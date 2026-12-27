using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using YeonsikPresence.Experiments;

internal static class ExperimentServerTests
{
    public static void Run(Action<bool, string> check)
    {
        var temp = Directory.CreateTempSubdirectory("ExperimentServer-");
        try { RunAsync(temp.FullName, check).GetAwaiter().GetResult(); }
        finally { temp.Delete(recursive: true); }
    }

    private static async Task RunAsync(string root, Action<bool, string> check)
    {
        string data = Directory.CreateDirectory(Path.Combine(root, "Experiments")).FullName;
        string config = Path.Combine(data, "controller.env");
        string bundle = Directory.CreateDirectory(Path.Combine(root, "사용자 지정 설치")).FullName;
        var probe = new Probe();
        var launches = new List<ProcessStartInfo>();
        var stops = new List<int>();
        using var server = new ExperimentServer(root, bundle, probe,
            info =>
            {
                launches.Add(info);
                probe.Offline = false;
                return Process.GetCurrentProcess();
            },
            port =>
            {
                stops.Add(port);
                probe.Offline = true;
            });
        var missing = await server.StartAsync().ConfigureAwait(false);
        check(!missing.CanStart && missing.LocalUrl == null && launches.Count == 0,
            "Missing controller configuration does not launch or guess a URL");

        File.WriteAllText(config, "# local configuration\nEXP_MODE=\nEXP_REMOTE_ORIGIN=\n");
        var noLauncher = await server.CheckAsync().ConfigureAwait(false);
        check(noLauncher is { Mode: "TEST", LocalUrl: "http://127.0.0.1:5138", RemoteUrl: null, CanStart: false },
            "Blank controller settings use server defaults and require an installation to launch");

        foreach (var invalid in new[] { "EXP_MODE=other", "EXP_PORT=1023", "EXP_PORT=65536",
                     "EXP_REMOTE_ORIGIN=http://test.example", "EXP_REMOTE_ORIGIN=https://localhost",
                     "EXP_REMOTE_ORIGIN=https://test.example/", "EXP_REMOTE_ORIGIN=https://private@lab.example",
                     "EXP_REMOTE_ORIGIN=https://lab.example?key=private" })
        {
            File.WriteAllText(config, invalid);
            var blocked = await server.StartAsync().ConfigureAwait(false);
            check(!blocked.CanStart && blocked.LocalUrl is null && blocked.RemoteUrl is null &&
                !blocked.ToString().Contains("private") && launches.Count == 0,
                "Malformed or unsafe settings block launch and hide values");
        }

        File.WriteAllText(Path.Combine(data, "admin.dpapi"), "private");
        string installed = Directory.CreateDirectory(Path.Combine(root, "ExperimentApp")).FullName;
        Install(loadedAt: installed);
        const string settings = "EXP_PORT=6500\nEXP_REMOTE_ORIGIN=https://lab.example\nEXP_GPT_API_KEY=private\n";
        File.WriteAllText(config, settings);
        var offline = await server.CheckAsync().ConfigureAwait(false);
        check(offline is { CanStart: true, Running: false, LocalUrl: "http://127.0.0.1:6500",
            RemoteUrl: "https://lab.example" } && !offline.ToString().Contains("private"),
            "Only configured controller endpoint metadata is exposed");

        var results = await Task.WhenAll(server.StartAsync(), server.StartAsync()).ConfigureAwait(false);
        check(results.All(result => result.Running && !result.CanStart && result.Mode == "TEST") &&
            launches.Count == 1 && launches[0].CreateNoWindow && !launches[0].UseShellExecute &&
            launches[0].WorkingDirectory == installed &&
            launches[0].FileName == Path.Combine(installed, "ExperimentController.exe") &&
            !launches[0].Environment.Keys.Any(k => k.StartsWith("EXP_", StringComparison.OrdinalIgnoreCase)) &&
            launches[0].ArgumentList.SequenceEqual(new[] { "--desktop-launch", "TEST" }),
            "Concurrent starts serialize and invoke only the installed launcher with the expected mode");

        File.WriteAllText(config, settings + "EXP_MODE=LIVE");
        var changed = await server.CheckAsync().ConfigureAwait(false);
        check(changed.Mode == "TEST" && changed.Detail.Contains("LIVE"), "Running mode wins over edited config");
        probe.Mode = null;
        var legacy = await server.CheckAsync().ConfigureAwait(false);
        check(legacy is { Running: true, Mode: "UNKNOWN" }, "Legacy server mode is not guessed");

        probe.ValidPage = false;
        var busy = await server.StartAsync("LIVE").ConfigureAwait(false);
        await server.StopAsync().ConfigureAwait(false);
        check(!busy.Running && !busy.CanStart && launches.Count == 1 && stops.Count == 0,
            "An unrelated process on this port cannot be started over or stopped");
        probe.ValidPage = true;
        probe.Protected = false;
        var exposed = await server.CheckAsync().ConfigureAwait(false);
        check(!exposed.Running && !exposed.CanStart, "Unprotected API does not count as a healthy server");
        probe.Protected = true;
        var moved = await server.StopAsync(expectedLocalUrl: "http://127.0.0.1:5138").ConfigureAwait(false);
        check(moved.Running && stops.Count == 0, "A changed endpoint cannot be stopped using stale confirmation");
        var stopped = await server.StopAsync(expectedLocalUrl: legacy.LocalUrl).ConfigureAwait(false);
        check(!stopped.Running && stopped.CanStart && stops.SequenceEqual(new[] { 6500 }),
            "Explicit stop signals only the validated controller and waits for it to stop");
        await server.StartAsync().ConfigureAwait(false);
        check(launches.Count == 1, "Unconfirmed LIVE start is blocked after configuration changes");

        Install(loadedAt: bundle);
        var custom = new Probe { Mode = "LIVE" };
        using var adjacent = new ExperimentServer(root, bundle, custom, info =>
        {
            launches.Add(info);
            custom.Offline = false;
            return Process.GetCurrentProcess();
        });
        var started = await adjacent.StartAsync("LIVE").ConfigureAwait(false);
        check(started is { Running: true, Mode: "LIVE" } && launches[^1].WorkingDirectory == bundle &&
            launches[^1].ArgumentList.Last() == "LIVE", "Explicitly confirmed mode uses the current installed bundle");
    }

    private static void Install(string loadedAt)
    {
        File.WriteAllText(Path.Combine(loadedAt, "Start-Experiment.ps1"), "");
        File.WriteAllText(Path.Combine(loadedAt, "ExperimentController.exe"), "");
    }

    private sealed class Probe : HttpMessageHandler
    {
        public bool Offline = true, ValidPage = true, Protected = true;
        public string? Mode = "TEST";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri?.Host != "127.0.0.1" || request.Method != HttpMethod.Get ||
                request.Headers.Contains("Cookie") || request.Headers.Authorization != null)
                throw new InvalidOperationException("Probes must only perform anonymous loopback GETs.");
            if (Offline) throw new HttpRequestException("offline", new SocketException((int)SocketError.ConnectionRefused));
            if (request.RequestUri.AbsolutePath == "/api/state")
                return Task.FromResult(new HttpResponseMessage(Protected ? HttpStatusCode.Unauthorized : HttpStatusCode.OK));
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ValidPage ? "<title>GPT Controller</title><form id=\"login\">" : "other")
            };
            if (Mode != null) response.Headers.Add("X-Experiment-Mode", Mode);
            return Task.FromResult(response);
        }
    }
}
