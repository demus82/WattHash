using WattHash.Core.Costs;
using WattHash.Core.Pricing;
using WattHash.Core.Settings;

namespace WattHash.Core.Scheduling;

/// <summary>Total prices per slot: spot from the series, everything else from the cost model and settings.</summary>
public sealed class PriceTable(PriceSeries series, ICountryCostModel model, CostSettings settings)
{
    public decimal Threshold => settings.Threshold ?? 0m;
    public bool ThresholdSet => settings.Threshold.HasValue;
    public TimeSpan MinCheapRun => TimeSpan.FromMinutes(CostSettings.NormalizeMinCheapRunMinutes(settings.MinCheapRunMinutes));
    public DateTimeOffset? LastSlotUtc => series.LastSlotUtc;

    public CostBreakdown? Breakdown(DateTimeOffset slotStartUtc) =>
        series.TryGetSpot(slotStartUtc, out var spot) ? model.Calculate(spot, slotStartUtc, settings) : null;

    public decimal? Total(DateTimeOffset slotStartUtc) => Breakdown(slotStartUtc)?.Total;
}
