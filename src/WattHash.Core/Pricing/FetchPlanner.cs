namespace WattHash.Core.Pricing;

/// <summary>When to fetch prices next. Nord Pool publishes tomorrow's prices around 13:00-14:00 Finnish time.</summary>
public static class FetchPlanner
{
    public static readonly TimeOnly DailyFetchTime = new(15, 0);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan MissingSlotMinInterval = TimeSpan.FromMinutes(5);

    public static DateTimeOffset NextFetchUtc(DateTimeOffset nowUtc, PriceSeries cache, DateTimeOffset? lastAttemptUtc, TimeSpan jitter)
    {
        var today = FinnishTime.LocalDate(nowUtc);
        var tomorrow = today.AddDays(1);

        if (!cache.CoversRestOfDay(nowUtc))
            return Retry(nowUtc, lastAttemptUtc, jitter);

        if (cache.IsDayComplete(tomorrow))
            return FinnishTime.LocalToUtc(tomorrow, DailyFetchTime) + jitter;

        var daily = FinnishTime.LocalToUtc(today, DailyFetchTime) + jitter;
        if (nowUtc < daily) return daily;
        if (lastAttemptUtc is null || lastAttemptUtc < daily) return nowUtc;
        return Retry(nowUtc, lastAttemptUtc, jitter);
    }

    private static DateTimeOffset Retry(DateTimeOffset nowUtc, DateTimeOffset? lastAttemptUtc, TimeSpan jitter)
    {
        if (lastAttemptUtc is not { } last) return nowUtc;
        var next = last + RetryInterval + jitter;
        return next > nowUtc ? next : nowUtc;
    }
}
