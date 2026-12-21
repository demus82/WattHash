using System.Globalization;
using System.Text.Json;

namespace WattHash.Core.Pricing.Providers;

/// <summary>Elering (Estonian TSO) Nord Pool data: €/MWh excluding VAT, Finnish area <c>data.fi</c>.</summary>
public sealed class EleringProvider(HttpClient http) : IPriceProvider
{
    private const string UtcFormat = "yyyy-MM-dd'T'HH':'mm':'ss'.'fff'Z'";

    public string Name => "Elering";

    public async Task<RawPrices> FetchAsync(DateOnly fromFinnishDate, DateOnly toFinnishDate, CancellationToken ct)
    {
        var start = FinnishTime.DayStartUtc(fromFinnishDate);
        var end = FinnishTime.DayStartUtc(toFinnishDate.AddDays(1));
        var url = "https://dashboard.elering.ee/api/nps/price"
            + $"?start={start.UtcDateTime.ToString(UtcFormat, CultureInfo.InvariantCulture)}"
            + $"&end={end.UtcDateTime.ToString(UtcFormat, CultureInfo.InvariantCulture)}";

        var raw = Parse(await http.GetStringAsync(url, ct).ConfigureAwait(false));
        var inRange = raw.CentsPerKwh.Where(kv => kv.Key < end).ToDictionary(kv => kv.Key, kv => kv.Value);
        return raw with { CentsPerKwh = inRange };
    }

    public static RawPrices Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var slots = new Dictionary<DateTimeOffset, decimal>();
        foreach (var item in doc.RootElement.GetProperty("data").GetProperty("fi").EnumerateArray())
        {
            var start = DateTimeOffset.FromUnixTimeSeconds(item.GetProperty("timestamp").GetInt64());
            slots[start] = item.GetProperty("price").GetDecimal() / 10m;
        }
        return new RawPrices(slots, VatBasis.ExcludesVat);
    }
}
