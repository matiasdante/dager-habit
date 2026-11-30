using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public sealed class AiTests : IAsyncLifetime
{
    private const string Key = "fixture-key-for-ai-provider";
    private const string Note = "Espaciar los repasos ayuda a recuperar lo leído con las propias palabras.";
    private readonly AiTestFactory factory = new();
    private HttpClient client = null!;

    public async Task InitializeAsync() => client = await factory.CreateAuthenticatedClientAsync();
    public Task DisposeAsync() { factory.Dispose(); return Task.CompletedTask; }

    [Fact]
    public async Task QuizUsesOnlyOwnNotesAndRevealsAnswersInOrderOncePerLocalDay()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/api/ai/quiz")).StatusCode);
        await AddNote(1, Note);
        var otherId = await AddReader();
        await AddNote(otherId, "Nota personal de otra cuenta que jamás debe salir.");
        (await Configure("openai", "modelo-de-prueba", Key)).EnsureSuccessStatusCode();

        var settings = await client.GetStringAsync("/api/ai");
        Assert.Contains("\"hasKey\":true", settings);
        Assert.DoesNotContain(Key, settings);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HabitDb>();
            scope.ServiceProvider.GetRequiredService<CurrentUser>().Id = 1;
            var encrypted = (await db.AiPreferences.SingleAsync()).ProtectedKey;
            Assert.NotNull(encrypted);
            Assert.DoesNotContain(Key, encrypted);
        }

        var response = await Send(HttpMethod.Post, "/api/ai/quiz");
        response.EnsureSuccessStatusCode();
        var question = await response.Content.ReadFromJsonAsync<JsonElement>();
        var day = question.GetProperty("day").GetString();
        Assert.Equal(0, question.GetProperty("index").GetInt32());
        Assert.Equal(4, question.GetProperty("choices").GetArrayLength());
        Assert.False(question.TryGetProperty("correctIndex", out _));
        var provider = Assert.Single(factory.Provider.Requests);
        Assert.Equal("https://api.openai.com/v1/chat/completions", provider.Url);
        Assert.Equal(Key, provider.Key);
        var notes = JsonDocument.Parse(provider.Body).RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
        Assert.Equal(new[] { Note }, JsonSerializer.Deserialize<string[]>(notes));

        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/api/ai/quiz/answer", new { day, index = 1, choice = 1 })).StatusCode);
        var answer = await Send(HttpMethod.Post, "/api/ai/quiz/answer", new { day, index = 0, choice = 1 });
        answer.EnsureSuccessStatusCode();
        Assert.Equal(1, (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("correctIndex").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/api/ai/quiz/answer", new { day, index = 0, choice = 1 })).StatusCode);

        var resumed = await (await Send(HttpMethod.Post, "/api/ai/quiz")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, resumed.GetProperty("index").GetInt32());
        (await Send(HttpMethod.Post, "/api/ai/quiz/answer", new { day, index = 1, choice = 2 })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/api/ai/quiz")).StatusCode);
        Assert.Single(factory.Provider.Requests);

        factory.Time.Now = factory.Time.Now.AddDays(1);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, "/api/ai/quiz")).StatusCode);
        Assert.Equal(2, factory.Provider.Requests.Count);
    }

    [Fact]
    public async Task ExplicitOriginAllowsLocalModelsAndOtherOriginsAndHeadersAreRejected()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Configure("ollama", "modelo-local", null, "http://127.0.0.1:11434/v1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Configure("custom", "modelo-local", null, "http://local-llm.evil.example:11434/v1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Configure("ollama", "modelo-local", null, "http://local-llm:11434/v1?key=hidden")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Configure("ollama", "modelo-local", null, "http://admin:password@local-llm:11434/v1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Configure("claude", "modelo-inventado", "no\nheaders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, "/api/ai", new { provider = "openai", model = "modelo", apiKey = Key }, browser: false)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, "/api/ai", new { provider = "openai", model = "modelo", apiKey = Key }, host: "habit.example")).StatusCode);

        (await Configure("ollama", "modelo-local", null, "http://local-llm:11434/v1")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/api/ai/quiz")).StatusCode);
        Assert.Empty(factory.Provider.Requests);
        await AddNote(1, Note);
        (await Send(HttpMethod.Post, "/api/ai/quiz")).EnsureSuccessStatusCode();
        var request = Assert.Single(factory.Provider.Requests);
        Assert.Equal("http://local-llm:11434/v1/chat/completions", request.Url);
        Assert.Null(request.Key);
    }

    [Fact]
    public async Task ClaudeUsesMessagesAndSwitchingProvidersCannotReuseThePreviousKey()
    {
        await AddNote(1, Note);
        (await Configure("openai", "modelo-de-prueba", Key)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await Configure("claude", "modelo-claude", null)).StatusCode);
        (await Configure("claude", "modelo-claude", Key)).EnsureSuccessStatusCode();
        (await Configure("claude", "modelo-claude-nuevo", null)).EnsureSuccessStatusCode();
        (await Send(HttpMethod.Post, "/api/ai/quiz")).EnsureSuccessStatusCode();
        var request = Assert.Single(factory.Provider.Requests);
        Assert.Equal("https://api.anthropic.com/v1/messages", request.Url);
        Assert.Equal(Key, request.Key);
        Assert.Equal("2023-06-01", request.ApiVersion);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("modelo-claude-nuevo", body.RootElement.GetProperty("model").GetString());
        Assert.True(body.RootElement.TryGetProperty("system", out _));
    }

    [Fact]
    public async Task ProviderFailureCanBeSkippedAndDisablingDeletesTheQuizAndCredential()
    {
        await AddNote(1, Note);
        (await Configure("groq", "modelo-de-prueba", Key)).EnsureSuccessStatusCode();
        factory.Provider.Status = HttpStatusCode.Unauthorized;
        var failed = await Send(HttpMethod.Post, "/api/ai/quiz");
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.DoesNotContain(Key, await failed.Content.ReadAsStringAsync());
        (await Send(HttpMethod.Post, "/api/ai/quiz/skip", new { day = (string?)null })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/api/ai/quiz")).StatusCode);
        Assert.Single(factory.Provider.Requests);

        (await Send(HttpMethod.Delete, "/api/ai")).EnsureSuccessStatusCode();
        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("aiEnabled").GetBoolean());
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentUser>().Id = 1;
        var db = scope.ServiceProvider.GetRequiredService<HabitDb>();
        Assert.Empty(await db.AiPreferences.ToListAsync());
        Assert.Empty(await db.MemoryQuizzes.ToListAsync());
    }

    [Fact]
    public async Task SkippingDuringGenerationWinsWithoutSendingADuplicateRequest()
    {
        await AddNote(1, Note);
        (await Configure("gemini", "modelo-de-prueba", Key)).EnsureSuccessStatusCode();
        var pause = factory.Provider.Pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var generating = Send(HttpMethod.Post, "/api/ai/quiz");
        await factory.Provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/api/ai/quiz")).StatusCode);
            (await Send(HttpMethod.Post, "/api/ai/quiz/skip", new { day = (string?)null })).EnsureSuccessStatusCode();
        }
        finally { pause.TrySetResult(); }
        Assert.Equal(HttpStatusCode.NoContent, (await generating).StatusCode);
        Assert.Single(factory.Provider.Requests);
    }

    [Fact]
    public async Task TheQuestionDeadlineSurvivesReloadAndRevealsTheAnswerAtZero()
    {
        await AddNote(1, Note);
        (await Configure("openai", "modelo-de-prueba", Key)).EnsureSuccessStatusCode();
        var opened = await (await Send(HttpMethod.Post, "/api/ai/quiz")).Content.ReadFromJsonAsync<JsonElement>();
        var day = opened.GetProperty("day").GetString();
        Assert.Equal(30_000, opened.GetProperty("timer").GetProperty("remainingMs").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/api/ai/quiz/answer", new { day, index = 0, choice = (int?)null })).StatusCode);

        factory.Time.Now = factory.Time.Now.AddSeconds(29);
        var reopened = await (await Send(HttpMethod.Post, "/api/ai/quiz")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1000, reopened.GetProperty("timer").GetProperty("remainingMs").GetInt32());
        factory.Time.Now = factory.Time.Now.AddSeconds(1);
        var expired = await Send(HttpMethod.Post, "/api/ai/quiz/answer", new { day, index = 0, choice = (int?)null });
        expired.EnsureSuccessStatusCode();
        var feedback = await expired.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(feedback.GetProperty("expired").GetBoolean());
        Assert.True(feedback.GetProperty("hasNext").GetBoolean());
        Assert.Equal(1, feedback.GetProperty("correctIndex").GetInt32());
        Assert.Equal(0, feedback.GetProperty("correct").GetInt32());

        factory.Time.Now = factory.Time.Now.AddMinutes(2);
        var next = await (await Send(HttpMethod.Post, "/api/ai/quiz")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, next.GetProperty("index").GetInt32());
        Assert.Equal(30_000, next.GetProperty("timer").GetProperty("remainingMs").GetInt32());
        factory.Time.Now = factory.Time.Now.AddSeconds(31);
        var late = await Send(HttpMethod.Post, "/api/ai/quiz/answer", new { day, index = 1, choice = 2 });
        late.EnsureSuccessStatusCode();
        Assert.Equal(0, (await late.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("correct").GetInt32());
    }

    [Fact]
    public async Task PeopleCanTurnOffTheDeadlineAndAnswerAtTheirOwnPace()
    {
        await AddNote(1, Note);
        (await Configure("openai", "modelo-de-prueba", Key)).EnsureSuccessStatusCode();
        (await Send(HttpMethod.Post, "/api/ai/quiz")).EnsureSuccessStatusCode();
        (await Send(HttpMethod.Put, "/api/ai", new { provider = "openai", model = "modelo-de-prueba", useTimer = false })).EnsureSuccessStatusCode();
        factory.Time.Now = factory.Time.Now.AddMinutes(2);
        var opened = await (await Send(HttpMethod.Post, "/api/ai/quiz")).Content.ReadFromJsonAsync<JsonElement>();
        var day = opened.GetProperty("day").GetString();
        Assert.Equal(JsonValueKind.Null, opened.GetProperty("timer").ValueKind);
        var answer = await Send(HttpMethod.Post, "/api/ai/quiz/answer", new { day, index = 0, choice = 1 });
        answer.EnsureSuccessStatusCode();
        var feedback = await answer.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(feedback.GetProperty("expired").GetBoolean());
        Assert.Equal(1, feedback.GetProperty("correct").GetInt32());
    }

    private Task<HttpResponseMessage> Configure(string provider, string model, string? apiKey, string? baseUrl = null) =>
        Send(HttpMethod.Put, "/api/ai", new { provider, model, apiKey, baseUrl });

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body = null, bool browser = true, string? host = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        if (browser) request.Headers.Add("X-Habit-Request", "1");
        if (host is not null) request.Headers.Host = host;
        return await client.SendAsync(request);
    }

    private async Task<int> AddReader()
    {
        (await Send(HttpMethod.Post, "/api/users", new { username = "ana", password = "lectora de prueba", adminPassword = ApiFactory.AdminPassword })).EnsureSuccessStatusCode();
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<HabitDb>().Users.Where(user => user.Username == "ana").Select(user => user.Id).SingleAsync();
    }

    private async Task AddNote(int user, string note)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HabitDb>();
        scope.ServiceProvider.GetRequiredService<CurrentUser>().Id = user;
        var book = new Book { UserId = user, Title = "Libro de prueba", Author = "Ana" };
        db.Books.Add(book);
        await db.SaveChangesAsync();
        var ended = factory.Time.Now.UtcDateTime.AddMinutes(-10);
        db.Sessions.Add(new ReadingSession { UserId = user, BookId = book.Id, Recall = note, EndedAt = ended, ClosedOn = DateOnly.FromDateTime(ended) });
        await db.SaveChangesAsync();
    }

    private sealed class AiTestFactory : ApiFactory
    {
        public ManualTime Time { get; } = new("2026-11-20T15:00:00Z");
        public DemoProvider Provider { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("HABIT_AI_ORIGINS", "http://local-llm:11434");
            builder.ConfigureTestServices(services =>
            {
                foreach (var item in services.Where(item => item.ServiceType == typeof(TimeProvider) || item.ImplementationType == typeof(MetadataWorker)).ToList())
                    services.Remove(item);
                services.AddSingleton<TimeProvider>(Time);
                services.AddHttpClient<AiQuestions>().ConfigurePrimaryHttpMessageHandler(() => Provider);
            });
        }
    }

    private sealed record ProviderRequest(string Url, string? Key, string? ApiVersion, string Body);

    private sealed class DemoProvider : HttpMessageHandler
    {
        private const string Questions = """
            [{"question":"¿Qué ayuda a retener lo leído?","choices":["Releer sin pausa","Espaciar repasos","Subrayar todo","Cambiar de tema"],"correctIndex":1,"explanation":"Tomarse un tiempo favorece recordar la idea."},
             {"question":"¿Con qué conviene explicar la idea?","choices":["Un número de página","Palabras ajenas","Tus propias palabras","La portada"],"correctIndex":2,"explanation":"Recuperás la idea con tus palabras."}]
            """;
        public List<ProviderRequest> Requests { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public TaskCompletionSource? Pause { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            var claude = request.Headers.TryGetValues("x-api-key", out var keys);
            Requests.Add(new(request.RequestUri!.AbsoluteUri, claude ? keys!.Single() : request.Headers.Authorization?.Parameter,
                request.Headers.TryGetValues("anthropic-version", out var version) ? version.Single() : null,
                await request.Content!.ReadAsStringAsync(cancellation)));
            Started.TrySetResult();
            if (Pause is { } pause) await pause.Task.WaitAsync(cancellation);
            return new HttpResponseMessage(Status) { Content = claude
                ? JsonContent.Create(new { content = new[] { new { type = "text", text = Questions } } })
                : JsonContent.Create(new { choices = new[] { new { message = new { content = "```json\n" + Questions + "\n```" } } } }) };
        }
    }
}
