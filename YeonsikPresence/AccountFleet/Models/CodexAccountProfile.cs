namespace YeonsikPresence.AccountFleet.Models;

/// <summary>
/// Persisted, non-secret identity and storage metadata for one isolated Codex
/// account profile. Credentials remain inside the Codex-managed home.
/// </summary>
public sealed record CodexAccountProfile
{
    public Guid ProfileId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public int SortOrder { get; init; }
    public string CodexHomePath { get; init; } = string.Empty;
    public string? AccountId { get; init; }
    public string? IdentityFingerprint { get; init; }
    public string? Email { get; init; }
    public string? PlanType { get; init; }
    public string? AccountType { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? LastValidatedAt { get; init; }

    public bool IsPending => string.IsNullOrWhiteSpace(IdentityFingerprint);
}
