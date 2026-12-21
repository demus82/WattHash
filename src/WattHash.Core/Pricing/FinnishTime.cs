namespace WattHash.Core.Pricing;

/// <summary>Finnish local time (EET/EEST). Everything else in WattHash is UTC.</summary>
public static class FinnishTime
{
    public static TimeZoneInfo Zone { get; } = TimeZoneInfo.FindSystemTimeZoneById("FLE Standard Time");

    public static DateTimeOffset ToLocal(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, Zone);

    public static DateOnly LocalDate(DateTimeOffset utc) => DateOnly.FromDateTime(ToLocal(utc).DateTime);

    /// <summary>Valid local times only: a time skipped by the spring DST change throws.</summary>
    public static DateTimeOffset LocalToUtc(DateOnly date, TimeOnly time)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, Zone), TimeSpan.Zero);
    }

    /// <summary>Local midnight as UTC. Finnish DST changes happen at 03:00/04:00, so midnight always exists.</summary>
    public static DateTimeOffset DayStartUtc(DateOnly date) => LocalToUtc(date, TimeOnly.MinValue);

    /// <summary>96 on a normal day, 92 when clocks spring forward, 100 when they fall back.</summary>
    public static int SlotsInDay(DateOnly date) =>
        (int)((DayStartUtc(date.AddDays(1)) - DayStartUtc(date)).Ticks / Slot.Length.Ticks);
}
