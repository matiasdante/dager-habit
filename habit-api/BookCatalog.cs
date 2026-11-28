using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

/// <summary>Cliente de Open Library con caché de una hora y una consulta por segundo, como pide su política de uso.</summary>
internal sealed class BookCatalog(HttpClient client, IMemoryCache cache, CatalogThrottle throttle)
{
    internal async Task<JsonElement> GetAsync(string path, CancellationToken cancellation)
    {
        var key = "catalog:" + path;
        if (cache.TryGetValue<JsonElement>(key, out var cached)) return cached;
        var data = await throttle.RunAsync(async () =>
        {
            if (cache.TryGetValue<JsonElement>(key, out var found)) return found;
            using var response = await client.GetAsync(path, cancellation);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellation));
            var root = json.RootElement.Clone();
            cache.Set(key, root, TimeSpan.FromHours(1));
            return root;
        }, cancellation);
        return data;
    }

    internal static string? TextAt(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String
            ? field.GetString() : null;
    internal static JsonElement[] ArrayAt(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.Array
            ? field.EnumerateArray().ToArray() : [];
    internal static int? PositiveAt(JsonElement item, string name) =>
        item.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out var value) && value > 0
            ? value : null;
    internal static string Shorten(string value, int length) => value.Length > length ? value[..(length - 3)].TrimEnd() + "..." : value;
}

internal sealed class CatalogThrottle : IDisposable
{
    private readonly SemaphoreSlim gate = new(1);
    private DateTimeOffset nextRequest;

    public async Task<T> RunAsync<T>(Func<Task<T>> fetch, CancellationToken cancellation)
    {
        if (!await gate.WaitAsync(TimeSpan.FromSeconds(5), cancellation))
            throw new HttpRequestException("Catalog queue busy");
        try
        {
            var delay = nextRequest - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellation);
            nextRequest = DateTimeOffset.UtcNow.AddSeconds(1);
            return await fetch();
        }
        finally { gate.Release(); }
    }

    public void Dispose() => gate.Dispose();
}
