using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

public sealed class BackupTests : IAsyncLifetime
{
    private sealed class IsolatedBackupFactory : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.ConfigureTestServices(services =>
            services.Remove(services.Single(service => service.ImplementationType == typeof(BackupWorker))));
    }

    private readonly ApiFactory factory = new IsolatedBackupFactory();
    private HttpClient admin = null!;

    public async Task InitializeAsync() => admin = await factory.CreateAuthenticatedClientAsync();
    public Task DisposeAsync() { factory.Dispose(); return Task.CompletedTask; }

    [Fact]
    public async Task ManualCopyIsAValidSqliteDatabaseWithReadingHistoryAndPlantActivity()
    {
        var book = await Send(admin, HttpMethod.Post, "/api/books", new { title = "Libro del respaldo", author = "Ana", totalPages = 100 });
        var bookId = (await book.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var session = await Send(admin, HttpMethod.Post, "/api/sessions", new { bookId });
        var sessionId = (await session.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        (await Send(admin, HttpMethod.Post, $"/api/sessions/{sessionId}/finish", new { recall = "La primera lectura" })).EnsureSuccessStatusCode();
        var response = await Send(admin, HttpMethod.Post, "/api/backups/download", new { password = ApiFactory.AdminPassword });
        response.EnsureSuccessStatusCode();
        Assert.Equal("application/vnd.sqlite3", response.Content.Headers.ContentType?.MediaType);
        Assert.EndsWith(".sqlite", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var copy = Path.Combine(factory.DataDir, "manual.sqlite");
        await File.WriteAllBytesAsync(copy, await response.Content.ReadAsByteArrayAsync());
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await db.OpenAsync();
        using var query = db.CreateCommand();
        query.CommandText = "PRAGMA integrity_check";
        Assert.Equal("ok", await query.ExecuteScalarAsync());
        query.CommandText = "SELECT Title FROM Books";
        Assert.Equal("Libro del respaldo", await query.ExecuteScalarAsync());
        query.CommandText = "SELECT Recall FROM Sessions";
        Assert.Equal("La primera lectura", await query.ExecuteScalarAsync());
        query.CommandText = "SELECT COUNT(*) FROM Activity";
        Assert.True((long)(await query.ExecuteScalarAsync())! > 0);
    }

    [Fact]
    public async Task CopiesRequireAdminAndManualDownloadRequiresConfirmation()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/backups")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Post, "/api/backups/download", new { password = "incorrecta" })).StatusCode);
        var create = await Send(admin, HttpMethod.Post, "/api/users", new { username = "ana", password = "otra contraseña larga", adminPassword = ApiFactory.AdminPassword });
        create.EnsureSuccessStatusCode();
        using var reader = factory.CreateClient();
        (await Send(reader, HttpMethod.Post, "/api/auth/login", new { username = "ana", password = "otra contraseña larga" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/backups")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(reader, HttpMethod.Put, "/api/backups", new { time = "03:00", everyDays = 7 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(reader, HttpMethod.Post, "/api/backups/download", new { password = "otra contraseña larga" })).StatusCode);
    }

    [Fact]
    public async Task AutomaticCopyKeepsOnlyTheLatestAtTheConfiguredFrequency()
    {
        var archive = factory.Services.GetRequiredService<BackupArchive>();
        var now = new DateTime(2026, 11, 20, 3, 0, 0, DateTimeKind.Utc);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Put, "/api/backups", new { time = "03:00", everyDays = 2 })).StatusCode);
        (await Send(admin, HttpMethod.Put, "/api/backups", new { time = "03:00", everyDays = 7 })).EnsureSuccessStatusCode();
        var status = await admin.GetFromJsonAsync<JsonElement>("/api/backups");
        Assert.Equal("03:00", status.GetProperty("time").GetString());
        Assert.Equal(7, status.GetProperty("everyDays").GetInt32());
        await archive.RunAutomaticAsync(now.AddMinutes(-1), 180, 7, CancellationToken.None);
        Assert.Null(archive.LastAutomatic());
        await archive.RunAutomaticAsync(now, 180, 7, CancellationToken.None);
        await archive.RunAutomaticAsync(now.AddDays(6), 180, 7, CancellationToken.None);
        Assert.Equal(now, archive.LastAutomatic());
        await archive.RunAutomaticAsync(now.AddDays(7), 180, 7, CancellationToken.None);
        Assert.Equal(now.AddDays(7), archive.LastAutomatic());
        Assert.Single(Directory.GetFiles(Path.Combine(factory.DataDir, "backups")));
        (await Send(admin, HttpMethod.Put, "/api/backups", new { time = (string?)null })).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await admin.GetFromJsonAsync<JsonElement>("/api/backups")).GetProperty("time").ValueKind);
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, object body)
    {
        using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-Habit-Request", "1");
        return await client.SendAsync(request);
    }
}
