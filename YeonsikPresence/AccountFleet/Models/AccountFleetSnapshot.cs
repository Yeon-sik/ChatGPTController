using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.AccountFleet.Models;

public enum AccountFleetStatus
{
    PendingLogin,
    Connecting,
    Connected,
    AuthenticationRequired,
    QueryFailed,
    CleanupPending,
    IdentityConflict,
    IdentityUnavailable,
    CliMissing
}

public enum QuotaWindowKind
{
    FiveHour,
    Weekly,
    Other
}

public enum QuotaResetTimingState
{
    Exact,
    NotStartedUnknown,
    Unknown
}

public enum ResetCreditDataSource
{
    Unavailable,
    OfficialAppServer,
    OfficialAppServerWithBestEffortDetails,
    BestEffortBackend
}

public sealed record QuotaWindowSnapshot
{
    public QuotaWindowKind Kind { get; init; }
    public string? SourceLimitId { get; init; }
    public long? WindowDurationMins { get; init; }
    public double? UsedPercent { get; init; }
    public double? RemainingPercent { get; init; }
    public DateTimeOffset? ResetsAt { get; init; }
    /// <summary>
    /// Raw server value retained only in the in-memory projection so repeated
    /// moving timestamps remain marked as unreliable.
    /// </summary>
    public DateTimeOffset? ObservedResetsAt { get; init; }
    public QuotaResetTimingState ResetTimingState { get; init; } =
        QuotaResetTimingState.Unknown;
    public string? ResetTimingNote { get; init; }
}

public sealed record QuotaAccountSnapshot
{
    public CodexAccountProfile Profile { get; init; } = new();
    public AccountSnapshot? Account { get; init; }
    public QuotaWindowSnapshot? FiveHour { get; init; }
    public QuotaWindowSnapshot? Weekly { get; init; }
    public ResetCreditCollection? ResetCredits { get; init; }
    public ResetCreditDataSource ResetCreditSource { get; init; } =
        ResetCreditDataSource.Unavailable;
    public AccountFleetStatus Status { get; init; } =
        AccountFleetStatus.PendingLogin;
    public string? StatusDetail { get; init; }
    public DateTimeOffset? LastSuccessfulQueryAt { get; init; }
    public bool IsStale { get; init; }
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.Now;
}

public sealed record AccountFleetDiagnostics
{
    public bool? CodexCliAvailable { get; init; }
    public string? ExecutableResult { get; init; }
    public int MaxConcurrentQueries { get; init; }
    public TimeSpan ProfilePollTimeout { get; init; }
    public int ActiveQueries { get; init; }
    public DateTimeOffset? LastPollAt { get; init; }
    public string? LastError { get; init; }
}

public sealed record AccountFleetSnapshot
{
    public static AccountFleetSnapshot Empty { get; } = new();

    public IReadOnlyList<QuotaAccountSnapshot> Accounts { get; init; } =
        Array.Empty<QuotaAccountSnapshot>();
    public bool DefaultCodexHomeAvailable { get; init; }
    public AccountFleetDiagnostics Diagnostics { get; init; } = new();
    public string? Notice { get; init; }
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.Now;
}

public sealed record AccountQuotaReadResult
{
    public AccountSnapshot? Account { get; init; }
    public RateLimitCollection? RateLimits { get; init; }
    public string? AccountError { get; init; }
    public string? RateLimitError { get; init; }
    public string? TransportError { get; init; }
    public bool AuthenticationFailure { get; init; }
}

public sealed record AccountBindingResult
{
    public AccountBindingStatus Status { get; init; }
    public CodexAccountProfile? Profile { get; init; }
    public CodexAccountProfile? ExistingProfile { get; init; }
}

public enum AccountBindingStatus
{
    Bound,
    Duplicate,
    IdentityChanged,
    NoStableIdentity,
    NotFound
}
