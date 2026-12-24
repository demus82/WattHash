using System.Text.Json;
using System.Text.Json.Serialization;
using WattHash.Core.Logging;
using WattHash.Core.Settings;

namespace WattHash.Core.Pricing;

public sealed class PriceCacheFile
{
    /// <summary>The source of the last successful fetch; absent in files written before it was kept.</summary>
    public string? Provider { get; set; }

    public DateTimeOffset? FetchedUtc { get; set; }

    public List<PriceCacheSlot> Slots { get; set; } = [];
}

/// <summary>The cached prices and where they came from. <see cref="FetchedUtc"/> is null only when there are no prices.</summary>
public sealed record PriceCache(PriceSeries Series, string? Provider, DateTimeOffset? FetchedUtc);

public sealed class PriceCacheSlot
{
    [JsonPropertyName("t")] public DateTimeOffset T { get; set; }
    [JsonPropertyName("p")] public decimal P { get; set; }
}

/// <summary>data/prices.json. A missing or corrupt file means an empty cache.</summary>
public sealed class PriceCacheStore(AppPaths paths, ILog log)
{
    public PriceSeries Load() => LoadCache().Series;

    public PriceCache LoadCache()
    {
        var empty = new PriceCache(new PriceSeries(), null, null);
        if (!File.Exists(paths.PricesFile)) return empty;
        try
        {
            var file = JsonSerializer.Deserialize(File.ReadAllText(paths.PricesFile), WattHashJsonContext.Default.PriceCacheFile);
            var series = new PriceSeries((file?.Slots ?? []).Select(s => KeyValuePair.Create(s.T, s.P)));
            if (series.Slots.Count == 0) return empty;
            // The file is written only right after a successful fetch, so an older file's time is its fetch time.
            var fetched = file?.FetchedUtc ?? new DateTimeOffset(File.GetLastWriteTimeUtc(paths.PricesFile));
            return new PriceCache(series, file?.Provider, fetched);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            log.Warn($"Price cache unreadable, starting empty: {ex.Message}");
            return empty;
        }
    }

    public void Save(PriceSeries series, string? provider = null, DateTimeOffset? fetchedUtc = null)
    {
        var file = new PriceCacheFile
        {
            Provider = provider,
            FetchedUtc = fetchedUtc,
            Slots = series.Slots.Select(kv => new PriceCacheSlot { T = kv.Key, P = kv.Value }).ToList(),
        };
        try
        {
            AtomicFile.WriteAllText(paths.PricesFile, JsonSerializer.Serialize(file, WattHashJsonContext.Default.PriceCacheFile));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("Could not save the price cache", ex);
        }
    }
}
