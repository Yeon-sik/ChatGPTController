namespace YeonsikPresence.Services;

public static class PresenceStatusText
{
    public static string ToDisplay(PresenceStatus status) => status switch
    {
        PresenceStatus.DiscordNotDetected => "Discord not detected",
        PresenceStatus.ConnectionFailed => "Connection failed",
        PresenceStatus.InvalidSettings => "Invalid settings",
        PresenceStatus.PresenceActive => "Presence active",
        PresenceStatus.PresenceStopped => "Presence stopped",
        _ => string.Concat(status.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? " " + c : c.ToString()))
    };
}
