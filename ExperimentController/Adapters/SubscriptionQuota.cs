using System.Text.Json;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.AccountFleet.Services;
using YeonsikPresence.ControlTower.Services;

namespace ExperimentController.Adapters;

internal interface IQuotaSource
{
    Task<Usage?> ReadAsync(CancellationToken ct);
}

internal static class QuotaPath
{
    public static string? Local(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)
            || path.StartsWith('\\') || path.StartsWith('/')) return null;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return null; }
    }
}

internal sealed class CodexQuota(string home, string plan) : IQuotaSource
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CodexAccountProfile profile = new() { CodexHomePath = home, ProfileId = Guid.NewGuid() };
    private QuotaWindowSnapshot? fiveHour, weekly;

    public async Task<Usage?> ReadAsync(CancellationToken ct)
    {
        if (!Directory.Exists(home) || !await gate.WaitAsync(0, ct)) return null;
        try
        {
            if (!CodexCliLocator.TryLocate(out var command, out _) || command is null) return null;
            var reader = AccountQuotaAppServerClient.CreateDefault(command);
            var result = await reader.ReadAsync(profile, ct);
            ct.ThrowIfCancellationRequested();
            return Project(result, DateTimeOffset.UtcNow);
        }
        finally { gate.Release(); }
    }

    internal Usage? Project(AccountQuotaReadResult result, DateTimeOffset now)
    {
        if (result.AuthenticationFailure || result.Account?.Authenticated != true ||
            !string.Equals(result.Account.PlanType, plan, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(result.Account.AccountType, "chatgpt", StringComparison.OrdinalIgnoreCase))
            return null;

        fiveHour = QuotaWindowMapper.Find(result.RateLimits, QuotaWindowKind.FiveHour, fiveHour);
        weekly = QuotaWindowMapper.Find(result.RateLimits, QuotaWindowKind.Weekly, weekly);
        foreach (var window in new[] { fiveHour, weekly })
        {
            if (window is null || window.ResetsAt <= now ||
                window.SourceLimitId is { Length: > 0 } id && !id.Equals("codex", StringComparison.OrdinalIgnoreCase))
                continue;
            var used = window.UsedPercent is >= 0 and <= 100 ? window.UsedPercent : null;
            if (used is null && window.ResetsAt is null) continue;
            return new Usage(used, window.ResetsAt, "Codex App Server",
                window.Kind == QuotaWindowKind.FiveHour ? "5h" : "7d") { CapturedAt = now };
        }
        return null;
    }
}

/// <summary>Read only the small, filtered statusLine file format shared with the desktop app.</summary>
internal sealed class ClaudeQuota(string path) : IQuotaSource
{
    public async Task<Usage?> ReadAsync(CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
        if (file.Length is < 2 or > 16384) return null;
        var bytes = new byte[file.Length];
        await file.ReadExactlyAsync(bytes, ct);
        using var body = JsonDocument.Parse(bytes);
        return Project(body.RootElement, DateTimeOffset.UtcNow);
    }

    internal static Usage? Project(JsonElement root, DateTimeOffset now)
    {
        var captured = Unix(root.Field("captured_at"));
        if (captured is null || captured > now || captured < now.AddMinutes(-30)) return null;
        var limits = root.Field("rate_limits");
        foreach (var (name, label) in new[] { ("five_hour", "5h"), ("seven_day", "7d") })
        {
            var window = limits.Field(name);
            var reset = Unix(window.Field("resets_at"));
            if (reset <= now) continue;
            var used = window.Field("used_percentage");
            double? percent = used.ValueKind == JsonValueKind.Number && used.TryGetDouble(out var value)
                && value is >= 0 and <= 100 ? value : null;
            if (percent is null && reset is null) continue;
            return new Usage(percent, reset, "Claude Code statusLine", label) { CapturedAt = captured };
        }
        return null;
    }

    private static DateTimeOffset? Unix(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var seconds) &&
        seconds is > 0 and <= 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
}
