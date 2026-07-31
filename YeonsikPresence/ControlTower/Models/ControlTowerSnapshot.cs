namespace YeonsikPresence.ControlTower.Models;

public enum CodexConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    CliMissing,
    AuthenticationRequired,
    StartFailed,
    ProtocolError,
    Offline
}

public sealed record ControlTowerDiagnostics
{
    public CodexConnectionState ConnectionState { get; init; } =
        CodexConnectionState.Disconnected;
    public DateTimeOffset? LastSuccessfulSync { get; init; }
    public string? ExecutableResult { get; init; }
    public string ConnectionMethod { get; init; } = "stdio JSON-RPC";
    public string? CloudCliStatus { get; init; }
    public bool? CloudCliAvailable { get; init; }
    public bool? UsageApiAvailable { get; init; }
    public string? ResetCreditDetailsStatus { get; init; }
    public int? LoadedThreadCount { get; init; }
    public string? AuthenticationError { get; init; }
    public string? JsonRpcError { get; init; }
    public string? LastStderrSummary { get; init; }
}

public sealed record ControlTowerSnapshot
{
    public static ControlTowerSnapshot Empty { get; } = new();

    public IReadOnlyList<TaskSnapshot> Tasks { get; init; } =
        Array.Empty<TaskSnapshot>();
    public AccountSnapshot? Account { get; init; }
    public UsageSnapshot? Usage { get; init; }
    public RateLimitCollection? RateLimits { get; init; }
    public ControlTowerDiagnostics Diagnostics { get; init; } = new();
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.Now;
}
