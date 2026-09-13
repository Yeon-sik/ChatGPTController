using System.Drawing;
using System.Globalization;
using System.Linq;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence;
using Timer = System.Windows.Forms.Timer;

namespace YeonsikPresence.AccountFleet.Views;

public class AccountFleetProfileEventArgs : EventArgs
{
    public AccountFleetProfileEventArgs(Guid profileId)
    {
        ProfileId = profileId;
    }

    public Guid ProfileId { get; }
}

public sealed class AccountFleetMoveEventArgs : AccountFleetProfileEventArgs
{
    public AccountFleetMoveEventArgs(Guid profileId, int offset)
        : base(profileId)
    {
        Offset = offset;
    }

    public int Offset { get; }
}

public sealed class AccountFleetRenameEventArgs : AccountFleetProfileEventArgs
{
    public AccountFleetRenameEventArgs(Guid profileId, string displayName)
        : base(profileId)
    {
        DisplayName = displayName;
    }

    public string DisplayName { get; }
}

/// <summary>
/// Account-only control-tower UI. It renders a dynamic list of cards; no card
/// is assigned a positional account role and countdowns are calculated locally.
/// </summary>
public sealed class AccountFleetView : UserControl
{
    private readonly FlowLayoutPanel _cardsPanel;
    private readonly Label _summaryLabel;
    private readonly Label _noticeLabel;
    private readonly Button _independentAccountButton;
    private readonly Timer _countdownTimer;
    private readonly List<AccountFleetCard> _cards = [];
    private AccountFleetSnapshot? _lastSnapshot;

    public AccountFleetView()
    {
        BackColor = UiTheme.WorkspaceBackground;
        Dock = DockStyle.Fill;

        var root = new TableLayoutPanel
        {
            ColumnCount = 1,
            Dock = DockStyle.Fill,
            BackColor = UiTheme.WorkspaceBackground,
            Padding = new Padding(UiTheme.Space3),
            RowCount = 3
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var toolbar = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        var addButton = new Button
        {
            AccessibleName = "계정 추가",
            AutoSize = true,
            Text = "+ 계정 추가"
        };
        UiStyles.ApplyButton(addButton, UiButtonStyle.Primary);
        addButton.Click += (_, _) => AddAccountRequested?.Invoke(this, EventArgs.Empty);
        _independentAccountButton = new Button
        {
            AccessibleName = "독립 모니터링 계정 추가",
            AutoSize = true,
            Text = "독립 모니터링 계정 추가",
            Visible = false
        };
        UiStyles.ApplyButton(_independentAccountButton, UiButtonStyle.Secondary);
        _independentAccountButton.Click += (_, _) =>
            IndependentAccountRequested?.Invoke(this, EventArgs.Empty);
        var refreshButton = new Button
        {
            AccessibleName = "계정 새로고침",
            AutoSize = true,
            Text = "새로고침"
        };
        UiStyles.ApplyButton(refreshButton, UiButtonStyle.Ghost);
        refreshButton.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);
        toolbar.Controls.Add(addButton);
        toolbar.Controls.Add(_independentAccountButton);
        toolbar.Controls.Add(refreshButton);

        _summaryLabel = new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(UiTheme.Space1, UiTheme.Space2, UiTheme.Space1, UiTheme.Space1),
            Font = UiTheme.SmallSemiboldFont,
            Text = "계정 0개 · 조회 대기"
        };
        UiStyles.ApplyLabel(_summaryLabel, UiSemanticTextRole.Secondary);
        _noticeLabel = new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            BackColor = UiTheme.WarningSurface,
            Padding = new Padding(UiTheme.Space1, UiTheme.Space2, UiTheme.Space1, UiTheme.Space1),
            Font = UiTheme.SmallFont,
            Visible = false
        };
        UiStyles.ApplyLabel(_noticeLabel, UiSemanticTextRole.Warning, useSemanticSurface: true);

        var summaryPanel = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            RowCount = 1
        };
        summaryPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        summaryPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        summaryPanel.Controls.Add(_summaryLabel, 0, 0);
        summaryPanel.Controls.Add(_noticeLabel, 1, 0);

        _cardsPanel = new FlowLayoutPanel
        {
            AutoScroll = true,
            BackColor = UiTheme.SurfaceSubtle,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            Padding = new Padding(UiTheme.Space2),
            WrapContents = false
        };
        _cardsPanel.Resize += (_, _) => ResizeCards();

        root.Controls.Add(toolbar, 0, 0);
        root.Controls.Add(summaryPanel, 0, 1);
        root.Controls.Add(_cardsPanel, 0, 2);
        Controls.Add(root);

        _countdownTimer = new Timer { Interval = 1000, Enabled = true };
        _countdownTimer.Tick += (_, _) =>
        {
            foreach (var card in _cards)
            {
                card.UpdateCountdown(DateTimeOffset.Now);
            }
        };

        UiStyles.RegisterThemeRoot(this);
        UiTheme.ThemeChanged += UiTheme_ThemeChanged;
    }

    public event EventHandler? AddAccountRequested;
    public event EventHandler? IndependentAccountRequested;
    public event EventHandler? RefreshRequested;
    public event EventHandler<AccountFleetProfileEventArgs>? LoginRequested;
    public event EventHandler<AccountFleetRenameEventArgs>? RenameRequested;
    public event EventHandler<AccountFleetMoveEventArgs>? MoveRequested;
    public event EventHandler<AccountFleetProfileEventArgs>? RemoveRequested;

    public void Render(AccountFleetSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (InvokeRequired)
        {
            if (IsHandleCreated)
            {
                BeginInvoke(() => Render(snapshot));
            }

            return;
        }

        _lastSnapshot = snapshot;
        _summaryLabel.Text = FormatSummary(snapshot);
        _noticeLabel.Text = snapshot.Notice ?? string.Empty;
        _noticeLabel.Visible = !string.IsNullOrWhiteSpace(snapshot.Notice);
        _independentAccountButton.Visible =
            snapshot.Diagnostics.CodexCliAvailable == true;

        _cardsPanel.SuspendLayout();
        try
        {
            foreach (var card in _cards)
            {
                card.Dispose();
            }

            _cards.Clear();
            _cardsPanel.Controls.Clear();
            var accounts = snapshot.Accounts ?? Array.Empty<QuotaAccountSnapshot>();
            for (var index = 0; index < accounts.Count; index++)
            {
                var account = accounts[index];
                var card = new AccountFleetCard(
                    account,
                    index > 0,
                    index < accounts.Count - 1,
                    DateTimeOffset.Now);
                card.LoginRequested += (_, args) => LoginRequested?.Invoke(this, args);
                card.RenameRequested += (_, args) => RenameRequested?.Invoke(this, args);
                card.MoveRequested += (_, args) => MoveRequested?.Invoke(this, args);
                card.RemoveRequested += (_, args) => RemoveRequested?.Invoke(this, args);
                _cards.Add(card);
                _cardsPanel.Controls.Add(card);
            }

            ResizeCards();
            UiStyles.ApplyControlTree(this);
        }
        finally
        {
            _cardsPanel.ResumeLayout();
        }
    }

    private static string FormatSummary(AccountFleetSnapshot snapshot)
    {
        var accounts = snapshot.Accounts ?? Array.Empty<QuotaAccountSnapshot>();
        var connected = accounts.Count(account =>
            account.Status == AccountFleetStatus.Connected &&
            !account.IsStale);
        var pending = accounts.Count(account =>
            account.Status == AccountFleetStatus.PendingLogin ||
            account.Status == AccountFleetStatus.AuthenticationRequired ||
            account.Status == AccountFleetStatus.CleanupPending);
        var suffix = pending == 0 ? string.Empty : $" · 인증 확인 필요 {pending}개";
        return $"계정 {accounts.Count}개 · 정상 조회 {connected}개{suffix} · " +
               (snapshot.Diagnostics.LastPollAt is { } lastPoll
                   ? $"마지막 poll {FormatDateTime(lastPoll)}"
                   : "조회 대기");
    }

    private void ResizeCards()
    {
        var width = Math.Max(
            680,
            _cardsPanel.ClientSize.Width -
            SystemInformation.VerticalScrollBarWidth -
            _cardsPanel.Padding.Horizontal -
            4);
        foreach (var card in _cards)
        {
            card.Width = width;
        }
    }

    private static string FormatDateTime(DateTimeOffset value) =>
        value.ToLocalTime().ToString(
            "yyyy-MM-dd HH:mm:ss zzz",
            CultureInfo.CurrentCulture);

    private void UiTheme_ThemeChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            if (IsHandleCreated)
            {
                BeginInvoke(() => UiTheme_ThemeChanged(sender, e));
            }

            return;
        }

        UiStyles.ApplyControlTree(this);
        if (_lastSnapshot is not null)
        {
            Render(_lastSnapshot);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UiTheme.ThemeChanged -= UiTheme_ThemeChanged;
            _countdownTimer.Dispose();
            foreach (var card in _cards)
            {
                card.Dispose();
            }

            _cards.Clear();
        }

        base.Dispose(disposing);
    }
}

internal sealed class AccountFleetCard : UiCardGroupBox
{
    private readonly QuotaWindowSnapshot? _fiveHour;
    private readonly QuotaWindowSnapshot? _weekly;
    private readonly Label _fiveHourValueLabel;
    private readonly Label _weeklyValueLabel;
    private readonly Label _creditValueLabel;
    private readonly bool _isStale;

    public AccountFleetCard(
        QuotaAccountSnapshot account,
        bool canMoveUp,
        bool canMoveDown,
        DateTimeOffset now)
    {
        _fiveHour = account.FiveHour;
        _weekly = account.Weekly;
        _isStale = IsStaleForDisplay(account);
        AutoSize = false;
        Height = 292;
        BackColor = UiTheme.Surface;
        Padding = new Padding(UiTheme.Space3, 22, UiTheme.Space3, UiTheme.Space2);
        Text = account.Profile.DisplayName;

        var table = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            RowCount = 7
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var row = 0; row < 7; row++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 7f));
        }
        AddRow(
            table,
            0,
            "이메일",
            account.Account?.Email ?? account.Profile.Email ?? "정보 없음");
        AddRow(
            table,
            1,
            "Plan",
            account.Account?.PlanType ?? account.Profile.PlanType ?? "정보 없음");
        AddRow(
            table,
            2,
            "인증 상태",
            FormatAuthenticationStatus(account),
            account.Status is AccountFleetStatus.AuthenticationRequired
                ? UiSemanticTextRole.Danger
                : account.Status is AccountFleetStatus.Connected && !IsStaleForDisplay(account)
                    ? UiSemanticTextRole.Success
                    : UiSemanticTextRole.Primary);
        AddRow(
            table,
            3,
            "데이터 상태",
            FormatDataStatus(account),
            IsStaleForDisplay(account)
                ? UiSemanticTextRole.Warning
                : account.Status is AccountFleetStatus.Connected
                    ? UiSemanticTextRole.Success
                    : UiSemanticTextRole.Primary);

        _fiveHourValueLabel = CreateValueLabel();
        _weeklyValueLabel = CreateValueLabel();
        _creditValueLabel = CreateValueLabel();
        if (_isStale)
        {
            UiStyles.ApplyLabel(_fiveHourValueLabel, UiSemanticTextRole.Warning);
            UiStyles.ApplyLabel(_weeklyValueLabel, UiSemanticTextRole.Warning);
            UiStyles.ApplyLabel(_creditValueLabel, UiSemanticTextRole.Warning);
        }
        AddValueRow(table, 4, "5시간 Codex 한도", _fiveHourValueLabel);
        AddValueRow(table, 5, "주간 한도", _weeklyValueLabel);
        AddValueRow(table, 6, "Reset Credit", _creditValueLabel);

        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false
        };
        var removeButton = CreateButton("제거");
        UiStyles.ApplyButton(removeButton, UiButtonStyle.Danger);
        removeButton.Click += (_, _) => RemoveRequested?.Invoke(
            this,
            new AccountFleetProfileEventArgs(account.Profile.ProfileId));
        var renameButton = CreateButton("이름 변경");
        UiStyles.ApplyButton(renameButton, UiButtonStyle.Secondary);
        renameButton.Click += (_, _) =>
        {
            using var dialog = new AccountNameDialog(account.Profile.DisplayName);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                RenameRequested?.Invoke(
                    this,
                    new AccountFleetRenameEventArgs(
                        account.Profile.ProfileId,
                        dialog.DisplayName));
            }
        };
        var moveDownButton = CreateButton("아래로");
        UiStyles.ApplyButton(moveDownButton, UiButtonStyle.Ghost);
        moveDownButton.Enabled = canMoveDown;
        moveDownButton.Click += (_, _) => MoveRequested?.Invoke(
            this,
            new AccountFleetMoveEventArgs(account.Profile.ProfileId, 1));
        var moveUpButton = CreateButton("위로");
        UiStyles.ApplyButton(moveUpButton, UiButtonStyle.Ghost);
        moveUpButton.Enabled = canMoveUp;
        moveUpButton.Click += (_, _) => MoveRequested?.Invoke(
            this,
            new AccountFleetMoveEventArgs(account.Profile.ProfileId, -1));
        var loginButton = CreateButton(
            account.Status == AccountFleetStatus.AuthenticationRequired
                ? "다시 로그인"
                : "로그인");
        UiStyles.ApplyButton(loginButton, UiButtonStyle.Primary);
        loginButton.Enabled = account.Status != AccountFleetStatus.CleanupPending;
        loginButton.Click += (_, _) => LoginRequested?.Invoke(
            this,
            new AccountFleetProfileEventArgs(account.Profile.ProfileId));
        if (!string.IsNullOrWhiteSpace(account.StatusDetail))
        {
            var detailsButton = CreateButton("상세");
            UiStyles.ApplyButton(detailsButton, UiButtonStyle.Ghost);
            detailsButton.AccessibleName = "계정 상태 상세 진단";
            detailsButton.AccessibleDescription = account.StatusDetail;
            detailsButton.Click += (_, _) =>
            {
                using var dialog = new AccountFleetStatusDetailDialog(
                    account.Profile.DisplayName,
                    account.StatusDetail);
                dialog.ShowDialog(FindForm());
            };
            actions.Controls.Add(detailsButton);
        }
        actions.Controls.Add(removeButton);
        actions.Controls.Add(renameButton);
        actions.Controls.Add(moveDownButton);
        actions.Controls.Add(moveUpButton);
        actions.Controls.Add(loginButton);

        Controls.Add(table);
        Controls.Add(actions);
        RenderQuotaValues(now);
        _creditValueLabel.Text = FormatCredits(
            account.ResetCredits,
            _isStale);
    }

    public event EventHandler<AccountFleetProfileEventArgs>? LoginRequested;
    public event EventHandler<AccountFleetRenameEventArgs>? RenameRequested;
    public event EventHandler<AccountFleetMoveEventArgs>? MoveRequested;
    public event EventHandler<AccountFleetProfileEventArgs>? RemoveRequested;

    public void UpdateCountdown(DateTimeOffset now) => RenderQuotaValues(now);

    private void RenderQuotaValues(DateTimeOffset now)
    {
        _fiveHourValueLabel.Text = FormatQuota(_fiveHour, now, _isStale);
        _weeklyValueLabel.Text = FormatQuota(_weekly, now, _isStale);
    }

    private static void AddRow(
        TableLayoutPanel table,
        int row,
        string title,
        string value,
        UiSemanticTextRole role = UiSemanticTextRole.Primary)
    {
        var titleLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(0, UiTheme.Space1, UiTheme.Space2, 2),
            Font = UiTheme.SmallSemiboldFont,
            Text = title
        };
        UiStyles.ApplyLabel(titleLabel, UiSemanticTextRole.Secondary);
        var valueLabel = CreateValueLabel();
        UiStyles.ApplyLabel(valueLabel, role);
        valueLabel.Text = value;
        table.Controls.Add(titleLabel, 0, row);
        table.Controls.Add(valueLabel, 1, row);
    }

    private static void AddValueRow(
        TableLayoutPanel table,
        int row,
        string title,
        Label valueLabel)
    {
        var titleLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(0, UiTheme.Space1, UiTheme.Space2, 2),
            Font = UiTheme.SmallSemiboldFont,
            Text = title
        };
        UiStyles.ApplyLabel(titleLabel, UiSemanticTextRole.Secondary);
        table.Controls.Add(titleLabel, 0, row);
        table.Controls.Add(valueLabel, 1, row);
    }

    private static Label CreateValueLabel()
    {
        var label = new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(0, UiTheme.Space1, 0, 2),
            Font = UiTheme.BodyFont
        };
        UiStyles.ApplyLabel(label, UiSemanticTextRole.Primary);
        return label;
    }

    private static Button CreateButton(string text) => new()
    {
        AutoSize = true,
        Text = text
    };

    private static string FormatAuthenticationStatus(QuotaAccountSnapshot account)
    {
        return account.Status == AccountFleetStatus.Connected && !account.IsStale
            ? "정상 · 실시간"
            : account.Status switch
        {
            AccountFleetStatus.Connected => "정상",
            AccountFleetStatus.PendingLogin => "로그인 대기",
            AccountFleetStatus.AuthenticationRequired => "로그아웃됨 · 다시 로그인 필요",
            AccountFleetStatus.CleanupPending => "정리 보류 · 인증 정보 삭제 확인 필요",
            AccountFleetStatus.IdentityConflict => "identity 충돌 · 갱신 보류",
            AccountFleetStatus.IdentityUnavailable => "identity 정보 없음 · 등록 보류",
            AccountFleetStatus.QueryFailed => "조회 실패",
            AccountFleetStatus.CliMissing => "Codex CLI 없음",
            _ => "조회 중"
        };
    }

    private static string FormatDataStatus(QuotaAccountSnapshot account)
    {
        if (IsStaleForDisplay(account))
        {
            return account.LastSuccessfulQueryAt is { } lastSuccessful
                ? $"마지막 정상 조회 데이터 · 마지막 정상 확인 {FormatDateTime(lastSuccessful)}"
                : "현재 데이터 미확인";
        }

        return account.Status == AccountFleetStatus.Connected
            ? "실시간 데이터"
            : "데이터 미확인";
    }

    private static bool IsStaleForDisplay(QuotaAccountSnapshot account) =>
        account.IsStale ||
        (account.Status == AccountFleetStatus.AuthenticationRequired &&
         (account.LastSuccessfulQueryAt is not null ||
          account.FiveHour is not null ||
          account.Weekly is not null ||
          account.ResetCredits is not null));

    private static string FormatQuota(
        QuotaWindowSnapshot? quota,
        DateTimeOffset now,
        bool isStale)
    {
        if (quota is null)
        {
            return "정보 없음";
        }

        if (isStale)
        {
            return FormatStaleQuota(quota, now);
        }

        var usage = quota.UsedPercent is double used
            ? $"사용 {FormatPercent(used)}"
            : quota.RemainingPercent is double remaining
                ? $"잔여 {FormatPercent(remaining)}"
                : "사용률 정보 없음";
        var remainingText = quota.UsedPercent is not null &&
                            quota.RemainingPercent is double remainingPercent
            ? $" · 잔여 {FormatPercent(remainingPercent)}"
            : string.Empty;
        var reset = quota.ResetTimingState == QuotaResetTimingState.NotStartedUnknown
            ? quota.ResetTimingNote ?? "미개시 / 초기화 시각 미확정"
            : quota.ResetsAt is { } resetsAt
                ? $"초기화 {FormatDateTime(resetsAt)} · {FormatCountdown(resetsAt, now)}"
                : "초기화 시각 정보 없음";
        return $"{usage}{remainingText} · {reset}";
    }

    private static string FormatStaleQuota(
        QuotaWindowSnapshot quota,
        DateTimeOffset now)
    {
        var observed = quota.RemainingPercent is double remaining
            ? $"마지막 확인 잔여 {FormatPercent(remaining)}"
            : quota.UsedPercent is double used
                ? $"마지막 확인 사용 {FormatPercent(used)}"
                : "마지막 확인 사용률 정보 없음";
        var reset = quota.ResetTimingState == QuotaResetTimingState.NotStartedUnknown
            ? "초기화 예정 시각 미확정 · 현재 상태 미확인"
            : quota.ResetsAt is not { } resetsAt
                ? "초기화 예정 시각 정보 없음 · 현재 상태 미확인"
                : resetsAt <= now
                    ? "초기화 예정 시각 경과 · 현재 상태 미확인"
                    : $"초기화 예정 {FormatResetDateTime(resetsAt)} · {FormatCountdown(resetsAt, now)}";
        return $"{observed} · {reset}";
    }

    private static string FormatCredits(
        ResetCreditCollection? credits,
        bool isStale)
    {
        if (credits is null)
        {
            return isStale
                ? "마지막 확인 개수 정보 없음 · 상세 만료 시각 정보 없음"
                : "사용 가능 개수 정보 없음 · 상세 만료 시각 정보 없음";
        }

        var count = credits.AvailableCount is long available
            ? isStale
                ? $"마지막 확인 {available}개"
                : $"사용 가능 {available}개"
            : isStale
                ? "마지막 확인 개수 정보 없음"
                : "사용 가능 개수 정보 없음";
        var expiries = credits.Credits?
            .Select(credit => credit.ExpiresAtLocal)
            .Where(value => value is not null)
            .Select(value => FormatDateTime(value!.Value))
            .ToArray() ?? Array.Empty<string>();
        var details = expiries.Length == 0
            ? "상세 만료 시각 미제공"
            : $"만료 {string.Join(", ", expiries)}";
        return $"{count} · {details}";
    }

    private static string FormatPercent(double value) =>
        value.ToString("0.#", CultureInfo.CurrentCulture) + "%";

    private static string FormatCountdown(
        DateTimeOffset resetsAt,
        DateTimeOffset now)
    {
        var remaining = resetsAt - now;
        if (remaining <= TimeSpan.Zero)
        {
            return "이미 지남";
        }

        var days = (int)remaining.TotalDays;
        var hours = remaining.Hours;
        var minutes = remaining.Minutes;
        var seconds = remaining.Seconds;
        if (days > 0)
        {
            return $"{days}일 {hours}시간 후";
        }

        if (hours > 0)
        {
            return $"{hours}시간 {minutes}분 후";
        }

        return minutes > 0
            ? $"{minutes}분 {seconds}초 후"
            : $"{seconds}초 후";
    }

    private static string FormatDateTime(DateTimeOffset value) =>
        value.ToLocalTime().ToString(
            "yyyy-MM-dd HH:mm:ss zzz",
            CultureInfo.CurrentCulture);

    private static string FormatResetDateTime(DateTimeOffset value) =>
        value.ToLocalTime().ToString(
            "yyyy-MM-dd HH:mm",
            CultureInfo.CurrentCulture);
}

internal sealed class AccountFleetStatusDetailDialog : Form
{
    public AccountFleetStatusDetailDialog(string accountName, string? statusDetail)
    {
        Text = $"{accountName} · 상태 상세";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(520, 180);

        var detailLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Top,
            Padding = new Padding(UiTheme.Space2),
            Font = UiTheme.SmallSemiboldFont,
            Text = "StatusDetail / 원시 진단 정보"
        };
        UiStyles.ApplyLabel(detailLabel, UiSemanticTextRole.Secondary);
        var detailTextBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Text = statusDetail ?? "상세 진단 정보가 없습니다."
        };
        var closeButton = new Button
        {
            AutoSize = true,
            DialogResult = DialogResult.Cancel,
            Text = "닫기"
        };
        UiStyles.ApplyButton(closeButton, UiButtonStyle.Secondary);
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft
        };
        buttons.Controls.Add(closeButton);
        Controls.Add(detailTextBox);
        Controls.Add(buttons);
        Controls.Add(detailLabel);
        CancelButton = closeButton;
        UiStyles.ApplyForm(this);
        BackColor = UiTheme.WorkspaceBackground;
    }
}

internal sealed class AccountNameDialog : Form
{
    private readonly TextBox _textBox;

    public AccountNameDialog(string initialName)
    {
        Text = "계정 이름 변경";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(360, 120);

        _textBox = new TextBox
        {
            Dock = DockStyle.Top,
            Text = initialName,
            MaxLength = 80
        };
        UiStyles.ApplyInput(_textBox);
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft
        };
        var cancel = new Button
        {
            AutoSize = true,
            DialogResult = DialogResult.Cancel,
            Text = "취소"
        };
        UiStyles.ApplyButton(cancel, UiButtonStyle.Ghost);
        var accept = new Button
        {
            AutoSize = true,
            DialogResult = DialogResult.OK,
            Text = "확인"
        };
        UiStyles.ApplyButton(accept, UiButtonStyle.Primary);
        accept.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_textBox.Text))
            {
                DialogResult = DialogResult.None;
                MessageBox.Show(
                    this,
                    "계정 이름을 입력하세요.",
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(accept);
        Controls.Add(_textBox);
        Controls.Add(buttons);
        AcceptButton = accept;
        CancelButton = cancel;
        UiStyles.ApplyForm(this);
        BackColor = UiTheme.WorkspaceBackground;
    }

    public string DisplayName => _textBox.Text.Trim();
}
