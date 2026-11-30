using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

internal sealed class AiPreference
{
    public int UserId { get; set; }
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string? BaseUrl { get; set; }
    public string? ProtectedKey { get; set; }
    public bool UseTimer { get; set; } = true;
}

internal sealed class MemoryQuiz
{
    public int UserId { get; set; }
    public DateOnly Day { get; set; }
    public string? Questions { get; set; }
    public int Answered { get; set; }
    public int Correct { get; set; }
    public long? DeadlineUtcMs { get; set; }
}

internal sealed class QuizGeneration
{
    private readonly ConcurrentDictionary<int, byte> active = new();
    public bool TryStart(int userId) => active.TryAdd(userId, 0);
    public void Finish(int userId) => active.TryRemove(userId, out _);
}

internal sealed record AiChange(string? Provider, string? Model, string? BaseUrl, string? ApiKey, bool? UseTimer);
internal sealed record QuizAnswer(DateOnly Day, int? Index, int? Choice);
internal sealed record QuizSkip(DateOnly? Day);
internal sealed record QuizTimer(int LimitMs, int RemainingMs);
internal sealed record QuizView(DateOnly Day, int Index, int Total, string Question, string[] Choices, QuizTimer? Timer);

internal static class AiEndpoints
{
    private const int QuestionLimitMs = 30_000;

    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup("/api/ai");
        routes.MapGet("/", async (HabitDb db, CancellationToken cancellation) =>
        {
            var preference = await db.AiPreferences.Select(item => new { item.Provider, item.Model, item.BaseUrl, item.UseTimer, HasKey = item.ProtectedKey != null })
                .SingleOrDefaultAsync(cancellation);
            return Results.Ok(new
            {
                Preference = preference,
                Providers = AiProviders.Options.Select(item => new { item.Id, item.Label, item.NeedsUrl, item.NeedsKey })
            });
        });
        routes.MapPut("/", SaveAsync);
        routes.MapDelete("/", async (HttpContext context, HabitDb db, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellation);
            await db.AiPreferences.ExecuteDeleteAsync(cancellation);
            await db.MemoryQuizzes.ExecuteDeleteAsync(cancellation);
            await transaction.CommitAsync(cancellation);
            return Results.NoContent();
        });
        routes.MapPost("/quiz", GetQuizAsync).RequireRateLimiting("quiz");
        routes.MapPost("/quiz/answer", AnswerAsync);
        routes.MapPost("/quiz/skip", async (HttpContext context, QuizSkip request, HabitDb db, CurrentUser current,
            UserClock clock, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var day = (await clock.NowAsync(cancellation)).Day;
            if (request.Day.HasValue && request.Day != day) return Results.NoContent();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MemoryQuizzes (UserId, Day, Questions, Answered, Correct)
                SELECT {current.Id}, {day}, NULL, 0, 0 WHERE EXISTS (SELECT 1 FROM AiPreferences WHERE UserId = {current.Id})
                ON CONFLICT(UserId) DO UPDATE SET Day = excluded.Day, Questions = NULL, Answered = 0, Correct = 0, DeadlineUtcMs = NULL
                """, cancellation);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> SaveAsync(HttpContext context, AiChange request, HabitDb db, CurrentUser current,
        AiProviders providers, IDataProtectionProvider protection, CancellationToken cancellation)
    {
        if (!AppAccess.IsBrowserRequest(context) || (!context.Request.IsHttps && !AppAccess.IsDirectSetup(context.Request)))
            return Results.StatusCode(403);
        var provider = AiProviders.Options.FirstOrDefault(item => item.Id == request.Provider);
        if (provider is null) return Problem("provider", "Elegí un proveedor de IA.");
        var model = request.Model?.Trim();
        if (model is not { Length: > 0 and <= 160 } || model.Any(char.IsControl))
            return Problem("model", "Ingresá el identificador del modelo (hasta 160 caracteres).");

        var baseUrl = provider.NeedsUrl ? providers.BaseUrl(request.BaseUrl?.Trim())?.AbsoluteUri.TrimEnd('/') : null;
        if (provider.NeedsUrl && baseUrl is null)
            return Problem("baseUrl", "Ingresá una URL válida cuyo origen esté autorizado en HABIT_AI_ORIGINS.");
        if (request.ApiKey is { Length: > 2048 }) return Problem("apiKey", "La clave es demasiado larga.");
        var key = request.ApiKey?.Trim();
        if (key?.Any(character => character <= ' ' || character > '~') == true)
            return Problem("apiKey", "La clave contiene espacios u otros caracteres inválidos.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellation);
        var previous = await db.AiPreferences.AsNoTracking().SingleOrDefaultAsync(cancellation);
        var protectedKey = key is { Length: > 0 }
            ? Credential(protection, current.Id).Protect(key)
            : previous?.Provider == provider.Id && previous.BaseUrl == baseUrl ? previous.ProtectedKey : null;
        if (provider.NeedsKey && protectedKey is null)
            return Problem("apiKey", "Ingresá la clave de API de este proveedor.");

        var useTimer = request.UseTimer ?? previous?.UseTimer ?? true;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO AiPreferences (UserId, Provider, Model, BaseUrl, ProtectedKey, UseTimer)
            VALUES ({current.Id}, {provider.Id}, {model}, {baseUrl}, {protectedKey}, {useTimer})
            ON CONFLICT(UserId) DO UPDATE SET Provider = excluded.Provider, Model = excluded.Model,
                BaseUrl = excluded.BaseUrl, ProtectedKey = excluded.ProtectedKey, UseTimer = excluded.UseTimer
            """, cancellation);
        if (previous is not null && previous.UseTimer != useTimer)
            await db.MemoryQuizzes.ExecuteUpdateAsync(set => set.SetProperty(item => item.DeadlineUtcMs, (long?)null), cancellation);
        await transaction.CommitAsync(cancellation);
        return Results.NoContent();
    }

    private static async Task<IResult> GetQuizAsync(HttpContext context, HabitDb db, CurrentUser current,
        UserClock clock, AiProviders providers, AiQuestions questions, QuizGeneration generation, IDataProtectionProvider protection,
        TimeProvider time, CancellationToken cancellation)
    {
        if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
        var day = (await clock.NowAsync(cancellation)).Day;
        var preference = await db.AiPreferences.AsNoTracking().SingleOrDefaultAsync(cancellation);
        if (preference is null) return Results.NoContent();
        if (await FindQuiz(db, day, cancellation) is { } saved) return await ViewAsync(db, saved, preference.UseTimer, time, cancellation);
        var provider = AiProviders.Options.Single(item => item.Id == preference.Provider);
        if (providers.Endpoint(provider, preference.BaseUrl) is not { } endpoint)
            return Problem("quiz", "La URL del proveedor ya no está autorizada. Revisá Ajustes.", 422);
        if (!generation.TryStart(current.Id)) return Problem("quiz", "Ya se está preparando tu repaso. Probá de nuevo en unos segundos.", 409);
        try
        {
            if (await FindQuiz(db, day, cancellation) is { } ready) return await ViewAsync(db, ready, preference.UseTimer, time, cancellation);
            var recent = await db.Sessions.Where(item => item.ClosedOn <= day && item.Recall != null && item.Recall.Trim() != "")
                .OrderByDescending(item => item.EndedAt).ThenByDescending(item => item.Id)
                .Select(item => item.Recall!).Take(3).ToArrayAsync(cancellation);
            if (recent.Length == 0) return Results.NoContent();
            var notes = recent.Select(note => note.Trim()).Select(note => note[..Math.Min(note.Length, 1500)]).ToArray();

            MemoryQuestion[] generated;
            try
            {
                var key = preference.ProtectedKey is { } encrypted ? Credential(protection, current.Id).Unprotect(encrypted) : null;
                generated = await questions.GenerateAsync(provider, endpoint, preference.Model, key, notes, cancellation);
            }
            catch (AiProviderException error) { return Problem("quiz", error.Message, 502); }
            catch (CryptographicException) { return Problem("quiz", "Volvé a guardar la clave de API en Ajustes.", 422); }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                return Problem("quiz", "El proveedor tardó demasiado. Podés reintentar o seguir leyendo.", 504);
            }
            catch (Exception error) when (error is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
            {
                return Problem("quiz", "No pude preparar el repaso. Revisá el proveedor o seguí a la lectura.", 502);
            }

            var json = JsonSerializer.Serialize(generated, AiQuestions.Json);
            // Una omisión guardada mientras se hacía el pedido gana. Un cambio de configuración también invalida el resultado en vuelo.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MemoryQuizzes (UserId, Day, Questions, Answered, Correct)
                SELECT {current.Id}, {day}, {json}, 0, 0 WHERE EXISTS (
                    SELECT 1 FROM AiPreferences WHERE UserId = {current.Id} AND Provider = {preference.Provider}
                        AND Model = {preference.Model} AND BaseUrl IS {preference.BaseUrl} AND ProtectedKey IS {preference.ProtectedKey})
                ON CONFLICT(UserId) DO UPDATE SET Day = excluded.Day, Questions = excluded.Questions, Answered = 0, Correct = 0, DeadlineUtcMs = NULL
                    WHERE MemoryQuizzes.Day <> excluded.Day
                """, cancellation);
            return await FindQuiz(db, day, cancellation) is { } result
                ? await ViewAsync(db, result, preference.UseTimer, time, cancellation) : Results.NoContent();
        }
        finally { generation.Finish(current.Id); }
    }

    private static async Task<IResult> AnswerAsync(HttpContext context, QuizAnswer answer, HabitDb db, UserClock clock,
        TimeProvider time, CancellationToken cancellation)
    {
        if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
        if (answer.Index is not (>= 0 and < 3) || answer.Choice is < 0 or >= 4)
            return Problem("choice", "Elegí una de las cuatro opciones.");
        var day = (await clock.NowAsync(cancellation)).Day;
        if (answer.Day != day || await FindQuiz(db, day, cancellation) is not { Questions: not null } quiz)
            return Problem("quiz", "Este repaso ya no está disponible. Podés seguir leyendo.", 409);
        var questions = ReadQuestions(quiz);
        if (quiz.Answered != answer.Index || quiz.Answered >= questions.Length)
            return Problem("quiz", "Esa pregunta ya se respondió. Volvé a cargar el repaso.", 409);

        var useTimer = await db.AiPreferences.AnyAsync(item => item.UseTimer, cancellation);
        if (useTimer && quiz.DeadlineUtcMs is null)
            return Problem("quiz", "Abrí la pregunta para iniciar el temporizador.", 409);
        var expired = useTimer && time.GetUtcNow().ToUnixTimeMilliseconds() >= quiz.DeadlineUtcMs;
        if (answer.Choice is null && !expired)
            return Problem("choice", "Elegí una opción antes de responder.", 409);

        var question = questions[quiz.Answered];
        var correct = quiz.Correct + (!expired && answer.Choice == question.CorrectIndex ? 1 : 0);
        var nextIndex = quiz.Answered + 1;
        var updated = await db.MemoryQuizzes.Where(item => item.Day == day && item.Questions != null && item.Answered == answer.Index &&
                item.DeadlineUtcMs == quiz.DeadlineUtcMs && db.AiPreferences.Any(preference => preference.UseTimer == useTimer))
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Answered, nextIndex).SetProperty(item => item.Correct, correct)
                .SetProperty(item => item.DeadlineUtcMs, (long?)null), cancellation);
        if (updated == 0) return Problem("quiz", "Este repaso cambió. Volvé a cargarlo.", 409);
        return Results.Ok(new { question.CorrectIndex, question.Explanation, Correct = correct, Expired = expired, HasNext = nextIndex < questions.Length });
    }

    private static Task<MemoryQuiz?> FindQuiz(HabitDb db, DateOnly day, CancellationToken cancellation) =>
        db.MemoryQuizzes.AsNoTracking().SingleOrDefaultAsync(item => item.Day == day, cancellation);

    private static MemoryQuestion[] ReadQuestions(MemoryQuiz quiz) =>
        quiz.Questions is null ? [] : JsonSerializer.Deserialize<MemoryQuestion[]>(quiz.Questions, AiQuestions.Json)!;

    private static async Task<IResult> ViewAsync(HabitDb db, MemoryQuiz quiz, bool useTimer, TimeProvider time, CancellationToken cancellation)
    {
        var questions = ReadQuestions(quiz);
        if (quiz.Answered >= questions.Length) return Results.NoContent();
        QuizTimer? timer = null;
        if (useTimer)
        {
            var deadline = quiz.DeadlineUtcMs;
            if (deadline is null)
            {
                var open = db.MemoryQuizzes.Where(item => item.Day == quiz.Day && item.Answered == quiz.Answered && item.Questions != null);
                var newDeadline = time.GetUtcNow().ToUnixTimeMilliseconds() + QuestionLimitMs;
                var updated = await open.Where(item => item.DeadlineUtcMs == null && db.AiPreferences.Any(preference => preference.UseTimer))
                    .ExecuteUpdateAsync(set => set.SetProperty(item => item.DeadlineUtcMs, newDeadline), cancellation);
                deadline = updated == 1 ? newDeadline : await open.Select(item => item.DeadlineUtcMs).SingleOrDefaultAsync(cancellation);
                if (deadline is null) return Problem("quiz", "Este repaso cambió. Volvé a cargarlo.", 409);
            }
            var remaining = Math.Clamp(deadline.Value - time.GetUtcNow().ToUnixTimeMilliseconds(), 0, QuestionLimitMs);
            timer = new QuizTimer(QuestionLimitMs, (int)remaining);
        }
        var question = questions[quiz.Answered];
        return Results.Ok(new QuizView(quiz.Day, quiz.Answered, questions.Length, question.Question, question.Choices, timer));
    }

    private static IDataProtector Credential(IDataProtectionProvider protection, int userId) =>
        protection.CreateProtector("ai-credentials", userId.ToString(CultureInfo.InvariantCulture));

    private static IResult Problem(string field, string message, int status = 400) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }, statusCode: status);
}
