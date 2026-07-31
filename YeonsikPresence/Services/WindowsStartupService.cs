using Microsoft.Win32;

namespace YeonsikPresence.Services;

public sealed class WindowsStartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "YeonsikPresence";
    private const string StartupArgument = "--startup";

    public void Apply(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new InvalidOperationException(
                "Failed to open Windows startup registry key.");

        if (enabled)
        {
            key.SetValue(
                ValueName,
                BuildCommand(Application.ExecutablePath),
                RegistryValueKind.String);
            return;
        }

        key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    public static string BuildCommand(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        if (executablePath.Contains('"', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Executable path contains quote characters which would break startup command line.",
                nameof(executablePath));
        }

        return $"\"{executablePath}\" {StartupArgument}";
    }
}
