using System.Diagnostics;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;
using YeonsikPresence.ControlTower.Views;
using YeonsikPresence.Models;
using YeonsikPresence.Services;

namespace YeonsikPresence;

public partial class MainForm : Form
{
    private readonly AppLogger _logger = new();
    private readonly SettingsService _settingsService;
    private readonly DiscordPresenceService _presence;
    private readonly ControlTowerCoordinator _controlTower;
    private readonly ControlTowerView _controlTowerView;
    private readonly MinimalModeForm _minimalModeForm;
    private readonly WindowsStartupService _startupService;
    private readonly bool _startInMinimalMode;
    private PresenceSettings? _settings;

    public MainForm(bool startInMinimalMode = false)
    {
        _startInMinimalMode = startInMinimalMode;
        InitializeComponent();

        _settingsService = new SettingsService(_logger);
        _presence = new DiscordPresenceService(_logger);
        _startupService = new WindowsStartupService();
        _controlTower = ControlTowerCoordinator.CreateDefault();
        _controlTowerView = new ControlTowerView { Dock = DockStyle.Fill };
        _minimalModeForm = new MinimalModeForm();

        controlTowerTabPage.Controls.Add(_controlTowerView);

        _controlTower.SnapshotChanged += OnControlTowerSnapshotChanged;
        _controlTowerView.RefreshRequested += (_, _) => _controlTower.RequestRefresh();
        _controlTowerView.OpenLogFolderRequested += (_, _) => OpenLogFolder();

        _presence.StatusChanged += UpdateStatus;
        Application.ApplicationExit += (_, _) => _presence.Dispose();

        elapsedTimer.Tick += (_, _) =>
            elapsedValueLabel.Text = _presence.Status == PresenceStatus.PresenceActive
                ? (DateTime.UtcNow - _presence.StartedAt).ToString(@"hh\:mm\:ss")
                : "—";
        retryTimer.Tick += (_, _) => _presence.Retry();
        notifyIcon.DoubleClick += (_, _) => ShowWindow();

        _minimalModeForm.RestoreRequested += (_, _) => ShowWindow();
        _minimalModeForm.HideToTrayRequested += (_, _) => HideToTray();

        Load += OnLoaded;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _logger.Info("Application started.");
        _controlTower.Start();

        if (!_settingsService.TryLoad(out _settings))
        {
            OpenSettings();
            return;
        }

        TryApplyStartupSetting(_settings!.StartWithWindows, showWarning: false);
        RefreshSummary();
        ApplyCurrentPresence();
        _minimalModeForm.Render(_controlTower.Current);

        if (_startInMinimalMode)
        {
            BeginInvoke(ShowMinimalMode);
        }
    }

    private void OpenSettings()
    {
        var previousStartupSetting = _settings?.StartWithWindows ?? false;
        using var dialog = new SettingsForm(
            _settings ?? new PresenceSettings(),
            enabled =>
                enabled == previousStartupSetting ||
                TryApplyStartupSetting(enabled, showWarning: true));

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var candidate = dialog.Settings;

        try
        {
            _settingsService.Save(candidate);
            _settings = candidate;
            RefreshSummary();
            ApplyCurrentPresence();
            _minimalModeForm.Render(_controlTower.Current);
        }
        catch (Exception ex)
        {
            TryApplyStartupSetting(previousStartupSetting, showWarning: false);
            _logger.Error("Settings save failed", ex);
            MessageBox.Show(
                "Settings could not be saved. See the local app log.",
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void RefreshSummary()
    {
        if (_settings is null)
        {
            return;
        }

        var content = DiscordPresenceContentFormatter.Format(_controlTower.Current);
        applicationIdValueLabel.Text = MaskId(_settings.DiscordApplicationId);
        detailsValueLabel.Text = content.Details;
        stateValueLabel.Text = content.State;
        assetsValueLabel.Text = $"{_settings.LargeImageKey} / {_settings.SmallImageKey}";
        timerValueLabel.Text = _settings.UseElapsedTimer ? "Enabled" : "Disabled";
    }

    private void ApplyCurrentPresence()
    {
        if (_settings is null)
        {
            return;
        }

        var content = DiscordPresenceContentFormatter.Format(_controlTower.Current);
        var runtimeSettings = _settings.Clone();
        runtimeSettings.Details = content.Details;
        runtimeSettings.State = content.State;
        _presence.Apply(runtimeSettings);
    }

    private static string MaskId(string value) =>
        value.Length <= 4
            ? "••••"
            : new string('•', value.Length - 4) + value[^4..];

    private void UpdateStatus(PresenceStatus status)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => UpdateStatus(status));
            return;
        }

        statusValueLabel.Text = PresenceStatusText.ToDisplay(status);
        statusValueLabel.ForeColor = status is PresenceStatus.PresenceActive
            ? Color.ForestGreen
            : status is PresenceStatus.InvalidSettings or PresenceStatus.ConnectionFailed
                ? Color.Firebrick
                : SystemColors.ControlText;
    }

    private void ApplyButton_Click(object? sender, EventArgs e)
    {
        if (_settings is null)
        {
            OpenSettings();
            return;
        }

        ApplyCurrentPresence();
    }

    private void StopButton_Click(object? sender, EventArgs e) => _presence.Stop();
    private void SettingsButton_Click(object? sender, EventArgs e) => OpenSettings();

    private void MinimizeButton_Click(object? sender, EventArgs e) => ShowMinimalMode();

    private void ShowWindow()
    {
        _minimalModeForm.Hide();
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void HideToTray()
    {
        _minimalModeForm.Hide();
        Hide();
        WindowState = FormWindowState.Normal;
        notifyIcon.ShowBalloonTip(
            1000,
            "Yeonsik Presence",
            "Still running in the system tray.",
            ToolTipIcon.Info);
    }

    private void MainForm_Resize(object? sender, EventArgs e)
    {
        if (WindowState == FormWindowState.Minimized)
        {
            ShowMinimalMode();
        }
    }

    private void MainForm_FormClosing(object? sender, FormClosingEventArgs e)
    {
        _presence.Dispose();
        notifyIcon.Visible = false;

        try
        {
            _minimalModeForm.CloseForApplication();
            _minimalModeForm.Dispose();
        }
        catch (Exception ex)
        {
            _logger.Error("Minimal window close failed", ex);
        }

        try
        {
            _controlTower.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.Error("Control tower shutdown failed", ex);
        }
    }

    private void ExitMenuItem_Click(object? sender, EventArgs e) => Close();

    private void ShowMinimalMode()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        var workingArea = Screen.FromControl(this).WorkingArea;
        _minimalModeForm.Render(_controlTower.Current);
        Hide();
        WindowState = FormWindowState.Normal;
        _minimalModeForm.ShowCompact(workingArea);
    }

    private void OnControlTowerSnapshotChanged(object? sender, ControlTowerSnapshot snapshot)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            if (IsHandleCreated)
            {
                BeginInvoke(() => OnControlTowerSnapshotChanged(sender, snapshot));
            }

            return;
        }

        _controlTowerView.Render(snapshot);
        _minimalModeForm.Render(snapshot);
        UpdateDiscordPresenceContent(snapshot);
    }

    private void UpdateDiscordPresenceContent(ControlTowerSnapshot snapshot)
    {
        if (_settings is null)
        {
            return;
        }

        var content = DiscordPresenceContentFormatter.Format(snapshot);
        detailsValueLabel.Text = content.Details;
        stateValueLabel.Text = content.State;
        _presence.UpdateContent(content.Details, content.State);
    }

    private bool TryApplyStartupSetting(bool enabled, bool showWarning)
    {
        try
        {
            _startupService.Apply(enabled);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Windows startup setting update failed", ex);
            if (showWarning)
            {
                MessageBox.Show(
                    "Windows 자동 실행 설정을 변경할 수 없습니다. 앱 로그를 확인하세요.",
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            return false;
        }
    }

    private void OpenLogFolder()
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "YeonsikPresence",
                "logs");

            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.Error("Log folder open failed", ex);
            MessageBox.Show(
                "로그 폴더를 열 수 없습니다.",
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
