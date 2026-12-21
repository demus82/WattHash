using WattHash.Core.Pricing;

namespace WattHash.Core.Scheduling;

public sealed record DashboardData(
    DateTimeOffset CurrentSlotUtc,
    decimal? CurrentTotal,
    bool? CurrentUnderThreshold,
    decimal? NextSlotTotal,
    DateTimeOffset NextHourStartUtc,
    decimal? NextHourAverage,
    DateTimeOffset? NextCheapWindowUtc);

/// <summary>The figures the main window shows: current price, next slot, next clock hour, next cheap window.</summary>
public static class Dashboard
{
    public static DashboardData Build(DateTimeOffset nowUtc, PriceTable t)
    {
        var current = Slot.Floor(nowUtc);
        var currentTotal = t.Total(current);
        var nextHour = NextClockHourUtc(nowUtc);
        var hourTotals = Enumerable.Range(0, 4).Select(i => t.Total(nextHour + i * Slot.Length)).ToList();

        return new DashboardData(
            CurrentSlotUtc: current,
            CurrentTotal: currentTotal,
            CurrentUnderThreshold: currentTotal is { } c ? c <= t.Threshold : null,
            NextSlotTotal: t.Total(current + Slot.Length),
            NextHourStartUtc: nextHour,
            NextHourAverage: hourTotals.All(v => v.HasValue) ? hourTotals.Average(v => v!.Value) : null,
            NextCheapWindowUtc: RunRule.NextStart(nowUtc, t));
    }

    /// <summary>Start of the next full Finnish clock hour (14:20 → 15:00), in UTC.</summary>
    private static DateTimeOffset NextClockHourUtc(DateTimeOffset nowUtc)
    {
        var local = FinnishTime.ToLocal(nowUtc);
        var hourStart = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, 0, 0, local.Offset);
        return hourStart.AddHours(1).ToUniversalTime();
    }
}
