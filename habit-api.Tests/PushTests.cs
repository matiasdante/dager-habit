using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

sealed class FakeSender : IPushSender
{
    public List<PushMessage> Sent { get; } = [];
    public PushResult Result { get; set; } = PushResult.Sent;

    public Task<PushResult> SendAsync(PushDevice device, PushMessage message, VapidKeys keys, CancellationToken cancellation)
    {
        if (Result == PushResult.Sent) Sent.Add(message);
        return Task.FromResult(Result);
    }
}

public sealed class PushApiFactory : ApiFactory
{
    internal ManualTime Time { get; } = new("2026-11-20T22:30:00Z");
    internal FakeSender Sender { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.ConfigureTestServices(services =>
    {
        foreach (var item in services.Where(item => item.ServiceType == typeof(TimeProvider) || item.ServiceType == typeof(IPushSender) ||
            item.ImplementationType == typeof(MetadataWorker) || item.ImplementationType == typeof(ReminderWorker)).ToList()) services.Remove(item);
        services.AddSingleton<TimeProvider>(Time);
        services.AddSingleton<IPushSender>(Sender);
    });
}

public sealed class PushTests : IAsyncLifetime
{
    private readonly PushApiFactory factory = new();
    private HttpClient client = null!;
    private ReminderWorker Worker => new(factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<ReminderWorker>.Instance);

    public async Task InitializeAsync() => client = await factory.CreateAuthenticatedClientAsync();
    public Task DisposeAsync() { factory.Dispose(); return Task.CompletedTask; }

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body = null, bool browser = true)
    {
        var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        if (browser) request.Headers.Add("X-Habit-Request", "1");
        return client.SendAsync(request);
    }

    private static object Device(string host = "fcm.googleapis.com") =>
        new { endpoint = $"https://{host}/fcm/send/abc123", keys = new { p256dh = "BKey", auth = "authkey" } };

    private async Task Setup(string time = "20:00")
    {
        await Send(HttpMethod.Put, "/api/me/time-zone", new { timeZone = "America/Argentina/Buenos_Aires" });
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/api/push/subscribe", Device())).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Put, "/api/me/reminder", new { time })).StatusCode);
    }

    private async Task AddBook() => await Send(HttpMethod.Post, "/api/books", new { title = "Libro", author = "Ana", totalPages = 300 });
    private void At(string utc) => factory.Time.Now = DateTimeOffset.Parse(utc);

    [Fact]
    public async Task OnlyKnownPushServicesOverHttpsAreAccepted()
    {
        foreach (var bad in new[] { "http://fcm.googleapis.com/x", "https://127.0.0.1/x", "https://evil.example.com/x", "https://fcm.googleapis.com.evil.com/x", "https://fcm.googleapis.com:8443/x" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/push/subscribe",
                new { endpoint = bad, keys = new { p256dh = "k", auth = "a" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/push/subscribe", new { endpoint = "https://fcm.googleapis.com/x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/api/push/subscribe", Device(), browser: false)).StatusCode);
        foreach (var good in new[] { "fcm.googleapis.com", "updates.push.services.mozilla.com", "web.push.apple.com", "wns2-par02p.notify.windows.com" })
            Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/api/push/subscribe", Device(good))).StatusCode);
    }

    [Fact]
    public async Task TheVapidKeyIsCreatedOnceAndStaysTheSame()
    {
        var first = (await (await client.GetAsync("/api/push/key")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("publicKey").GetString();
        var second = (await (await client.GetAsync("/api/push/key")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("publicKey").GetString();
        Assert.Equal(first, second);
        Assert.True(first!.Length >= 80);
    }

    [Fact]
    public async Task TheReminderTimeIsValidatedAndReportedInMe()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/api/me/reminder", new { time = "25:99" })).StatusCode);
        await Send(HttpMethod.Put, "/api/me/reminder", new { time = "07:05" });
        Assert.Equal("07:05", (await client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("reminderTime").GetString());
        await Send(HttpMethod.Put, "/api/me/reminder", new { time = (string?)null });
        Assert.Equal(JsonValueKind.Null, (await client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("reminderTime").ValueKind);
    }

    [Fact]
    public async Task SendsOneNeutralReminderPerDayAtTheChosenLocalTime()
    {
        await Setup();
        await AddBook();
        At("2026-11-20T22:30:00Z"); // 19:30 en Buenos Aires: todavía no es la hora.
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Empty(factory.Sender.Sent);

        At("2026-11-20T23:30:00Z"); // 20:30
        await Worker.RunOnceAsync(CancellationToken.None);
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Equal("🌱 ¿Un rato para leer?", Assert.Single(factory.Sender.Sent).Title);

        At("2026-11-21T23:30:00Z");
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Equal(2, factory.Sender.Sent.Count);
    }

    [Fact]
    public async Task DoesNotRemindAfterTheWindowOnceTheDayIsDoneOrDuringAPause()
    {
        await Setup();
        await AddBook();
        At("2026-11-21T02:30:00Z"); // 23:30 del 20: pasaron más de 3 horas desde las 20:00.
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Empty(factory.Sender.Sent);

        At("2026-11-21T23:30:00Z");
        await Send(HttpMethod.Post, "/api/pauses", new { from = "2026-11-21", to = "2026-11-22" });
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Empty(factory.Sender.Sent);

        At("2026-11-23T23:30:00Z");
        var bookId = (await (await Send(HttpMethod.Get, "/api/books")).Content.ReadFromJsonAsync<JsonElement>())[0].GetProperty("id").GetInt32();
        var session = (await (await Send(HttpMethod.Post, "/api/sessions", new { bookId })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        await Send(HttpMethod.Post, $"/api/sessions/{session}/finish", new { recall = "Ya leí hoy" });
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Empty(factory.Sender.Sent);
    }

    [Fact]
    public async Task CountsTheReviewsThatAreDueAndStaysQuietWithNothingToDo()
    {
        await Setup();
        // Sin libros ni repasos no hay nada para hacer: no se avisa.
        At("2026-11-20T23:30:00Z");
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Empty(factory.Sender.Sent);

        await AddBook();
        At("2026-11-18T15:00:00Z");
        var bookId = (await (await Send(HttpMethod.Get, "/api/books")).Content.ReadFromJsonAsync<JsonElement>())[0].GetProperty("id").GetInt32();
        var session = (await (await Send(HttpMethod.Post, "/api/sessions", new { bookId })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        await Send(HttpMethod.Post, $"/api/sessions/{session}/finish", new { recall = "Leí el 18" }); // repaso para el 20
        At("2026-11-20T23:30:00Z");
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Equal("🌿 Tenés un repaso", Assert.Single(factory.Sender.Sent).Title);
    }

    [Fact]
    public async Task RepeatsOnScheduleUntilReadingIsSavedOrRemindersAreDisabled()
    {
        await Setup();
        await AddBook();
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/api/me/reminder", new { time = "20:00", repeats = 3, interval = 60 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/api/me/reminder", new { time = "20:00", repeats = 2, interval = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Put, "/api/me/reminder", new { time = "20:00", repeats = 2, interval = 60 })).StatusCode);
        foreach (var utc in new[] { "2026-11-20T23:00:00Z", "2026-11-20T23:59:00Z", "2026-11-21T00:00:00Z" })
        {
            At(utc);
            await Worker.RunOnceAsync(CancellationToken.None);
            Assert.Equal(utc.EndsWith("00:00:00Z") ? 2 : 1, factory.Sender.Sent.Count);
        }

        var book = (await client.GetFromJsonAsync<JsonElement[]>("/api/books"))![0].GetProperty("id").GetInt32();
        var session = (await (await Send(HttpMethod.Post, "/api/sessions", new { bookId = book })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        await Send(HttpMethod.Post, $"/api/sessions/{session}/finish", new { recall = "Leí antes del último aviso" });
        At("2026-11-21T01:00:00Z");
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Equal(2, factory.Sender.Sent.Count);

        await Send(HttpMethod.Put, "/api/me/reminder", new { time = (string?)null });
        At("2026-11-21T23:00:00Z");
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Equal(2, factory.Sender.Sent.Count);
    }

    [Fact]
    public async Task ForgetsDevicesThatAreGoneAndRetriesWhenDeliveryFails()
    {
        await Setup();
        await AddBook();
        At("2026-11-20T23:30:00Z");
        factory.Sender.Result = PushResult.Failed;
        await Worker.RunOnceAsync(CancellationToken.None);
        factory.Sender.Result = PushResult.Sent;
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Single(factory.Sender.Sent);

        At("2026-11-21T23:30:00Z");
        factory.Sender.Result = PushResult.Gone;
        await Worker.RunOnceAsync(CancellationToken.None);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("devices").GetInt32());
    }

    [Fact]
    public async Task TheTestNoticeReachesTheRegisteredDevices()
    {
        await Setup();
        Assert.Equal(1, (await (await Send(HttpMethod.Post, "/api/push/test")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sent").GetInt32());
        await Send(HttpMethod.Post, "/api/push/unsubscribe", new { endpoint = "https://fcm.googleapis.com/fcm/send/abc123" });
        Assert.Equal(0, (await (await Send(HttpMethod.Post, "/api/push/test")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sent").GetInt32());
    }
}
