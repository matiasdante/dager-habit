using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

public sealed class ImportTests : IAsyncLifetime
{
    private readonly SessionApiFactory factory = new();
    private HttpClient client = null!;

    public async Task InitializeAsync() => client = await factory.CreateAuthenticatedClientAsync();
    public Task DisposeAsync() { factory.Dispose(); return Task.CompletedTask; }

    private Task<HttpResponseMessage> Import(object body, bool browser = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/import") { Content = JsonContent.Create(body) };
        if (browser) request.Headers.Add("X-Habit-Request", "1");
        return client.SendAsync(request);
    }

    private static object Backup(object[]? books = null, object[]? sessions = null, int version = 1) => new
    {
        version,
        books = books ?? [new { id = "b1", title = "Álgebra práctica", author = "Ana Pérez", totalPages = 200, page = 50, language = "spa", archived = false },
            new { id = "b2", title = "Sin páginas", author = "Luis" }],
        study = new
        {
            sessions = sessions ?? [
                new { id = "s1", bookId = "b1", step = "done", recall = "Un vector tiene magnitud y dirección.", exam = new[] { "¿Qué es un vector?", "¿Cómo se suma?" }, closedOn = "2026-11-15" },
                new { id = "s2", bookId = "b1", step = "done", recall = "", exam = Array.Empty<string>(), closedOn = "2026-11-16" },
                new { id = "s3", bookId = "b1", step = "recall", recall = "Sin terminar", exam = Array.Empty<string>(), closedOn = (string?)null }],
            attempts = Array.Empty<object>()
        }
    };

    [Fact]
    public async Task BringsBooksAndClosedSessionsAndRestartsTheReviews()
    {
        var response = await Import(Backup());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, result.GetProperty("books").GetInt32());
        Assert.Equal(2, result.GetProperty("sessions").GetInt32());

        var books = await client.GetFromJsonAsync<JsonElement>("/api/books");
        Assert.Equal(2, books.GetArrayLength());
        Assert.Contains(books.EnumerateArray(), book => book.GetProperty("title").GetString() == "Álgebra práctica" && book.GetProperty("page").GetInt32() == 50);

        var reviews = await client.GetFromJsonAsync<JsonElement>("/api/reviews");
        var upcoming = Assert.Single(reviews.GetProperty("upcoming").EnumerateArray());
        var session = await client.GetFromJsonAsync<JsonElement>($"/api/sessions/{upcoming.GetProperty("sessionId").GetInt32()}");
        Assert.Contains("Un vector tiene magnitud y dirección.", session.GetProperty("recall").GetString());
        Assert.Contains("- ¿Cómo se suma?", session.GetProperty("recall").GetString());
        Assert.Equal("2026-11-15", session.GetProperty("readOn").GetString());
    }

    [Fact]
    public async Task ImportingTwiceDoesNotDuplicateAnything()
    {
        await Import(Backup());
        var again = await (await Import(Backup())).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, again.GetProperty("books").GetInt32());
        Assert.Equal(0, again.GetProperty("sessions").GetInt32());
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>("/api/books")).GetArrayLength());
    }

    [Fact]
    public async Task RejectsTheWholeFileWhenAnythingIsInvalid()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Import(Backup(), browser: false)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Import(Backup(version: 2))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Import(Backup(sessions: [new { id = "s", bookId = "fantasma", step = "done", recall = "x", exam = Array.Empty<string>(), closedOn = "2026-11-15" }]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Import(Backup(sessions: [new { id = "s", bookId = "b1", step = "done", recall = "x", exam = Array.Empty<string>(), closedOn = "ayer" }]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Import(Backup(books: [new { id = "b1", title = "", author = "A" }]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Import(Backup(books: [new { id = "b1", title = "T", author = "A", totalPages = 10, page = 99 }]))).StatusCode);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/books")).GetArrayLength());
    }

    [Fact]
    public async Task AcceptsABackupWithManySessions()
    {
        var text = new string('a', 2000);
        var sessions = Enumerable.Range(0, 150).Select(n => (object)new { id = "s" + n, bookId = "b1", step = "done", recall = text + n, exam = Array.Empty<string>(), closedOn = "2026-11-15" }).ToArray();
        // El tope de 5 MB lo aplica Kestrel: el servidor de pruebas no lo aplica y se comprueba contra el contenedor real.
        Assert.Equal(HttpStatusCode.OK, (await Import(Backup(sessions: sessions))).StatusCode);
    }
}
