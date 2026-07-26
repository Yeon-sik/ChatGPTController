using System.Text.Json;
using YeonsikPresence.Models;

namespace YeonsikPresence.Services;

public sealed class SettingsService
{
    private readonly AppLogger _logger;
    private readonly string _path;
    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };
    public SettingsService(AppLogger logger)
    {
        _logger = logger;
        _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YeonsikPresence", "settings.json");
    }
    public bool TryLoad(out PresenceSettings? settings)
    {
        settings = null;
        if (!File.Exists(_path)) return false;
        try { settings = JsonSerializer.Deserialize<PresenceSettings>(File.ReadAllText(_path), _options); if (settings is null) return false; _logger.Info("Settings loaded."); return true; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { _logger.Error("Settings load failed", ex); return false; }
    }
    public void Save(PresenceSettings settings)
    {
        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, _options));
        File.Move(temp, _path, true);
        _logger.Info("Settings saved.");
    }
}
