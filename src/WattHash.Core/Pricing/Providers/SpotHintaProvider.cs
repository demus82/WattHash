using System.Globalization;
using System.Text.Json;

namespace WattHash.Core.Pricing.Providers;

/// <summary>spot-hinta.fi: €/kWh, <c>PriceNoTax</c> excludes VAT. Today and tomorrow in Finnish time.</summary>
public sealed class SpotHintaProvider(HttpClient http) : IPriceProvider
{
    private const string Url = "https://api.spot-hinta.fi/TodayAndDayForward";

    public string Name => "spot-hinta.fi";

    public async Task<RawPrices> FetchAsync(DateOnly fromFinnishDate, DateOnly toFinnishDate, CancellationToken ct) =>
        Parse(await http.GetStringAsync(Url, ct).ConfigureAwait(false));

    public static RawPrices Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var slots = new Dictionary<DateTimeOffset, decimal>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var start = DateTimeOffset.Parse(item.GetProperty("DateTime").GetString()!, CultureInfo.InvariantCulture);
            slots[start.ToUniversalTime()] = item.GetProperty("PriceNoTax").GetDecimal() * 100m;
        }
        return new RawPrices(slots, VatBasis.ExcludesVat);
    }
}
