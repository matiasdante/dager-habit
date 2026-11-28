using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

internal sealed record Credentials(string? Username, string? Password);
internal sealed record LoginRequest(string? Username, string? Password, string? Code);
internal sealed record PasswordChange(string? Current, string? Next);
internal sealed record CodeRequest(string? Code);
internal sealed record Confirmation(string? Password, string? Code);

/// <summary>Si el acceso con contraseña está activado. Se lee de la base al arrancar y se actualiza al cambiarlo.</summary>
internal sealed class AuthState { public volatile bool Enabled; }

internal static class Passwords
{
    private const int Iterations = 600_000;
    private static readonly byte[] DummySalt = new byte[16];

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"v1.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    /// <summary>Con un usuario inexistente hace el mismo trabajo, así el tiempo de respuesta no delata qué usuarios existen.</summary>
    public static bool Verify(string password, string? stored)
    {
        if (stored?.Split('.') is not ["v1", var rounds, var salt, var hash] || !int.TryParse(rounds, out var iterations) ||
            iterations is < 100_000 or > 5_000_000)
        {
            Rfc2898DeriveBytes.Pbkdf2(password, DummySalt, Iterations, HashAlgorithmName.SHA256, 32);
            return false;
        }
        try
        {
            var expected = Convert.FromBase64String(hash);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(salt), iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }

    public static string? Problem(string? password) =>
        password is { Length: >= 10 and <= 128 } ? null : "La contraseña tiene entre 10 y 128 caracteres.";
}

/// <summary>Contraseñas de un solo uso (RFC 6238) con HMAC-SHA1 y 6 dígitos: lo que aceptan Bitwarden y Google Authenticator.</summary>
internal static class Totp
{
    public const int Period = 30;
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string NewSecret() => Base32(RandomNumberGenerator.GetBytes(20));

    public static string Base32(byte[] data)
    {
        var text = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var value in data)
        {
            buffer = (buffer << 8) | value;
            for (bits += 8; bits >= 5; bits -= 5) text.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
            buffer &= (1 << bits) - 1;
        }
        if (bits > 0) text.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return text.ToString();
    }

    public static byte[] FromBase32(string text)
    {
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var letter in text.Where(letter => letter != '='))
        {
            buffer = (buffer << 5) | Alphabet.IndexOf(char.ToUpperInvariant(letter));
            bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; buffer &= (1 << bits) - 1; }
        }
        return bytes.ToArray();
    }

    public static string Code(byte[] key, long step, int digits = 6)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var mac = HMACSHA1.HashData(key, counter);
        var offset = mac[^1] & 0x0F;
        var binary = ((mac[offset] & 0x7F) << 24) | (mac[offset + 1] << 16) | (mac[offset + 2] << 8) | mac[offset + 3];
        return (binary % (int)Math.Pow(10, digits)).ToString().PadLeft(digits, '0');
    }

    /// <summary>Acepta el intervalo actual y uno a cada lado por si los relojes difieren. Devuelve el intervalo usado, o null.</summary>
    public static long? Verify(byte[] key, string? code, DateTimeOffset now, long lastStep)
    {
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit)) return null;
        for (var delta = -1; delta <= 1; delta++)
        {
            var step = now.ToUnixTimeSeconds() / Period + delta;
            if (step > lastStep && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, step)), Encoding.ASCII.GetBytes(code)))
                return step;
        }
        return null;
    }
}

internal static partial class AuthEndpoints
{
    public const string CookieName = "habit_session";
    private const int MaxFailures = 5;
    private static readonly TimeSpan Lockout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SessionLength = TimeSpan.FromDays(30);
    private const string Letters = "abcdefghjkmnpqrstuvwxyz23456789";

    [GeneratedRegex("^[a-z0-9._-]{3,32}$")] private static partial Regex UsernamePattern();

    private static string Sha256(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>Con el acceso activado, devuelve el usuario de la cookie, o null si no hay una sesión vigente.</summary>
    public static async Task<int?> UserFromCookieAsync(HttpContext context, HabitDb db, TimeProvider time)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var token) || token.Length is < 20 or > 100) return null;
        var hash = Sha256(token);
        var now = time.GetUtcNow().UtcDateTime;
        return await db.LoginSessions.Where(item => item.TokenHash == hash && item.ExpiresAt > now)
            .Select(item => (int?)item.UserId).FirstOrDefaultAsync(context.RequestAborted);
    }

    private static async Task SignInAsync(HttpContext context, HabitDb db, TimeProvider time, int userId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        await db.LoginSessions.Where(item => item.ExpiresAt < now).ExecuteDeleteAsync();
        db.LoginSessions.Add(new LoginSession { UserId = userId, TokenHash = Sha256(token), ExpiresAt = now.Add(SessionLength) });
        await db.SaveChangesAsync();
        // Secure solo con HTTPS: en una red local sin certificado el navegador rechazaría la cookie y nadie podría entrar.
        context.Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = context.Request.IsHttps, Path = "/", MaxAge = SessionLength
        });
    }

    private static bool IsLocalHost(HttpContext context) => context.Request.Host.Host is "localhost" or "127.0.0.1" or "[::1]" or "::1";

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/auth", async (HttpContext context, AuthState state, HabitDb db, CurrentUser current, CancellationToken cancellation) =>
        {
            var user = current.Id == 0 ? null : await db.Users.FirstOrDefaultAsync(item => item.Id == current.Id, cancellation);
            return Results.Ok(new
            {
                enabled = state.Enabled, signedIn = user is not null, username = user?.Username, isAdmin = user?.IsAdmin ?? false,
                totpEnabled = user?.TotpEnabled ?? false, https = context.Request.IsHttps, local = IsLocalHost(context)
            });
        });

        app.MapPost("/api/auth/enable", async (HttpContext context, Credentials request, AuthState state, HabitDb db, TimeProvider time,
            CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            if (state.Enabled) return Results.Conflict();
            var username = request.Username?.Trim().ToLowerInvariant();
            if (username is null || !UsernamePattern().IsMatch(username)) return Invalid("username", "El usuario tiene entre 3 y 32 letras, números, punto, guion o guion bajo.");
            if (Passwords.Problem(request.Password) is { } problem) return Invalid("password", problem);
            var owner = await db.Users.FirstAsync(item => item.Id == HabitDb.LocalUserId, cancellation);
            owner.Username = username;
            owner.PasswordHash = Passwords.Hash(request.Password!);
            var settings = await db.Settings.FirstOrDefaultAsync(cancellation);
            if (settings is null) db.Settings.Add(settings = new AppSettings { Id = 1 });
            settings.AuthEnabled = true;
            await db.SaveChangesAsync(cancellation);
            state.Enabled = true;
            await SignInAsync(context, db, time, owner.Id);
            return Results.NoContent();
        });

        app.MapPost("/api/auth/login", async (HttpContext context, LoginRequest request, AuthState state, HabitDb db, TimeProvider time,
            IDataProtectionProvider protection, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            if (!state.Enabled) return Results.Conflict();
            var now = time.GetUtcNow();
            var username = request.Username?.Trim().ToLowerInvariant() ?? "";
            var user = await db.Users.FirstOrDefaultAsync(item => item.Username == username, cancellation);
            if (user?.LockedUntil > now.UtcDateTime) return Results.Json(new { title = "Demasiados intentos. Esperá unos minutos." }, statusCode: 429);

            var passwordOk = Passwords.Verify(request.Password ?? "", user?.PasswordHash) && user is not null;
            var codeOk = true;
            if (passwordOk && user!.TotpEnabled)
            {
                if (string.IsNullOrWhiteSpace(request.Code)) return Results.Json(new { requires = "code" }, statusCode: 401);
                codeOk = await CodeAcceptedAsync(db, user, request.Code, now, protection, cancellation);
            }
            if (!passwordOk || !codeOk)
            {
                if (user is not null)
                {
                    user.FailedLogins++;
                    if (user.FailedLogins >= MaxFailures) (user.LockedUntil, user.FailedLogins) = (now.UtcDateTime.Add(Lockout), 0);
                    await db.SaveChangesAsync(cancellation);
                }
                return Results.Json(new { title = passwordOk ? "El código no es válido." : "Usuario o contraseña incorrectos." }, statusCode: 401);
            }
            user!.FailedLogins = 0;
            user.LockedUntil = null;
            await db.SaveChangesAsync(cancellation);
            await SignInAsync(context, db, time, user.Id);
            return Results.NoContent();
        }).RequireRateLimiting("login");

        app.MapPost("/api/auth/logout", async (HttpContext context, HabitDb db, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            if (context.Request.Cookies.TryGetValue(CookieName, out var token))
            {
                var hash = Sha256(token);
                await db.LoginSessions.Where(item => item.TokenHash == hash).ExecuteDeleteAsync(cancellation);
            }
            context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
            return Results.NoContent();
        });

        app.MapPost("/api/auth/password", async (HttpContext context, PasswordChange request, HabitDb db, CurrentUser current,
            CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var user = await db.Users.FirstAsync(item => item.Id == current.Id, cancellation);
            if (!Passwords.Verify(request.Current ?? "", user.PasswordHash)) return Invalid("current", "La contraseña actual no coincide.");
            if (Passwords.Problem(request.Next) is { } problem) return Invalid("next", problem);
            user.PasswordHash = Passwords.Hash(request.Next!);
            await db.SaveChangesAsync(cancellation);
            return Results.NoContent();
        }).RequireRateLimiting("login");

        app.MapPost("/api/auth/disable", async (HttpContext context, Confirmation request, AuthState state, HabitDb db, CurrentUser current,
            TimeProvider time, IDataProtectionProvider protection, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var user = await db.Users.FirstAsync(item => item.Id == current.Id, cancellation);
            if (!user.IsAdmin) return Results.StatusCode(403);
            if (await Confirm(db, user, request, time, protection, cancellation) is { } refused) return refused;
            (await db.Settings.FirstAsync(cancellation)).AuthEnabled = false;
            await db.LoginSessions.ExecuteDeleteAsync(cancellation);
            await db.SaveChangesAsync(cancellation);
            state.Enabled = false;
            context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
            return Results.NoContent();
        }).RequireRateLimiting("login");

        app.MapPost("/api/auth/totp/setup", async (HttpContext context, HabitDb db, CurrentUser current, IDataProtectionProvider protection,
            CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var user = await db.Users.FirstAsync(item => item.Id == current.Id, cancellation);
            if (user.TotpEnabled) return Results.Conflict();
            var secret = Totp.NewSecret();
            user.TotpSecret = protection.CreateProtector("totp").Protect(secret);
            await db.SaveChangesAsync(cancellation);
            var label = Uri.EscapeDataString("The Dager Habit:" + user.Username);
            return Results.Ok(new { secret, uri = $"otpauth://totp/{label}?secret={secret}&issuer=The%20Dager%20Habit&algorithm=SHA1&digits=6&period=30" });
        });

        app.MapPost("/api/auth/totp/confirm", async (HttpContext context, CodeRequest request, HabitDb db, CurrentUser current,
            TimeProvider time, IDataProtectionProvider protection, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var user = await db.Users.FirstAsync(item => item.Id == current.Id, cancellation);
            if (user.TotpEnabled || user.TotpSecret is null) return Results.Conflict();
            var key = Totp.FromBase32(protection.CreateProtector("totp").Unprotect(user.TotpSecret));
            if (Totp.Verify(key, request.Code, time.GetUtcNow(), 0) is not { } step) return Invalid("code", "El código no es válido. Revisá que la hora del celular sea la correcta.");
            user.TotpEnabled = true;
            user.LastTotpStep = step;
            var codes = Enumerable.Range(0, 10).Select(_ => NewRecoveryCode()).ToList();
            db.RecoveryCodes.AddRange(codes.Select(code => new RecoveryCode { UserId = user.Id, Hash = Sha256(Normalize(code)) }));
            await db.SaveChangesAsync(cancellation);
            return Results.Ok(new { recoveryCodes = codes });
        }).RequireRateLimiting("login");

        app.MapPost("/api/auth/totp/disable", async (HttpContext context, Confirmation request, HabitDb db, CurrentUser current,
            TimeProvider time, IDataProtectionProvider protection, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var user = await db.Users.FirstAsync(item => item.Id == current.Id, cancellation);
            if (!user.TotpEnabled) return Results.Conflict();
            if (await Confirm(db, user, request, time, protection, cancellation) is { } refused) return refused;
            user.TotpEnabled = false;
            user.TotpSecret = null;
            await db.RecoveryCodes.Where(item => item.UserId == user.Id).ExecuteDeleteAsync(cancellation);
            await db.SaveChangesAsync(cancellation);
            return Results.NoContent();
        }).RequireRateLimiting("login");

        app.MapGet("/api/users", async (HabitDb db, CurrentUser current, CancellationToken cancellation) =>
            await db.Users.AnyAsync(item => item.Id == current.Id && item.IsAdmin, cancellation)
                ? Results.Ok(await db.Users.OrderBy(item => item.Id).Select(item => new { item.Id, item.Username, item.IsAdmin }).ToListAsync(cancellation))
                : Results.StatusCode(403));

        app.MapPost("/api/users", async (HttpContext context, Credentials request, HabitDb db, CurrentUser current, AuthState state,
            CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            if (!state.Enabled || !await db.Users.AnyAsync(item => item.Id == current.Id && item.IsAdmin, cancellation)) return Results.StatusCode(403);
            var username = request.Username?.Trim().ToLowerInvariant();
            if (username is null || !UsernamePattern().IsMatch(username)) return Invalid("username", "El usuario tiene entre 3 y 32 letras, números, punto, guion o guion bajo.");
            if (Passwords.Problem(request.Password) is { } problem) return Invalid("password", problem);
            if (await db.Users.AnyAsync(item => item.Username == username, cancellation)) return Results.Conflict();
            db.Users.Add(new User { Username = username, PasswordHash = Passwords.Hash(request.Password!) });
            await db.SaveChangesAsync(cancellation);
            return Results.NoContent();
        });
    }

    /// <summary>Operaciones delicadas: piden la contraseña y, si hay segundo factor, también el código.</summary>
    private static async Task<IResult?> Confirm(HabitDb db, User user, Confirmation request, TimeProvider time, IDataProtectionProvider protection,
        CancellationToken cancellation)
    {
        if (!Passwords.Verify(request.Password ?? "", user.PasswordHash)) return Invalid("password", "La contraseña no coincide.");
        if (user.TotpEnabled && !await CodeAcceptedAsync(db, user, request.Code, time.GetUtcNow(), protection, cancellation))
            return Invalid("code", "El código no es válido.");
        return null;
    }

    /// <summary>Un código de 6 dígitos de la app o uno de recuperación, que se gasta al usarlo.</summary>
    private static async Task<bool> CodeAcceptedAsync(HabitDb db, User user, string? code, DateTimeOffset now, IDataProtectionProvider protection,
        CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(code) || user.TotpSecret is null) return false;
        var key = Totp.FromBase32(protection.CreateProtector("totp").Unprotect(user.TotpSecret));
        if (Totp.Verify(key, code.Trim(), now, user.LastTotpStep) is { } step)
        {
            user.LastTotpStep = step;
            await db.SaveChangesAsync(cancellation);
            return true;
        }
        var hash = Sha256(Normalize(code));
        var recovery = await db.RecoveryCodes.FirstOrDefaultAsync(item => item.UserId == user.Id && item.Hash == hash && !item.Used, cancellation);
        if (recovery is null) return false;
        recovery.Used = true;
        await db.SaveChangesAsync(cancellation);
        return true;
    }

    private static string Normalize(string code) => new(code.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static string NewRecoveryCode()
    {
        var text = new string(Enumerable.Range(0, 10).Select(_ => Letters[RandomNumberGenerator.GetInt32(Letters.Length)]).ToArray());
        return text[..5] + "-" + text[5..];
    }
}

/// <summary>Comandos de mantenimiento que se corren con `dotnet Habit.Api.dll reset-password &lt;usuario&gt;`, sin levantar la web.</summary>
internal static class Cli
{
    public static async Task<int> ResetPasswordAsync(string username, string dataPath)
    {
        Directory.CreateDirectory(dataPath);
        await using var db = new HabitDb(new DbContextOptionsBuilder<HabitDb>().UseSqlite(HabitDb.ConnectionString(dataPath)).Options, new CurrentUser());
        await db.Database.MigrateAsync();
        var user = await db.Users.FirstOrDefaultAsync(item => item.Username == username.Trim().ToLowerInvariant());
        if (user is null)
        {
            Console.Error.WriteLine($"No existe el usuario \"{username}\".");
            return 1;
        }
        var password = new string(Enumerable.Range(0, 16).Select(_ => "abcdefghjkmnpqrstuvwxyz23456789"[RandomNumberGenerator.GetInt32(31)]).ToArray());
        user.PasswordHash = Passwords.Hash(password);
        user.TotpEnabled = false;
        user.TotpSecret = null;
        user.FailedLogins = 0;
        user.LockedUntil = null;
        await db.RecoveryCodes.Where(item => item.UserId == user.Id).ExecuteDeleteAsync();
        await db.LoginSessions.Where(item => item.UserId == user.Id).ExecuteDeleteAsync();
        await db.SaveChangesAsync();
        Console.WriteLine($"Contraseña nueva de \"{user.Username}\": {password}");
        Console.WriteLine("Se desactivó el segundo factor y se cerraron las sesiones. Cambiá la contraseña al entrar.");
        return 0;
    }
}
