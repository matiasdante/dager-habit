using Microsoft.EntityFrameworkCore;

internal sealed record PlantLife(DateOnly PlantedOn, DateOnly? DiedOn, int FulfilledDays);

/// <summary>Estado de la planta. Stage: none, seed, sprout, young, adult, flowering o dead. Wilt va de 0 (sana) a 4.</summary>
internal sealed record PlantState(string Stage, int Wilt, int GrowthDays, int RecoveryDays, int Fertilizer, IReadOnlyList<PlantLife> Lives)
{
    public int Resilience => Lives.Count(life => life.DiedOn is not null);
}

/// <summary>Función pura: recorre los días cerrados en orden y devuelve cómo está la planta.</summary>
internal static class PlantEngine
{
    public const int DeathAt = 5;
    public const int RecoveryNeeded = 3;
    public const int FertilizerLimit = 3;
    private static readonly (int Days, string Stage)[] Growth = [(30, "flowering"), (14, "adult"), (7, "young"), (3, "sprout"), (1, "seed")];

    public static PlantState Fold(IEnumerable<DayRecord> days)
    {
        var lives = new List<(DateOnly PlantedOn, DateOnly? DiedOn, int Fulfilled)>();
        int wilt = 0, recovery = 0, fertilizer = 0;
        var alive = false;
        var plantedWithBonus = false;
        foreach (var entry in days.OrderBy(item => item.Day))
        {
            if (entry.Status == DayStatus.Neutral) continue;
            if (entry.Status == DayStatus.Fulfilled)
            {
                var credits = entry.Reward == ReadingReward.None ? 1 : 2;
                if (entry.Reward == ReadingReward.Fertilizer) fertilizer = Math.Min(FertilizerLimit, fertilizer + 1);
                if (!alive)
                {
                    // El primer día cumplido, o el primero después de morir, planta una semilla nueva.
                    lives.Add((entry.Day, null, credits));
                    plantedWithBonus = credits == 2;
                    (alive, wilt, recovery) = (true, 0, 0);
                    continue;
                }
                var current = lives[^1];
                lives[^1] = current with { Fulfilled = current.Fulfilled + credits };
                if (wilt > 0 && ++recovery == RecoveryNeeded) (wilt, recovery) = (0, 0);
            }
            else if (alive && fertilizer > 0) fertilizer--;
            else if (alive)
            {
                recovery = 0;
                if (++wilt >= DeathAt)
                {
                    lives[^1] = lives[^1] with { DiedOn = entry.Day };
                    (alive, wilt) = (false, 0);
                }
            }
        }
        var history = lives.Select(life => new PlantLife(life.PlantedOn, life.DiedOn, life.Fulfilled)).ToList();
        if (history.Count == 0) return new PlantState("none", 0, 0, 0, fertilizer, history);
        if (!alive) return new PlantState("dead", 0, history[^1].FulfilledDays, 0, fertilizer, history);
        var growth = history[^1].FulfilledDays;
        var stage = growth == 2 && plantedWithBonus ? "sprout" : Growth.First(step => growth >= step.Days).Stage;
        return new PlantState(stage, wilt, growth, recovery, fertilizer, history);
    }
}

/// <summary>Cierra los días que ya pasaron y los guarda; la planta sale de ese historial.</summary>
internal sealed record PlantOverview(PlantState State, bool TodayDone, bool Paused, bool BonusToday, int Fertilizer,
    bool FertilizerEarned, PlantState? AfterToday);

internal sealed class PlantService(HabitDb db, CurrentUser current, UserClock clock)
{
    public async Task<PlantOverview> GetAsync(int? wateredBy, CancellationToken cancellation)
    {
        var today = (await clock.NowAsync(cancellation)).Day;
        await CloseDaysAsync(today, cancellation);
        var records = await db.Days.OrderBy(item => item.Day).ToListAsync(cancellation);
        var state = PlantEngine.Fold(records);
        var activity = await db.Activity.Where(item => item.LocalDay == today && item.Kind != ActivityKind.SessionStarted)
            .OrderBy(item => item.Id).Select(item => new { item.Id, item.Reward }).ToListAsync(cancellation);
        var paused = await db.Pauses.AnyAsync(pause => pause.From <= today && pause.To >= today, cancellation);
        var canGrow = records.Count == 0 || records[^1].Day < today;
        var reward = activity.Count == 0 ? ReadingReward.None : activity.Max(item => item.Reward);
        var bonusBy = activity.FirstOrDefault(item => item.Reward != ReadingReward.None)?.Id;
        var fertilizerBy = activity.FirstOrDefault(item => item.Reward == ReadingReward.Fertilizer)?.Id;
        var addFertilizer = canGrow && fertilizerBy is not null && state.Fertilizer < PlantEngine.FertilizerLimit;
        var water = canGrow && wateredBy is not null && (activity.FirstOrDefault()?.Id == wateredBy || bonusBy == wateredBy);
        var afterToday = water ? PlantEngine.Fold(records.Append(new DayRecord { Day = today, Status = DayStatus.Fulfilled, Reward = reward })) : null;
        return new(state, activity.Count > 0, paused, bonusBy is not null, state.Fertilizer + (addFertilizer ? 1 : 0),
            addFertilizer && fertilizerBy == wateredBy, afterToday);
    }

    /// <summary>Un día cuenta si hubo un repaso o un volcado. Es neutro dentro de una pausa o si no había nada que hacer.</summary>
    internal async Task CloseDaysAsync(DateOnly today, CancellationToken cancellation)
    {
        var last = await db.Days.OrderByDescending(item => item.Day).Select(item => (DateOnly?)item.Day).FirstOrDefaultAsync(cancellation);
        var first = last?.AddDays(1) ?? await db.Activity.OrderBy(item => item.LocalDay).Select(item => (DateOnly?)item.LocalDay).FirstOrDefaultAsync(cancellation);
        if (first is null || first >= today) return;

        var active = await db.Activity.Where(item => item.LocalDay >= first && item.LocalDay < today && item.Kind != ActivityKind.SessionStarted)
            .GroupBy(item => item.LocalDay).Select(day => new { Day = day.Key, Reward = day.Max(item => (int)item.Reward) })
            .ToDictionaryAsync(item => item.Day, item => (ReadingReward)item.Reward, cancellation);
        var pauses = await db.Pauses.ToListAsync(cancellation);
        var zone = await clock.ZoneAsync(cancellation);
        var books = (await db.Books.Where(book => !book.Archived && (book.TotalPages == null || book.Page == null || book.Page < book.TotalPages))
            .Select(book => book.CreatedAt).ToListAsync(cancellation))
            .Select(created => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(created, DateTimeKind.Utc), zone))).ToList();
        var sessions = await db.Sessions.Where(session => session.Recall != null && session.ClosedOn != null)
            .Select(session => new { session.Id, ClosedOn = session.ClosedOn!.Value }).ToListAsync(cancellation);
        var attempts = (await db.Attempts.OrderBy(item => item.Day).ThenBy(item => item.Id).ToListAsync(cancellation))
            .ToLookup(item => item.SessionId);

        for (var day = first.Value; day < today; day = day.AddDays(1))
        {
            var status = active.TryGetValue(day, out var reward) ? DayStatus.Fulfilled
                : pauses.Any(pause => pause.From <= day && pause.To >= day) ? DayStatus.Neutral
                : !books.Any(created => created <= day) && !HasPending(sessions.Select(s => (s.Id, s.ClosedOn)), attempts, day) ? DayStatus.Neutral
                : DayStatus.Missed;
            db.Days.Add(new DayRecord { UserId = current.Id, Day = day, Status = status, Reward = reward });
        }
        try { await db.SaveChangesAsync(cancellation); }
        catch (DbUpdateException)
        {
            // Otra petición cerró los mismos días al mismo tiempo: alcanza con lo que ya quedó guardado.
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Reconstruye el calendario de cada volcado hasta ese día para saber si tenía un repaso vencido.</summary>
    private static bool HasPending(IEnumerable<(int Id, DateOnly ClosedOn)> sessions, ILookup<int, ReviewAttempt> attempts, DateOnly day)
    {
        foreach (var (id, closedOn) in sessions.Where(item => item.ClosedOn < day))
        {
            var stage = 0;
            DateOnly? due = ReviewSchedule.FirstDue(closedOn);
            foreach (var attempt in attempts[id].Where(item => item.Day < day))
                if (due is not null) (stage, due) = ReviewSchedule.Advance(stage, attempt.Day, attempt.Remembered);
            if (due is not null && due <= day) return true;
        }
        return false;
    }
}

internal sealed record PauseRequest(DateOnly? From, DateOnly? To);

internal static class PlantEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/plant", async (int? wateredBy, PlantService plant, CancellationToken cancellation) =>
        {
            var overview = await plant.GetAsync(wateredBy, cancellation);
            var state = overview.State;
            return Results.Ok(new
            {
                state.Stage, state.Wilt, state.GrowthDays, state.RecoveryDays, state.Resilience, state.Lives,
                overview.TodayDone, overview.Paused, overview.BonusToday, overview.Fertilizer, overview.FertilizerEarned, overview.AfterToday
            });
        });

        app.MapGet("/api/pauses", async (HabitDb db, UserClock clock, CancellationToken cancellation) =>
        {
            var today = (await clock.NowAsync(cancellation)).Day;
            return Results.Ok(await db.Pauses.Where(pause => pause.To >= today).OrderBy(pause => pause.From)
                .Select(pause => new { pause.Id, pause.From, pause.To }).ToListAsync(cancellation));
        });

        app.MapPost("/api/pauses", async (HttpContext context, PauseRequest request, HabitDb db, CurrentUser current,
            UserClock clock, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var today = (await clock.NowAsync(cancellation)).Day;
            var problems = new Dictionary<string, string[]>();
            if (request.From is null || request.From < today) problems["from"] = ["La pausa empieza hoy o después: los días que ya pasaron no se cambian."];
            if (request.To is null || request.To < request.From || request.To > request.From?.AddDays(89))
                problems["to"] = ["La pausa termina el mismo día o después, y dura hasta 90 días."];
            if (problems.Count > 0) return Results.ValidationProblem(problems);
            var pause = new PauseRange { UserId = current.Id, From = request.From!.Value, To = request.To!.Value };
            db.Pauses.Add(pause);
            await db.SaveChangesAsync(cancellation);
            return Results.Created($"/api/pauses/{pause.Id}", new { pause.Id, pause.From, pause.To });
        });

        app.MapDelete("/api/pauses/{id:int}", async (HttpContext context, int id, HabitDb db, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            return await db.Pauses.Where(pause => pause.Id == id).ExecuteDeleteAsync(cancellation) > 0 ? Results.NoContent() : Results.NotFound();
        });
    }
}
