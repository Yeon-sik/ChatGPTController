using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace YeonsikPresence.Experiments;

internal sealed class ExperimentView : UserControl
{
    private readonly ExperimentServer _server;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 10000 };
    private readonly ExperimentDashboard _dashboard = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly Label _state = Caption("실험 서버 확인 중", UiTheme.TitleFont);
    private readonly Label _detail = Caption("", UiTheme.BodyFont);
    private readonly Label _local = Caption("", UiTheme.BodyFont);
    private readonly Label _remote = Caption("", UiTheme.BodyFont);
    private readonly Button _refresh = ActionButton("새로고침");
    private readonly Button _browser = ActionButton("브라우저로 열기");
    private readonly Button _toggle = ActionButton("서버 시작");
    private readonly Button _copy = ActionButton("주소 복사");
    private readonly ToolTip _help = new();
    private ExperimentServerStatus? _status;
    private bool _busy;

    public ExperimentView(ExperimentServer server)
    {
        _server = server;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 2, AutoSize = true,
            Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 0, 0, 6)
        };
        UiStyles.ApplyCardSurface(bar);
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 2; i < 5; i++) bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.Controls.Add(_state, 0, 0);
        bar.Controls.Add(_local, 1, 0);
        bar.Controls.Add(_refresh, 2, 0);
        bar.Controls.Add(_browser, 3, 0);
        bar.Controls.Add(_toggle, 4, 0);
        bar.Controls.Add(Caption("외부 접속 주소", UiTheme.BodySemiboldFont), 0, 1);
        bar.Controls.Add(_remote, 1, 1);
        bar.SetColumnSpan(_remote, 3);
        bar.Controls.Add(_copy, 4, 1);
        _remote.AutoEllipsis = true;
        _remote.AutoSize = false;
        _remote.Dock = DockStyle.Fill;
        _remote.TextAlign = ContentAlignment.MiddleLeft;
        _detail.AutoEllipsis = true;
        _detail.AutoSize = false;
        _detail.Height = 27;
        _detail.Dock = DockStyle.Fill;
        _detail.TextAlign = ContentAlignment.MiddleLeft;
        UiStyles.ApplyLabel(_detail, UiSemanticTextRole.Secondary);
        layout.Controls.Add(bar, 0, 0);
        layout.Controls.Add(_dashboard, 0, 1);
        layout.Controls.Add(_detail, 0, 2);
        Controls.Add(layout);
        UiStyles.ApplyControlTree(this);
        _toggle.Enabled = _browser.Enabled = _copy.Enabled = false;
        _refresh.Click += async (_, _) => await UpdateAsync(Command.Refresh);
        _toggle.Click += async (_, _) => await UpdateAsync(_status?.Running == true ? Command.Stop : Command.Start);
        _copy.Click += (_, _) => CopyRemote();
        _browser.Click += (_, _) => OpenLocal();
        _timer.Tick += async (_, _) => await UpdateAsync(Command.Poll);
    }

    public async Task StartSessionAsync()
    {
        await UpdateAsync(Command.Start);
        if (!IsDisposed) _timer.Start();
    }

    private enum Command { Start, Stop, Refresh, Poll }

    private async Task UpdateAsync(Command command)
    {
        if (_busy || IsDisposed) return;
        _busy = true;
        var token = _lifetime.Token;
        if (command != Command.Poll) _toggle.Enabled = _refresh.Enabled = false;
        try
        {
            var state = await _server.CheckAsync(token);
            if (token.IsCancellationRequested) return;
            if (command == Command.Start && state.CanStart && ConfirmMode(state.Mode))
            {
                _state.Text = $"서버 시작 중 · {state.Mode}";
                _dashboard.ShowMessage("실험 서버를 시작하고 있습니다.");
                state = await _server.StartAsync(state.Mode, token);
            }
            else if (command == Command.Stop && state.Running && _status?.LocalUrl == state.LocalUrl &&
                     MessageBox.Show(this,
                         "실험 서버를 종료하면 원격 접속과 진행 중인 작업이 중단됩니다.\n" +
                         "대기 작업은 다음 시작 때 재개될 수 있습니다. 서버를 종료할까요?",
                         "실험 서버 종료", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                         MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            {
                _state.Text = "서버 종료 중";
                state = await _server.StopAsync(token, state.LocalUrl);
            }
            if (token.IsCancellationRequested) return;
            Render(state);
            if (state.Running && state.LocalUrl != null)
                await _dashboard.ConnectAsync(state.LocalUrl, command != Command.Poll);
            else
                _dashboard.ShowMessage(state.Detail);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            _busy = false;
            if (!IsDisposed)
            {
                _refresh.Enabled = true;
                _toggle.Enabled = _status is { Running: true } or { CanStart: true };
            }
        }
    }

    private bool ConfirmMode(string mode) =>
        mode == "TEST" || (mode == "LIVE" && MessageBox.Show(this,
            "LIVE 서버를 시작하면 대기 중인 실제 작업이 재개되고 API 요금이 발생할 수 있습니다.\n시작할까요?",
            "LIVE 서버 시작", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes);

    private void Render(ExperimentServerStatus state)
    {
        _status = state;
        _state.Text = $"서버 {state.StateText} · {state.Mode}";
        UiStyles.ApplyLabel(_state, state.Running ? UiSemanticTextRole.Success : UiSemanticTextRole.Warning);
        _local.Text = state.LocalUrl ?? "";
        _remote.Text = state.RemoteUrl == null
            ? "미설정 · Tailscale Serve 연결 후 EXP_REMOTE_ORIGIN을 등록하세요."
            : $"{state.RemoteUrl}   ·   설정값, 외부 연결 미확인";
        _copy.Enabled = state.RemoteUrl != null;
        _browser.Enabled = state.Running && state.LocalUrl != null;
        _toggle.Text = state.Running ? "서버 종료" : "서버 시작";
        UiStyles.ApplyButton(_toggle, state.Running ? UiButtonStyle.Secondary : UiButtonStyle.Primary);
        _detail.Text = $"{DateTime.Now:HH:mm:ss} 확인   ·   {state.Detail}" +
            (state.Running ? "   ·   창을 닫아도 서버는 계속 실행됩니다." : "");
        _help.SetToolTip(_remote, _remote.Text);
        _help.SetToolTip(_detail, _detail.Text);
    }

    private void CopyRemote()
    {
        if (_status?.RemoteUrl is not string url) return;
        try { Clipboard.SetText(url); _detail.Text = "외부 접속 주소를 복사했습니다."; }
        catch (ExternalException) { _detail.Text = "클립보드가 사용 중입니다. 다시 시도하세요."; }
    }

    private void OpenLocal()
    {
        if (_status is not { Running: true, LocalUrl: string url }) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _detail.Text = "Windows 기본 브라우저를 확인하거나 표시된 로컬 주소를 직접 여세요.";
        }
    }

    private static Label Caption(string text, Font font) => new()
    {
        AutoSize = true, Text = text, Font = font, Anchor = AnchorStyles.Left,
        UseMnemonic = false, Margin = new Padding(5, 2, 10, 2)
    };

    private static Button ActionButton(string text) => new()
    {
        Text = text, AutoSize = true, MinimumSize = new Size(88, 30), Padding = new Padding(5, 1, 5, 1)
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            _timer.Dispose();
            _lifetime.Cancel();
            _server.Dispose();
            _lifetime.Dispose();
            _help.Dispose();
        }
        base.Dispose(disposing);
    }
}
