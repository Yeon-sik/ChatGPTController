namespace YeonsikPresence.ControlTower.Models;

public sealed record RateLimitWindow
{
    public double? UsedPercent { get; init; }
    public double? ReportedRemainingPercent { get; init; }
    public long? WindowDurationMins { get; init; }
    public long? ResetsAtUnixSeconds { get; init; }

    public double? RemainingPercent =>
        ReportedRemainingPercent is double remaining
            ? Math.Clamp(remaining, 0d, 100d)
            : UsedPercent is double used
                ? Math.Clamp(100d - used, 0d, 100d)
                : null;

    public long? WindowDurationMinutes => WindowDurationMins;
    public long? ResetsAt => ResetsAtUnixSeconds;
    public DateTimeOffset? ResetsAtLocal => UnixSecondsToLocal(ResetsAtUnixSeconds);

    public static DateTimeOffset? UnixSecondsToLocal(long? unixSeconds)
    {
        if (unixSeconds is not long value)
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(value).ToLocalTime();
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}

public sealed record CreditBalanceSnapshot
{
    public bool? HasCredits { get; init; }
    public bool? Unlimited { get; init; }
    public string? Balance { get; init; }
}

public sealed record IndividualRateLimitSnapshot
{
    public string? Limit { get; init; }
    public string? Used { get; init; }
    public double? RemainingPercent { get; init; }
    public long? ResetsAtUnixSeconds { get; init; }
    public DateTimeOffset? ResetsAtLocal =>
        RateLimitWindow.UnixSecondsToLocal(ResetsAtUnixSeconds);
}

/// <summary>
/// One metered rate-limit bucket, such as the "codex" bucket.
/// </summary>
public sealed record RateLimitSnapshot
{
    public string? LimitId { get; init; }
    public string? LimitName { get; init; }
    public RateLimitWindow? Primary { get; init; }
    public RateLimitWindow? Secondary { get; init; }
    public CreditBalanceSnapshot? Credits { get; init; }
    public IndividualRateLimitSnapshot? IndividualLimit { get; init; }
    public bool? SpendControlReached { get; init; }
    public string? PlanType { get; init; }
    public string? RateLimitReachedType { get; init; }
}

/// <summary>
/// The complete account/rateLimits/read result. Both the historical single
/// bucket and the newer limit-id map are preserved independently.
/// </summary>
public sealed record RateLimitCollection
{
    public RateLimitSnapshot? Fallback { get; init; }
    public IReadOnlyDictionary<string, RateLimitSnapshot>? RateLimitsByLimitId { get; init; }
    public ResetCreditCollection? ResetCredits { get; init; }

    public IReadOnlyList<RateLimitSnapshot> EffectiveLimits
    {
        get
        {
            if (RateLimitsByLimitId is { Count: > 0 })
            {
                return RateLimitsByLimitId.Values.ToArray();
            }

            return Fallback is null
                ? Array.Empty<RateLimitSnapshot>()
                : new[] { Fallback };
        }
    }
}

public sealed record ResetCreditSnapshot
{
    public string? Status { get; init; }
    public long? GrantedAtUnixSeconds { get; init; }
    public long? ExpiresAtUnixSeconds { get; init; }
    public string? Title { get; init; }

    public long? GrantedAt => GrantedAtUnixSeconds;
    public long? ExpiresAt => ExpiresAtUnixSeconds;
    public DateTimeOffset? GrantedAtLocal =>
        RateLimitWindow.UnixSecondsToLocal(GrantedAtUnixSeconds);
    public DateTimeOffset? ExpiresAtLocal =>
        RateLimitWindow.UnixSecondsToLocal(ExpiresAtUnixSeconds);
}

public sealed record ResetCreditCollection
{
    public long? AvailableCount { get; init; }
    public IReadOnlyList<ResetCreditSnapshot>? Credits { get; init; }
}
