using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;

if (args is ["reset-password", var resetUser])
    return await Cli.ResetPasswordAsync(resetUser, Path.GetFullPath(Environment.GetEnvironmentVariable("HABIT_DATA_DIR") is { Length: > 0 } dir
        ? dir : Path.Combine(AppContext.BaseDirectory, "data")));

var builder = WebApplication.CreateBuilder(args);
var webRoot = builder.Configuration["HABIT_WEB_ROOT"];
var dataPath = Path.GetFullPath(builder.Configuration["HABIT_DATA_DIR"] is { Length: > 0 } dataDir
    ? dataDir : Path.Combine(builder.Environment.ContentRootPath, "data"));
Directory.CreateDirectory(dataPath);
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<UserClock>();
builder.Services.AddSingleton<AiProviders>();
builder.Services.AddSingleton<QuizGeneration>();
builder.Services.AddHttpClient<AiQuestions>()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false });
builder.Services.AddScoped<VapidStore>();
builder.Services.AddSingleton<IPushSender, WebPushSender>();
builder.Services.AddHostedService<ReminderWorker>();
builder.Services.AddSingleton<BackupArchive>();
builder.Services.AddHostedService<BackupWorker>();
// Las claves viven junto a la base: con ellas se descifra el secreto TOTP, y sin ellas deja de poder leerse.
builder.Services.AddDataProtection().SetApplicationName("dager-habit")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataPath, "keys")));
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    // Detrás de un proxy inverso con HTTPS, el esquema real llega en X-Forwarded-Proto; solo se usa para marcar la cookie como Secure.
    options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});
builder.Services.AddScoped<PlantService>();
builder.Services.AddDbContext<HabitDb>(options => options.UseSqlite(HabitDb.ConnectionString(dataPath)));

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 100_000);
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<CatalogThrottle>();
builder.Services.AddHttpClient<BookCatalog>(client =>
{
    var catalogUrl = new Uri("https://openlibrary.org/");
    if (builder.Environment.IsDevelopment() &&
        Uri.TryCreate(builder.Configuration["CATALOG_DEV_URL"], UriKind.Absolute, out var test) &&
        test.IsLoopback && test.Scheme == Uri.UriSchemeHttp) catalogUrl = test;
    client.BaseAddress = catalogUrl;
    client.Timeout = TimeSpan.FromSeconds(20);
    client.MaxResponseContentBufferSize = 256_000;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Dager-Habit/1.0");
    if (!string.IsNullOrWhiteSpace(builder.Configuration["OPENLIBRARY_CONTACT"]))
        client.DefaultRequestHeaders.From = builder.Configuration["OPENLIBRARY_CONTACT"];
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton(new DataPaths(dataPath));
builder.Services.AddSingleton<CoverStore>();
builder.Services.AddTransient<IBookSource, OpenLibrarySource>();
if (!string.IsNullOrWhiteSpace(builder.Configuration["GOOGLE_BOOKS_API_KEY"]))
{
    builder.Services.AddHttpClient<GoogleBooksSource>(client =>
    {
        client.BaseAddress = new Uri("https://www.googleapis.com/");
        client.Timeout = TimeSpan.FromSeconds(10);
        client.MaxResponseContentBufferSize = 256_000;
    }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    builder.Services.AddTransient<IBookSource>(services => services.GetRequiredService<GoogleBooksSource>());
}
builder.Services.AddTransient<BookLookup>();
builder.Services.AddTransient<BookEnricher>();
builder.Services.AddHostedService<MetadataWorker>();
builder.Services.AddHttpClient("covers", client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
    client.MaxResponseContentBufferSize = 400_000;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Dager-Habit/1.0");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("quiz", context => RateLimitPartition.GetFixedWindowLimiter(
        context.RequestServices.GetRequiredService<CurrentUser>().Id,
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 6, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 240,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    var startup = scope.ServiceProvider.GetRequiredService<HabitDb>();
    await startup.Database.MigrateAsync();
    await AuthEndpoints.NameInitialAdminAsync(startup);
}
app.UseForwardedHeaders();
app.Use(async (context, next) =>
{
    // Solo la importación admite un cuerpo grande: un respaldo puede pesar varios MB.
    if (context.Request.Path == "/api/import" && context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        limit.MaxRequestBodySize = Importer.MaxBytes;
    await next(context);
});
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    if (context.Request.Path.StartsWithSegments("/api"))
        context.Response.Headers.CacheControl = "no-store";
    await next(context);
});
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        if (await AuthEndpoints.UserFromCookieAsync(context, context.RequestServices.GetRequiredService<HabitDb>(),
            context.RequestServices.GetRequiredService<TimeProvider>()) is { } userId)
        {
            context.RequestServices.GetRequiredService<CurrentUser>().Id = userId;
        }
        else if (!AppAccess.IsPublic(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
    }
    await next(context);
});
if (!string.IsNullOrWhiteSpace(webRoot))
{
    var webFiles = new PhysicalFileProvider(Path.GetFullPath(webRoot));
    app.Lifetime.ApplicationStopped.Register(webFiles.Dispose);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = webFiles });
    var contentTypes = new FileExtensionContentTypeProvider();
    contentTypes.Mappings[".webmanifest"] = "application/manifest+json";
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = webFiles,
        ContentTypeProvider = contentTypes,
        OnPrepareResponse = context =>
        {
            if (context.File.Name is "index.html" or "ngsw.json" or "ngsw-worker.js")
                context.Context.Response.Headers.CacheControl = "no-cache";
        }
    });
}
app.UseRateLimiter();
BookEndpoints.Map(app);
SessionEndpoints.Map(app);
PlantEndpoints.Map(app);
AuthEndpoints.Map(app);
PushEndpoints.Map(app);
Importer.Map(app);
BackupEndpoints.Map(app);
AiEndpoints.Map(app);
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/me", async (HabitDb db, CurrentUser current, CancellationToken cancellation) =>
{
    var me = await db.Users.Where(user => user.Id == current.Id)
        .Select(user => new { user.Id, user.Username, user.IsAdmin, user.TimeZone, user.ReminderMinute, user.ReminderRepeats, user.ReminderInterval,
            Devices = db.Devices.Count(), AiEnabled = db.AiPreferences.Any() })
        .SingleAsync(cancellation);
    return Results.Ok(new { me.Id, me.Username, me.IsAdmin, me.TimeZone, ReminderTime = PushEndpoints.Format(me.ReminderMinute),
        me.ReminderRepeats, me.ReminderInterval, me.Devices, me.AiEnabled });
});
app.MapPut("/api/me/time-zone", async (HttpContext context, TimeZoneChange change, HabitDb db, CurrentUser current,
    CancellationToken cancellation) =>
{
    if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
    if (change.TimeZone is not { Length: > 0 and <= 64 } id || !TimeZoneInfo.TryFindSystemTimeZoneById(id, out _))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["timeZone"] = ["Elegí una zona horaria válida."] });
    await db.Users.Where(user => user.Id == current.Id)
        .ExecuteUpdateAsync(set => set.SetProperty(user => user.TimeZone, id), cancellation);
    return Results.NoContent();
});
app.Run();
return 0;

record TimeZoneChange(string? TimeZone);

static class AppAccess
{
    /// <summary>Los pedidos que cambian datos tienen que venir de la propia web: la cabecera descarta formularios de otros sitios.</summary>
    public static bool IsBrowserRequest(HttpContext context) => context.Request.Headers["X-Habit-Request"] == "1";

    public static bool IsPublic(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) && request.Path == "/api/auth" ||
        HttpMethods.IsPost(request.Method) && (request.Path == "/api/auth/login" || request.Path == "/api/auth/bootstrap");

    // Compose publica en el loopback del host. Los proxies deben conservar el host público o señalar el reenvío.
    public static bool IsDirectSetup(HttpRequest request) =>
        request.Host.Host is "localhost" or "127.0.0.1" or "[::1]" or "::1" &&
        !request.Headers.Keys.Any(name => name.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("X-Original-", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Forwarded", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("CF-Connecting-IP", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("X-Real-IP", StringComparison.OrdinalIgnoreCase));
}
