namespace WattHash.Core.Pricing;

public sealed record CrossCheckResult(int ComparedSlots, decimal MaxDifference, DateTimeOffset? WorstSlotUtc)
{
    /// <summary>c/kWh. VAT counted twice shows up as ~25 % of the price, far above this.</summary>
    public const decimal Tolerance = 0.05m;

    public bool Agrees => ComparedSlots > 0 && MaxDifference <= Tolerance;
}

public static class PriceCrossCheck
{
    /// <summary>Compares two ex-VAT series over the slots both contain.</summary>
    public static CrossCheckResult Compare(IReadOnlyDictionary<DateTimeOffset, decimal> a, IReadOnlyDictionary<DateTimeOffset, decimal> b)
    {
        var compared = 0;
        var max = 0m;
        DateTimeOffset? worst = null;
        foreach (var (slot, value) in a.OrderBy(kv => kv.Key))
        {
            if (!b.TryGetValue(slot, out var other)) continue;
            compared++;
            var diff = Math.Abs(value - other);
            if (worst is null || diff > max)
            {
                max = diff;
                worst = slot;
            }
        }
        return new CrossCheckResult(compared, max, worst);
    }
}
