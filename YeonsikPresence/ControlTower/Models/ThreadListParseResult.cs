namespace YeonsikPresence.ControlTower.Models;

public sealed record ThreadListParseResult
{
    public IReadOnlyList<TaskSnapshot> Snapshots { get; init; } = Array.Empty<TaskSnapshot>();
    public string? NextCursor { get; init; }
    public string? BackwardsCursor { get; init; }

    public IReadOnlyList<TaskSnapshot> Tasks => Snapshots;
}
