using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

sealed class ManualTime(string utc) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.Parse(utc);
    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class SessionApiFactory : ApiFactory
{
    internal ManualTime Time { get; } = new("2026-11-20T01:00:00Z");

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.ConfigureTestServices(services =>
    {
        foreach (var item in services.Where(item => item.ServiceType == typeof(TimeProvider) || item.ImplementationType == typeof(MetadataWorker)).ToList())
            services.Remove(item);
        services.AddSingleton<TimeProvider>(Time);
    });
}

public sealed class ReviewScheduleTests
{
    [Fact]
    public void FollowsTwoThreeFiveSevenAndEndsAtTheFourthSuccess()
    {
        var day = ReviewSchedule.FirstDue(new DateOnly(2026, 11, 20));
        Assert.Equal(new DateOnly(2026, 11, 22), day);
        var stage = 0;
        foreach (DateOnly? expected in new DateOnly?[] { new(2026, 11, 25), new(2026, 11, 30), new(2026, 12, 7), null })
        {
            (stage, var due) = ReviewSchedule.Advance(stage, day, true);
            Assert.Equal(expected, due);
            day = due ?? day;
        }
        Assert.Equal(ReviewSchedule.Done, stage);
    }

    [Fact]
    public void ADelayShiftsTheIntervalAndAHardAnswerRepeatsTomorrow()
    {
        Assert.Equal((1, new DateOnly(2026, 11, 27)), ReviewSchedule.Advance(0, new DateOnly(2026, 11, 24), true));
        Assert.Equal((0, new DateOnly(2026, 11, 25)), ReviewSchedule.Advance(0, new DateOnly(2026, 11, 24), false));
        Assert.Equal((2, new DateOnly(2026, 12, 2)), ReviewSchedule.Advance(1, new DateOnly(2026, 11, 27), true));
    }

    [Fact]
    public void AFinishedCalendarDoesNotAdvance() =>
        Assert.Equal((ReviewSchedule.Done, (DateOnly?)null), ReviewSchedule.Advance(ReviewSchedule.Done, new DateOnly(2026, 12, 7), true));
}

public sealed class SessionApiTests(SessionApiFactory factory) : IClassFixture<SessionApiFactory>
{
    private async Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body = null, bool browser = true)
    {
        var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        if (browser) request.Headers.Add("X-Habit-Request", "1");
        return await (await factory.CreateAuthenticatedClientAsync()).SendAsync(request);
    }

    private async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<int> AddBook(int totalPages = 300) =>
        (await Json(await Send(HttpMethod.Post, "/api/books", new { title = "Libro " + Guid.NewGuid().ToString("N")[..6], author = "Ana", totalPages })))
            .GetProperty("id").GetInt32();

    [Fact]
    public async Task ReadingThenRecallingThenReviewingFollowsThePersonsLocalDays()
    {
        await Send(HttpMethod.Put, "/api/me/time-zone", new { timeZone = "America/Argentina/Buenos_Aires" });
        var bookId = await AddBook();
        // 01:00 UTC es la noche anterior en Buenos Aires: la sesión cuenta para el 19.
        var started = await Json(await Send(HttpMethod.Post, "/api/sessions", new { bookId, minutes = 10 }));
        var id = started.GetProperty("id").GetInt32();
        var finished = await Json(await Send(HttpMethod.Post, $"/api/sessions/{id}/finish", new { pageTo = 50, recall = "  Habla de la memoria.  " }));
        Assert.Equal("2026-11-19", finished.GetProperty("closedOn").GetString());
        Assert.Equal("2026-11-21", finished.GetProperty("dueOn").GetString());
        Assert.Equal(50, (await Json(await Send(HttpMethod.Get, "/api/books"))).EnumerateArray().Single(item => item.GetProperty("id").GetInt32() == bookId).GetProperty("page").GetInt32());

        var reviews = await Json(await Send(HttpMethod.Get, "/api/reviews"));
        Assert.Equal(0, reviews.GetProperty("due").GetArrayLength());
        Assert.Equal(id, reviews.GetProperty("upcoming")[0].GetProperty("sessionId").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, $"/api/sessions/{id}/review", new { remembered = true })).StatusCode);

        factory.Time.Now = DateTimeOffset.Parse("2026-11-21T12:00:00Z");
        Assert.Equal(1, (await Json(await Send(HttpMethod.Get, "/api/reviews"))).GetProperty("due").GetArrayLength());
        Assert.Equal("Habla de la memoria.", (await Json(await Send(HttpMethod.Get, $"/api/sessions/{id}"))).GetProperty("recall").GetString());

        var reviewed = await Json(await Send(HttpMethod.Post, $"/api/sessions/{id}/review", new { remembered = true }));
        Assert.Equal("2026-11-24", reviewed.GetProperty("dueOn").GetString());
        Assert.Equal(1, reviewed.GetProperty("stage").GetInt32());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HabitDb>();
        // La base se comparte con las otras pruebas de la clase: los tres últimos eventos son los de este recorrido.
        var events = (await db.Activity.IgnoreQueryFilters().OrderBy(item => item.Id).ToListAsync()).TakeLast(3).ToList();
        Assert.Equal([ActivityKind.SessionStarted, ActivityKind.Volcado, ActivityKind.Review], events.Select(item => item.Kind));
        Assert.Equal(22 * 60, events[0].LocalMinute);
        Assert.Equal(new DateOnly(2026, 11, 19), events[0].LocalDay);
        Assert.Equal(id, (await db.Attempts.IgnoreQueryFilters().SingleAsync()).SessionId);
    }

    [Fact]
    public async Task ASessionWithoutRecallIsNotScheduledForReview()
    {
        var id = (await Json(await Send(HttpMethod.Post, "/api/sessions", new { bookId = await AddBook() }))).GetProperty("id").GetInt32();
        var finished = await Json(await Send(HttpMethod.Post, $"/api/sessions/{id}/finish", new { recall = "   " }));
        Assert.Equal(JsonValueKind.Null, finished.GetProperty("dueOn").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, $"/api/sessions/{id}/finish", new { })).StatusCode);
    }

    [Fact]
    public async Task RejectsInvalidRequests()
    {
        var bookId = await AddBook(100);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/api/sessions", new { bookId }, browser: false)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/sessions", new { bookId, minutes = 7 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/sessions", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, "/api/sessions", new { bookId = 99999 })).StatusCode);

        var id = (await Json(await Send(HttpMethod.Post, "/api/sessions", new { bookId }))).GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, $"/api/sessions/{id}/finish", new { pageTo = 101 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, $"/api/sessions/{id}/finish", new { recall = new string('a', 5001) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, $"/api/sessions/{id}/review", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/api/sessions/99999")).StatusCode);
    }

    [Fact]
    public async Task StartingANewSessionDiscardsTheAbandonedOne()
    {
        var bookId = await AddBook();
        var first = (await Json(await Send(HttpMethod.Post, "/api/sessions", new { bookId }))).GetProperty("id").GetInt32();
        var second = (await Json(await Send(HttpMethod.Post, "/api/sessions", new { bookId }))).GetProperty("id").GetInt32();
        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, $"/api/sessions/{first}/finish", new { })).StatusCode);
    }
}

public sealed class SessionIsolationTests
{
    [Fact]
    public async Task EachPersonOnlySeesTheirOwnSessions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<HabitDb>().UseSqlite(connection).Options;
        await using (var setup = new HabitDb(options, new CurrentUser { Id = HabitDb.LocalUserId }))
        {
            await setup.Database.MigrateAsync();
            setup.Users.Add(new User { Id = 2, Username = "ana" });
            setup.Books.Add(new Book { Id = 1, UserId = 1, Title = "A", Author = "A" });
            setup.Books.Add(new Book { Id = 2, UserId = 2, Title = "B", Author = "B" });
            setup.Sessions.Add(new ReadingSession { UserId = 1, BookId = 1 });
            setup.Sessions.Add(new ReadingSession { UserId = 2, BookId = 2 });
            await setup.SaveChangesAsync();
        }
        await using var asAna = new HabitDb(options, new CurrentUser { Id = 2 });
        Assert.Equal([2], await asAna.Sessions.Select(session => session.BookId).ToListAsync());
    }
}
