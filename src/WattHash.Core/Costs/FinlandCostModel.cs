using WattHash.Core.Pricing;
using WattHash.Core.Settings;

namespace WattHash.Core.Costs;

/// <summary>
/// Finland: spot + VAT (only on positive spot) + electricity tax incl. VAT + transfer + margin.
/// Transfer and margin are added exactly as the user entered them (retail prices already include VAT).
/// Empty fields count as 0. Monthly fees are not part of a per-kWh price.
/// </summary>
public sealed class FinlandCostModel : ICountryCostModel
{
    private static readonly HashSet<int> WinterMonths = [11, 12, 1, 2, 3];

    public CostBreakdown Calculate(decimal spotExVat, DateTimeOffset slotStartUtc, CostSettings s)
    {
        var vat = (s.VatPercent ?? 0m) / 100m;
        return new CostBreakdown(
            SpotExVat: spotExVat,
            SpotVat: spotExVat > 0 ? spotExVat * vat : 0m,
            ElectricityTaxInclVat: (s.ElectricityTaxExVat ?? 0m) * (1m + vat),
            Transfer: Transfer(slotStartUtc, s),
            Margin: s.Margin ?? 0m);
    }

    private static decimal Transfer(DateTimeOffset slotStartUtc, CostSettings s)
    {
        var local = FinnishTime.ToLocal(slotStartUtc);
        var time = TimeOnly.FromDateTime(local.DateTime);
        return s.TransferType switch
        {
            TransferFeeType.DayNight => (Within(time, s.DayStart, s.DayEnd) ? s.TransferDay : s.TransferNight) ?? 0m,
            TransferFeeType.Seasonal =>
                (WinterMonths.Contains(local.Month) && local.DayOfWeek != DayOfWeek.Sunday && Within(time, s.SeasonalStart, s.SeasonalEnd)
                    ? s.TransferWinterWeekday
                    : s.TransferOther) ?? 0m,
            _ => s.TransferFlat ?? 0m,
        };
    }

    private static bool Within(TimeOnly t, TimeOnly start, TimeOnly end) => start <= t && t < end;
}
