namespace YeonsikPresence.ControlTower.Models;

public sealed record AccountSnapshot
{
    public bool? Authenticated { get; init; }
    public bool? RequiresOpenAiAuth { get; init; }
    public string? AuthMode { get; init; }
    public string? AccountId { get; init; }
    public string? PlanType { get; init; }
    public string? Email { get; init; }
    public string? AccountType { get; init; }
    public bool? UsesCodexManagedCredentials { get; init; }

    public bool? RequiresOpenAIAuth => RequiresOpenAiAuth;
}
