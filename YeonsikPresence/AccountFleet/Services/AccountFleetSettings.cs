namespace YeonsikPresence.AccountFleet.Services;

/// <summary>
/// Central defaults for bounded Account Fleet operations. Callers can inject
/// different values through the coordinator constructor without changing the
/// domain flow or persisting operational secrets.
/// </summary>
public static class AccountFleetSettings
{
    public const int DefaultProfilePollTimeoutSeconds = 20;
    public const int DefaultProfilePollShutdownTimeoutSeconds = 5;
    public const int DefaultResetCreditFallbackCacheSeconds = 5 * 60;

    public static TimeSpan DefaultProfilePollTimeout =>
        TimeSpan.FromSeconds(DefaultProfilePollTimeoutSeconds);

    public static TimeSpan DefaultProfilePollShutdownTimeout =>
        TimeSpan.FromSeconds(DefaultProfilePollShutdownTimeoutSeconds);

    public static TimeSpan DefaultResetCreditFallbackCacheTtl =>
        TimeSpan.FromSeconds(DefaultResetCreditFallbackCacheSeconds);

    public static TimeSpan ResolvePositiveTimeout(
        TimeSpan? configured,
        TimeSpan defaultValue,
        string parameterName)
    {
        var value = configured ?? defaultValue;
        if (value <= TimeSpan.Zero || value == Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                "Account Fleet timeout must be finite and greater than zero.");
        }

        return value;
    }
}
