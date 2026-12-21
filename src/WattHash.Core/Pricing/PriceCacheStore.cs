using System.Text.Json;
using System.Text.Json.Serialization;
using WattHash.Core.Logging;
using WattHash.Core.Settings;

namespace WattHash.Core.Pricing;

public sealed class PriceCacheFile
{
    public List<PriceCacheSlot> Slots { get; set; } = [];
}

public sealed class PriceCacheSlot
{
    [JsonPropertyName("t")] public DateTimeOffset T { get; set; }
    [JsonPropertyName("p")] public decimal P { get; set; }
}

/// <summary>data/prices.json. A missing or corrupt file means an empty cache.</summary>
public sealed class PriceCacheStore(AppPaths paths, ILog log)
{
    public PriceSeries Load()
    {
        if (!File.Exists(paths.PricesFile)) return new PriceSeries();
        try
        {
            var file = JsonSerializer.Deserialize(File.ReadAllText(paths.PricesFile), WattHashJsonContext.Default.PriceCacheFile);
            return new PriceSeries((file?.Slots ?? []).Select(s => KeyValuePair.Create(s.T, s.P)));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            log.Warn($"Price cache unreadable, starting empty: {ex.Message}");
            return new PriceSeries();
        }
    }

    public void Save(PriceSeries series)
    {
        var file = new PriceCacheFile { Slots = series.Slots.Select(kv => new PriceCacheSlot { T = kv.Key, P = kv.Value }).ToList() };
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
