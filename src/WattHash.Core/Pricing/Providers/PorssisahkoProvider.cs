using System.Globalization;
using System.Text.Json;

namespace WattHash.Core.Pricing.Providers;

/// <summary>porssisahko.net: c/kWh including 25.5 % VAT on positive prices, the latest ~48 h of 15-minute slots.</summary>
public sealed class PorssisahkoProvider(HttpClient http) : IPriceProvider
{
    public const decimal IncludedVatPercent = 25.5m;
    private const string Url = "https://api.porssisahko.net/v2/latest-prices.json";

    public string Name => "porssisahko.net";

    public async Task<RawPrices> FetchAsync(DateOnly fromFinnishDate, DateOnly toFinnishDate, CancellationToken ct) =>
        Parse(await http.GetStringAsync(Url, ct).ConfigureAwait(false)); // the endpoint takes no dates

    public static RawPrices Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var slots = new Dictionary<DateTimeOffset, decimal>();
        foreach (var item in doc.RootElement.GetProperty("prices").EnumerateArray())
        {
            var start = DateTimeOffset.Parse(item.GetProperty("startDate").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
            slots[start.ToUniversalTime()] = item.GetProperty("price").GetDecimal();
        }
        return new RawPrices(slots, VatBasis.IncludesVat, IncludedVatPercent);
    }
}
