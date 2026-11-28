using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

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

/// <summary>Cada prueba arranca su propia aplicación: activar el acceso cambia el estado de todo el servidor.</summary>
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

    protected async Task<HttpClient> Enabled(string username = "matias")
    {
        var client = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, HttpMethod.Post, "/api/auth/enable", new { username, password = "una clave larga" })).StatusCode);
        return client;
    }

    protected Task<HttpResponseMessage> Login(HttpClient client, string password, string? code = null, string username = "matias") =>
        Send(client, HttpMethod.Post, "/api/auth/login", new { username, password, code });
}

public sealed class AuthApiTests : AuthTestBase
{
    [Fact]
    public async Task WorksWithoutLoginUntilItIsTurnedOn()
    {
        var client = Factory.CreateClient();
        var state = await Json(await Send(client, HttpMethod.Get, "/api/auth"));
        Assert.False(state.GetProperty("enabled").GetBoolean());
        Assert.True(state.GetProperty("signedIn").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/books")).StatusCode);
    }

    [Fact]
    public async Task TurningItOnKeepsTheDataAndClosesTheDoorToStrangers()
    {
        var owner = Factory.CreateClient();
        await Send(owner, HttpMethod.Post, "/api/books", new { title = "Mi libro", author = "Ana", totalPages = 100 });

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(owner, HttpMethod.Post, "/api/auth/enable", new { username = "matias", password = "corta" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(owner, HttpMethod.Post, "/api/auth/enable", new { username = "Ma", password = "una clave larga" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(owner, HttpMethod.Post, "/api/auth/enable", new { username = "matias", password = "una clave larga" }, browser: false)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(owner, HttpMethod.Post, "/api/auth/enable", new { username = "matias", password = "una clave larga" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(owner, HttpMethod.Post, "/api/auth/enable", new { username = "otro", password = "una clave larga" })).StatusCode);

        Assert.Contains("Mi libro", await (await owner.GetAsync("/api/books")).Content.ReadAsStringAsync());
        var stranger = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/books")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(stranger, HttpMethod.Post, "/api/sessions", new { bookId = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await stranger.GetAsync("/health")).StatusCode);
        var state = await Json(await Send(stranger, HttpMethod.Get, "/api/auth"));
        Assert.True(state.GetProperty("enabled").GetBoolean());
        Assert.False(state.GetProperty("signedIn").GetBoolean());
    }

    [Fact]
    public async Task LoginNeedsTheRightPasswordAndTheCookieIsNotReadableByScripts()
    {
        await Enabled();
        var client = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "clave equivocada")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "una clave larga", username: "nadie")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, HttpMethod.Post, "/api/auth/login", new { username = "matias", password = "una clave larga" }, browser: false)).StatusCode);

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
        await Enabled();
        var client = Factory.CreateClient();
        for (var n = 0; n < 5; n++) Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "mal " + n)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(client, "una clave larga")).StatusCode);
        Factory.Time.Now = Factory.Time.Now.AddMinutes(6);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(client, "una clave larga")).StatusCode);
    }

    [Fact]
    public async Task ChangesThePasswordWithTheCurrentOneAndKeepsEachPersonsDataApart()
    {
        var admin = await Enabled();
        await Send(admin, HttpMethod.Post, "/api/books", new { title = "Libro del admin", author = "A", totalPages = 10 });
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Post, "/api/auth/password", new { current = "no es", next = "otra clave larga" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Post, "/api/auth/password", new { current = "una clave larga", next = "otra clave larga" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(Factory.CreateClient(), "una clave larga")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Post, "/api/users", new { username = "ana", password = "clave de ana 123" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(admin, HttpMethod.Post, "/api/users", new { username = "ana", password = "clave de ana 123" })).StatusCode);
        var ana = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await Login(ana, "clave de ana 123", username: "ana")).StatusCode);
        Assert.Equal(0, (await Json(await ana.GetAsync("/api/books"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(ana, HttpMethod.Post, "/api/users", new { username = "luis", password = "clave de luis 123" })).StatusCode);
    }

    [Fact]
    public async Task TurningItOffNeedsThePasswordAndRestoresOpenAccess()
    {
        var admin = await Enabled();
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Post, "/api/auth/disable", new { password = "mal" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Post, "/api/auth/disable", new { password = "una clave larga" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Factory.CreateClient().GetAsync("/api/books")).StatusCode);
    }
}

public sealed class AuthTotpTests : AuthTestBase
{
    private static string CodeAt(string secret, DateTimeOffset time, int stepOffset = 0) =>
        Totp.Code(Totp.FromBase32(secret), time.ToUnixTimeSeconds() / Totp.Period + stepOffset);

    [Fact]
    public async Task SecondFactorWithAuthenticatorCodesAndRecoveryCodes()
    {
        var client = await Enabled();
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
        var client = await Enabled();
        var secret = (await Json(await Send(client, HttpMethod.Post, "/api/auth/totp/setup"))).GetProperty("secret").GetString()!;
        await Send(client, HttpMethod.Post, "/api/auth/totp/confirm", new { code = CodeAt(secret, Factory.Time.Now) });
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(Factory.CreateClient(), "una clave larga")).StatusCode);

        var output = new StringWriter();
        var previous = Console.Out;
        Console.SetOut(output);
        try { Assert.Equal(0, await Cli.ResetPasswordAsync("matias", Factory.DataDir)); }
        finally { Console.SetOut(previous); }
        var password = output.ToString().Split('\n')[0].Split(": ")[1].Trim();

        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(Factory.CreateClient(), "una clave larga")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(Factory.CreateClient(), password)).StatusCode);
        Assert.Equal(1, await Cli.ResetPasswordAsync("nadie", Factory.DataDir));
    }
}
