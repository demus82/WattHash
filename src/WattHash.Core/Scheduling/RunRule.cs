using WattHash.Core.Pricing;

namespace WattHash.Core.Scheduling;

/// <summary>
/// Start only when every slot touching the next minimum cheap run (default an hour) is at or under the threshold;
/// stop as soon as the current slot is over it or has no price.
/// </summary>
public static class RunRule
{
    /// <summary>Every slot that overlaps [now, now + run): four for an hour on a boundary, five mid-slot.</summary>
    public static IReadOnlyList<DateTimeOffset> SlotsCovering(DateTimeOffset nowUtc, TimeSpan run)
    {
        var slots = new List<DateTimeOffset>();
        var last = Slot.Floor(nowUtc + run - TimeSpan.FromTicks(1));
        for (var s = Slot.Floor(nowUtc); s <= last; s += Slot.Length) slots.Add(s);
        return slots;
    }

    public static bool CanStart(DateTimeOffset nowUtc, PriceTable t) =>
        SlotsCovering(nowUtc, t.MinCheapRun).All(s => t.Total(s) is { } total && total <= t.Threshold);

    public static bool ShouldStop(DateTimeOffset nowUtc, PriceTable t) =>
        t.Total(Slot.Floor(nowUtc)) is not { } total || total > t.Threshold;

    /// <summary>Now if mining may start now; otherwise the first later slot boundary where it may; null if none in the known prices.</summary>
    public static DateTimeOffset? NextStart(DateTimeOffset nowUtc, PriceTable t)
    {
        if (CanStart(nowUtc, t)) return nowUtc;
        if (t.LastSlotUtc is not { } lastSlot) return null;
        for (var b = Slot.NextBoundary(nowUtc); b <= lastSlot; b += Slot.Length)
        {
            if (CanStart(b, t)) return b;
        }
        return null;
    }
}
