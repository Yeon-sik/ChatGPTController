namespace YeonsikPresence.Services;

public sealed class AppLogger
{
    private const long MaxBytes = 1024 * 1024;
    private readonly object _gate = new();
    private readonly string _path;
    public AppLogger()
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YeonsikPresence", "logs");
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "app.log");
    }
    public void Info(string message) => Write("INFO", message);
    public void Error(string message, Exception? exception = null) => Write("ERROR", exception is null ? message : $"{message}: {exception.GetType().Name} {exception.Message}");
    private void Write(string level, string message)
    {
        try { lock (_gate) { RotateIfNeeded(); File.AppendAllText(_path, $"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}"); } }
        catch { /* Logging must never terminate the app. */ }
    }
    private void RotateIfNeeded()
    {
        if (!File.Exists(_path) || new FileInfo(_path).Length < MaxBytes) return;
        var backup = _path + ".1";
        if (File.Exists(backup)) File.Delete(backup);
        File.Move(_path, backup);
    }
}
