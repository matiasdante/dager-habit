using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using WebPush;

internal sealed record SubscribeKeys(string? P256dh, string? Auth);
internal sealed record SubscribeRequest(string? Endpoint, SubscribeKeys? Keys);
internal sealed record UnsubscribeRequest(string? Endpoint);
internal sealed record ReminderChange(string? Time);

internal sealed record VapidKeys(string Subject, string PublicKey, string PrivateKey);
internal sealed record PushMessage(string Title, string Body);
internal enum PushResult { Sent, Gone, Failed }

/// <summary>Quien entrega el aviso al servicio de push del navegador. En las pruebas se reemplaza por uno que solo anota.</summary>
internal interface IPushSender
{
    Task<PushResult> SendAsync(PushDevice device, PushMessage message, VapidKeys keys, CancellationToken cancellation);
}

internal sealed class WebPushSender(ILogger<WebPushSender> log) : IPushSender
{
    public async Task<PushResult> SendAsync(PushDevice device, PushMessage message, VapidKeys keys, CancellationToken cancellation)
    {
        // El formato notification lo muestra el service worker de Angular sin código propio.
        var payload = JsonSerializer.Serialize(new
        {
            notification = new
            {
                title = message.Title, body = message.Body, icon = "icons/icon-192.png",
                data = new { onActionClick = new { @default = new { operation = "navigateLastFocusedOrOpen", url = "/" } } }
            }
        });
        try
        {
            using var client = new WebPushClient();
            await client.SendNotificationAsync(new WebPush.PushSubscription(device.Endpoint, device.P256dh, device.Auth), payload,
                new VapidDetails(keys.Subject, keys.PublicKey, keys.PrivateKey), cancellation);
            return PushResult.Sent;
        }
        catch (WebPushException error) when (error.StatusCode is System.Net.HttpStatusCode.Gone or System.Net.HttpStatusCode.NotFound)
        {
            return PushResult.Gone;
        }
        catch (Exception error) when (error is WebPushException or HttpRequestException or TaskCanceledException)
        {
            log.LogWarning("No se pudo entregar un aviso ({Error}).", error.GetType().Name);
            return PushResult.Failed;
        }
    }
}

/// <summary>Las claves VAPID se crean la primera vez que hacen falta y quedan en la base, con la privada cifrada.</summary>
internal sealed class VapidStore(HabitDb db, IDataProtectionProvider protection, IConfiguration config)
{
    public async Task<VapidKeys> GetAsync(CancellationToken cancellation)
    {
        var settings = await db.Settings.FirstOrDefaultAsync(cancellation);
        if (settings is null) db.Settings.Add(settings = new AppSettings { Id = 1 });
        var protector = protection.CreateProtector("vapid");
        if (settings.VapidPublicKey is null || settings.VapidPrivateKey is null)
        {
            var generated = VapidHelper.GenerateVapidKeys();
            settings.VapidPublicKey = generated.PublicKey;
            settings.VapidPrivateKey = protector.Protect(generated.PrivateKey);
            await db.SaveChangesAsync(cancellation);
        }
        // El asunto identifica quién envía ante el servicio de push; es el proyecto, no una persona.
        return new VapidKeys(config["VAPID_SUBJECT"] is { Length: > 0 } subject ? subject : "https://github.com/matiasdante/dager-habit",
            settings.VapidPublicKey, protector.Unprotect(settings.VapidPrivateKey));
    }
}

internal static class PushEndpoints
{
    /// <summary>El servidor llama a la dirección que le manda el navegador: solo se aceptan los servicios de push conocidos.</summary>
    public static bool Allowed(string? endpoint)
    {
        if (endpoint is not { Length: <= 600 } || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort)
            return false;
        var host = uri.Host;
        return host == "fcm.googleapis.com" || host.EndsWith(".push.services.mozilla.com") || host.EndsWith(".push.apple.com") ||
            host.EndsWith(".notify.windows.com");
    }

    public static string? Format(int? minute) => minute is null ? null : $"{minute / 60:00}:{minute % 60:00}";

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/push/key", async (VapidStore store, CancellationToken cancellation) =>
            Results.Ok(new { publicKey = (await store.GetAsync(cancellation)).PublicKey }));

        app.MapPost("/api/push/subscribe", async (HttpContext context, SubscribeRequest request, HabitDb db, CurrentUser current,
            CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var keys = request.Keys;
            if (!Allowed(request.Endpoint) || keys?.P256dh is not { Length: > 0 and <= 200 } || keys.Auth is not { Length: > 0 and <= 100 })
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["endpoint"] = ["Este navegador no ofrece avisos compatibles."] });
            var device = await db.Devices.FirstOrDefaultAsync(item => item.Endpoint == request.Endpoint, cancellation);
            if (device is null) db.Devices.Add(device = new PushDevice { UserId = current.Id, Endpoint = request.Endpoint! });
            (device.P256dh, device.Auth) = (keys.P256dh, keys.Auth);
            await db.SaveChangesAsync(cancellation);
            return Results.NoContent();
        });

        app.MapPost("/api/push/unsubscribe", async (HttpContext context, UnsubscribeRequest request, HabitDb db, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            await db.Devices.Where(item => item.Endpoint == request.Endpoint).ExecuteDeleteAsync(cancellation);
            return Results.NoContent();
        });

        app.MapPut("/api/me/reminder", async (HttpContext context, ReminderChange change, HabitDb db, CurrentUser current,
            CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            int? minute = null;
            if (change.Time is not null)
            {
                if (!TimeOnly.TryParseExact(change.Time, "HH:mm", out var time))
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["time"] = ["Elegí una hora válida."] });
                minute = time.Hour * 60 + time.Minute;
            }
            var user = await db.Users.FirstAsync(item => item.Id == current.Id, cancellation);
            (user.ReminderMinute, user.LastReminderDay) = (minute, null);
            await db.SaveChangesAsync(cancellation);
            return Results.NoContent();
        });

        app.MapPost("/api/push/test", async (HttpContext context, HabitDb db, VapidStore store, IPushSender sender, CancellationToken cancellation) =>
        {
            if (!AppAccess.IsBrowserRequest(context)) return Results.StatusCode(403);
            var keys = await store.GetAsync(cancellation);
            var sent = 0;
            foreach (var device in await db.Devices.ToListAsync(cancellation))
            {
                var result = await sender.SendAsync(device, new PushMessage("Así van a verse tus avisos", "Si lo ves, los recordatorios funcionan."), keys, cancellation);
                if (result == PushResult.Sent) sent++;
                else if (result == PushResult.Gone) db.Devices.Remove(device);
            }
            await db.SaveChangesAsync(cancellation);
            return Results.Ok(new { sent });
        });
    }
}

/// <summary>Cada minuto revisa a quién le toca el aviso: a lo sumo uno por día, y solo si hay algo para hacer y el día no se cumplió.</summary>
internal sealed class ReminderWorker(IServiceScopeFactory scopes, ILogger<ReminderWorker> log) : BackgroundService
{
    private const int WindowMinutes = 180;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try { await RunOnceAsync(stop); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                log.LogWarning("No se pudieron enviar los recordatorios ({Error}).", error.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    internal async Task RunOnceAsync(CancellationToken cancellation)
    {
        List<int> ids;
        await using (var scope = scopes.CreateAsyncScope())
            ids = await scope.ServiceProvider.GetRequiredService<HabitDb>().Users
                .Where(user => user.ReminderMinute != null).Select(user => user.Id).ToListAsync(cancellation);
        foreach (var id in ids)
        {
            // Un alcance por persona: así todas las consultas salen filtradas por esa persona.
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<CurrentUser>().Id = id;
            await RemindAsync(scope.ServiceProvider, id, cancellation);
        }
    }

    private static async Task RemindAsync(IServiceProvider services, int id, CancellationToken cancellation)
    {
        var db = services.GetRequiredService<HabitDb>();
        var now = await services.GetRequiredService<UserClock>().NowAsync(cancellation);
        var user = await db.Users.FirstAsync(item => item.Id == id, cancellation);
        if (user.LastReminderDay == now.Day || now.Minute < user.ReminderMinute || now.Minute > user.ReminderMinute + WindowMinutes) return;
        var devices = await db.Devices.ToListAsync(cancellation);
        if (devices.Count == 0) return;
        if (await db.Activity.AnyAsync(item => item.LocalDay == now.Day && item.Kind != ActivityKind.SessionStarted, cancellation) ||
            await db.Pauses.AnyAsync(pause => pause.From <= now.Day && pause.To >= now.Day, cancellation)) return;

        var due = await db.Sessions.CountAsync(session => session.DueOn != null && session.DueOn <= now.Day, cancellation);
        var hasBook = await db.Books.AnyAsync(book => !book.Archived && (book.TotalPages == null || book.Page == null || book.Page < book.TotalPages), cancellation);
        if (due == 0 && !hasBook) return;
        // Tono neutro: dice qué hay para hacer, sin reproches ni pérdidas.
        var message = due > 0
            ? new PushMessage(due == 1 ? "Tenés 1 repaso" : $"Tenés {due} repasos", "Te lleva un par de minutos.")
            : new PushMessage("¿15 minutos de lectura?", "Leé un rato y después contá lo que recordás.");

        var keys = await services.GetRequiredService<VapidStore>().GetAsync(cancellation);
        var sender = services.GetRequiredService<IPushSender>();
        var delivered = false;
        foreach (var device in devices)
        {
            var result = await sender.SendAsync(device, message, keys, cancellation);
            if (result == PushResult.Sent) delivered = true;
            else if (result == PushResult.Gone) db.Devices.Remove(device);
        }
        if (delivered) user.LastReminderDay = now.Day;
        await db.SaveChangesAsync(cancellation);
    }
}
