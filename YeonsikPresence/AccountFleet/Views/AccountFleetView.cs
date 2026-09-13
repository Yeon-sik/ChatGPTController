using System.Drawing;
using System.Globalization;
using System.Linq;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;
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

    public AccountFleetView()
    {
        BackColor = SystemColors.Control;
        Dock = DockStyle.Fill;

        var root = new TableLayoutPanel
        {
            ColumnCount = 1,
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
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
        addButton.Click += (_, _) => AddAccountRequested?.Invoke(this, EventArgs.Empty);
        _independentAccountButton = new Button
        {
            AccessibleName = "독립 모니터링 계정 추가",
            AutoSize = true,
            Text = "독립 모니터링 계정 추가",
            Visible = false
        };
        _independentAccountButton.Click += (_, _) =>
            IndependentAccountRequested?.Invoke(this, EventArgs.Empty);
        var refreshButton = new Button
        {
            AccessibleName = "계정 새로고침",
            AutoSize = true,
            Text = "새로고침"
        };
        refreshButton.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);
        toolbar.Controls.Add(addButton);
        toolbar.Controls.Add(_independentAccountButton);
        toolbar.Controls.Add(refreshButton);

        _summaryLabel = new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(3, 8, 3, 3),
            Text = "계정 0개 · 조회 대기"
        };
        _noticeLabel = new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            ForeColor = Color.DarkGoldenrod,
            Padding = new Padding(3, 8, 3, 3),
            Visible = false
        };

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
            BackColor = Color.FromArgb(245, 245, 245),
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            Padding = new Padding(8),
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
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

internal sealed class AccountFleetCard : GroupBox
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
        _isStale = account.IsStale;
        AutoSize = false;
        Height = 250;
        Padding = new Padding(8, 18, 8, 8);
        Text = account.Profile.DisplayName;

        var table = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            RowCount = 6
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var row = 0; row < 5; row++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 17));
        }

        table.RowStyles.Add(new RowStyle(SizeType.Percent, 15));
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
            "인증/조회 상태",
            FormatStatus(account),
            account.Status is AccountFleetStatus.Connected && !account.IsStale
                ? Color.ForestGreen
                : account.Status is AccountFleetStatus.AuthenticationRequired
                    ? Color.Firebrick
                    : account.IsStale
                        ? Color.DarkGoldenrod
                        : SystemColors.ControlText);

        _fiveHourValueLabel = CreateValueLabel();
        _weeklyValueLabel = CreateValueLabel();
        _creditValueLabel = CreateValueLabel();
        AddValueRow(table, 3, "5시간 Codex 한도", _fiveHourValueLabel);
        AddValueRow(table, 4, "주간 한도", _weeklyValueLabel);
        AddValueRow(table, 5, "Reset Credit", _creditValueLabel);

        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false
        };
        var removeButton = CreateButton("제거");
        removeButton.Click += (_, _) => RemoveRequested?.Invoke(
            this,
            new AccountFleetProfileEventArgs(account.Profile.ProfileId));
        var renameButton = CreateButton("이름 변경");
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
        moveDownButton.Enabled = canMoveDown;
        moveDownButton.Click += (_, _) => MoveRequested?.Invoke(
            this,
            new AccountFleetMoveEventArgs(account.Profile.ProfileId, 1));
        var moveUpButton = CreateButton("위로");
        moveUpButton.Enabled = canMoveUp;
        moveUpButton.Click += (_, _) => MoveRequested?.Invoke(
            this,
            new AccountFleetMoveEventArgs(account.Profile.ProfileId, -1));
        var loginButton = CreateButton(
            account.Status == AccountFleetStatus.AuthenticationRequired
                ? "다시 로그인"
                : "로그인");
        loginButton.Enabled = account.Status != AccountFleetStatus.CleanupPending;
        loginButton.Click += (_, _) => LoginRequested?.Invoke(
            this,
            new AccountFleetProfileEventArgs(account.Profile.ProfileId));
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
            account.IsStale);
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
        Color? color = null)
    {
        var titleLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 4, 8, 2),
            Text = title
        };
        var valueLabel = CreateValueLabel();
        valueLabel.ForeColor = color ?? SystemColors.ControlText;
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
            Padding = new Padding(0, 4, 8, 2),
            Text = title
        };
        table.Controls.Add(titleLabel, 0, row);
        table.Controls.Add(valueLabel, 1, row);
    }

    private static Label CreateValueLabel() => new()
    {
        AutoEllipsis = true,
        Dock = DockStyle.Fill,
        Padding = new Padding(0, 4, 0, 2)
    };

    private static Button CreateButton(string text) => new()
    {
        AutoSize = true,
        Text = text
    };

    private static string FormatStatus(QuotaAccountSnapshot account)
    {
        var status = account.Status == AccountFleetStatus.Connected &&
                     !account.IsStale
            ? "정상 · 실시간"
            : account.Status switch
        {
            AccountFleetStatus.Connected => "정상",
            AccountFleetStatus.PendingLogin => "로그인 대기",
            AccountFleetStatus.AuthenticationRequired => "인증 만료 · 다시 로그인 필요",
            AccountFleetStatus.CleanupPending => "정리 보류 · 인증 정보 삭제 확인 필요",
            AccountFleetStatus.IdentityConflict => "identity 충돌 · 갱신 보류",
            AccountFleetStatus.IdentityUnavailable => "identity 정보 없음 · 등록 보류",
            AccountFleetStatus.QueryFailed => "조회 실패",
            AccountFleetStatus.CliMissing => "Codex CLI 없음",
            _ => "조회 중"
        };
        if (account.IsStale)
        {
            status = account.Status == AccountFleetStatus.AuthenticationRequired &&
                     account.LastSuccessfulQueryAt is not null
                ? "모니터링 인증 만료 · 저장된 데이터 표시"
                : account.LastSuccessfulQueryAt is { } lastSuccessful
                    ? $"마지막 정상 데이터 · {FormatDateTime(lastSuccessful)}"
                    : $"{status} · 현재 데이터 미확인";
        }

        return string.IsNullOrWhiteSpace(account.StatusDetail)
            ? status
            : $"{status} · {account.StatusDetail}";
    }

    private static string FormatQuota(
        QuotaWindowSnapshot? quota,
        DateTimeOffset now,
        bool isStale)
    {
        if (quota is null)
        {
            return "정보 없음";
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
                ? isStale && resetsAt <= now
                    ? $"초기화 {FormatDateTime(resetsAt)} · 초기화 시각 경과 · 현재 사용량 미확인"
                    : $"초기화 {FormatDateTime(resetsAt)} · {FormatCountdown(resetsAt, now)}"
                : "초기화 시각 정보 없음";
        return $"{usage}{remainingText} · {reset}";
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
        var accept = new Button
        {
            AutoSize = true,
            DialogResult = DialogResult.OK,
            Text = "확인"
        };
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
    }

    public string DisplayName => _textBox.Text.Trim();
}
