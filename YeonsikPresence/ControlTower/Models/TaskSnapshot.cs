namespace YeonsikPresence.ControlTower.Models;

public enum TaskSource
{
    Local,
    Cloud
}

public enum TaskStatus
{
    Running,
    RecentlyActive,
    InputRequired,
    ApprovalRequired,
    Idle,
    Failed,
    Completed,
    Unknown
}

public enum DataConfidence
{
    Live,
    Observed,
    Persisted,
    Cloud,
    Unknown
}

/// <summary>
/// A read-only projection of either a local Codex thread or a Codex Cloud task.
/// Missing upstream values remain <see langword="null"/>.
/// </summary>
public sealed record TaskSnapshot
{
    public TaskSource Source { get; init; }
    public string? Id { get; init; }
    public string? Url { get; init; }
    public string? Name { get; init; }
    public string? Cwd { get; init; }
    public string? Project { get; init; }
    public string? ThreadPath { get; init; }
    public TaskStatus Status { get; init; } = TaskStatus.Unknown;
    public string? RawStatus { get; init; }
    public DataConfidence Confidence { get; init; } = DataConfidence.Unknown;
    public GoalSnapshot? Goal { get; init; }

    /// <summary>
    /// Completion percentage in the inclusive range 0 through 100, when known.
    /// </summary>
    public double? PlanProgressPercent { get; init; }

    public long? UsedTokens { get; init; }
    public long? TokenBudget { get; init; }
    public long? ElapsedSeconds { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public bool? InputRequired { get; init; }
    public bool? ApprovalRequired { get; init; }
    public string? ErrorSummary { get; init; }

    // Cloud-only metadata. These stay null for local threads.
    public string? Summary { get; init; }
    public string? EnvironmentId { get; init; }
    public string? EnvironmentLabel { get; init; }
    public bool? IsReview { get; init; }
    public long? AttemptTotal { get; init; }

    public bool IsLocal => Source == TaskSource.Local;
    public bool IsCloud => Source == TaskSource.Cloud;
    public bool? NeedsInput => InputRequired;
    public bool? NeedsApproval => ApprovalRequired;
    public string? GoalObjective => Goal?.Objective;
    public double? PlanProgress => PlanProgressPercent;
}
