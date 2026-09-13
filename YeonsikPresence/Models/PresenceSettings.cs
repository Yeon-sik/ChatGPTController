namespace YeonsikPresence.Models;

public sealed class PresenceSettings
{
    public string DiscordApplicationId { get; set; } = string.Empty;
    public string Details { get; set; } = "Playing with ChatGPT";
    public string State { get; set; } = "Building the next system";
    public string LargeImageKey { get; set; } = "chatgpt";
    public string LargeImageText { get; set; } = "Human & AI work session";
    public string SmallImageKey { get; set; } = "yeonsik";
    public string SmallImageText { get; set; } = "YEONSIK";
    public bool UseElapsedTimer { get; set; } = true;
    public string Button1Label { get; set; } = string.Empty;
    public string Button1Url { get; set; } = string.Empty;
    public string Button2Label { get; set; } = string.Empty;
    public string Button2Url { get; set; } = string.Empty;
    public bool StartWithWindows { get; set; }
    public ThemeMode ThemeMode { get; set; } = ThemeMode.Light;

    public PresenceSettings Clone() => (PresenceSettings)MemberwiseClone();
}
