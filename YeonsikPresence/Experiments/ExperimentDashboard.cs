using Microsoft.Web.WebView2.WinForms;

namespace YeonsikPresence.Experiments;

// Only the verified loopback origin is rendered here. The remote address is for other devices.
internal sealed class ExperimentDashboard : Panel
{
    private readonly Label _message = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        Font = UiTheme.TitleFont, Padding = new Padding(24)
    };
    private WebView2? _browser;
    private string? _origin;

    public ExperimentDashboard()
    {
        UiStyles.ApplyLabel(_message, UiSemanticTextRole.Secondary);
        Controls.Add(_message);
        ShowMessage("실험 서버를 확인하고 있습니다.");
    }

    public void ShowMessage(string text)
    {
        _origin = null;
        var previous = _browser;
        _browser = null;
        previous?.Dispose();
        _message.Text = text;
        _message.Visible = true;
    }

    internal static bool AllowsNavigation(Uri origin, string destination) =>
        Uri.TryCreate(destination, UriKind.Absolute, out var target) &&
        target.Scheme == "http" && target.Host == "127.0.0.1" &&
        target.Port == origin.Port && target.UserInfo.Length == 0;

    public async Task ConnectAsync(string localUrl, bool retry)
    {
        if (_origin == localUrl && (_browser != null || !retry)) return;
        ShowMessage("대시보드를 여는 중입니다.");
        _origin = localUrl;
        var origin = new Uri(localUrl);
        try
        {
            var web = new WebView2
            {
                Dock = DockStyle.Fill,
                CreationProperties = new CoreWebView2CreationProperties
                {
                    UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "YeonsikPresence", "DashboardWebView"),
                    IsInPrivateModeEnabled = true
                }
            };
            _browser = web;
            Controls.Add(web);
            await web.EnsureCoreWebView2Async();
            if (IsDisposed || web != _browser) return;
            var core = web.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.NavigationStarting += (_, e) => e.Cancel = !AllowsNavigation(origin, e.Uri);
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && !IsDisposed && web == _browser)
                    BeginInvoke(() => Fallback(localUrl, web));
            };
            core.ProcessFailed += (_, _) =>
            {
                if (!IsDisposed && web == _browser) BeginInvoke(() => Fallback(localUrl, web));
            };
            core.Navigate(localUrl);
            _message.Visible = false;
            web.BringToFront();
        }
        catch (Exception)
        {
            // WebView2 may be missing or disabled by the laptop's Windows policy.
            if (!IsDisposed && _origin == localUrl) Fallback(localUrl, _browser);
        }
    }

    private void Fallback(string localUrl, WebView2? web)
    {
        if (IsDisposed || web != _browser) return;
        ShowMessage("내장 화면을 열 수 없습니다. ‘브라우저로 열기’를 사용하세요.\n" +
            "Microsoft Edge WebView2 런타임을 확인한 뒤 새로고침하면 다시 시도합니다.");
        _origin = localUrl; // Retry only on explicit refresh, never in a polling loop.
    }
}
