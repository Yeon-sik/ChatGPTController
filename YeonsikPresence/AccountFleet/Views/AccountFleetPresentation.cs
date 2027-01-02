using System.Drawing.Drawing2D;
using System.Globalization;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;
using Timer = System.Windows.Forms.Timer;

namespace YeonsikPresence.AccountFleet.Views;

internal static class AccountFleetPresentation
{
    private static readonly Color[] CardColors =
    [
        Color.FromArgb(255, 205, 210),
        Color.FromArgb(255, 224, 178),
        Color.FromArgb(255, 245, 157),
        Color.FromArgb(200, 230, 201),
        Color.FromArgb(187, 222, 251),
        Color.FromArgb(197, 202, 233),
        Color.FromArgb(225, 190, 231)
    ];

    private static readonly TimeZoneInfo KoreaTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Korea Standard Time");

    public static Color TextColor { get; } = Color.FromArgb(28, 28, 30);

    public static Color GetCardColor(int index) =>
        CardColors[Math.Abs(index % CardColors.Length)];

    public static string GetDisplayName(QuotaAccountSnapshot account)
    {
        if (!string.IsNullOrWhiteSpace(account.Profile.DisplayName))
        {
            return account.Profile.DisplayName.Trim();
        }

        var email = GetEmail(account);
        return string.IsNullOrWhiteSpace(email) ? "새 계정" : email.Trim();
    }

    public static string? GetEmail(QuotaAccountSnapshot account) =>
        FirstNonEmpty(account.Account?.Email, account.Profile.Email);

    public static string? GetPlan(QuotaAccountSnapshot account) =>
        FirstNonEmpty(account.Account?.PlanType, account.Profile.PlanType);

    public static string FormatShortStatus(
        QuotaAccountSnapshot account,
        DateTimeOffset now)
    {
        return account.Status switch
        {
            AccountFleetStatus.PendingLogin => "로그인 대기",
            AccountFleetStatus.Connecting => "로그인 대기",
            AccountFleetStatus.AuthenticationRequired => "로그인 필요",
            AccountFleetStatus.QueryFailed => "조회 실패",
            AccountFleetStatus.CleanupPending => "로그인 필요",
            AccountFleetStatus.IdentityConflict => "계정 확인 필요",
            AccountFleetStatus.IdentityUnavailable => "계정 확인 필요",
            AccountFleetStatus.CliMissing => "조회 실패",
            AccountFleetStatus.Connected when IsStaleForDisplay(account) =>
                "데이터 오래됨",
            AccountFleetStatus.Connected when HasElapsedReset(account, now) =>
                "리셋됨/만료",
            AccountFleetStatus.Connected => "정상",
            _ => "조회 중"
        };
    }

    public static bool IsStaleForDisplay(QuotaAccountSnapshot account) =>
        account.IsStale ||
        (account.Status == AccountFleetStatus.AuthenticationRequired &&
         (account.LastSuccessfulQueryAt is not null ||
          account.FiveHour is not null ||
          account.Weekly is not null ||
          account.ResetCredits is not null));

    public static string FormatRemaining(
        QuotaWindowSnapshot? quota,
        bool isStale)
    {
        if (quota?.RemainingPercent is not double remaining)
        {
            return isStale ? "마지막 확인 잔여 —" : "잔여 —";
        }

        var value = FormatPercent(remaining);
        return isStale ? $"마지막 확인 잔여 {value}" : $"잔여 {value}";
    }

    public static int? GetProgressValue(QuotaWindowSnapshot? quota) =>
        quota?.RemainingPercent is double remaining
            ? (int)Math.Round(Math.Clamp(remaining, 0d, 100d))
            : null;

    public static string FormatCardReset(
        QuotaWindowSnapshot? quota,
        DateTimeOffset now,
        bool isStale)
    {
        if (quota is null)
        {
            return "리셋 —";
        }

        if (quota.ResetTimingState == QuotaResetTimingState.NotStartedUnknown)
        {
            return "리셋 미확정";
        }

        if (quota.ResetsAt is not { } resetsAt)
        {
            return "리셋 시각 없음";
        }

        if (isStale)
        {
            return resetsAt <= now
                ? "예정 시각 경과 · 현재 미확인"
                : $"이전 예정 {FormatKst(resetsAt)}";
        }

        return $"리셋 {FormatKst(resetsAt)}";
    }

    public static string FormatCreditCount(
        ResetCreditCollection? credits,
        bool isStale)
    {
        if (credits?.AvailableCount is not long count)
        {
            return isStale ? "마지막 확인 개수 —" : "남은 개수 —";
        }

        return isStale ? $"마지막 확인 {count}개" : $"남은 {count}개";
    }

    public static string FormatNearestCreditExpiry(
        ResetCreditCollection? credits,
        bool isStale)
    {
        DateTimeOffset? expiry = credits?.Credits?
            .Select(credit => credit.ExpiresAtLocal)
            .Where(value => value is not null)
            .Select(value => (DateTimeOffset?)value!.Value)
            .OrderBy(value => value)
            .FirstOrDefault();
        if (expiry is null)
        {
            return "만료 시각 없음";
        }

        var prefix = isStale ? "이전 만료" : "가까운 만료";
        return $"{prefix} {FormatKst(expiry.Value)}";
    }

    public static string FormatAuthenticationStatus(QuotaAccountSnapshot account) =>
        account.Status switch
        {
            AccountFleetStatus.Connected => "인증됨",
            AccountFleetStatus.PendingLogin => "로그인 대기",
            AccountFleetStatus.Connecting => "로그인 확인 중",
            AccountFleetStatus.AuthenticationRequired => "로그아웃 / 로그인 필요",
            AccountFleetStatus.CleanupPending => "인증 정보 정리 보류",
            AccountFleetStatus.IdentityConflict => "계정 identity 충돌",
            AccountFleetStatus.IdentityUnavailable => "계정 identity 확인 불가",
            AccountFleetStatus.QueryFailed => "조회 실패",
            AccountFleetStatus.CliMissing => "Codex CLI 없음",
            _ => "확인 중"
        };

    public static string FormatDataStatus(QuotaAccountSnapshot account)
    {
        if (IsStaleForDisplay(account))
        {
            return account.LastSuccessfulQueryAt is { } lastSuccessful
                ? $"데이터 오래됨 · 마지막 정상 조회 {FormatKst(lastSuccessful)}"
                : "데이터 오래됨 · 마지막 정상 조회 시각 없음";
        }

        return account.Status == AccountFleetStatus.Connected
            ? "최신 snapshot"
            : "현재 데이터 미확인";
    }

    public static string FormatWindowDetail(
        QuotaWindowSnapshot? quota,
        DateTimeOffset now,
        bool isStale)
    {
        if (quota is null)
        {
            return "사용률 —  ·  잔여율 —\r\nreset 시각 정보 없음  ·  countdown —";
        }

        var observedPrefix = isStale ? "마지막 확인 " : string.Empty;
        var used = quota.UsedPercent is double usedPercent
            ? FormatPercent(usedPercent)
            : "—";
        var remaining = quota.RemainingPercent is double remainingPercent
            ? FormatPercent(remainingPercent)
            : "—";
        var reset = FormatDetailedReset(quota, now, isStale);
        return $"{observedPrefix}사용률 {used}  ·  {observedPrefix}잔여율 {remaining}\r\n{reset}";
    }

    public static string FormatCreditDetails(
        ResetCreditCollection? credits,
        bool isStale)
    {
        var lines = new List<string>
        {
            FormatCreditCount(credits, isStale)
        };
        if (credits?.Credits is not { Count: > 0 })
        {
            lines.Add("만료 목록 없음");
            return string.Join(Environment.NewLine, lines);
        }

        for (var index = 0; index < credits.Credits.Count; index++)
        {
            var credit = credits.Credits[index];
            var title = string.IsNullOrWhiteSpace(credit.Title)
                ? $"Credit {index + 1}"
                : credit.Title.Trim();
            var status = string.IsNullOrWhiteSpace(credit.Status)
                ? string.Empty
                : $" · {credit.Status.Trim()}";
            var expiry = credit.ExpiresAtLocal is { } expiresAt
                ? FormatKst(expiresAt)
                : "만료 시각 없음";
            lines.Add($"{title}{status} · {expiry}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    public static string FormatKst(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, KoreaTimeZone)
            .ToString("MM/dd HH:mm:ss", CultureInfo.CurrentCulture) +
        " (KST)";

    public static string FormatCountdown(
        DateTimeOffset target,
        DateTimeOffset now)
    {
        var remaining = target - now;
        if (remaining <= TimeSpan.Zero)
        {
            return "이미 지남";
        }

        var days = (int)remaining.TotalDays;
        if (days > 0)
        {
            return $"{days}일 {remaining.Hours}시간 후";
        }

        if (remaining.Hours > 0)
        {
            return $"{remaining.Hours}시간 {remaining.Minutes}분 후";
        }

        return remaining.Minutes > 0
            ? $"{remaining.Minutes}분 {remaining.Seconds}초 후"
            : $"{remaining.Seconds}초 후";
    }

    private static bool HasElapsedReset(
        QuotaAccountSnapshot account,
        DateTimeOffset now) =>
        HasElapsedReset(account.FiveHour, now) ||
        HasElapsedReset(account.Weekly, now);

    private static bool HasElapsedReset(
        QuotaWindowSnapshot? quota,
        DateTimeOffset now) =>
        quota is
        {
            ResetTimingState: not QuotaResetTimingState.NotStartedUnknown,
            ResetsAt: { } resetsAt
        } && resetsAt <= now;

    private static string FormatDetailedReset(
        QuotaWindowSnapshot quota,
        DateTimeOffset now,
        bool isStale)
    {
        if (quota.ResetTimingState == QuotaResetTimingState.NotStartedUnknown)
        {
            return quota.ResetTimingNote ?? "미개시 / reset 시각 미확정";
        }

        if (quota.ResetsAt is not { } resetsAt)
        {
            return "reset 시각 정보 없음  ·  countdown —";
        }

        if (isStale && resetsAt <= now)
        {
            return $"이전 reset 예정 {FormatKst(resetsAt)}  ·  예정 시각 경과 / 현재 상태 미확인";
        }

        var prefix = isStale ? "이전 reset 예정" : "reset";
        return $"{prefix} {FormatKst(resetsAt)}  ·  {FormatCountdown(resetsAt, now)}";
    }

    private static string FormatPercent(double value) =>
        value.ToString("0.#", CultureInfo.CurrentCulture) + "%";

    private static string? FirstNonEmpty(string? preferred, string? fallback) =>
        !string.IsNullOrWhiteSpace(preferred)
            ? preferred.Trim()
            : !string.IsNullOrWhiteSpace(fallback)
                ? fallback.Trim()
                : null;
}

internal sealed class AccountFleetCard : Panel
{
    private const int CardSize = 272;
    private const int CornerRadius = 18;
    private QuotaAccountSnapshot _account;
    private Color _cardColor;
    private bool _isStale;
    private readonly Label _nameLabel;
    private readonly Label _statusLabel;
    private readonly Label _creditCountLabel;
    private readonly Label _creditExpiryLabel;
    private readonly QuotaCardBlock _fiveHourBlock;
    private readonly QuotaCardBlock _weeklyBlock;

    public AccountFleetCard(
        QuotaAccountSnapshot account,
        Color cardColor,
        DateTimeOffset now)
    {
        _account = account;
        _cardColor = cardColor;
        _isStale = AccountFleetPresentation.IsStaleForDisplay(account);
        AutoSize = false;
        BackColor = cardColor;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        Margin = new Padding(8);
        MaximumSize = new Size(CardSize, CardSize);
        MinimumSize = new Size(CardSize, CardSize);
        Padding = new Padding(16, 14, 16, 12);
        Size = new Size(CardSize, CardSize);

        var displayName = AccountFleetPresentation.GetDisplayName(account);
        AccessibleName = $"{displayName} 계정 카드";
        AccessibleRole = AccessibleRole.PushButton;

        var root = new TableLayoutPanel
        {
            BackColor = Color.Transparent,
            ColumnCount = 1,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            RowCount = 5
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _nameLabel = new Label
        {
            AutoEllipsis = true,
            BackColor = Color.Transparent,
            Dock = DockStyle.Fill,
            Font = new Font(UiTheme.BodySemiboldFont.FontFamily, 12f, FontStyle.Bold),
            ForeColor = AccountFleetPresentation.TextColor,
            Text = displayName,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _statusLabel = CreateLabel(UiTheme.SmallSemiboldFont);
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _fiveHourBlock = new QuotaCardBlock("5시간 한도", cardColor);
        _weeklyBlock = new QuotaCardBlock("7일 한도", cardColor);

        var creditPanel = new TableLayoutPanel
        {
            BackColor = Color.Transparent,
            ColumnCount = 1,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 0, 0),
            RowCount = 2
        };
        creditPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        creditPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        _creditCountLabel = CreateLabel(UiTheme.SmallSemiboldFont);
        _creditExpiryLabel = CreateLabel(UiTheme.SmallFont);
        creditPanel.Controls.Add(_creditCountLabel, 0, 0);
        creditPanel.Controls.Add(_creditExpiryLabel, 0, 1);

        root.Controls.Add(_nameLabel, 0, 0);
        root.Controls.Add(_statusLabel, 0, 1);
        root.Controls.Add(_fiveHourBlock, 0, 2);
        root.Controls.Add(_weeklyBlock, 0, 3);
        root.Controls.Add(creditPanel, 0, 4);
        Controls.Add(root);

        WireDetailClick(this);
        Update(account, cardColor, now);
        ApplyAccountFleetStyle();
    }

    public event EventHandler? DetailRequested;

    public Guid ProfileId => _account.Profile.ProfileId;

    public QuotaAccountSnapshot Account => _account;

    public void Update(
        QuotaAccountSnapshot account,
        Color cardColor,
        DateTimeOffset now)
    {
        _account = account;
        _isStale = AccountFleetPresentation.IsStaleForDisplay(account);
        SetCardColor(cardColor);

        var displayName = AccountFleetPresentation.GetDisplayName(account);
        SetTextIfChanged(_nameLabel, displayName);
        AccessibleName = $"{displayName} 계정 카드";
        UpdateCountdown(now);
        _fiveHourBlock.Render(account.FiveHour, now, _isStale);
        _weeklyBlock.Render(account.Weekly, now, _isStale);
        SetTextIfChanged(
            _creditCountLabel,
            "Reset Credit · " +
            AccountFleetPresentation.FormatCreditCount(account.ResetCredits, _isStale));
        SetTextIfChanged(
            _creditExpiryLabel,
            AccountFleetPresentation.FormatNearestCreditExpiry(
                account.ResetCredits,
                _isStale));
    }

    public void UpdateCountdown(DateTimeOffset now)
    {
        var status = AccountFleetPresentation.FormatShortStatus(_account, now);
        SetTextIfChanged(_statusLabel, $"상태 · {status}");
        if (!string.Equals(AccessibleDescription, status, StringComparison.Ordinal))
        {
            AccessibleDescription = status;
        }

        _fiveHourBlock.UpdateResetState(_account.FiveHour, now, _isStale);
        _weeklyBlock.UpdateResetState(_account.Weekly, now, _isStale);
    }

    private void SetCardColor(Color cardColor)
    {
        if (_cardColor == cardColor)
        {
            return;
        }

        _cardColor = cardColor;
        BackColor = cardColor;
        _fiveHourBlock.SetCardColor(cardColor);
        _weeklyBlock.SetCardColor(cardColor);
        Invalidate();
    }

    private static void SetTextIfChanged(Label label, string text)
    {
        if (!string.Equals(label.Text, text, StringComparison.Ordinal))
        {
            label.Text = text;
        }
    }

    public void ApplyAccountFleetStyle()
    {
        BackColor = _cardColor;
        ApplyStyle(this);
        Invalidate();
    }

    protected override void OnResize(EventArgs eventArgs)
    {
        base.OnResize(eventArgs);
        using var path = CreateRoundedPath(ClientRectangle, CornerRadius);
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        eventArgs.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var backgroundPath = CreateRoundedPath(
            new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)),
            CornerRadius);
        using var brush = new SolidBrush(_cardColor);
        using var pen = new Pen(Color.FromArgb(65, AccountFleetPresentation.TextColor));
        eventArgs.Graphics.FillPath(brush, backgroundPath);
        eventArgs.Graphics.DrawPath(pen, backgroundPath);
    }

    private static Label CreateLabel(Font font) => new()
    {
        AutoEllipsis = true,
        BackColor = Color.Transparent,
        Dock = DockStyle.Fill,
        Font = font,
        ForeColor = AccountFleetPresentation.TextColor,
        TextAlign = ContentAlignment.MiddleLeft
    };

    private void WireDetailClick(Control control)
    {
        control.Cursor = Cursors.Hand;
        control.Click += (_, _) => DetailRequested?.Invoke(this, EventArgs.Empty);
        foreach (Control child in control.Controls)
        {
            WireDetailClick(child);
        }
    }

    private static void ApplyStyle(Control control)
    {
        control.ForeColor = AccountFleetPresentation.TextColor;
        if (control is Label or TableLayoutPanel or QuotaCardBlock)
        {
            control.BackColor = Color.Transparent;
        }

        foreach (Control child in control.Controls)
        {
            ApplyStyle(child);
        }
    }

    private static GraphicsPath CreateRoundedPath(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }

        var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class QuotaCardBlock : TableLayoutPanel
    {
        private readonly Label _remainingLabel;
        private readonly AccountQuotaProgressBar _progressBar;
        private readonly Label _resetLabel;

        public QuotaCardBlock(string title, Color cardColor)
        {
            BackColor = Color.Transparent;
            ColumnCount = 2;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            RowCount = 3;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
            RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var titleLabel = CreateLabel(UiTheme.SmallSemiboldFont);
            titleLabel.Text = title;
            _remainingLabel = CreateLabel(UiTheme.SmallSemiboldFont);
            _remainingLabel.TextAlign = ContentAlignment.MiddleRight;
            _progressBar = new AccountQuotaProgressBar
            {
                AccessibleName = $"{title} 잔여량",
                BackColor = cardColor,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 1, 0, 1)
            };
            _resetLabel = CreateLabel(UiTheme.SmallFont);
            Controls.Add(titleLabel, 0, 0);
            Controls.Add(_remainingLabel, 1, 0);
            Controls.Add(_progressBar, 0, 1);
            SetColumnSpan(_progressBar, 2);
            Controls.Add(_resetLabel, 0, 2);
            SetColumnSpan(_resetLabel, 2);
        }

        public void Render(
            QuotaWindowSnapshot? quota,
            DateTimeOffset now,
            bool isStale)
        {
            SetTextIfChanged(
                _remainingLabel,
                AccountFleetPresentation.FormatRemaining(quota, isStale));
            _progressBar.Value = AccountFleetPresentation.GetProgressValue(quota);
            UpdateResetState(quota, now, isStale);
        }

        public void UpdateResetState(
            QuotaWindowSnapshot? quota,
            DateTimeOffset now,
            bool isStale)
        {
            SetTextIfChanged(
                _resetLabel,
                AccountFleetPresentation.FormatCardReset(quota, now, isStale));
        }

        public void SetCardColor(Color cardColor)
        {
            if (_progressBar.BackColor != cardColor)
            {
                _progressBar.BackColor = cardColor;
            }
        }

        private static void SetTextIfChanged(Label label, string text)
        {
            if (!string.Equals(label.Text, text, StringComparison.Ordinal))
            {
                label.Text = text;
            }
        }
    }
}

internal sealed class AccountQuotaProgressBar : Control
{
    private int? _value;

    public int? Value
    {
        get => _value;
        set
        {
            int? normalized = value is null ? null : Math.Clamp(value.Value, 0, 100);
            if (_value == normalized)
            {
                return;
            }

            _value = normalized;
            AccessibleDescription = _value is { } percent
                ? $"잔여 {percent}%"
                : "잔여량 정보 없음";
            Invalidate();
        }
    }

    public AccountQuotaProgressBar()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer,
            true);
        Height = 10;
    }

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        eventArgs.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        using var trackPath = CreatePill(bounds);
        using var trackBrush = new SolidBrush(Color.FromArgb(45, Color.Black));
        eventArgs.Graphics.FillPath(trackBrush, trackPath);
        if (_value is not { } value || value <= 0)
        {
            return;
        }

        var fillWidth = Math.Max(1, (int)Math.Round(bounds.Width * (value / 100d)));
        var fillBounds = new Rectangle(bounds.Left, bounds.Top, fillWidth, bounds.Height);
        using var fillPath = CreatePill(fillBounds);
        using var fillBrush = new SolidBrush(Color.FromArgb(190, Color.Black));
        eventArgs.Graphics.FillPath(fillBrush, fillPath);
    }

    private static GraphicsPath CreatePill(Rectangle bounds)
    {
        var path = new GraphicsPath();
        var radius = Math.Max(1, bounds.Height);
        path.AddArc(bounds.Left, bounds.Top, radius, radius, 90, 180);
        path.AddArc(bounds.Right - radius, bounds.Top, radius, radius, 270, 180);
        path.CloseFigure();
        return path;
    }
}

internal sealed class AccountDetailDialog : Form
{
    private readonly QuotaAccountSnapshot _account;
    private readonly bool _isStale;
    private readonly Label _fiveHourValue;
    private readonly Label _weeklyValue;
    private readonly Timer _countdownTimer;

    public AccountDetailDialog(
        QuotaAccountSnapshot account,
        bool canMoveUp,
        bool canMoveDown,
        DateTimeOffset now)
    {
        _account = account;
        _isStale = AccountFleetPresentation.IsStaleForDisplay(account);
        var displayName = AccountFleetPresentation.GetDisplayName(account);
        Text = $"{displayName} · 계정 상세";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(650, 680);

        var actions = CreateActions(account, canMoveUp, canMoveDown);
        var scrollPanel = new Panel
        {
            AutoScroll = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(UiTheme.Space3)
        };
        var details = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            Dock = DockStyle.Top,
            Padding = Padding.Empty,
            RowCount = 0
        };
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 430));

        AddRow(details, "이름", displayName);
        AddRow(
            details,
            "이메일",
            AccountFleetPresentation.GetEmail(account) ?? "정보 없음");
        AddRow(
            details,
            "Plan",
            AccountFleetPresentation.GetPlan(account) ?? "정보 없음");
        AddRow(
            details,
            "인증 상태",
            AccountFleetPresentation.FormatAuthenticationStatus(account));
        AddRow(
            details,
            "데이터 상태 / stale",
            $"{AccountFleetPresentation.FormatDataStatus(account)} · stale={_isStale.ToString().ToLowerInvariant()}");
        AddRow(
            details,
            "마지막 정상 조회",
            account.LastSuccessfulQueryAt is { } lastSuccessful
                ? AccountFleetPresentation.FormatKst(lastSuccessful)
                : "정보 없음");

        _fiveHourValue = AddRow(details, "5시간 한도", string.Empty, 58);
        _weeklyValue = AddRow(details, "7일 한도", string.Empty, 58);
        AddRow(
            details,
            "Reset Credit 전체",
            AccountFleetPresentation.FormatCreditDetails(
                account.ResetCredits,
                _isStale),
            Math.Max(58, 28 + ((account.ResetCredits?.Credits?.Count ?? 0) * 22)));
        AddRow(
            details,
            "StatusDetail",
            string.IsNullOrWhiteSpace(account.StatusDetail)
                ? "상세 진단 정보 없음"
                : account.StatusDetail,
            82);

        scrollPanel.Controls.Add(details);
        Controls.Add(scrollPanel);
        Controls.Add(actions);
        var closeButton = actions.Controls.OfType<Button>()
            .FirstOrDefault(button => button.Text == "닫기");
        AcceptButton = closeButton;
        CancelButton = closeButton;
        UiStyles.ApplyForm(this);
        BackColor = UiTheme.WorkspaceBackground;

        RenderDynamic(now);
        _countdownTimer = new Timer { Interval = 1000, Enabled = true };
        _countdownTimer.Tick += (_, _) => RenderDynamic(DateTimeOffset.Now);
    }

    public event EventHandler<AccountFleetProfileEventArgs>? LoginRequested;
    public event EventHandler<AccountFleetRenameEventArgs>? RenameRequested;
    public event EventHandler<AccountFleetMoveEventArgs>? MoveRequested;
    public event EventHandler<AccountFleetProfileEventArgs>? RemoveRequested;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _countdownTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private FlowLayoutPanel CreateActions(
        QuotaAccountSnapshot account,
        bool canMoveUp,
        bool canMoveDown)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(UiTheme.Space2),
            WrapContents = false
        };
        var close = CreateButton("닫기", UiButtonStyle.Secondary);
        close.DialogResult = DialogResult.Cancel;
        var remove = CreateButton("제거", UiButtonStyle.Danger);
        remove.Click += (_, _) =>
        {
            Close();
            RemoveRequested?.Invoke(
                this,
                new AccountFleetProfileEventArgs(account.Profile.ProfileId));
        };
        var rename = CreateButton("이름 변경", UiButtonStyle.Secondary);
        rename.Click += (_, _) =>
        {
            using var dialog = new AccountNameDialog(account.Profile.DisplayName);
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            Close();
            RenameRequested?.Invoke(
                this,
                new AccountFleetRenameEventArgs(
                    account.Profile.ProfileId,
                    dialog.DisplayName));
        };
        var moveDown = CreateButton("아래로", UiButtonStyle.Ghost);
        moveDown.Enabled = canMoveDown;
        moveDown.Click += (_, _) =>
        {
            Close();
            MoveRequested?.Invoke(
                this,
                new AccountFleetMoveEventArgs(account.Profile.ProfileId, 1));
        };
        var moveUp = CreateButton("위로", UiButtonStyle.Ghost);
        moveUp.Enabled = canMoveUp;
        moveUp.Click += (_, _) =>
        {
            Close();
            MoveRequested?.Invoke(
                this,
                new AccountFleetMoveEventArgs(account.Profile.ProfileId, -1));
        };
        var login = CreateButton(
            account.Status == AccountFleetStatus.AuthenticationRequired
                ? "다시 로그인"
                : "로그인",
            UiButtonStyle.Primary);
        login.Enabled = account.Status != AccountFleetStatus.CleanupPending;
        login.Click += (_, _) =>
        {
            Close();
            LoginRequested?.Invoke(
                this,
                new AccountFleetProfileEventArgs(account.Profile.ProfileId));
        };

        panel.Controls.Add(close);
        panel.Controls.Add(remove);
        panel.Controls.Add(rename);
        panel.Controls.Add(moveDown);
        panel.Controls.Add(moveUp);
        panel.Controls.Add(login);
        return panel;
    }

    private void RenderDynamic(DateTimeOffset now)
    {
        _fiveHourValue.Text = AccountFleetPresentation.FormatWindowDetail(
            _account.FiveHour,
            now,
            _isStale);
        _weeklyValue.Text = AccountFleetPresentation.FormatWindowDetail(
            _account.Weekly,
            now,
            _isStale);
    }

    private static Label AddRow(
        TableLayoutPanel table,
        string title,
        string value,
        int height = 34)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        var titleLabel = new Label
        {
            Dock = DockStyle.Fill,
            Font = UiTheme.SmallSemiboldFont,
            Padding = new Padding(0, UiTheme.Space1, UiTheme.Space2, 0),
            Text = title,
            TextAlign = ContentAlignment.TopLeft
        };
        UiStyles.ApplyLabel(titleLabel, UiSemanticTextRole.Secondary);
        var valueLabel = new Label
        {
            AutoEllipsis = height <= 34,
            Dock = DockStyle.Fill,
            Font = UiTheme.BodyFont,
            Padding = new Padding(0, UiTheme.Space1, 0, 0),
            Text = value,
            TextAlign = ContentAlignment.TopLeft
        };
        UiStyles.ApplyLabel(valueLabel, UiSemanticTextRole.Primary);
        table.Controls.Add(titleLabel, 0, row);
        table.Controls.Add(valueLabel, 1, row);
        return valueLabel;
    }

    private static Button CreateButton(string text, UiButtonStyle style)
    {
        var button = new Button { AutoSize = true, Text = text };
        UiStyles.ApplyButton(button, style);
        return button;
    }
}
