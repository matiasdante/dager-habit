using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

/// <summary>Usuario autenticado de la petición en curso. Cero indica una petición anónima.</summary>
internal sealed class CurrentUser
{
    public int Id { get; set; }
}

internal sealed class User
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public bool IsAdmin { get; set; }
    /// <summary>Id IANA, por ejemplo America/Argentina/Buenos_Aires.</summary>
    public string TimeZone { get; set; } = "UTC";
    /// <summary>PBKDF2 con sal propia. Null para la cuenta inicial pendiente de configuración.</summary>
    public string? PasswordHash { get; set; }
    /// <summary>Secreto TOTP cifrado con Data Protection: si se pierde la carpeta de claves, deja de poder leerse.</summary>
    public string? TotpSecret { get; set; }
    public bool TotpEnabled { get; set; }
    /// <summary>Último intervalo de 30 s aceptado: impide reutilizar un código ya usado.</summary>
    public long LastTotpStep { get; set; }
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    /// <summary>Hora del aviso diario en minutos desde la medianoche, en la zona de la persona. Null: sin avisos.</summary>
    public int? ReminderMinute { get; set; }
    public DateOnly? LastReminderDay { get; set; }
    public int ReminderRepeats { get; set; }
    public int? ReminderInterval { get; set; }
    public int? LastReminderMinute { get; set; }
    public int LastReminderCount { get; set; }
}

/// <summary>Un navegador o celular que aceptó recibir avisos.</summary>
internal sealed class PushDevice
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Endpoint { get; set; } = "";
    public string P256dh { get; set; } = "";
    public string Auth { get; set; } = "";
}

internal sealed class AppSettings
{
    public int Id { get; set; }
    public bool AuthEnabled { get; set; } // Campo legado para compatibilidad con las migraciones existentes.
    public string? VapidPublicKey { get; set; }
    /// <summary>Cifrada con Data Protection.</summary>
    public string? VapidPrivateKey { get; set; }
    public int? BackupMinuteUtc { get; set; }
    public int? BackupEveryDays { get; set; }
}

/// <summary>Sesión iniciada. Se guarda el hash del token, así una copia de la base no sirve para entrar.</summary>
internal sealed class LoginSession
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
}

internal sealed class RecoveryCode
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Hash { get; set; } = "";
    public bool Used { get; set; }
}

internal enum MetadataStatus { Complete, Pending }

internal sealed class Book
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Title { get; set; } = "";
    public string Author { get; set; } = "";
    public string? Isbn { get; set; }
    public int? TotalPages { get; set; }
    public int? Page { get; set; }
    public string? Language { get; set; }
    public int? PublicationYear { get; set; }
    public string? Summary { get; set; }
    /// <summary>Tipo MIME de la portada guardada en el volumen, o null si no tiene.</summary>
    public string? CoverType { get; set; }
    public int MetadataAttempts { get; set; }
    public bool Archived { get; set; }
    public MetadataStatus MetadataStatus { get; set; } = MetadataStatus.Complete;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Una sesión de lectura. El volcado (Recall) es lo que se repasa: Stage y DueOn guardan dónde va el calendario.</summary>
internal sealed class ReadingSession
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int BookId { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Duración elegida: 15, 30 o null si fue libre. El valor legado 10 se conserva.</summary>
    public int? Minutes { get; set; }
    public DateTime? ReadingStoppedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public int? PageTo { get; set; }
    public string? Recall { get; set; }
    /// <summary>Día local de la persona en que terminó la sesión.</summary>
    public DateOnly? ClosedOn { get; set; }
    public int Stage { get; set; }
    /// <summary>Día del próximo repaso; null si no tiene volcado o ya completó el calendario.</summary>
    public DateOnly? DueOn { get; set; }
}

internal sealed class ReviewAttempt
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int SessionId { get; set; }
    public DateOnly Day { get; set; }
    public bool Remembered { get; set; }
}

internal enum ActivityKind { SessionStarted, Volcado, Review }
internal enum ReadingReward { None, DoubleGrowth, Fertilizer }

/// <summary>Registro de cada acción con su hora local. Alimenta la planta y, más adelante, el horario inteligente.</summary>
internal sealed class ActivityEvent
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public ActivityKind Kind { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public DateOnly LocalDay { get; set; }
    /// <summary>Minutos desde la medianoche, en la zona de la persona.</summary>
    public int LocalMinute { get; set; }
    public ReadingReward Reward { get; set; }
}

internal enum DayStatus { Fulfilled, Missed, Neutral }

/// <summary>Resultado de un día ya cerrado. Una vez escrito no cambia: archivar un libro después no borra una falta.</summary>
internal sealed class DayRecord
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public DateOnly Day { get; set; }
    public DayStatus Status { get; set; }
    public ReadingReward Reward { get; set; }
}

/// <summary>Pausa manual (viaje, enfermedad): los días dentro del rango son neutros. Ambos extremos incluidos.</summary>
internal sealed class PauseRange
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
}

internal sealed class HabitDb(DbContextOptions<HabitDb> options, CurrentUser current) : DbContext(options)
{
    public const int LocalUserId = 1;

    public DbSet<AppSettings> Settings => Set<AppSettings>();
    public DbSet<PushDevice> Devices => Set<PushDevice>();
    public DbSet<LoginSession> LoginSessions => Set<LoginSession>();
    public DbSet<RecoveryCode> RecoveryCodes => Set<RecoveryCode>();
    public DbSet<DayRecord> Days => Set<DayRecord>();
    public DbSet<PauseRange> Pauses => Set<PauseRange>();

    public DbSet<User> Users => Set<User>();
    public DbSet<Book> Books => Set<Book>();
    public DbSet<ReadingSession> Sessions => Set<ReadingSession>();
    public DbSet<ReviewAttempt> Attempts => Set<ReviewAttempt>();
    public DbSet<ActivityEvent> Activity => Set<ActivityEvent>();
    public DbSet<AiPreference> AiPreferences => Set<AiPreference>();
    public DbSet<MemoryQuiz> MemoryQuizzes => Set<MemoryQuiz>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>(user =>
        {
            user.HasIndex(item => item.Username).IsUnique();
            user.Property(item => item.Username).HasMaxLength(64);
            user.Property(item => item.TimeZone).HasMaxLength(64);
            user.HasData(new User { Id = LocalUserId, Username = "local", IsAdmin = true, TimeZone = "UTC" });
        });

        // Todo dato de una persona se filtra acá, así ninguna consulta se olvida de limitar por usuario.
        model.Entity<Book>(book =>
        {
            book.HasQueryFilter(item => item.UserId == current.Id);
            book.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
            book.Property(item => item.Title).HasMaxLength(200);
            book.Property(item => item.Author).HasMaxLength(150);
            book.Property(item => item.Isbn).HasMaxLength(13);
            book.Property(item => item.Language).HasMaxLength(3);
            book.Property(item => item.Summary).HasMaxLength(1000);
            book.Property(item => item.CoverType).HasMaxLength(16);
            book.HasIndex(item => new { item.UserId, item.Isbn }).IsUnique();
            book.Property(item => item.MetadataStatus).HasConversion<string>().HasMaxLength(16);
            book.HasIndex(item => new { item.UserId, item.Archived });
        });

        model.Entity<ReadingSession>(session =>
        {
            session.Property(item => item.EndedAt).IsConcurrencyToken();
            session.HasQueryFilter(item => item.UserId == current.Id);
            session.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
            session.HasOne<Book>().WithMany().HasForeignKey(item => item.BookId).OnDelete(DeleteBehavior.Cascade);
            session.Property(item => item.Recall).HasMaxLength(5000);
            session.HasIndex(item => new { item.UserId, item.DueOn });
        });

        model.Entity<ReviewAttempt>(attempt =>
        {
            attempt.HasQueryFilter(item => item.UserId == current.Id);
            attempt.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
            attempt.HasOne<ReadingSession>().WithMany().HasForeignKey(item => item.SessionId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<AiPreference>(preference =>
        {
            preference.HasKey(item => item.UserId);
            preference.HasQueryFilter(item => item.UserId == current.Id);
            preference.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
            preference.Property(item => item.Provider).HasMaxLength(24);
            preference.Property(item => item.Model).HasMaxLength(160);
            preference.Property(item => item.BaseUrl).HasMaxLength(400);
            preference.Property(item => item.UseTimer).HasDefaultValue(true);
        });

        model.Entity<MemoryQuiz>(quiz =>
        {
            quiz.HasKey(item => item.UserId);
            quiz.HasQueryFilter(item => item.UserId == current.Id);
            quiz.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // Las tablas de acceso no llevan filtro por persona: se consultan antes de saber quién es la persona.
        model.Entity<LoginSession>(login =>
        {
            login.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
            login.Property(item => item.TokenHash).HasMaxLength(64);
            login.HasIndex(item => item.TokenHash).IsUnique();
        });

        model.Entity<RecoveryCode>(code =>
        {
            code.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
            code.Property(item => item.Hash).HasMaxLength(64);
            code.HasIndex(item => new { item.UserId, item.Hash }).IsUnique();
        });

        model.Entity<PushDevice>(device =>
        {
            device.HasQueryFilter(item => item.UserId == current.Id);
            device.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
            device.Property(item => item.Endpoint).HasMaxLength(600);
            device.Property(item => item.P256dh).HasMaxLength(200);
            device.Property(item => item.Auth).HasMaxLength(100);
            device.HasIndex(item => item.Endpoint).IsUnique();
        });

        model.Entity<DayRecord>(record =>
        {
            record.HasQueryFilter(item => item.UserId == current.Id);
            record.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
            record.Property(item => item.Status).HasConversion<string>().HasMaxLength(16);
            record.HasIndex(item => new { item.UserId, item.Day }).IsUnique();
        });

        model.Entity<PauseRange>(pause =>
        {
            pause.HasQueryFilter(item => item.UserId == current.Id);
            pause.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<ActivityEvent>(activity =>
        {
            activity.HasQueryFilter(item => item.UserId == current.Id);
            activity.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
            activity.Property(item => item.Kind).HasConversion<string>().HasMaxLength(16);
            activity.HasIndex(item => new { item.UserId, item.LocalDay });
        });
    }

    public static string ConnectionString(string dataDir) =>
        $"Data Source={Path.Combine(dataDir, "habit.db")}";
}

/// <summary>Lo usa solo `dotnet ef`, sin levantar la aplicación.</summary>
internal sealed class HabitDbFactory : IDesignTimeDbContextFactory<HabitDb>
{
    public HabitDb CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<HabitDb>().UseSqlite("Data Source=design-time.db").Options, new CurrentUser());
}
