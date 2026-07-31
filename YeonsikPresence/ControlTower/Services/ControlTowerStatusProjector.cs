using YeonsikPresence.ControlTower.Models;
using ControlTowerTaskStatus = YeonsikPresence.ControlTower.Models.TaskStatus;

namespace YeonsikPresence.ControlTower.Services;

public sealed record ControlTowerStatusSummary(
    int? ActiveTaskCount,
    double? RemainingPercent,
    DateTimeOffset? ResetsAtLocal);

/// <summary>
/// Produces the small, user-facing status shared by Discord and minimal mode.
/// Rate-limit values always come from the signed-in Codex CLI account's
/// canonical "codex" bucket.
/// </summary>
public static class ControlTowerStatusProjector
{
    private const string CanonicalAccountLimitId = "codex";

    public static ControlTowerStatusSummary Project(ControlTowerSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var taskCountsAvailable =
            snapshot.Diagnostics.ConnectionState == CodexConnectionState.Connected ||
            snapshot.Tasks.Any(task => task.Confidence is
                DataConfidence.Observed or
                DataConfidence.Cloud);
        int? activeTaskCount = taskCountsAvailable
            ? snapshot.Tasks.Count(task =>
                IsCurrentWorkState(task) && IsRunning(task))
            : null;

        var window = GetCliAccountWindow(snapshot.RateLimits);
        return new ControlTowerStatusSummary(
            activeTaskCount,
            window?.RemainingPercent,
            window?.ResetsAtLocal);
    }

    public static string FormatResetCountdown(
        DateTimeOffset resetsAt,
        DateTimeOffset now)
    {
        var remaining = resetsAt - now;
        if (remaining <= TimeSpan.Zero)
        {
            return "초기화 시각 지남";
        }

        var totalMinutes = Math.Max(1L, (long)Math.Ceiling(remaining.TotalMinutes));
        var days = totalMinutes / (24 * 60);
        var hours = totalMinutes % (24 * 60) / 60;
        var minutes = totalMinutes % 60;

        if (days > 0)
        {
            return $"{days}일 {hours}시간 {minutes}분 후 초기화";
        }

        if (hours > 0)
        {
            return $"{hours}시간 {minutes}분 후 초기화";
        }

        return $"{minutes}분 후 초기화";
    }

    private static bool IsCurrentWorkState(TaskSnapshot task) =>
        task.Confidence is
            DataConfidence.Live or
            DataConfidence.Observed or
            DataConfidence.Cloud;

    private static bool IsRunning(TaskSnapshot task) =>
        task.Status is
            ControlTowerTaskStatus.Running or
            ControlTowerTaskStatus.RecentlyActive;

    private static RateLimitWindow? GetCliAccountWindow(
        RateLimitCollection? rateLimits)
    {
        if (rateLimits is null)
        {
            return null;
        }

        var accountLimit = rateLimits.EffectiveLimits.FirstOrDefault(
            limit => string.Equals(
                limit.LimitId,
                CanonicalAccountLimitId,
                StringComparison.OrdinalIgnoreCase));

        if (accountLimit is null &&
            rateLimits.Fallback is { } fallback &&
            (string.IsNullOrWhiteSpace(fallback.LimitId) ||
             string.Equals(
                 fallback.LimitId,
                 CanonicalAccountLimitId,
                 StringComparison.OrdinalIgnoreCase)))
        {
            accountLimit = fallback;
        }

        return accountLimit?.Primary ?? accountLimit?.Secondary;
    }
}
