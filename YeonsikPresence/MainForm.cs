using System.Diagnostics;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.AccountFleet.Services;
using YeonsikPresence.AccountFleet.Views;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;
using YeonsikPresence.ControlTower.Views;
using YeonsikPresence.Experiments;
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
    private readonly MultiAccountQuotaCoordinator _accountFleet;
    private readonly AccountFleetView _accountFleetView;
    private readonly MinimalModeForm _minimalModeForm;
    private readonly WindowsStartupService _startupService;
    private readonly bool _startInMinimalMode;
    private PresenceSettings? _settings;
    private ExperimentView? _experiment;

    public MainForm(bool startInMinimalMode = false)
        : this(LaunchMode.Transmission, startInMinimalMode) { }

    internal MainForm(LaunchMode mode, bool startInMinimalMode = false)
    {
        _startInMinimalMode = startInMinimalMode;
        InitializeComponent();

        _settingsService = new SettingsService(_logger);
        _presence = new DiscordPresenceService(_logger);
        _startupService = new WindowsStartupService();
        _controlTower = ControlTowerCoordinator.CreateDefault();
        _controlTowerView = new ControlTowerView { Dock = DockStyle.Fill };
        _accountFleet = MultiAccountQuotaCoordinator.CreateDefault();
        _accountFleetView = new AccountFleetView { Dock = DockStyle.Fill };
        _minimalModeForm = new MinimalModeForm();

        controlTowerTabPage.Controls.Add(_controlTowerView);
        accountFleetTabPage.Controls.Add(_accountFleetView);
        SetMode(mode);

        _controlTower.SnapshotChanged += OnControlTowerSnapshotChanged;
        _controlTowerView.RefreshRequested += (_, _) => _controlTower.RequestRefresh();
        _controlTowerView.OpenLogFolderRequested += (_, _) => OpenLogFolder();
        _accountFleet.SnapshotChanged += OnAccountFleetSnapshotChanged;
        _accountFleetView.AddAccountRequested += (_, _) => AddAccount();
        _accountFleetView.IndependentAccountRequested += (_, _) => AddIndependentAccount();
        _accountFleetView.RefreshRequested += (_, _) => _accountFleet.RequestRefresh();
        _accountFleetView.LoginRequested += (_, args) => LoginAccount(args.ProfileId);
        _accountFleetView.RenameRequested += (_, args) =>
            RenameAccount(args.ProfileId, args.DisplayName);
        _accountFleetView.MoveRequested += (_, args) =>
            MoveAccount(args.ProfileId, args.Offset);
        _accountFleetView.RemoveRequested += async (_, args) =>
            await RemoveAccount(args.ProfileId);

        _presence.StatusChanged += UpdateStatus;
        Application.ApplicationExit += (_, _) => _presence.Dispose();

        elapsedTimer.Tick += (_, _) =>
            elapsedValueLabel.Text = _presence.Status == PresenceStatus.PresenceActive
                ? (DateTime.UtcNow - _presence.StartedAt).ToString(@"hh\:mm\:ss")
                : "—";
        retryTimer.Tick += (_, _) =>
        {
            UpdateDiscordPresenceContent(_controlTower.Current);
            _presence.Retry();
        };
        notifyIcon.DoubleClick += (_, _) => ShowWindow();

        _minimalModeForm.RestoreRequested += (_, _) => ShowWindow();
        _minimalModeForm.HideToTrayRequested += (_, _) => HideToTray();

        UiTheme.ThemeChanged += MainForm_ThemeChanged;
        Load += OnLoaded;
        Shown += async (_, _) =>
        {
            if (_experiment != null) await _experiment.StartSessionAsync();
        };
    }

    private async void ChooseMode()
    {
        ShowWindow();
        using var dialog = new LaunchModeDialog { StartPosition = FormStartPosition.CenterParent };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var enteringFull = _experiment == null && dialog.SelectedMode == LaunchMode.Full;
        SetMode(dialog.SelectedMode);
        UpdateDiscordPresenceContent(_controlTower.Current);
        if (enteringFull) await _experiment!.StartSessionAsync();
    }

    private void SetMode(LaunchMode mode)
    {
        if (mode == LaunchMode.Full)
        {
            if (_experiment == null)
            {
                var page = new TabPage("수익화 실험")
                {
                    BackColor = UiTheme.WorkspaceBackground,
                    Padding = new Padding(UiTheme.Space2),
                    UseVisualStyleBackColor = false
                };
                _experiment = new ExperimentView(new ExperimentServer()) { Dock = DockStyle.Fill };
                page.Controls.Add(_experiment);
                mainTabs.TabPages.Add(page);
            }
            mainTabs.SelectedTab = (TabPage)_experiment.Parent!;
            Text = "GPT Controller · 총합 관제탑";
        }
        else
        {
            mainTabs.SelectedIndex = 0;
            if (_experiment?.Parent is TabPage page)
            {
                mainTabs.TabPages.Remove(page);
                page.Dispose();
                _experiment = null;
            }
            Text = "GPT Controller · 전송 모드";
        }
        notifyIcon.Text = Text;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _logger.Info("Application started.");
        _controlTower.Start();
        _accountFleet.Start();

        if (!_settingsService.TryLoad(out _settings))
        {
            // The experiment server has its own authentication. Discord setup can wait.
            if (_experiment == null) OpenSettings();
            return;
        }

        UiTheme.Apply(_settings!.ThemeMode);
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
            UiTheme.Apply(candidate.ThemeMode);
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

        var content = CurrentContent(_controlTower.Current);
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

        var content = CurrentContent(_controlTower.Current);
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
        UiStyles.ApplyLabel(
            statusValueLabel,
            status is PresenceStatus.PresenceActive
                ? UiSemanticTextRole.Success
                : status is PresenceStatus.InvalidSettings or PresenceStatus.ConnectionFailed
                    ? UiSemanticTextRole.Danger
                    : UiSemanticTextRole.Primary);
    }

    private void MainForm_ThemeChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            if (IsHandleCreated)
            {
                BeginInvoke(() => MainForm_ThemeChanged(sender, e));
            }

            return;
        }

        UiStyles.ApplyControlTree(this);
        UpdateStatus(_presence.Status);
        _minimalModeForm.Render(_controlTower.Current);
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
        UiTheme.ThemeChanged -= MainForm_ThemeChanged;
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

        try
        {
            _accountFleet.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.Error("Account fleet shutdown failed", ex);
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

    private DiscordPresenceContent CurrentContent(ControlTowerSnapshot snapshot) =>
        (_experiment == null ? null : ExperimentPresence.ReadFresh()) ?? DiscordPresenceContentFormatter.Format(snapshot);

    private void UpdateDiscordPresenceContent(ControlTowerSnapshot snapshot)
    {
        if (_settings is null)
        {
            return;
        }

        var content = CurrentContent(snapshot);
        detailsValueLabel.Text = content.Details;
        stateValueLabel.Text = content.State;
        _presence.UpdateContent(content.Details, content.State);
    }

    private void AddAccount()
    {
        if (!TryPromptForAccountName(out var displayName))
        {
            return;
        }

        try
        {
            _accountFleet.AddAccountAndStartLogin(displayName);
        }
        catch (Exception ex)
        {
            _logger.Error("Account login launch failed", ex);
            MessageBox.Show(
                this,
                "계정 전용 로그인 창을 열 수 없습니다. 앱 로그를 확인하세요.",
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void AddIndependentAccount()
    {
        if (!TryPromptForAccountName(out var displayName))
        {
            return;
        }

        try
        {
            _accountFleet.AddIndependentAccount(displayName);
        }
        catch (Exception ex)
        {
            _logger.Error("Independent Account Fleet login launch failed", ex);
            MessageBox.Show(
                this,
                "독립 모니터링 로그인 창을 열 수 없습니다. 앱 로그를 확인하세요.",
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private bool TryPromptForAccountName(out string displayName)
    {
        using var dialog = new AccountNameDialog(
            string.Empty,
            allowEmpty: true,
            title: "새 계정 이름");
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            displayName = string.Empty;
            return false;
        }

        displayName = dialog.DisplayName;
        return true;
    }

    private void LoginAccount(Guid profileId)
    {
        try
        {
            _accountFleet.StartLogin(profileId);
        }
        catch (Exception ex)
        {
            _logger.Error("Account re-login launch failed", ex);
            MessageBox.Show(
                this,
                "로그인 창을 열 수 없습니다. 앱 로그를 확인하세요.",
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void RenameAccount(Guid profileId, string displayName)
    {
        if (_accountFleet.RenameAccount(profileId, displayName))
        {
            return;
        }

        MessageBox.Show(
            this,
            "계정 이름을 변경하지 못했습니다.",
            Text,
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    private void MoveAccount(Guid profileId, int offset)
    {
        if (!_accountFleet.MoveAccount(profileId, offset))
        {
            return;
        }
    }

    private async Task RemoveAccount(Guid profileId)
    {
        var profile = _accountFleet.Registry.Find(profileId);
        if (profile is null)
        {
            return;
        }

        var confirmation = MessageBox.Show(
            this,
            $"'{profile.DisplayName}' 계정을 제거할까요?\n전용 CODEX_HOME과 그 안의 Codex 인증도 함께 삭제됩니다.",
            Text,
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);
        if (confirmation != DialogResult.Yes)
        {
            return;
        }

        try
        {
            var result = await _accountFleet.RemoveAccountAsync(profileId);
            if (!result.Succeeded)
            {
                MessageBox.Show(
                    this,
                    result.Detail ??
                    "계정 제거가 완료되지 않았습니다. 정리 보류 상태를 확인하세요.",
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Account removal failed", ex);
            MessageBox.Show(
                this,
                "계정을 제거하지 못했습니다. 앱 로그를 확인하세요.",
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void OnAccountFleetSnapshotChanged(
        object? sender,
        AccountFleetSnapshot snapshot)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            if (IsHandleCreated)
            {
                BeginInvoke(() => OnAccountFleetSnapshotChanged(sender, snapshot));
            }

            return;
        }

        _accountFleetView.Render(snapshot);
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
