namespace WattHash.Core.Pricing;

/// <summary>A 15-minute market time unit, keyed by its UTC start.</summary>
public static class Slot
{
    public static readonly TimeSpan Length = TimeSpan.FromMinutes(15);

    /// <summary>Start of the slot containing <paramref name="utc"/>, with Offset == 0.</summary>
    public static DateTimeOffset Floor(DateTimeOffset utc)
    {
        var ticks = utc.UtcTicks;
        return new DateTimeOffset(ticks - ticks % Length.Ticks, TimeSpan.Zero);
    }

    public static bool IsBoundary(DateTimeOffset utc) => utc.UtcTicks % Length.Ticks == 0;

    /// <summary>The first slot boundary strictly after <paramref name="utc"/>.</summary>
    public static DateTimeOffset NextBoundary(DateTimeOffset utc) => Floor(utc) + Length;
}
