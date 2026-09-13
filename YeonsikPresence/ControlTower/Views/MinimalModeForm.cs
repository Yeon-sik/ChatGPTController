using System.Globalization;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;
using YeonsikPresence;

namespace YeonsikPresence.ControlTower.Views;

public sealed class MinimalModeForm : Form
{
    private readonly Label _activeTaskLabel;
    private readonly Label _remainingLimitLabel;
    private readonly UiProgressBar _remainingLimitProgressBar;
    private readonly Label _resetCountdownLabel;
    private readonly System.Windows.Forms.Timer _countdownTimer;
    private DateTimeOffset? _resetsAt;
    private bool _allowClose;
    private bool _hasBeenPositioned;

    public MinimalModeForm()
    {
        Text = "ChatGPT Work";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ClientSize = new Size(360, 156);
        MinimumSize = Size;
        MaximumSize = Size;
        AutoScaleMode = AutoScaleMode.Font;
        DoubleBuffered = true;
        UiStyles.ApplyForm(this);
        BackColor = UiTheme.WorkspaceBackground;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 9, 12, 10),
            BackColor = UiTheme.Surface,
            ColumnCount = 1,
            RowCount = 5
        };
        UiStyles.ApplyCardSurface(root);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 3,
            Margin = Padding.Empty
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(new Label
        {
            Text = "ChatGPT Work",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Font = UiTheme.TitleFont,
            Padding = new Padding(0, 5, 0, 0)
        }, 0, 0);
        UiStyles.ApplyLabel((Label)header.GetControlFromPosition(0, 0)!, UiSemanticTextRole.Primary);

        var restoreButton = new Button
        {
            Text = "전체 보기",
            AutoSize = true,
            Margin = new Padding(4, 0, 0, 0)
        };
        UiStyles.ApplyButton(restoreButton, UiButtonStyle.Secondary);
        restoreButton.Click += (_, _) => RestoreRequested?.Invoke(this, EventArgs.Empty);
        header.Controls.Add(restoreButton, 1, 0);

        var trayButton = new Button
        {
            Text = "트레이",
            AutoSize = true,
            Margin = new Padding(4, 0, 0, 0)
        };
        UiStyles.ApplyButton(trayButton, UiButtonStyle.Ghost);
        trayButton.Click += (_, _) => HideToTrayRequested?.Invoke(this, EventArgs.Empty);
        header.Controls.Add(trayButton, 2, 0);
        root.Controls.Add(header, 0, 0);

        _activeTaskLabel = new Label
        {
            Name = "activeTaskLabel",
            Text = "진행 —",
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 3),
            Font = UiTheme.SmallFont
        };
        UiStyles.ApplyLabel(_activeTaskLabel, UiSemanticTextRole.Secondary);
        root.Controls.Add(_activeTaskLabel, 0, 1);

        _remainingLimitLabel = new Label
        {
            Name = "remainingLimitLabel",
            Text = "CLI Codex 한도 —",
            AutoSize = true,
            Margin = new Padding(0, 3, 0, 3),
            Font = UiTheme.BodySemiboldFont
        };
        UiStyles.ApplyLabel(_remainingLimitLabel, UiSemanticTextRole.Primary);
        root.Controls.Add(_remainingLimitLabel, 0, 2);

        _remainingLimitProgressBar = new UiProgressBar
        {
            Name = "remainingLimitProgressBar",
            Dock = DockStyle.Top,
            Height = 16,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Margin = new Padding(0, 2, 0, 5),
        };
        UiStyles.ApplyProgressBar(_remainingLimitProgressBar);
        root.Controls.Add(_remainingLimitProgressBar, 0, 3);

        _resetCountdownLabel = new Label
        {
            Name = "resetCountdownLabel",
            Text = "초기화 —",
            AutoSize = true,
            Margin = new Padding(0, 3, 0, 0),
            Font = UiTheme.SmallFont
        };
        UiStyles.ApplyLabel(_resetCountdownLabel, UiSemanticTextRole.Secondary);
        root.Controls.Add(_resetCountdownLabel, 0, 4);

        Controls.Add(root);

        MouseDoubleClick += (_, _) => RestoreRequested?.Invoke(this, EventArgs.Empty);
        root.MouseDoubleClick += (_, _) => RestoreRequested?.Invoke(this, EventArgs.Empty);

        _countdownTimer = new System.Windows.Forms.Timer { Interval = 1000, Enabled = true };
        _countdownTimer.Tick += (_, _) => UpdateCountdown(DateTimeOffset.Now);
    }

    public event EventHandler? RestoreRequested;
    public event EventHandler? HideToTrayRequested;

    protected override bool ShowWithoutActivation => true;

    public void Render(ControlTowerSnapshot snapshot, DateTimeOffset? now = null)
    {
        var status = ControlTowerStatusProjector.Project(snapshot);

        _activeTaskLabel.Text = status.ActiveTaskCount is int activeTaskCount
            ? $"진행 {activeTaskCount}"
            : "진행 —";

        if (status.RemainingPercent is double remainingPercent)
        {
            _remainingLimitLabel.Text =
                $"CLI Codex 한도 {remainingPercent.ToString("0.##", CultureInfo.InvariantCulture)}% 남음";
            _remainingLimitProgressBar.Value = Math.Clamp(
                (int)Math.Round(remainingPercent, MidpointRounding.AwayFromZero),
                _remainingLimitProgressBar.Minimum,
                _remainingLimitProgressBar.Maximum);
        }
        else
        {
            _remainingLimitLabel.Text = "CLI Codex 한도 —";
            _remainingLimitProgressBar.Value = 0;
        }

        _resetsAt = status.ResetsAtLocal;
        UpdateCountdown(now ?? DateTimeOffset.Now);
    }

    public void ShowCompact(Rectangle? workingArea = null)
    {
        if (!_hasBeenPositioned)
        {
            PositionAtBottomRight(
                workingArea ?? Screen.PrimaryScreen?.WorkingArea ??
                new Rectangle(0, 0, 1280, 720));
            _hasBeenPositioned = true;
        }

        if (!Visible)
        {
            Show();
        }
    }

    public void CloseForApplication()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            HideToTrayRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _countdownTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private void UpdateCountdown(DateTimeOffset now)
    {
        _resetCountdownLabel.Text = _resetsAt is DateTimeOffset resetsAt
            ? ControlTowerStatusProjector.FormatResetCountdown(resetsAt, now)
            : "초기화 —";
    }

    private void PositionAtBottomRight(Rectangle workingArea)
    {
        Location = new Point(
            Math.Max(workingArea.Left, workingArea.Right - Width - 12),
            Math.Max(workingArea.Top, workingArea.Bottom - Height - 12));
    }
}
