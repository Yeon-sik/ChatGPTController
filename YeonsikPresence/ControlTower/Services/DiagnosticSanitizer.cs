using System.Text.RegularExpressions;

namespace YeonsikPresence.ControlTower.Services;

public static partial class DiagnosticSanitizer
{
    private const int MaxSummaryLength = 240;

    public static string? Summarize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var lastLine = text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault();
        if (string.IsNullOrWhiteSpace(lastLine))
            return null;

        var sanitized = BearerRegex().Replace(lastLine, "Bearer [redacted]");
        sanitized = ApiKeyRegex().Replace(sanitized, "[redacted-key]");
        sanitized = JwtRegex().Replace(sanitized, "[redacted-token]");
        return sanitized.Length <= MaxSummaryLength
            ? sanitized
            : sanitized[..MaxSummaryLength] + "…";
    }

    [GeneratedRegex(@"(?i)\bBearer\s+\S+")]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_-]{12,}\b")]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\b")]
    private static partial Regex JwtRegex();
}
