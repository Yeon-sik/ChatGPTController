namespace YeonsikPresence.ControlTower.Services;

/// <summary>
/// Reads the small subset of Codex's persisted shell settings that is needed
/// to find the CLI and its default credential home. It intentionally does not
/// read or retain auth.json contents.
/// </summary>
public sealed record CodexSettingsInfo(
    string ConfigPath,
    string? CodexHomePath,
    string? CodexCliPath);

internal sealed record CodexConfiguredPath(string Path, string Source);

public static class CodexSettingsLocator
{
    private const string CodexHomeVariable = "CODEX_HOME";
    private const string CodexCliPathVariable = "CODEX_CLI_PATH";

    /// <summary>
    /// Returns the default Codex home using the same persisted settings that
    /// Codex uses when the application is launched outside a Codex shell.
    /// </summary>
    public static string? GetDefaultCodexHomePath()
    {
        foreach (var configuredHome in EnumerateEnvironmentValues(CodexHomeVariable))
        {
            if (TryNormalizePath(configuredHome, baseDirectory: null, out var home))
            {
                return home;
            }
        }

        foreach (var settings in ReadAvailable())
        {
            if (!string.IsNullOrWhiteSpace(settings.CodexHomePath))
            {
                return settings.CodexHomePath;
            }
        }

        var userProfile = GetUserProfilePath();
        return string.IsNullOrWhiteSpace(userProfile)
            ? null
            : Path.Combine(userProfile, ".codex");
    }

    /// <summary>
    /// Reads all candidate Codex config files without throwing when a stale or
    /// inaccessible candidate exists. The list is intentionally small and
    /// deterministic so launching the app from any working directory produces
    /// the same result.
    /// </summary>
    public static IReadOnlyList<CodexSettingsInfo> ReadAvailable()
    {
        var settings = new List<CodexSettingsInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var configPath in EnumerateConfigPaths())
        {
            if (!seen.Add(configPath) ||
                !TryRead(configPath, out var candidate) ||
                candidate is null)
            {
                continue;
            }

            settings.Add(candidate);
        }

        return settings;
    }

    /// <summary>
    /// Reads a Codex config file. This public overload also gives the
    /// regression suite a filesystem-only way to verify path resolution.
    /// </summary>
    public static bool TryRead(
        string configPath,
        out CodexSettingsInfo? settings)
    {
        settings = null;
        if (string.IsNullOrWhiteSpace(configPath))
        {
            return false;
        }

        string fullConfigPath;
        try
        {
            fullConfigPath = Path.GetFullPath(configPath);
        }
        catch (Exception ex) when (
            ex is ArgumentException or NotSupportedException)
        {
            return false;
        }

        if (!File.Exists(fullConfigPath))
        {
            return false;
        }

        string contents;
        try
        {
            contents = File.ReadAllText(fullConfigPath);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or
                System.Text.DecoderFallbackException)
        {
            return false;
        }

        var configDirectory = Path.GetDirectoryName(fullConfigPath);
        var rawHome = ReadTomlString(contents, CodexHomeVariable);
        var rawCliPath = ReadTomlString(contents, CodexCliPathVariable);
        settings = new CodexSettingsInfo(
            fullConfigPath,
            TryNormalizePath(rawHome, configDirectory, out var home)
                ? home
                : null,
            TryNormalizePath(rawCliPath, configDirectory, out var cliPath)
                ? cliPath
                : null);
        return true;
    }

    internal static IEnumerable<CodexConfiguredPath> EnumerateCliCandidates()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var configuredCliPath in EnumerateEnvironmentValues(CodexCliPathVariable))
        {
            if (TryNormalizePath(configuredCliPath, baseDirectory: null, out var path) &&
                seen.Add(path))
            {
                yield return new CodexConfiguredPath(
                    path,
                    $"환경 변수 {CodexCliPathVariable}");
            }
        }

        foreach (var settings in ReadAvailable())
        {
            var configuredCliPath = settings.CodexCliPath;
            if (string.IsNullOrWhiteSpace(configuredCliPath) ||
                !seen.Add(configuredCliPath))
            {
                continue;
            }

            yield return new CodexConfiguredPath(
                configuredCliPath,
                $"Codex 설정({settings.ConfigPath})");
        }
    }

    internal static IEnumerable<string> EnumeratePathValues()
    {
        return EnumerateEnvironmentValues("PATH");
    }

    private static IEnumerable<string> EnumerateConfigPaths()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var configuredHome in EnumerateEnvironmentValues(CodexHomeVariable))
        {
            if (!TryNormalizePath(configuredHome, baseDirectory: null, out var home))
            {
                continue;
            }

            var configPath = Path.Combine(home, "config.toml");
            if (seen.Add(configPath))
            {
                yield return configPath;
            }
        }

        var userProfile = GetUserProfilePath();
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            yield break;
        }

        var defaultConfigPath = Path.Combine(userProfile, ".codex", "config.toml");
        if (seen.Add(defaultConfigPath))
        {
            yield return defaultConfigPath;
        }
    }

    private static IEnumerable<string> EnumerateEnvironmentValues(string variableName)
    {
        var processValue = Environment.GetEnvironmentVariable(variableName);
        if (!string.IsNullOrWhiteSpace(processValue))
        {
            yield return processValue;
        }

        if (!OperatingSystem.IsWindows())
        {
            yield break;
        }

        foreach (var target in new[]
                 {
                     EnvironmentVariableTarget.User,
                     EnvironmentVariableTarget.Machine
                 })
        {
            string? value;
            try
            {
                value = Environment.GetEnvironmentVariable(variableName, target);
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException or
                    System.Security.SecurityException)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(value))
            {
                yield return value;
            }
        }
    }

    private static string? GetUserProfilePath()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            return userProfile;
        }

        var home = Environment.GetEnvironmentVariable("HOME");
        return string.IsNullOrWhiteSpace(home)
            ? null
            : home;
    }

    private static bool TryNormalizePath(
        string? rawPath,
        string? baseDirectory,
        out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        var value = rawPath.Trim();
        if (value.Length >= 2 &&
            ((value[0] == '\'' && value[^1] == '\'') ||
             (value[0] == '"' && value[^1] == '"')))
        {
            value = value[1..^1];
        }

        value = Environment.ExpandEnvironmentVariables(value);
        var userProfile = GetUserProfilePath();
        if (userProfile is not null &&
            (value.Equals("~", StringComparison.Ordinal) ||
             value.StartsWith("~\\", StringComparison.Ordinal) ||
             value.StartsWith("~/", StringComparison.Ordinal)))
        {
            value = value.Length == 1
                ? userProfile
                : Path.Combine(userProfile, value[2..]);
        }

        try
        {
            normalizedPath = string.IsNullOrWhiteSpace(baseDirectory)
                ? Path.GetFullPath(value)
                : Path.GetFullPath(value, baseDirectory);
            return true;
        }
        catch (Exception ex) when (
            ex is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static string? ReadTomlString(string contents, string key)
    {
        foreach (var rawLine in contents.Split('\n'))
        {
            var line = RemoveTomlComment(rawLine).Trim();
            var separator = line.IndexOf('=');
            if (separator <= 0 ||
                !string.Equals(
                    line[..separator].Trim(),
                    key,
                    StringComparison.Ordinal))
            {
                continue;
            }

            return ParseTomlValue(line[(separator + 1)..].Trim());
        }

        return null;
    }

    private static string RemoveTomlComment(string line)
    {
        var quote = '\0';
        var escaped = false;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (quote == '"')
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (character == '\\')
                {
                    escaped = true;
                }
                else if (character == '"')
                {
                    quote = '\0';
                }

                continue;
            }

            if (quote == '\'')
            {
                if (character == '\'')
                {
                    quote = '\0';
                }

                continue;
            }

            if (character is '\'' or '"')
            {
                quote = character;
            }
            else if (character == '#')
            {
                return line[..index];
            }
        }

        return line;
    }

    private static string? ParseTomlValue(string value)
    {
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
        {
            return value[1..^1];
        }

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            var result = new System.Text.StringBuilder(value.Length - 2);
            var escaped = false;
            for (var index = 1; index < value.Length - 1; index++)
            {
                var character = value[index];
                if (escaped)
                {
                    result.Append(character switch
                    {
                        '\\' => '\\',
                        '"' => '"',
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        _ => character
                    });
                    escaped = false;
                }
                else if (character == '\\')
                {
                    escaped = true;
                }
                else
                {
                    result.Append(character);
                }
            }

            if (escaped)
            {
                result.Append('\\');
            }

            return result.ToString();
        }

        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
