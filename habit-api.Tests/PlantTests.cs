using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

public sealed class PlantEngineTests
{
    // Un carácter por día consecutivo: F cumplido, M no cumplido, N neutro.
    private static PlantState Fold(string days) => PlantEngine.Fold(days.Select((letter, index) =>
        (new DateOnly(2026, 11, 1).AddDays(index), letter switch { 'F' => DayStatus.Fulfilled, 'M' => DayStatus.Missed, _ => DayStatus.Neutral })));

    [Theory]
    [InlineData("")]
    [InlineData("N")]
    [InlineData("MMM")]
    public void WithoutAFulfilledDayThereIsNoPlant(string days) => Assert.Equal("none", Fold(days).Stage);

    [Fact]
    public void TheFirstFulfilledDayPlantsASeedAndEarlierMissesDoNotCount()
    {
        var state = Fold("MMF");
        Assert.Equal(("seed", 0, 1), (state.Stage, state.Wilt, state.GrowthDays));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EachMissedDayWiltsOneMoreLevel(int misses)
    {
        var state = Fold("F" + new string('M', misses));
        Assert.Equal(misses, state.Wilt);
        Assert.NotEqual("dead", state.Stage);
    }

    [Fact]
    public void TheFifthMissedDayKillsThePlantAndLeavesAResilienceMark()
    {
        var state = Fold("FFMMMMM");
        Assert.Equal("dead", state.Stage);
        Assert.Equal(1, state.Resilience);
        Assert.Equal(new DateOnly(2026, 11, 7), state.Lives[0].DiedOn);
        Assert.Equal(2, state.Lives[0].FulfilledDays);
    }

    [Fact]
    public void ThreeFulfilledDaysInARowBringItBack()
    {
        var state = Fold("FMMFFF");
        Assert.Equal(0, state.Wilt);
        Assert.Equal(4, state.GrowthDays);
    }

    [Fact]
    public void AMissedDayCutsTheRecoveryStreak()
    {
        var state = Fold("FMMFFMFF");
        Assert.Equal((3, 2), (state.Wilt, state.RecoveryDays));
    }

    [Fact]
    public void NeutralDaysChangeNothing()
    {
        Assert.Equal(2, Fold("FMNMNN").Wilt);
        // Un día neutro entre dos cumplidos no corta la racha de recuperación.
        Assert.Equal(0, Fold("FMFFNF").Wilt);
    }

    [Fact]
    public void AfterDyingTheNextFulfilledDayPlantsANewSeed()
    {
        var state = Fold("FMMMMMNFF");
        Assert.Equal(("seed", 0, 2), (state.Stage, state.Wilt, state.GrowthDays));
        Assert.Equal(2, state.Lives.Count);
        Assert.Equal(1, state.Resilience);
    }

    [Theory]
    [InlineData(1, "seed")]
    [InlineData(2, "seed")]
    [InlineData(3, "sprout")]
    [InlineData(7, "young")]
    [InlineData(14, "adult")]
    [InlineData(29, "adult")]
    [InlineData(30, "flowering")]
    public void GrowsWithTheFulfilledDays(int days, string stage) => Assert.Equal(stage, Fold(new string('F', days)).Stage);
}

public sealed class PlantApiTests(SessionApiFactory factory) : IClassFixture<SessionApiFactory>
{
    private async Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Add("X-Habit-Request", "1");
        return await (await factory.CreateAuthenticatedClientAsync()).SendAsync(request);
    }

    private async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    private void At(string utc) => factory.Time.Now = DateTimeOffset.Parse(utc);

    private async Task<int> Read(object? recall)
    {
        var bookId = (await Json(await Send(HttpMethod.Post, "/api/books", new { title = "Libro", author = "Ana", totalPages = 300 }))).GetProperty("id").GetInt32();
        var id = (await Json(await Send(HttpMethod.Post, "/api/sessions", new { bookId }))).GetProperty("id").GetInt32();
        await Send(HttpMethod.Post, $"/api/sessions/{id}/finish", new { recall });
        return bookId;
    }

    [Fact]
    public async Task ClosesDaysLazilyAndAPauseKeepsTheNeutralDaysFromWilting()
    {
        await Send(HttpMethod.Put, "/api/me/time-zone", new { timeZone = "America/Argentina/Buenos_Aires" });
        At("2026-11-20T15:00:00Z");
        await Read("Lo que leí hoy");
        var today = await Json(await Send(HttpMethod.Get, "/api/plant"));
        Assert.Equal("none", today.GetProperty("stage").GetString());
        Assert.True(today.GetProperty("todayDone").GetBoolean());

        At("2026-11-21T15:00:00Z");
        Assert.Equal("seed", (await Json(await Send(HttpMethod.Get, "/api/plant"))).GetProperty("stage").GetString());

        At("2026-11-23T15:00:00Z");
        Assert.Equal(2, (await Json(await Send(HttpMethod.Get, "/api/plant"))).GetProperty("wilt").GetInt32());

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/pauses", new { from = "2026-11-22", to = "2026-11-24" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/pauses", new { from = "2026-11-23", to = "2026-11-22" })).StatusCode);
        var pause = await Json(await Send(HttpMethod.Post, "/api/pauses", new { from = "2026-11-23", to = "2026-11-25" }));
        Assert.Equal(1, (await Json(await Send(HttpMethod.Get, "/api/pauses"))).GetArrayLength());
        Assert.True((await Json(await Send(HttpMethod.Get, "/api/plant"))).GetProperty("paused").GetBoolean());

        At("2026-11-26T15:00:00Z");
        Assert.Equal(2, (await Json(await Send(HttpMethod.Get, "/api/plant"))).GetProperty("wilt").GetInt32());
        At("2026-11-27T15:00:00Z");
        Assert.Equal(3, (await Json(await Send(HttpMethod.Get, "/api/plant"))).GetProperty("wilt").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, $"/api/pauses/{pause.GetProperty("id").GetInt32()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Delete, "/api/pauses/999")).StatusCode);
    }
}

public sealed class NeutralDayTests(SessionApiFactory factory) : IClassFixture<SessionApiFactory>
{
    [Fact]
    public async Task ADayWithNothingToDoDoesNotWilt()
    {
        async Task<JsonElement> Call(HttpMethod method, string url, object? body = null)
        {
            var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
            request.Headers.Add("X-Habit-Request", "1");
            var response = await (await factory.CreateAuthenticatedClientAsync()).SendAsync(request);
            return response.Content.Headers.ContentLength == 0 ? default : await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        await Call(HttpMethod.Put, "/api/me/time-zone", new { timeZone = "America/Argentina/Buenos_Aires" });
        factory.Time.Now = DateTimeOffset.Parse("2026-11-20T15:00:00Z");
        var bookId = (await Call(HttpMethod.Post, "/api/books", new { title = "Libro", author = "Ana", totalPages = 300 })).GetProperty("id").GetInt32();
        var id = (await Call(HttpMethod.Post, "/api/sessions", new { bookId })).GetProperty("id").GetInt32();
        await Call(HttpMethod.Post, $"/api/sessions/{id}/finish", new { recall = "Algo" });
        factory.Time.Now = DateTimeOffset.Parse("2026-11-22T15:00:00Z");
        await Call(HttpMethod.Post, $"/api/sessions/{id}/review", new { remembered = true });
        await Call(HttpMethod.Patch, $"/api/books/{bookId}", new { archived = true });

        // El próximo repaso vence el 25 y el libro está archivado: el 23 y el 24 no había nada que hacer.
        factory.Time.Now = DateTimeOffset.Parse("2026-11-25T15:00:00Z");
        var plant = await Call(HttpMethod.Get, "/api/plant");
        Assert.Equal(("seed", 0, 2), (plant.GetProperty("stage").GetString(), plant.GetProperty("wilt").GetInt32(), plant.GetProperty("growthDays").GetInt32()));
    }
}
