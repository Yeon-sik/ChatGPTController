using System.Text.Json;
namespace YeonsikPresence.ControlTower.Services;

// This is the only controller data the desktop RPC client needs. No arbitrary text or links.
public record ExperimentPresence(DateTimeOffset At, bool Stopped, int Waiting, bool Ceo, bool Gpt, bool Claude, bool Gemini)
{
    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "YeonsikPresence", "experiment-presence.json");

    public static DiscordPresenceContent? ReadFresh()
    {
        try
        {
            if (!File.Exists(FilePath) || new FileInfo(FilePath).Length > 1024) return null;
            return JsonSerializer.Deserialize<ExperimentPresence>(File.ReadAllText(FilePath))?.Format(DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public DiscordPresenceContent? Format(DateTimeOffset now)
    {
        if ((now - At).TotalSeconds is < 0 or > 30 || Waiting < 0) return null;
        var count = new[] { Ceo, Gpt, Claude, Gemini }.Count(x => x);
        static string Flag(bool busy) => busy ? "실행" : "대기";
        return new(Stopped ? "실험 비상 정지" : $"실험 진행 {count} · 대기 {Waiting}",
            $"CEO {Flag(Ceo)} · GPT {Flag(Gpt)} · Claude {Flag(Claude)} · Gemini {Flag(Gemini)}");
    }
}
