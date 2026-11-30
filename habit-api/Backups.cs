using System.Globalization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

internal sealed record BackupSchedule(string? Time, int? EveryDays);

internal static class BackupEndpoints
{
    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup("/api/backups");
        routes.MapGet("/", async (HabitDb db, CurrentUser current, BackupArchive backup, CancellationToken cancellation) =>
        {
            if (!await db.Users.AnyAsync(user => user.Id == current.Id && user.IsAdmin, cancellation)) return Results.StatusCode(403);
            var settings = await db.Settings.FindAsync([1], cancellation);
            return Results.Ok(new
            {
                Time = PushEndpoints.Format(settings?.BackupMinuteUtc), EveryDays = settings?.BackupEveryDays,
                LastAutomatic = backup.LastAutomatic()
            });
        });

        routes.MapPut("/", async (HttpContext context, BackupSchedule schedule, HabitDb db, CurrentUser current, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context) || !await db.Users.AnyAsync(user => user.Id == current.Id && user.IsAdmin, cancellation))
                return Results.StatusCode(403);
            int? minute = null;
            if (schedule.Time is not null)
            {
                if (!TimeOnly.TryParseExact(schedule.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["time"] = ["Elegí una hora válida en UTC."] });
                if (schedule.EveryDays is not (1 or 7))
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["everyDays"] = ["Elegí una copia diaria o semanal."] });
                minute = time.Hour * 60 + time.Minute;
            }
            var days = minute.HasValue ? schedule.EveryDays : null;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Settings (Id, AuthEnabled, BackupMinuteUtc, BackupEveryDays) VALUES (1, 0, {minute}, {days})
                ON CONFLICT(Id) DO UPDATE SET BackupMinuteUtc = excluded.BackupMinuteUtc, BackupEveryDays = excluded.BackupEveryDays
                """, cancellation);
            return Results.NoContent();
        });

        routes.MapPost("/download", async (HttpContext context, Confirmation request, HabitDb db, CurrentUser current,
            BackupArchive backup, TimeProvider time, IDataProtectionProvider protection, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context) || (!context.Request.IsHttps && !AppAccess.IsDirectSetup(context.Request)))
                return Results.StatusCode(403);
            var admin = await db.Users.SingleOrDefaultAsync(user => user.Id == current.Id && user.IsAdmin, cancellation);
            if (admin is null) return Results.StatusCode(403);
            if (await AuthEndpoints.Confirm(db, admin, request, time, protection, cancellation) is { } refused) return refused;
            var copy = await backup.DownloadAsync(cancellation);
            return Results.File(copy, "application/vnd.sqlite3", $"dager-habit-{time.GetUtcNow():yyyy-MM-dd-HHmmss}.sqlite");
        }).RequireRateLimiting("login");
    }
}

internal sealed class BackupArchive(DataPaths data)
{
    private readonly string directory = Path.Combine(data.Root, "backups");
    private readonly SemaphoreSlim gate = new(1);
    private string AutomaticPath => Path.Combine(directory, "automatic.sqlite");

    public DateTime? LastAutomatic()
    {
        var file = new FileInfo(AutomaticPath);
        return file.Exists ? file.LastWriteTimeUtc : null;
    }

    public async Task<FileStream> DownloadAsync(CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation);
        var path = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            Snapshot(path);
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
        }
        catch { if (File.Exists(path)) File.Delete(path); throw; }
        finally { gate.Release(); }
    }

    public async Task RunAutomaticAsync(DateTime now, int minute, int days, CancellationToken cancellation)
    {
        if (now.Hour * 60 + now.Minute < minute) return;
        await gate.WaitAsync(cancellation);
        var path = Path.Combine(directory, "automatic.tmp");
        try
        {
            if (LastAutomatic() is { } last && (now.Date - last.Date).Days < days) return;
            if (File.Exists(path)) File.Delete(path);
            Snapshot(path);
            File.SetLastWriteTimeUtc(path, now);
            File.Move(path, AutomaticPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(path)) File.Delete(path); }
            finally { gate.Release(); }
        }
    }

    private void Snapshot(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        using var source = Open(Path.Combine(data.Root, "habit.db"), SqliteOpenMode.ReadOnly);
        using var copy = Open(path, SqliteOpenMode.ReadWriteCreate);
        source.Open();
        copy.Open();
        source.BackupDatabase(copy);
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode) =>
        new(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
}

internal sealed class BackupWorker(IServiceScopeFactory scopes, TimeProvider time, BackupArchive backup, ILogger<BackupWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<HabitDb>();
                var settings = await db.Settings.FindAsync([1], stop);
                if (settings?.BackupMinuteUtc is int minute && settings.BackupEveryDays is int days)
                    await backup.RunAutomaticAsync(time.GetUtcNow().UtcDateTime, minute, days, stop);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                log.LogWarning("No se pudo actualizar la copia automática de SQLite ({Error}).", error.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}
