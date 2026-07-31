using System.Text.Json;
using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.ControlTower.Services;

public sealed class CodexCloudClient : IWorkSource
{
    private readonly CodexCliCommand _command;
    private readonly ICodexCommandRunner _runner;
    private readonly SemaphoreSlim _supportGate = new(1, 1);
    private bool _supportChecked;

    public CodexCloudClient(
        CodexCliCommand command,
        ICodexCommandRunner? runner = null)
    {
        _command = command;
        _runner = runner ?? new CodexCommandRunner();
    }

    public bool? IsAvailable { get; private set; }
    public string Status { get; private set; } = "확인 전";
    public string? LastError { get; private set; }

    public static bool TryCreateDefault(
        out CodexCloudClient? client,
        out string diagnostic)
    {
        if (!CodexCliLocator.TryLocate(out var command, out diagnostic) || command is null)
        {
            client = null;
            return false;
        }

        client = new CodexCloudClient(command);
        return true;
    }

    public async Task<IReadOnlyList<TaskSnapshot>> GetTasksAsync(
        CancellationToken cancellationToken = default)
    {
        if (!await EnsureSupportedAsync(cancellationToken).ConfigureAwait(false))
            return Array.Empty<TaskSnapshot>();

        var tasks = new List<TaskSnapshot>();
        var seenCursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;

        do
        {
            var arguments = new List<string>
            {
                "cloud",
                "list",
                "--limit",
                "20",
                "--json"
            };
            if (cursor is not null)
            {
                arguments.Add("--cursor");
                arguments.Add(cursor);
            }

            var result = await _runner.RunAsync(
                _command,
                arguments,
                TimeSpan.FromSeconds(20),
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                LastError = DiagnosticSanitizer.Summarize(result.StandardError) ??
                            $"Cloud CLI 종료 코드 {result.ExitCode}";
                Status = ClassifyFailure(LastError);
                return tasks;
            }

            if (!CodexCloudParser.TryParse(
                    result.StandardOutput,
                    out var page,
                    out var parseError) ||
                page is null)
            {
                LastError = DiagnosticSanitizer.Summarize(parseError);
                Status = "Cloud JSON 해석 실패";
                return tasks;
            }

            tasks.AddRange(page);
            cursor = ReadCursor(result.StandardOutput);
            if (cursor is not null && !seenCursors.Add(cursor))
            {
                LastError = "Cloud CLI가 같은 cursor를 반복했습니다.";
                Status = "Cloud 페이지네이션 오류";
                return tasks;
            }
        }
        while (cursor is not null);

        LastError = null;
        Status = $"지원됨 · {tasks.Count}개";
        return tasks;
    }

    private async Task<bool> EnsureSupportedAsync(CancellationToken cancellationToken)
    {
        if (_supportChecked)
            return IsAvailable == true;

        await _supportGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_supportChecked)
                return IsAvailable == true;

            try
            {
                var result = await _runner.RunAsync(
                    _command,
                    ["cloud", "list", "--help"],
                    TimeSpan.FromSeconds(10),
                    cancellationToken).ConfigureAwait(false);
                IsAvailable = result.ExitCode == 0 &&
                              result.StandardOutput.Contains(
                                  "--json",
                                  StringComparison.Ordinal);
                Status = IsAvailable == true
                    ? "지원됨"
                    : "현재 CLI에서 미지원";
                LastError = IsAvailable == true
                    ? null
                    : DiagnosticSanitizer.Summarize(result.StandardError);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                IsAvailable = false;
                Status = "Cloud CLI 확인 실패";
                LastError = DiagnosticSanitizer.Summarize(ex.Message);
            }

            _supportChecked = true;
            return IsAvailable == true;
        }
        finally
        {
            _supportGate.Release();
        }
    }

    private static string? ReadCursor(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("cursor", out var cursor) ||
                cursor.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                return null;
            return cursor.ValueKind == JsonValueKind.String
                ? cursor.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ClassifyFailure(string? message)
    {
        if (message?.Contains("auth", StringComparison.OrdinalIgnoreCase) == true ||
            message?.Contains("login", StringComparison.OrdinalIgnoreCase) == true ||
            message?.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) == true)
            return "Cloud 인증 필요";
        if (message?.Contains("network", StringComparison.OrdinalIgnoreCase) == true ||
            message?.Contains("connect", StringComparison.OrdinalIgnoreCase) == true ||
            message?.Contains("timed out", StringComparison.OrdinalIgnoreCase) == true)
            return "Cloud 네트워크 오류";
        return "Cloud 조회 실패";
    }
}
