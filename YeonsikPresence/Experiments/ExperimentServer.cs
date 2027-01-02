using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace YeonsikPresence.Experiments;

internal sealed record ExperimentServerStatus(
    bool Running, bool CanStart, string StateText, string Detail, string Mode,
    string? LocalUrl, string? RemoteUrl);

internal sealed class ExperimentServer : IDisposable
{
    private readonly string _data;
    private readonly string _localAppData;
    private readonly string _applicationDirectory;
    private readonly HttpClient _client;
    private readonly Func<ProcessStartInfo, Process?> _start;
    private readonly Action<int> _stop;
    private readonly SemaphoreSlim _commands = new(1, 1);

    public ExperimentServer() : this(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YeonsikPresence"),
        AppContext.BaseDirectory) { }

    internal ExperimentServer(string appDataRoot, string applicationDirectory,
        HttpMessageHandler? handler = null, Func<ProcessStartInfo, Process?>? start = null, Action<int>? stop = null)
    {
        _data = Path.Combine(appDataRoot, "Experiments");
        _localAppData = Directory.GetParent(appDataRoot)!.FullName;
        _applicationDirectory = File.Exists(Path.Combine(applicationDirectory, "ExperimentController.exe"))
            ? applicationDirectory : Path.Combine(appDataRoot, "ExperimentApp");
        _start = start ?? Process.Start;
        _stop = stop ?? RequestShutdown;
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            UseProxy = false, UseCookies = false, AllowAutoRedirect = false
        })
        {
            Timeout = TimeSpan.FromSeconds(3),
            MaxResponseContentBufferSize = 16 * 1024
        };
    }

    private string Launcher => Path.Combine(_applicationDirectory, "ExperimentController.exe");
    private bool Installed => File.Exists(Launcher) &&
        File.Exists(Path.Combine(_data, "admin.dpapi"));

    private static ExperimentServerStatus Unavailable(string title, string detail) =>
        new(false, false, title, detail, "UNKNOWN", null, null);

    public async Task<ExperimentServerStatus> CheckAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ExperimentServerStatus config;
        try
        {
            config = ReadSettings(Path.Combine(_data, "controller.env"));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Unavailable("미설치", "이 Windows 계정에서 Install-Experiment.ps1을 실행하세요.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Unavailable("설정 확인 실패", "controller.env 파일의 읽기 권한을 확인하세요.");
        }
        return config.LocalUrl is null ? config : await ProbeAsync(config, token).ConfigureAwait(false);
    }

    // Mirror Start-Experiment.ps1 defaults. Never retain unrelated values, including provider keys.
    private static ExperimentServerStatus ReadSettings(string path)
    {
        string mode = "TEST", port = "5138";
        string? remote = null;
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
            int separator = line.IndexOf('=');
            if (separator <= 4 || !line.StartsWith("EXP_", StringComparison.OrdinalIgnoreCase))
                return Unavailable("설정 오류", "controller.env의 EXP_ 설정 형식을 확인하세요.");
            var value = line.AsSpan(separator + 1).Trim();
            if (value.IsEmpty) continue;
            switch (line[..separator].ToUpperInvariant())
            {
                case "EXP_MODE": mode = value.ToString(); break;
                case "EXP_PORT": port = value.ToString(); break;
                case "EXP_REMOTE_ORIGIN": remote = value.ToString(); break;
            }
        }
        if (mode is not ("TEST" or "LIVE"))
            return Unavailable("설정 오류", "EXP_MODE를 TEST 또는 LIVE로 설정하세요.");
        if (!int.TryParse(port, out int number) || number is < 1024 or > 65535)
            return Unavailable("설정 오류", "EXP_PORT는 1024~65535 범위의 숫자여야 합니다.");
        if (remote != null && (!Uri.TryCreate(remote, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.IsLoopback || uri.UserInfo.Length != 0 ||
            uri.GetLeftPart(UriPartial.Authority) != remote))
            return Unavailable("설정 오류", "EXP_REMOTE_ORIGIN에 경로와 끝 슬래시가 없는 HTTPS 주소를 입력하세요.");

        return new(false, false, "중지됨", "", mode, $"http://127.0.0.1:{number}", remote);
    }

    private async Task<ExperimentServerStatus> ProbeAsync(ExperimentServerStatus config, CancellationToken token)
    {
        try
        {
            using var page = await _client.GetAsync(config.LocalUrl + "/", token).ConfigureAwait(false);
            if (page.StatusCode == HttpStatusCode.OK)
            {
                var html = await page.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                if (html.Contains("<title>GPT Controller</title>", StringComparison.Ordinal) &&
                    html.Contains("<form id=\"login\"", StringComparison.Ordinal))
                {
                    using var state = await _client.GetAsync(config.LocalUrl + "/api/state", token).ConfigureAwait(false);
                    if (state.StatusCode == HttpStatusCode.Unauthorized)
                    {
                        string? actual = page.Headers.TryGetValues("X-Experiment-Mode", out var values)
                            ? values.FirstOrDefault() : null;
                        string mode = actual is "TEST" or "LIVE" ? actual : "UNKNOWN";
                        return config with
                        {
                            Running = true, CanStart = false, StateText = "실행 중", Mode = mode,
                            Detail = mode == "UNKNOWN" ? "실행 모드는 대시보드에서 확인하세요." :
                                mode != config.Mode ? $"재시작하면 {config.Mode} 설정이 적용됩니다." :
                                "로컬 대시보드와 로그인 보호를 확인했습니다."
                        };
                    }
                }
            }
            return config with { CanStart = false, StateText = "포트 확인 필요",
                Detail = "해당 포트에서 관제 화면 또는 로그인 보호를 확인할 수 없습니다." };
        }
        catch (HttpRequestException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            return Installed
                ? config with { Running = false, CanStart = true, StateText = "중지됨", Detail = "서버를 시작하면 대시보드를 열 수 있습니다." }
                : config with { Running = false, CanStart = false, StateText = "설치 필요", Detail = "Install-Experiment.ps1로 서버와 관리자 설정을 설치하세요." };
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return config with { Running = false, CanStart = false, StateText = "응답 확인 실패",
                Detail = "설정한 포트와 서버 상태를 확인한 뒤 새로고침하세요." };
        }
    }

    public Task<ExperimentServerStatus> StartAsync(CancellationToken token = default) => StartAsync("TEST", token);

    public Task<ExperimentServerStatus> StartAsync(string confirmedMode, CancellationToken token = default) =>
        ChangeAsync(confirmedMode ?? throw new ArgumentNullException(nameof(confirmedMode)), token);

    public Task<ExperimentServerStatus> StopAsync(CancellationToken token = default, string? expectedLocalUrl = null) =>
        ChangeAsync(null, token, expectedLocalUrl);

    private async Task<ExperimentServerStatus> ChangeAsync(string? startMode, CancellationToken token,
        string? expectedLocalUrl = null)
    {
        await _commands.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var current = await CheckAsync(token).ConfigureAwait(false);
            bool start = startMode is not null;
            if (start ? !current.CanStart : !current.Running) return current;
            if (start && current.Mode != startMode)
                return current with { Detail = "서버를 시작하지 않았습니다. 실행 모드를 다시 확인하세요." };
            if (!start && expectedLocalUrl != null && current.LocalUrl != expectedLocalUrl)
                return current with { Detail = "서버 주소가 변경되어 종료하지 않았습니다. 주소를 다시 확인하세요." };

            token.ThrowIfCancellationRequested();
            try
            {
                // Disposing the process handle leaves the independent server running.
                using var process = start ? _start(LaunchInfo(current.Mode)) : null;
                if (!start) _stop(new Uri(current.LocalUrl!).Port);
                var timer = Stopwatch.StartNew();
                while (timer.Elapsed < TimeSpan.FromSeconds(start ? 24 : 12))
                {
                    await Task.Delay(350, token).ConfigureAwait(false);
                    if (start && (process == null || process.HasExited)) break;
                    var next = await CheckAsync(token).ConfigureAwait(false);
                    if (next.LocalUrl != current.LocalUrl)
                        return next with { Detail = "주소 설정이 변경되었습니다. 새로고침하세요." };
                    if (start ? next.Running : !next.Running && next.CanStart) return next;
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or
                WaitHandleCannotBeOpenedException or IOException or UnauthorizedAccessException)
            {
                // The launcher may have failed or another instance may have won a startup race.
            }
            var final = await CheckAsync(token).ConfigureAwait(false);
            if (start ? final.Running : !final.Running) return final;
            return final with { Detail = start
                ? "시작을 확인하지 못했습니다. 최신 설치본과 이 Windows 계정의 관리자 설정을 확인하세요."
                : "서버 종료를 확인하지 못했습니다. 같은 Windows 세션에서 실행했는지 확인하세요." };
        }
        finally { _commands.Release(); }
    }

    private ProcessStartInfo LaunchInfo(string mode)
    {
        var info = new ProcessStartInfo(Launcher)
        {
            WorkingDirectory = _applicationDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            ArgumentList = { "--desktop-launch", mode }
        };
        foreach (string key in info.Environment.Keys.Where(k => k.StartsWith("EXP_", StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(key);
        info.Environment["LOCALAPPDATA"] = _localAppData;
        return info;
    }

    private static void RequestShutdown(int port)
    {
        using var signal = EventWaitHandle.OpenExisting($@"Local\GPTController-Stop-{port}");
        signal.Set();
    }

    public void Dispose() => _client.Dispose();
}
