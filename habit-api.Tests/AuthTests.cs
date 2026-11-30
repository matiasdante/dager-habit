using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public sealed class TotpTests
{
    private static readonly byte[] Rfc = "12345678901234567890"u8.ToArray();

    // Vectores de la RFC 6238 (apéndice B, SHA-1, 8 dígitos).
    [Theory]
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    [InlineData(20000000000L, "65353130")]
    public void MatchesTheRfcVectors(long seconds, string expected) =>
        Assert.Equal(expected, Totp.Code(Rfc, seconds / Totp.Period, 8));

    [Fact]
    public void Base32RoundTrips()
    {
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", Totp.Base32(Rfc));
        Assert.Equal(Rfc, Totp.FromBase32("gezdgnbvgy3tqojqgezdgnbvgy3tqojq"));
    }

    [Fact]
    public void AcceptsOneStepOfClockSkewAndNeverReusesACode()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_010);
        var step = now.ToUnixTimeSeconds() / Totp.Period;
        Assert.Equal(step, Totp.Verify(Rfc, Totp.Code(Rfc, step), now, 0));
        Assert.Equal(step - 1, Totp.Verify(Rfc, Totp.Code(Rfc, step - 1), now, 0));
        Assert.Null(Totp.Verify(Rfc, Totp.Code(Rfc, step - 2), now, 0));
        Assert.Null(Totp.Verify(Rfc, Totp.Code(Rfc, step), now, step));
        Assert.Null(Totp.Verify(Rfc, "12345", now, 0));
        Assert.Null(Totp.Verify(Rfc, "abcdef", now, 0));
    }
}

public sealed class PasswordTests
{
    [Fact]
    public void VerifiesOnlyTheRightPasswordAndRejectsMalformedHashes()
    {
        var hash = Passwords.Hash("una clave larga");
        Assert.True(Passwords.Verify("una clave larga", hash));
        Assert.False(Passwords.Verify("otra clave larga", hash));
        Assert.False(Passwords.Verify("una clave larga", null));
        Assert.False(Passwords.Verify("una clave larga", "v1.1.x.y"));
        Assert.NotEqual(hash, Passwords.Hash("una clave larga"));
    }

    [Theory]
    [InlineData("corta", false)]
    [InlineData("una clave larga", true)]
    public void RequiresAtLeastTenCharacters(string password, bool valid) => Assert.Equal(valid, Passwords.Problem(password) is null);
}

/// <summary>Cada prueba de acceso arranca con su propia base.</summary>
public abstract class AuthTestBase : IDisposable
{
    protected SessionApiFactory Factory { get; } = new();

    public void Dispose() => Factory.Dispose();

    protected static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, object? body = null, bool browser = true)
    {
        var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        if (browser) request.Headers.Add("X-Habit-Request", "1");
        return await client.SendAsync(request);
    }

    protected static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    protected Task<HttpClient> Configured() => Factory.CreateAuthenticatedClientAsync();

    protected Task<HttpResponseMessage> Login(HttpClient client, string password, string? code = null, string username = "admin") =>
        Send(client, HttpMethod.Post, "/api/auth/login", new { username, password, code });

    protected static Task<HttpResponseMessage> SetInitialPassword(HttpClient client, string password) =>
        Send(client, HttpMethod.Post, "/api/auth/bootstrap", new { password });
}

public sealed class AuthApiTests : AuthTestBase
{
    [Fact]
    public async Task DeniesPrivateEndpointsBeforeAndDuringInitialPasswordSetup()
    {
        var client = Factory.CreateClient();
        var state = await Json(await Send(client, HttpMethod.Get, "/api/auth"));
        Assert.True(state.GetProperty("setupRequired").GetBoolean());
        Assert.False(state.GetProperty("signedIn").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/books")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SetInitialPassword(client, "una clave larga")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "no es vacía")).StatusCode);

        var login = await Login(client, "");
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("password", (await Json(login)).GetProperty("requires").GetString());
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("habit_setup=", cookie);
        Assert.Contains("path=/api/auth/bootstrap", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/books")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(client, HttpMethod.Post, "/api/users", new { username = "ana" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetInitialPassword(client, "corta")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SetInitialPassword(client, "una clave larga")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/books")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(Factory.CreateClient(), "")).StatusCode);
    }

    [Fact]
    public async Task ConcurrentSetupKeepsTheOwnersDataAndOnlyOnePasswordWins()
    {
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HabitDb>();
            db.Books.Add(new Book { UserId = HabitDb.LocalUserId, Title = "Mi libro", Author = "Ana" });
            await db.SaveChangesAsync();
        }
        var clients = new[] { Factory.CreateClient(), Factory.CreateClient() };
        foreach (var client in clients) Assert.Equal(HttpStatusCode.OK, (await Login(client, "")).StatusCode);
        var results = await Task.WhenAll(SetInitialPassword(clients[0], "una clave larga"), SetInitialPassword(clients[1], "otra clave larga"));
        var winner = Array.FindIndex(results, result => result.StatusCode == HttpStatusCode.NoContent);
        Assert.InRange(winner, 0, 1);
        Assert.Equal(HttpStatusCode.Conflict, results[1 - winner].StatusCode);
        Assert.Contains("Mi libro", await (await clients[winner].GetAsync("/api/books")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await clients[1 - winner].GetAsync("/api/books")).StatusCode);
    }

    [Fact]
    public async Task InitialSetupRejectsPublicHostsAndForwardedLocalhost()
    {
        var remote = Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://habit.example") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(remote, "")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetInitialPassword(remote, "una clave larga")).StatusCode);

        var proxy = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await Login(proxy, "")).StatusCode);
        proxy.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        Assert.False((await Json(await proxy.GetAsync("/api/auth"))).GetProperty("localSetup").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(proxy, "")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetInitialPassword(proxy, "una clave larga")).StatusCode);
    }

    [Fact]
    public async Task LoginNeedsTheRightPasswordAndTheCookieIsNotReadableByScripts()
    {
        await Configured();
        var client = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "clave equivocada")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "una clave larga", username: "nadie")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, HttpMethod.Post, "/api/auth/login", new { username = "admin", password = "una clave larga" }, browser: false)).StatusCode);

        var ok = await Login(client, "una clave larga");
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        var cookie = ok.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/books")).StatusCode);

        await Send(client, HttpMethod.Post, "/api/auth/logout");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/books")).StatusCode);
    }

    [Fact]
    public async Task LocksTheAccountAfterFiveFailuresAndOpensAgainLater()
    {
        await Configured();
        var client = Factory.CreateClient();
        for (var n = 0; n < 5; n++) Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "mal " + n)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(client, "una clave larga")).StatusCode);
        Factory.Time.Now = Factory.Time.Now.AddMinutes(6);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(client, "una clave larga")).StatusCode);
    }

    [Fact]
    public async Task ChangesThePasswordWithTheCurrentOneAndKeepsEachPersonsDataApart()
    {
        var admin = await Configured();
        var oldSession = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await Login(oldSession, "una clave larga")).StatusCode);
        await Send(admin, HttpMethod.Post, "/api/books", new { title = "Libro del admin", author = "A", totalPages = 10 });
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Post, "/api/auth/password", new { current = "no es", next = "otra clave larga" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Post, "/api/auth/password", new { current = "una clave larga", next = "otra clave larga" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(Factory.CreateClient(), "una clave larga")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.GetAsync("/api/books")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Post, "/api/users", new { username = "ana", password = "clave de ana 123" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Post, "/api/users", new { username = "ana", password = "clave de ana 123", adminPassword = "una clave larga" })).StatusCode);
        var invite = new { username = "ana", password = "clave de ana 123", adminPassword = "otra clave larga" };
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Post, "/api/users", invite)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(admin, HttpMethod.Post, "/api/users", invite)).StatusCode);
        var ana = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await Login(ana, "clave de ana 123", username: "ana")).StatusCode);
        Assert.Equal(0, (await Json(await ana.GetAsync("/api/books"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(ana, HttpMethod.Post, "/api/users", new { username = "luis", password = "clave de luis 123", adminPassword = "clave de ana 123" })).StatusCode);
    }

    [Fact]
    public async Task LegacyCredentialsStillWorkEvenIfAccessWasPreviouslyDisabled()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HabitDb>();
        var owner = await db.Users.SingleAsync(item => item.Id == HabitDb.LocalUserId);
        owner.Username = "local";
        owner.PasswordHash = Passwords.Hash("una clave larga");
        await db.SaveChangesAsync();
        await AuthEndpoints.NameInitialAdminAsync(db);

        var client = Factory.CreateClient();
        Assert.False((await Json(await client.GetAsync("/api/auth"))).GetProperty("setupRequired").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(client, "una clave larga", username: "local")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(client, HttpMethod.Post, "/api/auth/disable", new { password = "una clave larga" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync("/api/books")).StatusCode);
    }
}

public sealed class AuthTotpTests : AuthTestBase
{
    private static string CodeAt(string secret, DateTimeOffset time, int stepOffset = 0) =>
        Totp.Code(Totp.FromBase32(secret), time.ToUnixTimeSeconds() / Totp.Period + stepOffset);

    [Fact]
    public async Task SecondFactorWithAuthenticatorCodesAndRecoveryCodes()
    {
        var client = await Configured();
        var setup = await Json(await Send(client, HttpMethod.Post, "/api/auth/totp/setup"));
        var secret = setup.GetProperty("secret").GetString()!;
        Assert.StartsWith("otpauth://totp/", setup.GetProperty("uri").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, HttpMethod.Post, "/api/auth/totp/confirm", new { code = "000000" })).StatusCode);
        var confirmed = await Json(await Send(client, HttpMethod.Post, "/api/auth/totp/confirm", new { code = CodeAt(secret, Factory.Time.Now) }));
        var recovery = confirmed.GetProperty("recoveryCodes").EnumerateArray().Select(item => item.GetString()!).ToList();
        Assert.Equal(10, recovery.Count);

        var other = Factory.CreateClient();
        var needsCode = await Login(other, "una clave larga");
        Assert.Equal(HttpStatusCode.Unauthorized, needsCode.StatusCode);
        Assert.Equal("code", (await Json(needsCode)).GetProperty("requires").GetString());

        // El código de la confirmación ya se usó: hace falta el del intervalo siguiente.
        Factory.Time.Now = Factory.Time.Now.AddSeconds(Totp.Period);
        var code = CodeAt(secret, Factory.Time.Now);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(other, "una clave larga", code)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(Factory.CreateClient(), "una clave larga", code)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Login(Factory.CreateClient(), "una clave larga", recovery[0])).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(Factory.CreateClient(), "una clave larga", recovery[0])).StatusCode);
    }

    [Fact]
    public async Task TheResetCommandSetsANewPasswordAndRemovesTheSecondFactor()
    {
        var client = await Configured();
        var secret = (await Json(await Send(client, HttpMethod.Post, "/api/auth/totp/setup"))).GetProperty("secret").GetString()!;
        await Send(client, HttpMethod.Post, "/api/auth/totp/confirm", new { code = CodeAt(secret, Factory.Time.Now) });
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(Factory.CreateClient(), "una clave larga")).StatusCode);

        var output = new StringWriter();
        var previous = Console.Out;
        Console.SetOut(output);
        try { Assert.Equal(0, await Cli.ResetPasswordAsync("admin", Factory.DataDir)); }
        finally { Console.SetOut(previous); }
        var password = output.ToString().Split('\n')[0].Split(": ")[1].Trim();

        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(Factory.CreateClient(), "una clave larga")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(Factory.CreateClient(), password)).StatusCode);
        Assert.Equal(1, await Cli.ResetPasswordAsync("nadie", Factory.DataDir));
    }
}
