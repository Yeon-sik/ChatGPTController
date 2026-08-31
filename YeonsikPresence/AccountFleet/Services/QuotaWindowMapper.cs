using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.AccountFleet.Services;

/// <summary>
/// Maps server-provided durations to product windows. The position/name of a
/// field such as primary or secondary is intentionally not an identity rule.
/// </summary>
public static class QuotaWindowMapper
{
    public const long FiveHourWindowMinutes = 5 * 60;
    public const long WeeklyWindowMinutes = 7 * 24 * 60;

    public static QuotaWindowSnapshot? Find(
        RateLimitCollection? rateLimits,
        QuotaWindowKind kind,
        QuotaWindowSnapshot? previous = null)
    {
        if (rateLimits is null)
        {
            return null;
        }

        foreach (var candidate in EnumerateCandidates(rateLimits))
        {
            if (GetKind(candidate.Window) != kind)
            {
                continue;
            }

            return CreateSnapshot(
                candidate.LimitId,
                candidate.Window,
                kind,
                previous);
        }

        return null;
    }

    public static IReadOnlyList<QuotaWindowSnapshot> FindOtherWindows(
        RateLimitCollection? rateLimits)
    {
        if (rateLimits is null)
        {
            return Array.Empty<QuotaWindowSnapshot>();
        }

        return EnumerateCandidates(rateLimits)
            .Select(candidate =>
            {
                var kind = GetKind(candidate.Window);
                return CreateSnapshot(
                    candidate.LimitId,
                    candidate.Window,
                    kind,
                    previous: null);
            })
            .Where(snapshot => snapshot.Kind == QuotaWindowKind.Other)
            .ToArray();
    }

    private static QuotaWindowSnapshot CreateSnapshot(
        string? limitId,
        RateLimitWindow window,
        QuotaWindowKind kind,
        QuotaWindowSnapshot? previous)
    {
        var resetAt = window.ResetsAtLocal;
        var resetTimingState = QuotaResetTimingState.Unknown;
        string? resetTimingNote = null;

        if (resetAt is not null)
        {
            resetTimingState = QuotaResetTimingState.Exact;
            var previousResetAt = previous?.ObservedResetsAt ?? previous?.ResetsAt;
            if (window.UsedPercent == 0 &&
                previous?.UsedPercent == 0 &&
                (previous?.ResetTimingState ==
                    QuotaResetTimingState.NotStartedUnknown ||
                 previousResetAt is { } &&
                 Math.Abs((resetAt.Value - previousResetAt.Value).TotalSeconds) > 30))
            {
                // An unused bucket whose reset timestamp moves on every read
                // has no trustworthy countdown target. Preserve its semantic
                // state instead of displaying a fabricated schedule.
                resetAt = null;
                resetTimingState = QuotaResetTimingState.NotStartedUnknown;
                resetTimingNote = "미개시 / 초기화 시각 미확정";
            }
        }

        return new QuotaWindowSnapshot
        {
            Kind = kind,
            SourceLimitId = limitId,
            WindowDurationMins = window.WindowDurationMins,
            UsedPercent = window.UsedPercent,
            RemainingPercent = window.RemainingPercent,
            ResetsAt = resetAt,
            ObservedResetsAt = window.ResetsAtLocal,
            ResetTimingState = resetTimingState,
            ResetTimingNote = resetTimingNote
        };
    }

    private static QuotaWindowKind GetKind(RateLimitWindow window) =>
        window.WindowDurationMins switch
        {
            FiveHourWindowMinutes => QuotaWindowKind.FiveHour,
            WeeklyWindowMinutes => QuotaWindowKind.Weekly,
            _ => QuotaWindowKind.Other
        };

    private static IEnumerable<(string? LimitId, RateLimitWindow Window)> EnumerateCandidates(
        RateLimitCollection rateLimits)
    {
        var effectiveLimits = rateLimits.EffectiveLimits;
        var canonical = effectiveLimits.FirstOrDefault(limit =>
            string.Equals(limit.LimitId, "codex", StringComparison.OrdinalIgnoreCase));
        var limits = canonical is not null
            ? new[] { canonical }
            : effectiveLimits.Count == 1
                ? effectiveLimits.ToArray()
                : Array.Empty<RateLimitSnapshot>();

        foreach (var limit in limits)
        {
            // These are merely all server-provided windows. Classification is
            // performed exclusively by windowDurationMins above.
            if (limit.Primary is { } primary)
            {
                yield return (limit.LimitId, primary);
            }

            if (limit.Secondary is { } secondary)
            {
                yield return (limit.LimitId, secondary);
            }
        }
    }
}
