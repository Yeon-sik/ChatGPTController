using YeonsikPresence.Models;
using YeonsikPresence.Services;

namespace YeonsikPresence;

public partial class MainForm : Form
{
    private readonly AppLogger _logger = new();
    private readonly SettingsService _settingsService;
    private readonly DiscordPresenceService _presence;
    private PresenceSettings? _settings;
    public MainForm()
    {
        InitializeComponent();
        _settingsService = new SettingsService(_logger);
        _presence = new DiscordPresenceService(_logger);
        _presence.StatusChanged += UpdateStatus;
        Application.ApplicationExit += (_, _) => _presence.Dispose();
        elapsedTimer.Tick += (_, _) => elapsedValueLabel.Text = _presence.Status == PresenceStatus.PresenceActive ? (DateTime.UtcNow - _presence.StartedAt).ToString(@"hh\:mm\:ss") : "—";
        retryTimer.Tick += (_, _) => _presence.Retry();
        notifyIcon.DoubleClick += (_, _) => ShowWindow();
        Load += OnLoaded;
    }
    private void OnLoaded(object? sender, EventArgs e)
    {
        _logger.Info("Application started.");
        if (!_settingsService.TryLoad(out _settings)) { OpenSettings(); return; }
        RefreshSummary();
        _presence.Apply(_settings!);
    }
    private void OpenSettings()
    {
        using var dialog = new SettingsForm(_settings ?? new PresenceSettings());
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _settings = dialog.Settings;
        try { _settingsService.Save(_settings); RefreshSummary(); _presence.Apply(_settings); }
        catch (Exception ex) { _logger.Error("Settings save failed", ex); MessageBox.Show("Settings could not be saved. See the local app log.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
    private void RefreshSummary()
    {
        if (_settings is null) return;
        applicationIdValueLabel.Text = MaskId(_settings.DiscordApplicationId);
        detailsValueLabel.Text = _settings.Details;
        stateValueLabel.Text = _settings.State;
        assetsValueLabel.Text = $"{_settings.LargeImageKey} / {_settings.SmallImageKey}";
        timerValueLabel.Text = _settings.UseElapsedTimer ? "Enabled" : "Disabled";
    }
    private static string MaskId(string value) => value.Length <= 4 ? "••••" : new string('•', value.Length - 4) + value[^4..];
    private void UpdateStatus(PresenceStatus status)
    {
        if (InvokeRequired) { BeginInvoke(() => UpdateStatus(status)); return; }
        statusValueLabel.Text = PresenceStatusText.ToDisplay(status);
        statusValueLabel.ForeColor = status is PresenceStatus.PresenceActive ? Color.ForestGreen : status is PresenceStatus.InvalidSettings or PresenceStatus.ConnectionFailed ? Color.Firebrick : SystemColors.ControlText;
    }
    private void ApplyButton_Click(object? sender, EventArgs e) { if (_settings is null) OpenSettings(); else _presence.Apply(_settings); }
    private void StopButton_Click(object? sender, EventArgs e) => _presence.Stop();
    private void SettingsButton_Click(object? sender, EventArgs e) => OpenSettings();
    private void MinimizeButton_Click(object? sender, EventArgs e) => HideToTray();
    private void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }
    private void HideToTray() { Hide(); notifyIcon.ShowBalloonTip(1000, "Yeonsik Presence", "Still running in the system tray.", ToolTipIcon.Info); }
    private void MainForm_Resize(object? sender, EventArgs e) { if (WindowState == FormWindowState.Minimized) HideToTray(); }
    private void MainForm_FormClosing(object? sender, FormClosingEventArgs e) { _presence.Dispose(); notifyIcon.Visible = false; }
    private void ExitMenuItem_Click(object? sender, EventArgs e) => Close();
}
