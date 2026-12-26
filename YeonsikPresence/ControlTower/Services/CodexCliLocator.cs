using System.Diagnostics;

namespace YeonsikPresence.ControlTower.Services;

public sealed record CodexCliCommand(
    string DisplayPath,
    string FileName,
    IReadOnlyList<string> PrefixArguments)
{
    public ProcessStartInfo CreateStartInfo(
        IEnumerable<string> arguments,
        string? codexHomePath = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = FileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };

        // The controller can hold credentials for other providers. Never pass them to Codex.
        foreach (var name in startInfo.Environment.Keys.Where(k =>
                     k.StartsWith("EXP_", StringComparison.OrdinalIgnoreCase)).ToArray())
            startInfo.Environment.Remove(name);

        foreach (var argument in PrefixArguments)
            startInfo.ArgumentList.Add(argument);
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        if (!string.IsNullOrWhiteSpace(codexHomePath))
        {
            startInfo.Environment["CODEX_HOME"] = codexHomePath;
        }

        return startInfo;
    }

    public ProcessStartInfo CreateInteractiveStartInfo(
        IEnumerable<string> arguments,
        string codexHomePath)
    {
        var startInfo = CreateStartInfo(arguments, codexHomePath);
        startInfo.CreateNoWindow = false;
        startInfo.RedirectStandardInput = false;
        startInfo.RedirectStandardOutput = false;
        startInfo.RedirectStandardError = false;
        startInfo.StandardOutputEncoding = null;
        startInfo.StandardErrorEncoding = null;
        return startInfo;
    }
}

public static class CodexCliLocator
{
    private const string OverrideVariable = "YEONSIK_CODEX_EXECUTABLE";

    public static bool TryLocate(out CodexCliCommand? command, out string diagnostic)
    {
        var overridePath = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            string fullOverridePath;
            try
            {
                fullOverridePath = Path.GetFullPath(overridePath.Trim('"'));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                command = null;
                diagnostic = $"{OverrideVariable} 경로 형식이 올바르지 않음";
                return false;
            }

            if (TryCreateCommand(fullOverridePath, out command))
            {
                diagnostic = $"환경 변수 {OverrideVariable}에서 탐지";
                return true;
            }

            command = null;
            diagnostic = $"{OverrideVariable} 경로를 실행 가능한 Codex CLI로 해석할 수 없음";
            return false;
        }

        foreach (var configured in CodexSettingsLocator.EnumerateCliCandidates())
        {
            if (!TryCreateCommand(configured.Path, out command))
                continue;

            diagnostic = $"{configured.Source}에서 탐지: {configured.Path}";
            return true;
        }

        foreach (var directory in EnumerateSearchDirectories())
        {
            foreach (var fileName in OperatingSystem.IsWindows()
                         ? new[] { "codex.exe", "codex.cmd", "codex.bat" }
                         : new[] { "codex" })
            {
                var candidate = Path.Combine(directory, fileName);
                if (!File.Exists(candidate) || !TryCreateCommand(candidate, out command))
                    continue;

                diagnostic = $"PATH에서 탐지: {candidate}";
                return true;
            }
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var candidate in EnumerateWindowsInstallationCandidates())
            {
                if (!TryCreateCommand(candidate, out command))
                    continue;

                diagnostic = $"Codex 설치 경로에서 탐지: {candidate}";
                return true;
            }
        }

        var adjacent = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "codex.exe" : "codex");
        if (File.Exists(adjacent) && TryCreateCommand(adjacent, out command))
        {
            diagnostic = $"앱 디렉터리에서 탐지: {adjacent}";
            return true;
        }

        command = null;
        diagnostic = "codex.exe/codex.cmd를 PATH, Codex 설치 경로 또는 앱 디렉터리에서 찾지 못함";
        return false;
    }

    private static bool TryCreateCommand(string path, out CodexCliCommand? command)
    {
        command = null;
        if (!File.Exists(path))
            return false;

        var extension = Path.GetExtension(path);
        if (!extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".bat", StringComparison.OrdinalIgnoreCase))
        {
            command = new CodexCliCommand(path, path, Array.Empty<string>());
            return true;
        }

        // npm's .cmd shim is unwrapped to node + codex.js. This keeps redirected
        // stdio working without constructing a shell command string.
        var shimDirectory = Path.GetDirectoryName(path);
        if (shimDirectory is null)
            return false;

        var script = Path.Combine(shimDirectory, "node_modules", "@openai", "codex", "bin", "codex.js");
        if (!File.Exists(script))
            return false;

        var bundledNode = Path.Combine(shimDirectory, "node.exe");
        var node = File.Exists(bundledNode) ? bundledNode : FindOnPath("node.exe");
        if (node is null)
            return false;

        command = new CodexCliCommand(path, node, new[] { script });
        return true;
    }

    private static string? FindOnPath(string fileName)
    {
        foreach (var directory in EnumerateSearchDirectories())
        {
            var candidate = Path.Combine(directory, fileName);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static IEnumerable<string> EnumerateWindowsInstallationCandidates()
    {
        var localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            yield break;

        var installRoot = Path.Combine(localAppData, "OpenAI", "Codex", "bin");
        string[] candidates;
        try
        {
            var candidatePaths = new List<string>
            {
                Path.Combine(installRoot, "codex.exe")
            };

            foreach (var versionDirectory in Directory.GetDirectories(installRoot))
            {
                candidatePaths.Add(Path.Combine(versionDirectory, "codex.exe"));
            }

            candidates = candidatePaths.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var candidate in candidates
                     .Where(File.Exists)
                     .OrderByDescending(GetLastWriteTimeUtcSafe)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            yield return candidate;
        }
    }

    private static DateTime GetLastWriteTimeUtcSafe(string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    private static IEnumerable<string> EnumerateSearchDirectories()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in CodexSettingsLocator.EnumeratePathValues())
        {
            foreach (var part in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string directory;
                try
                {
                    directory = Path.GetFullPath(
                        Environment.ExpandEnvironmentVariables(part.Trim().Trim('"')));
                }
                catch
                {
                    continue;
                }

                if (Directory.Exists(directory) && seen.Add(directory))
                    yield return directory;
            }
        }
    }
}
