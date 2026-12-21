namespace WattHash.Core.Pricing;

public static class PriceValidator
{
    /// <summary>Not empty, every key on a 15-minute boundary, and no gaps between the first and last slot.</summary>
    public static bool IsValid(IReadOnlyDictionary<DateTimeOffset, decimal> slots)
    {
        if (slots.Count == 0) return false;
        DateTimeOffset? previous = null;
        foreach (var key in slots.Keys.OrderBy(k => k))
        {
            if (!Slot.IsBoundary(key)) return false;
            if (previous is { } p && key - p != Slot.Length) return false;
            previous = key;
        }
        return true;
    }
}
