using System.Globalization;
using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.ControlTower.Services;

public sealed record DiscordPresenceContent(string Details, string State);

public static class DiscordPresenceContentFormatter
{
    private const string UnknownValue = "—";

    public static DiscordPresenceContent Format(
        ControlTowerSnapshot snapshot,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var status = ControlTowerStatusProjector.Project(snapshot);

        var details = status.ActiveTaskCount is int activeTaskCount
            ? $"진행 {activeTaskCount}"
            : $"진행 {UnknownValue}";

        var remaining = status.RemainingPercent is double remainingPercent
            ? $"{remainingPercent.ToString("0.##", CultureInfo.InvariantCulture)}% 남음"
            : UnknownValue;
        var reset = status.ResetsAtLocal is DateTimeOffset resetsAt
            ? ControlTowerStatusProjector.FormatResetCountdown(
                resetsAt,
                now ?? DateTimeOffset.Now)
            : UnknownValue;

        return new DiscordPresenceContent(
            details,
            $"한도 {remaining} · {reset}");
    }
}
