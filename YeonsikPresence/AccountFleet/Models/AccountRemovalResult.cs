namespace YeonsikPresence.AccountFleet.Models;

public enum AccountRemovalStatus
{
    Removed,
    NotFound,
    CleanupPending,
    RegistryUpdateFailed
}

/// <summary>
/// Explicit result for profile removal. A profile is reported as removed only
/// after the requested owned CODEX_HOME cleanup and registry commit succeed.
/// </summary>
public sealed record AccountRemovalResult
{
    public AccountRemovalStatus Status { get; init; }
    public CodexAccountProfile? Profile { get; init; }
    public string? Detail { get; init; }
    public bool HomeDeletionConfirmed { get; init; }

    public bool Succeeded => Status == AccountRemovalStatus.Removed;
}
