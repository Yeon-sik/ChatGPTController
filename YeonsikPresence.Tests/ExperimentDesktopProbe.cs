using System.Diagnostics;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using YeonsikPresence;
using YeonsikPresence.Experiments;

// Explicit opt-in only. Requires an installed bundle, not a real controller profile.
internal static class ExperimentDesktopProbe
{
    private const string Remote = "https://controller.example";

    public static async Task<int> RunAsync(string appDir, string outDir)
    {
        appDir = Path.GetFullPath(appDir);
        outDir = Directory.CreateDirectory(outDir).FullName;
        Require(File.Exists(Path.Combine(appDir, "Start-Experiment.ps1")) &&
            File.Exists(Path.Combine(appDir, "ExperimentController.exe")), "Missing installed experiment bundle.");

        var profile = Directory.CreateTempSubdirectory("ExperimentProbe-").FullName;
        var root = Path.Combine(profile, "YeonsikPresence");
        var data = Directory.CreateDirectory(Path.Combine(root, "Experiments")).FullName;
        var secret = Path.Combine(data, "admin.dpapi");
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var encrypted = ProtectedData.Protect(Encoding.Unicode.GetBytes(password), null, DataProtectionScope.CurrentUser);
        File.WriteAllText(secret, Convert.ToHexString(encrypted), Encoding.ASCII);
        var port = FreePort();
        File.WriteAllLines(Path.Combine(data, "controller.env"), [
            "EXP_MODE=TEST", $"EXP_PORT={port}", $"EXP_REMOTE_ORIGIN={Remote}", $"EXP_DATA_ROOT={data}"
        ]);

        var oldBrowserProfile = Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(profile, "Browser"));
        Process? launcher = null;
        using var monitor = new ExperimentServer(root, appDir);
        try
        {
            Require((await monitor.CheckAsync()).CanStart, "The isolated TEST server cannot start.");
            using var server = new ExperimentServer(root, appDir, start: info =>
            {
                // The installed server must read the probe's DPAPI credentials and TEST configuration only.
                info.Environment["LOCALAPPDATA"] = profile;
                var child = Process.Start(info) ?? throw new InvalidOperationException("Cannot start TEST launcher.");
                launcher = Process.GetProcessById(child.Id);
                return child;
            });
            await StaTest.RunAsync(() => ProbeWindow(server, outDir, password, $"http://127.0.0.1:{port}"));
            Require(launcher != null && (await monitor.CheckAsync()).Running,
                "Closing the desktop unexpectedly stopped the server.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", oldBrowserProfile);
            try
            {
                if (launcher is { HasExited: false })
                {
                    var stopped = await monitor.StopAsync();
                    await launcher.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
                    Require(stopped.CanStart && !stopped.Running && launcher.HasExited, "TEST shutdown failed.");
                }
            }
            finally
            {
                launcher?.Dispose();
                File.Delete(secret);
                // WebView2 may still be releasing its private profile after the window closes.
                for (int i = 0; i < 10 && Directory.Exists(profile); i++)
                {
                    try { Directory.Delete(profile, recursive: true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        await Task.Delay(200);
                    }
                }
            }
        }

        Console.WriteLine("PASS: launch choices, isolated TEST server, local and remote labels, desktop close, server stop.");
        return 0;
    }

    private static int ProbeWindow(ExperimentServer server, string output, string password, string address)
    {
        CheckChoice("전송 모드", LaunchMode.Transmission, Path.Combine(output, "chooser.png"));
        CheckChoice("총합 관제탑", LaunchMode.Full, null);
        using var host = new Form
        {
            ClientSize = new Size(1180, 760), FormBorderStyle = FormBorderStyle.None,
            Location = new Point(-32000, -32000), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false
        };
        var tabs = new UiTabControl { Dock = DockStyle.Fill };
        UiStyles.ApplySegmentedTabs(tabs);
        foreach (string title in new[] { "작업 관제탑", "계정 Fleet", "디스코드 송신", "수익화 실험" })
            tabs.TabPages.Add(new TabPage(title)
            {
                Padding = new Padding(UiTheme.Space2), BackColor = UiTheme.WorkspaceBackground
            });
        var view = new ExperimentView(server) { Dock = DockStyle.Fill };
        tabs.TabPages[3].Controls.Add(view);
        tabs.SelectedIndex = 3;
        host.Controls.Add(tabs);

        Exception? failure = null;
        host.Shown += async (_, _) =>
        {
            try
            {
                await view.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(45));
                foreach (var text in new[] { "실행 중", "TEST", address, Remote, "외부 연결 미확인" })
                    Require(Children(view).OfType<Label>().Any(c => c.Visible && c.Text.Contains(text)),
                        $"Missing server label: {text}");
                await ProbeDashboardAsync(host, tabs, view, output, password, address);
            }
            catch (Exception ex) { failure = ex; }
            finally { host.Close(); }
        };
        Application.Run(host);
        if (failure != null) throw new InvalidOperationException("Experiment desktop probe failed.", failure);
        return 0;
    }

    private static void CheckChoice(string label, LaunchMode expected, string? screenshot)
    {
        using var dialog = new LaunchModeDialog
        {
            Location = new Point(-32000, -32000), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false
        };
        dialog.Show();
        dialog.Update();
        if (screenshot != null) Capture(dialog, screenshot);
        Children(dialog).OfType<Button>().Single(b => b.Text == label).PerformClick();
        Require(dialog.DialogResult == DialogResult.OK && dialog.SelectedMode == expected, $"Wrong mode: {label}");
        dialog.Close();
    }

    private static async Task ProbeDashboardAsync(Form host, TabControl tabs, ExperimentView view,
        string output, string password, string address)
    {
        var screenshot = Path.Combine(output, "running.png");
        try { _ = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (WebView2RuntimeNotFoundException)
        {
            Capture(host, screenshot);
            Console.WriteLine("SKIP: WebView2 Runtime missing. Embedded login not verified.");
            return;
        }
        WebView2? browser = null;
        await UntilAsync(() => Task.FromResult((browser = Children(view).OfType<WebView2>().FirstOrDefault())
            is { Visible: true, CoreWebView2: not null } && browser.Source?.GetLeftPart(UriPartial.Authority) == address),
            "WebView2 did not open the isolated server.");
        var web = browser!.CoreWebView2!;
        await UntilAsync(async () => await web.ExecuteScriptAsync(
            "document.querySelector('#auth')?.hidden === false") == "true", "Login did not appear.");
        await web.ExecuteScriptAsync(
            $"if (location.origin === '{address}') {{ document.querySelector('#login input').value='{password}';" +
            "document.querySelector('#login button').click(); }");
        const string signedIn = "document.querySelector('#shell')?.hidden === false && " +
            "document.querySelector('#mode')?.textContent === 'TEST' && document.querySelector('#title')?.textContent === '실험 개요'";
        await UntilAsync(async () => await web.ExecuteScriptAsync(signedIn) == "true", "Embedded TEST login failed.");
        await web.ExecuteScriptAsync("window.probeSession = true");
        tabs.SelectedIndex = 0;
        await Task.Delay(100);
        tabs.SelectedIndex = 3;
        var refresh = Children(view).OfType<Button>().Single(b => b.Text == "새로고침");
        await UntilAsync(() => Task.FromResult(refresh.Enabled), "Status refresh stayed disabled.");
        refresh.PerformClick();
        await UntilAsync(() => Task.FromResult(refresh.Enabled), "Status refresh failed.");
        await Task.Delay(300);
        Require(await web.ExecuteScriptAsync("window.probeSession && " + signedIn) == "true",
            "Switching tabs or refreshing server status reloaded the dashboard.");

        // DrawToBitmap does not capture the compositor-backed WebView2 surface.
        await using var preview = new MemoryStream();
        await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, preview);
        preview.Position = 0;
        using var page = Image.FromStream(preview);
        Capture(host, screenshot, browser, page);
        Console.WriteLine("PASS: embedded login, authenticated TEST dashboard and session retention.");
    }

    private static void Capture(Form form, string path, Control? browser = null, Image? page = null)
    {
        using var image = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
        if (browser != null && page != null)
        {
            using var graphics = Graphics.FromImage(image);
            graphics.DrawImage(page, form.RectangleToClient(browser.RectangleToScreen(browser.ClientRectangle)));
        }
        image.Save(path, ImageFormat.Png);
    }

    private static async Task UntilAsync(Func<Task<bool>> predicate, string error)
    {
        var timer = Stopwatch.StartNew();
        while (!await predicate().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            Require(timer.Elapsed < TimeSpan.FromSeconds(20), error);
            await Task.Delay(150);
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static IEnumerable<Control> Children(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => Children(c).Prepend(c));

    private static void Require(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }
}
