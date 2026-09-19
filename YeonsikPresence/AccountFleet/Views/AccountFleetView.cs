using System.Drawing;
using System.Globalization;
using System.Linq;
using YeonsikPresence.AccountFleet.Models;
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
    private readonly Dictionary<Guid, AccountFleetCard> _cardsByProfileId = [];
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
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(UiTheme.Space2),
            WrapContents = true
        };

        root.Controls.Add(toolbar, 0, 0);
        root.Controls.Add(summaryPanel, 0, 1);
        root.Controls.Add(_cardsPanel, 0, 2);
        Controls.Add(root);

        _countdownTimer = new Timer { Interval = 30_000, Enabled = true };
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
        SetTextIfChanged(_summaryLabel, FormatSummary(snapshot));
        SetTextIfChanged(_noticeLabel, snapshot.Notice ?? string.Empty);
        var noticeVisible = !string.IsNullOrWhiteSpace(snapshot.Notice);
        if (_noticeLabel.Visible != noticeVisible)
        {
            _noticeLabel.Visible = noticeVisible;
        }

        var independentAccountVisible = snapshot.Diagnostics.CodexCliAvailable == true;
        if (_independentAccountButton.Visible != independentAccountVisible)
        {
            _independentAccountButton.Visible = independentAccountVisible;
        }

        var accounts = snapshot.Accounts ?? Array.Empty<QuotaAccountSnapshot>();
        var now = DateTimeOffset.Now;
        var desiredCards = new List<AccountFleetCard>(accounts.Count);
        var desiredProfileIds = accounts
            .Select(account => account.Profile.ProfileId)
            .ToHashSet();
        var cardsToRemove = _cards
            .Where(card => !desiredProfileIds.Contains(card.ProfileId))
            .ToArray();
        var structureChanged = cardsToRemove.Length > 0;

        for (var index = 0; index < accounts.Count; index++)
        {
            var account = accounts[index];
            if (!_cardsByProfileId.TryGetValue(account.Profile.ProfileId, out var card))
            {
                card = new AccountFleetCard(
                    account,
                    AccountFleetPresentation.GetCardColor(index),
                    now);
                card.DetailRequested += Card_DetailRequested;
                _cardsByProfileId.Add(account.Profile.ProfileId, card);
                structureChanged = true;
            }
            else
            {
                card.Update(
                    account,
                    AccountFleetPresentation.GetCardColor(index),
                    now);
            }

            desiredCards.Add(card);
        }

        var orderChanged = _cards.Count != desiredCards.Count ||
                           _cards.Zip(desiredCards).Any(pair => pair.First != pair.Second);
        if (!structureChanged && !orderChanged)
        {
            return;
        }

        _cardsPanel.SuspendLayout();
        try
        {
            foreach (var card in cardsToRemove)
            {
                _cardsByProfileId.Remove(card.ProfileId);
                _cardsPanel.Controls.Remove(card);
                card.Dispose();
            }

            foreach (var card in desiredCards)
            {
                if (card.Parent != _cardsPanel)
                {
                    _cardsPanel.Controls.Add(card);
                }
            }

            for (var index = 0; index < desiredCards.Count; index++)
            {
                if (_cardsPanel.Controls.GetChildIndex(desiredCards[index]) != index)
                {
                    _cardsPanel.Controls.SetChildIndex(desiredCards[index], index);
                }
            }

            _cards.Clear();
            _cards.AddRange(desiredCards);
        }
        finally
        {
            _cardsPanel.ResumeLayout();
        }
    }

    private void Card_DetailRequested(object? sender, EventArgs e)
    {
        if (sender is not AccountFleetCard card)
        {
            return;
        }

        var accountIndex = _cards.IndexOf(card);
        if (accountIndex < 0)
        {
            return;
        }

        ShowAccountDetails(
            card.Account,
            accountIndex > 0,
            accountIndex < _cards.Count - 1);
    }

    private static void SetTextIfChanged(Label label, string text)
    {
        if (!string.Equals(label.Text, text, StringComparison.Ordinal))
        {
            label.Text = text;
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

    private void ShowAccountDetails(
        QuotaAccountSnapshot account,
        bool canMoveUp,
        bool canMoveDown)
    {
        using var dialog = new AccountDetailDialog(
            account,
            canMoveUp,
            canMoveDown,
            DateTimeOffset.Now);
        dialog.LoginRequested += (_, args) => LoginRequested?.Invoke(this, args);
        dialog.RenameRequested += (_, args) => RenameRequested?.Invoke(this, args);
        dialog.MoveRequested += (_, args) => MoveRequested?.Invoke(this, args);
        dialog.RemoveRequested += (_, args) => RemoveRequested?.Invoke(this, args);
        dialog.ShowDialog(FindForm());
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
        foreach (var card in _cards)
        {
            card.ApplyAccountFleetStyle();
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
            _cardsByProfileId.Clear();
        }

        base.Dispose(disposing);
    }
}

internal sealed class AccountNameDialog : Form
{
    private readonly TextBox _textBox;

    private readonly bool _allowEmpty;

    public AccountNameDialog(
        string initialName,
        bool allowEmpty = false,
        string title = "계정 이름 변경")
    {
        _allowEmpty = allowEmpty;
        Text = title;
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
            PlaceholderText = allowEmpty
                ? "선택 사항 · 비워두면 이메일을 표시합니다."
                : string.Empty,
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
            if (!_allowEmpty && string.IsNullOrWhiteSpace(_textBox.Text))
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
