using DiscordRPC;
using YeonsikPresence.Models;
using YeonsikPresence.Validation;

namespace YeonsikPresence.Services;

public enum PresenceStatus { Starting, DiscordNotDetected, Connecting, Connected, PresenceActive, PresenceStopped, InvalidSettings, ConnectionFailed }

public sealed class DiscordPresenceService : IDisposable
{
    private readonly AppLogger _logger;
    private DiscordRpcClient? _client;
    private string? _applicationId;
    private bool _initialized;
    private PresenceSettings? _settings;
    private DateTime _startedAt;
    private bool _disposed;
    public PresenceStatus Status { get; private set; } = PresenceStatus.Starting;
    public event Action<PresenceStatus>? StatusChanged;
    public DateTime StartedAt => _startedAt;
    public DiscordPresenceService(AppLogger logger) => _logger = logger;

    public bool Apply(PresenceSettings settings)
    {
        var validation = PresenceSettingsValidator.Validate(settings);
        if (!validation.IsValid) { SetStatus(PresenceStatus.InvalidSettings); return false; }
        _settings = settings.Clone();
        _startedAt = DateTime.UtcNow;
        try
        {
            if (Status == PresenceStatus.ConnectionFailed) DisposeClient();
            if (_client is null || _applicationId != _settings.DiscordApplicationId) CreateClient(_settings.DiscordApplicationId);
            SetStatus(PresenceStatus.Connecting);
            if (!_initialized)
            {
                if (!_client!.Initialize()) { SetStatus(PresenceStatus.DiscordNotDetected); return false; }
                _initialized = true;
            }
            SetStatus(PresenceStatus.Connected);
            _client!.SetPresence(CreatePresence(_settings));
            SetStatus(PresenceStatus.PresenceActive);
            _logger.Info("Presence applied.");
            return true;
        }
        catch (Exception ex) { _logger.Error("Discord connection/apply failed", ex); SetStatus(PresenceStatus.ConnectionFailed); return false; }
    }

    public bool UpdateContent(string details, string state)
    {
        if (_disposed || _settings is null)
        {
            return false;
        }

        if (string.Equals(_settings.Details, details, StringComparison.Ordinal) &&
            string.Equals(_settings.State, state, StringComparison.Ordinal))
        {
            return Status == PresenceStatus.PresenceActive;
        }

        _settings.Details = details;
        _settings.State = state;

        if (_client is null ||
            !_initialized ||
            Status != PresenceStatus.PresenceActive)
        {
            return false;
        }

        try
        {
            _client.SetPresence(CreatePresence(_settings));
            _logger.Info("Presence content updated.");
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Discord presence update failed", ex);
            SetStatus(PresenceStatus.ConnectionFailed);
            return false;
        }
    }

    public void Retry()
    {
        if (_disposed || _settings is null || Status is PresenceStatus.PresenceActive or PresenceStatus.PresenceStopped) return;
        Apply(_settings);
    }
    public void Stop()
    {
        try { _client?.ClearPresence(); _logger.Info("Presence cleared."); }
        catch (Exception ex) { _logger.Error("Presence clear failed", ex); }
        SetStatus(PresenceStatus.PresenceStopped);
    }
    private void CreateClient(string applicationId)
    {
        DisposeClient();
        _client = new DiscordRpcClient(applicationId);
        _applicationId = applicationId;
        _client.OnReady += (_, _) => _logger.Info("Discord connected.");
        _client.OnError += (_, e) => { _logger.Error($"Discord RPC error: {e.Message}"); SetStatus(PresenceStatus.ConnectionFailed); };
        _logger.Info("RPC initialized.");
    }
    private RichPresence CreatePresence(PresenceSettings s)
    {
        var presence = new RichPresence
        {
            Details = s.Details,
            State = s.State,
            Assets = new Assets { LargeImageKey = s.LargeImageKey, LargeImageText = s.LargeImageText, SmallImageKey = s.SmallImageKey, SmallImageText = s.SmallImageText },
            Buttons = null!
        };
        if (s.UseElapsedTimer) presence.Timestamps = new Timestamps { Start = _startedAt };
        var buttons = new List<DiscordRPC.Button>();
        if (PresenceSettingsValidator.HasCompleteButton(s.Button1Label, s.Button1Url)) buttons.Add(new DiscordRPC.Button { Label = s.Button1Label, Url = s.Button1Url });
        if (PresenceSettingsValidator.HasCompleteButton(s.Button2Label, s.Button2Url)) buttons.Add(new DiscordRPC.Button { Label = s.Button2Label, Url = s.Button2Url });
        if (buttons.Count > 0) presence.Buttons = buttons.ToArray();
        return presence;
    }
    private void SetStatus(PresenceStatus status) { Status = status; StatusChanged?.Invoke(status); }
    private void DisposeClient()
    {
        if (_client is null) return;
        try { _client.ClearPresence(); _client.Dispose(); } catch { }
        _client = null;
        _applicationId = null;
        _initialized = false;
    }
    public void Dispose() { if (_disposed) return; _disposed = true; Stop(); DisposeClient(); }
}
