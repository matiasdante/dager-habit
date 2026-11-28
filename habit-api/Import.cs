using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

// Formato del respaldo que exportaba la versión anterior (version 1). Los campos que no se usan se ignoran.
internal sealed record OldBook(string? Id, string? Title, string? Author, string? Language, int? PublicationYear, string? Summary,
    int? TotalPages, int? Page, bool? Archived);
internal sealed record OldSession(string? Id, string? BookId, string? Step, string? Recall, List<string>? Exam, string? ClosedOn);
internal sealed record OldStudy(List<OldSession>? Sessions);
internal sealed record OldBackup(int? Version, List<OldBook>? Books, OldStudy? Study);

/// <summary>Trae a la base nueva los libros y las sesiones cerradas de un respaldo anterior. Los repasos arrancan de nuevo.</summary>
internal static partial class Importer
{
    public const int MaxBytes = 5_000_000;
    private const int MaxBooks = 2_000;
    private const int MaxSessions = 20_000;

    [GeneratedRegex(@"^[a-z]{2,3}$")] private static partial Regex Language();

    public static void Map(WebApplication app)
    {
        app.MapPost("/api/import", async (HttpContext context, OldBackup? backup, HabitDb db, CurrentUser current, UserClock clock,
            CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            if (Validate(backup) is { } problem)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["backup"] = [problem] });
            var now = await clock.NowAsync(cancellation);
            var result = await ImportAsync(db, current.Id, backup!, now.Day, now.Utc, cancellation);
            return Results.Ok(result);
        });
    }

    /// <summary>Todo o nada: un respaldo con un solo dato inválido se rechaza entero y no toca la base.</summary>
    internal static string? Validate(OldBackup? backup)
    {
        if (backup is not { Version: 1, Books: { } books } || backup.Study?.Sessions is not { } sessions)
            return "No es un respaldo de The Dager Habit.";
        if (books.Count > MaxBooks || sessions.Count > MaxSessions) return "El respaldo tiene demasiados datos.";
        var ids = new HashSet<string>();
        foreach (var book in books)
        {
            if (book.Id is not { Length: > 0 and <= 80 } || !ids.Add(book.Id)) return "Un libro del respaldo no tiene un identificador válido.";
            if (book.Title?.Trim() is not { Length: > 0 and <= 200 } || book.Author?.Trim() is not { Length: > 0 and <= 150 })
                return "Un libro del respaldo tiene un título o autor inválido.";
            if ((book.Language is not null && !Language().IsMatch(book.Language)) || book.PublicationYear is < 1000 or > 3000 ||
                book.Summary is { Length: > 1000 } || book.TotalPages is < 1 or > 100_000 ||
                (book.Page is not null && (book.TotalPages is null || book.Page < 0 || book.Page > book.TotalPages)))
                return $"Los datos de \"{book.Title}\" no son válidos.";
        }
        foreach (var session in sessions)
        {
            if (session.BookId is null || !ids.Contains(session.BookId)) return "Una sesión del respaldo apunta a un libro que no existe.";
            if (session.Step == "done" && !ValidDay(session.ClosedOn)) return "Una sesión cerrada del respaldo tiene una fecha inválida.";
            if (session.Recall is { Length: > 20_000 } || session.Exam is { Count: > 100 } || session.Exam?.Any(question => question is null || question.Length > 2_000) == true)
                return "Una sesión del respaldo tiene textos demasiado largos.";
        }
        return null;
    }

    private static bool ValidDay(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is >= 2000 and <= 2100;

    private static async Task<object> ImportAsync(HabitDb db, int userId, OldBackup backup, DateOnly today, DateTime now, CancellationToken cancellation)
    {
        var existing = await db.Books.ToListAsync(cancellation);
        var byKey = existing.ToDictionary(book => Key(book.Title, book.Author), book => book, StringComparer.Ordinal);
        var created = new Dictionary<string, Book>();
        var newBooks = 0;
        foreach (var old in backup.Books!)
        {
            var title = old.Title!.Trim();
            var author = old.Author!.Trim();
            if (!byKey.TryGetValue(Key(title, author), out var book))
            {
                book = new Book
                {
                    UserId = userId, Title = title, Author = author, Language = old.Language, PublicationYear = old.PublicationYear,
                    Summary = old.Summary, TotalPages = old.TotalPages, Page = old.Page, Archived = old.Archived ?? false, CreatedAt = now,
                    MetadataStatus = old.TotalPages is null ? MetadataStatus.Pending : MetadataStatus.Complete
                };
                db.Books.Add(book);
                byKey[Key(title, author)] = book;
                newBooks++;
            }
            created[old.Id!] = book;
        }
        await db.SaveChangesAsync(cancellation);

        var known = (await db.Sessions.Select(session => new { session.BookId, session.ClosedOn, session.Recall }).ToListAsync(cancellation))
            .Select(session => (session.BookId, session.ClosedOn, session.Recall)).ToHashSet();
        var newSessions = 0;
        var order = 0;
        foreach (var old in backup.Study!.Sessions!.Where(session => session.Step == "done").OrderBy(session => session.ClosedOn, StringComparer.Ordinal))
        {
            var recall = Compose(old);
            var closedOn = DateOnly.ParseExact(old.ClosedOn!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var book = created[old.BookId!];
            if (!known.Add((book.Id, closedOn, recall))) continue;
            var moment = closedOn.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
            db.Sessions.Add(new ReadingSession
            {
                UserId = userId, BookId = book.Id, StartedAt = moment, EndedAt = moment, ClosedOn = closedOn, Recall = recall,
                // Los repasos arrancan de nuevo y se reparten en la próxima semana para no juntar todo el mismo día.
                Stage = 0, DueOn = recall is null ? null : today.AddDays(1 + order++ % 7)
            });
            newSessions++;
        }
        await db.SaveChangesAsync(cancellation);
        return new { books = newBooks, sessions = newSessions, skippedBooks = backup.Books.Count - newBooks };
    }

    /// <summary>El volcado queda como lo escribió la persona, más las preguntas del examen que había armado.</summary>
    private static string? Compose(OldSession session)
    {
        var text = session.Recall?.Trim() ?? "";
        var questions = session.Exam?.Where(question => !string.IsNullOrWhiteSpace(question)).Select(question => "- " + question.Trim()).ToList() ?? [];
        if (questions.Count > 0) text += (text.Length > 0 ? "\n\n" : "") + "Preguntas del examen:\n" + string.Join('\n', questions);
        if (text.Length == 0) return null;
        return text.Length > 5000 ? text[..4997] + "..." : text;
    }

    private static string Key(string title, string author) => BookLookup.Key(title, author);
}
