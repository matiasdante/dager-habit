using Microsoft.EntityFrameworkCore;

internal sealed record StartSession(int? BookId, int? Minutes);

internal sealed record FinishSession(int? PageTo, string? Recall);

internal sealed record ReviewAnswer(bool? Remembered);

/// <summary>Calendario de repasos: +2 días tras el volcado, después 3, 5 y 7. Si costó, se repite mañana.</summary>
internal static class ReviewSchedule
{
    public const int Done = 4;
    private static readonly int[] Gaps = [0, 3, 5, 7];

    public static DateOnly FirstDue(DateOnly closedOn) => closedOn.AddDays(2);

    /// <summary>El intervalo corre desde el día en que se repasó, no desde el vencimiento: un atraso lo desplaza.</summary>
    public static (int Stage, DateOnly? Due) Advance(int stage, DateOnly day, bool remembered)
    {
        if (stage >= Done) return (stage, null);
        var next = stage + (remembered ? 1 : 0);
        return (next, next == Done ? null : day.AddDays(remembered ? Gaps[next] : 1));
    }
}

/// <summary>El "hoy" de la persona: su zona horaria decide en qué día cae cada acción.</summary>
internal sealed class UserClock(TimeProvider time, HabitDb db, CurrentUser current)
{
    public async Task<TimeZoneInfo> ZoneAsync(CancellationToken cancellation)
    {
        var id = await db.Users.Where(user => user.Id == current.Id).Select(user => user.TimeZone).SingleAsync(cancellation);
        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var found) ? found : TimeZoneInfo.Utc;
    }

    public async Task<(DateTime Utc, DateOnly Day, int Minute)> NowAsync(CancellationToken cancellation)
    {
        var zone = await ZoneAsync(cancellation);
        var utc = time.GetUtcNow().UtcDateTime;
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        return (utc, DateOnly.FromDateTime(local), local.Hour * 60 + local.Minute);
    }
}

internal static class SessionEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/sessions", async (HttpContext context, StartSession request, HabitDb db, CurrentUser current,
            UserClock clock, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var problems = new Dictionary<string, string[]>();
            if (request.BookId is null) problems["bookId"] = ["Elegí un libro."];
            if (request.Minutes is not null and not (15 or 30)) problems["minutes"] = ["Elegí 15 o 30 minutos, o dejalo libre."];
            if (problems.Count > 0) return Results.ValidationProblem(problems);
            if (await db.Books.FirstOrDefaultAsync(book => book.Id == request.BookId && !book.Archived, cancellation) is null)
                return Results.NotFound();

            // Una sesión abierta que nunca se cerró no tiene nada para guardar: se descarta.
            await db.Sessions.Where(session => session.EndedAt == null).ExecuteDeleteAsync(cancellation);
            var now = await clock.NowAsync(cancellation);
            var started = new ReadingSession { UserId = current.Id, BookId = request.BookId!.Value, Minutes = request.Minutes, StartedAt = now.Utc };
            db.Sessions.Add(started);
            db.Activity.Add(Event(current, ActivityKind.SessionStarted, now));
            await db.SaveChangesAsync(cancellation);
            return Results.Created($"/api/sessions/{started.Id}", new { started.Id, started.BookId, started.Minutes });
        });

        app.MapPost("/api/sessions/{id:int}/stop-reading", async (HttpContext context, int id, HabitDb db,
            TimeProvider time, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var now = time.GetUtcNow().UtcDateTime;
            var open = db.Sessions.Where(session => session.Id == id && session.EndedAt == null);
            var stopped = await open.Where(session => session.ReadingStoppedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(session => session.ReadingStoppedAt, now), cancellation);
            if (stopped > 0 || await open.AnyAsync(cancellation)) return Results.NoContent();
            return await db.Sessions.AnyAsync(session => session.Id == id, cancellation) ? Results.Conflict() : Results.NotFound();
        });

        app.MapPost("/api/sessions/{id:int}/finish", async (HttpContext context, int id, FinishSession request, HabitDb db,
            CurrentUser current, UserClock clock, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            if (await db.Sessions.FirstOrDefaultAsync(session => session.Id == id, cancellation) is not { } session) return Results.NotFound();
            if (session.EndedAt is not null) return Results.Conflict();
            var book = await db.Books.FirstAsync(item => item.Id == session.BookId, cancellation);
            var recall = request.Recall?.Trim();
            var problems = new Dictionary<string, string[]>();
            if (request.PageTo is < 0 || request.PageTo > (book.TotalPages ?? 100_000))
                problems["pageTo"] = ["La página tiene que estar entre 0 y el total del libro."];
            if (recall is { Length: > 5000 }) problems["recall"] = ["El volcado admite hasta 5000 caracteres."];
            if (problems.Count > 0) return Results.ValidationProblem(problems);

            var now = await clock.NowAsync(cancellation);
            session.EndedAt = now.Utc;
            session.ClosedOn = now.Day;
            session.PageTo = request.PageTo;
            if (request.PageTo is not null) book.Page = request.PageTo;
            ActivityEvent? activity = null;
            if (!string.IsNullOrEmpty(recall))
            {
                session.Recall = recall;
                session.DueOn = ReviewSchedule.FirstDue(now.Day);
                activity = Event(current, ActivityKind.Volcado, now);
                activity.Reward = RewardFor(session);
                db.Activity.Add(activity);
            }
            try { await db.SaveChangesAsync(cancellation); }
            catch (DbUpdateConcurrencyException) { return Results.Conflict(); }
            return Results.Ok(new { session.Id, session.BookId, session.PageTo, session.ClosedOn, session.DueOn, ActivityId = activity?.Id });
        });

        app.MapGet("/api/sessions/{id:int}", async (int id, HabitDb db, CancellationToken cancellation) =>
            await db.Sessions.Where(session => session.Id == id && session.EndedAt != null)
                .Join(db.Books, session => session.BookId, book => book.Id, (session, book) => new
                {
                    session.Id, session.BookId, BookTitle = book.Title, ReadOn = session.ClosedOn, session.Recall, session.DueOn, session.Stage
                }).FirstOrDefaultAsync(cancellation) is { } found ? Results.Ok(found) : Results.NotFound());

        app.MapGet("/api/reviews", async (HabitDb db, UserClock clock, CancellationToken cancellation) =>
        {
            var today = (await clock.NowAsync(cancellation)).Day;
            var week = today.AddDays(7);
            var items = await db.Sessions.Where(session => session.DueOn != null && session.DueOn <= week)
                .Join(db.Books, session => session.BookId, book => book.Id, (session, book) => new
                {
                    SessionId = session.Id, session.BookId, BookTitle = book.Title, ReadOn = session.ClosedOn, DueOn = session.DueOn!.Value, session.Stage
                }).OrderBy(item => item.DueOn).ThenBy(item => item.SessionId).ToListAsync(cancellation);
            return Results.Ok(new
            {
                today,
                due = items.Where(item => item.DueOn <= today),
                upcoming = items.Where(item => item.DueOn > today)
            });
        });

        app.MapPost("/api/sessions/{id:int}/review", async (HttpContext context, int id, ReviewAnswer answer, HabitDb db,
            CurrentUser current, UserClock clock, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            if (answer.Remembered is null)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["remembered"] = ["Contestá si lo recordabas o te costó."] });
            if (await db.Sessions.FirstOrDefaultAsync(session => session.Id == id, cancellation) is not { } session) return Results.NotFound();
            var now = await clock.NowAsync(cancellation);
            if (session.DueOn is null || session.DueOn > now.Day) return Results.Conflict();

            var (stage, due) = ReviewSchedule.Advance(session.Stage, now.Day, answer.Remembered.Value);
            session.Stage = stage;
            session.DueOn = due;
            db.Attempts.Add(new ReviewAttempt { UserId = current.Id, SessionId = id, Day = now.Day, Remembered = answer.Remembered.Value });
            var activity = Event(current, ActivityKind.Review, now);
            db.Activity.Add(activity);
            await db.SaveChangesAsync(cancellation);
            return Results.Ok(new { session.Id, session.Stage, session.DueOn, Done = due is null, ActivityId = activity.Id });
        });
    }

    private static ActivityEvent Event(CurrentUser current, ActivityKind kind, (DateTime Utc, DateOnly Day, int Minute) now) =>
        new() { UserId = current.Id, Kind = kind, OccurredAt = now.Utc, LocalDay = now.Day, LocalMinute = now.Minute };

    private static ReadingReward RewardFor(ReadingSession session)
    {
        if (session.Minutes is not null || session.ReadingStoppedAt is not { } stoppedAt) return ReadingReward.None;
        var duration = stoppedAt - session.StartedAt;
        if (duration > TimeSpan.FromHours(2)) return ReadingReward.Fertilizer;
        return duration >= TimeSpan.FromHours(1) ? ReadingReward.DoubleGrowth : ReadingReward.None;
    }
}
