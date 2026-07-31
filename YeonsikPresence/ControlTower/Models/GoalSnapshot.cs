namespace YeonsikPresence.ControlTower.Models;

public enum GoalStatus
{
    Active,
    Paused,
    Complete,
    BudgetLimited,
    Blocked,
    UsageLimited,
    Unknown
}

public sealed record GoalSnapshot
{
    public string? ThreadId { get; init; }
    public string? Objective { get; init; }
    public GoalStatus Status { get; init; } = GoalStatus.Unknown;
    public string? RawStatus { get; init; }
    public long? TokenBudget { get; init; }
    public long? TokensUsed { get; init; }
    public long? TimeUsedSeconds { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }

    public long? RemainingTokens =>
        TokenBudget is long budget && TokensUsed is long used
            ? Math.Max(0, budget - used)
            : null;

    public double? ProgressPercent =>
        TokenBudget is > 0 && TokensUsed is long used
            ? Math.Clamp(used * 100d / TokenBudget.Value, 0d, 100d)
            : null;
}
