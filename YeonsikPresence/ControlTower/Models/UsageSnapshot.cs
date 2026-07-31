namespace YeonsikPresence.ControlTower.Models;

public sealed record DailyUsageBucket
{
    public DateOnly? StartDate { get; init; }
    public string? RawStartDate { get; init; }
    public long? Tokens { get; init; }
}

public sealed record UsageSnapshot
{
    public long? LifetimeTokens { get; init; }
    public long? PeakDailyTokens { get; init; }
    public long? LongestRunningTurnSec { get; init; }
    public long? CurrentStreakDays { get; init; }
    public long? LongestStreakDays { get; init; }
    public IReadOnlyList<DailyUsageBucket>? DailyUsageBuckets { get; init; }

    public long? GetTodayTokens(DateOnly today) =>
        SumTokens(DailyUsageBuckets, today, today);

    public long? GetLastSevenDaysTokens(DateOnly today)
    {
        try
        {
            return SumTokens(DailyUsageBuckets, today.AddDays(-6), today);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public long? CalculateTodayTokens(DateOnly today) => GetTodayTokens(today);

    public long? CalculateLastSevenDaysTokens(DateOnly today) =>
        GetLastSevenDaysTokens(today);

    /// <summary>
    /// Sums only the supplied daily buckets in the inclusive date range.
    /// A missing collection, date, token value, invalid range, or overflow returns null.
    /// An available collection with no bucket in the range returns zero.
    /// </summary>
    public static long? SumTokens(
        IEnumerable<DailyUsageBucket>? buckets,
        DateOnly fromInclusive,
        DateOnly toInclusive)
    {
        if (buckets is null || toInclusive < fromInclusive)
        {
            return null;
        }

        long total = 0;
        foreach (var bucket in buckets)
        {
            if (bucket.StartDate is not DateOnly date)
            {
                return null;
            }

            if (date < fromInclusive || date > toInclusive)
            {
                continue;
            }

            if (bucket.Tokens is not long tokens)
            {
                return null;
            }

            try
            {
                total = checked(total + tokens);
            }
            catch (OverflowException)
            {
                return null;
            }
        }

        return total;
    }
}
