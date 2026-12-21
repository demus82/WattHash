namespace WattHash.Core.Pricing;

public static class PriceNormalizer
{
    /// <summary>
    /// Converts provider prices to c/kWh excluding VAT. Values at or below zero carry no VAT
    /// (verified for porssisahko.net on 2026-12-18, spec §8.1 check 5), so they pass through unchanged.
    /// </summary>
    public static IReadOnlyDictionary<DateTimeOffset, decimal> ToExVat(RawPrices raw)
    {
        if (raw.Basis == VatBasis.ExcludesVat)
            return new Dictionary<DateTimeOffset, decimal>(raw.CentsPerKwh);

        var divisor = 1m + raw.IncludedVatPercent / 100m;
        return raw.CentsPerKwh.ToDictionary(kv => kv.Key, kv => kv.Value > 0 ? kv.Value / divisor : kv.Value);
    }
}
