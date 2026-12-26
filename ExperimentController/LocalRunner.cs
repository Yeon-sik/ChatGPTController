using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using YeonsikPresence.ControlTower.Services;

namespace ExperimentController;

public sealed class Machine
{
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory memory);
    [StructLayout(LayoutKind.Sequential)]
    struct Memory
    {
        public uint Length, Load;
        public ulong Total, Available, Page, FreePage, Virtual, FreeVirtual, Extended;
    }

    (ulong Idle, ulong Total)? last;
    public DateTimeOffset? Heartbeat { get; private set; }
    double? cpu;
    public void Tick()
    {
        lock (this)
        {
            Heartbeat = DateTimeOffset.UtcNow;
            cpu = null;
            if (!GetSystemTimes(out var idle, out var kernel, out var user)) return;
            var total = kernel + user;
            if (last is { } prev && total > prev.Total && idle >= prev.Idle)
                cpu = Math.Round(Math.Clamp(100d - 100d * (idle - prev.Idle) / (total - prev.Total), 0, 100), 1);
            last = (idle, total);
        }
    }

    public object Snapshot(string root)
    {
        var memory = new Memory { Length = (uint)Marshal.SizeOf<Memory>() };
        var ram = GlobalMemoryStatusEx(ref memory);
        var disk = new DriveInfo(Path.GetPathRoot(root)!);
        var processes = new List<object>();
        foreach (var name in new[] { "codex", "claude", "gemini", "antigravity" })
        {
            foreach (var process in Process.GetProcessesByName(name))
                using (process) processes.Add(new { name, pid = process.Id });
        }
        lock (this) return new
        {
            cpu, heartbeat = Heartbeat, online = Heartbeat > DateTimeOffset.UtcNow.AddSeconds(-15),
            ramTotal = ram ? memory.Total : (ulong?)null, ramUsed = ram ? memory.Total - memory.Available : (ulong?)null,
            diskTotal = disk.TotalSize, diskUsed = disk.TotalSize - disk.TotalFreeSpace,
            network = NetworkInterface.GetIsNetworkAvailable(), uptime = Environment.TickCount64 / 1000, processes
        };
    }
}

public sealed class LocalRunner(Controller controller, Store store, Machine machine, DiscordBridge discord,
    IHostApplicationLifetime lifetime) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        while (!lifetime.ApplicationStarted.IsCancellationRequested) await Task.Delay(100, token);
        List<Task> pending = [];
        DateTimeOffset next = default;
        while (!token.IsCancellationRequested)
        {
            try
            {
                foreach (var done in pending.Where(t => t.IsCompleted).ToArray())
                {
                    pending.Remove(done);
                    await done;
                }
                if (DateTimeOffset.UtcNow >= next)
                {
                    machine.Tick();
                    next = DateTimeOffset.UtcNow.AddSeconds(5);
                    try { discord.Project(controller.Snapshot); }
                    catch (IOException) { store.Log("DISCORD_FAILURE", null, "상태 파일 갱신 실패"); }
                }
                pending.AddRange(controller.Dispatch(token));
            }
            catch (Exception e)
            {
                store.Log("ERROR", null, "Runner · " + e.GetType().Name);
            }
            try { await Task.Delay(1000, token); } catch (OperationCanceledException) { break; }
        }
        await Task.WhenAll(pending);
    }
}

public sealed class DiscordBridge(Store store, Controller controller, Settings settings) : BackgroundService
{
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(8) };
    readonly string? url = store.TestMode ? null : Environment.GetEnvironmentVariable("EXP_DISCORD_WEBHOOK");
    public bool PresenceEnabled { get; } = !store.TestMode && Environment.GetEnvironmentVariable("EXP_PRESENCE") == "1";
    public bool WebhookEnabled => url != null && System.Text.RegularExpressions.Regex.IsMatch(url,
        @"^https://discord\.com/api/webhooks/[0-9]+/[\w-]+$");

    public void Project(Control state)
    {
        if (!PresenceEnabled) return;
        bool Running(string id) => state.Tasks.Any(j => j.Agent == id && j.Status == "RUNNING");
        var projection = new ExperimentPresence(DateTimeOffset.UtcNow, state.Stopped, state.Tasks.Count(j => j.Queued),
            Running("ceo"), Running("gpt"), Running("claude"), Running("gemini"));
        var path = ExperimentPresence.FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(projection));
        File.Move(path + ".tmp", path, true);
    }

    public static string Report(Store store, DateTime day)
    {
        var from = new DateTimeOffset(day.Date);
        var to = new DateTimeOffset(day.Date.AddDays(1)).AddMilliseconds(-1);
        var events = store.Events(from: from, to: to, limit: 100000);
        int Count(string type) => events.Count(e => e.Type == type);
        return $"{day:yyyy-MM-dd} · 명령 {Count("COMMAND")} · 위임 {Count("DELEGATION")} · 완료 {Count("COMPLETED")} · 실패 {Count("FAILED")} · 오류 {Count("ERROR")} · 정지 {Count("EMERGENCY")}";
    }

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        var cursor = store.Events(limit: 1).FirstOrDefault()?.Id ?? 0;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var day = DateTime.Today.AddDays(-1);
                var notes = controller.Snapshot;
                if (notes.StartedAt.LocalDateTime.Date <= day && !notes.Notes.Any(n =>
                    n.Kind == "REPORT" && n.Text.StartsWith(day.ToString("yyyy-MM-dd"), StringComparison.Ordinal)))
                {
                    var summary = Report(store, day);
                    store.Edit("control", new Control(), (c, log) =>
                    {
                        c.Notes.Add(new("REPORT", summary, DateTimeOffset.UtcNow));
                        log("DAILY", null, summary);
                        return c;
                    });
                }
                if (WebhookEnabled)
                {
                    var batch = store.Events(limit: 200).Where(e => e.Id > cursor).ToArray();
                    if (batch.Length > 0)
                    {
                        var lines = batch.Where(e => e.Type is "FAILED" or "ERROR" or "EMERGENCY" or "RESUME" or "COMPLETED"
                            or "STRATEGY" or "DELEGATION" or "DAILY" or "START" or "WALLET_TRANSACTION" or "WALLET_ERROR")
                            .OrderByDescending(e => e.Type is "EMERGENCY" or "DAILY").Take(12)
                            .Select(e => e.Type == "DAILY" ? e.Detail : $"{e.At.ToLocalTime():HH:mm} · {e.Agent ?? "Runner"} · {e.Type}").ToArray();
                        if (lines.Length > 0)
                        {
                            var content = string.Join('\n', lines) + (settings.Remote == null ? "" : $"\n<{settings.Remote}>");
                            using var response = await Client.PostAsJsonAsync(url, new { content, allowed_mentions = new { parse = Array.Empty<string>() } }, token);
                            response.EnsureSuccessStatusCode();
                        }
                        cursor = batch[0].Id;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) { store.Log("DISCORD_FAILURE", null, "전달 확인 실패 · " + ex.GetType().Name); }
            await Task.Delay(10000, token);
        }
    }
}
