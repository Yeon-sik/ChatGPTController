using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ExperimentController;

// Native counterpart of Start-Experiment.ps1. Only the server reads the DPAPI password.
internal static class InstalledStartup
{
    internal static Settings Load(string confirmedMode)
    {
        string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(local) || !Path.IsPathFullyQualified(local) ||
            local.StartsWith('\\') || local.StartsWith('/') ||
            new DriveInfo(Path.GetPathRoot(local)!).DriveType == DriveType.Network)
            throw new InvalidOperationException("LOCALAPPDATA must be a local Windows path.");
        string directory = Path.Combine(local, "YeonsikPresence", "Experiments");
        var values = ReadConfiguration(Path.Combine(directory, "controller.env"), confirmedMode);
        foreach (string key in Environment.GetEnvironmentVariables().Keys.Cast<string>())
            if (key.StartsWith("EXP_", StringComparison.OrdinalIgnoreCase))
                Environment.SetEnvironmentVariable(key, null);
        foreach (var pair in values) Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        if (!values.ContainsKey("EXP_DATA_ROOT")) Environment.SetEnvironmentVariable("EXP_DATA_ROOT", directory);

        var encrypted = Convert.FromHexString(File.ReadAllText(Path.Combine(directory, "admin.dpapi")).Trim());
        var plaintext = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
        try { return new Settings(Encoding.Unicode.GetString(plaintext)); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    internal static Dictionary<string, string> ReadConfiguration(string path, string confirmedMode)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
            int separator = line.IndexOf('=');
            if (separator <= 4 || !Regex.IsMatch(line[..separator], "^EXP_[A-Z_]+$",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
                throw new InvalidOperationException("Invalid controller.env entry.");
            string key = line[..separator].ToUpperInvariant();
            string value = line[(separator + 1)..].Trim();
            if (value.Length > 0 && key != "EXP_ADMIN_PASSWORD") values[key] = value;
        }
        // Validate the same in-memory snapshot used for launch. The file may have changed since confirmation.
        if (confirmedMode is not ("TEST" or "LIVE") || values.GetValueOrDefault("EXP_MODE", "TEST") != confirmedMode)
            throw new InvalidOperationException("Experiment mode changed. Refresh before starting.");
        return values;
    }
}
