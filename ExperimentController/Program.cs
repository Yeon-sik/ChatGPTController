using System.Net;
using System.Text;
using ExperimentController;
using ExperimentController.Adapters;
using ExperimentController.Archive;
using ExperimentController.Finance;

var settings = args is ["--desktop-launch", var mode] ? InstalledStartup.Load(mode) : new Settings();
using var shutdown = new EventWaitHandle(false, EventResetMode.AutoReset,
    $@"Local\GPTController-Stop-{settings.Port}", out var first);
if (!first) throw new InvalidOperationException("Controller already running on the configured port.");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    ContentRootPath = AppContext.BaseDirectory,
    WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
});
builder.Logging.ClearProviders();
builder.Configuration.Sources.Clear();
builder.WebHost.ConfigureKestrel(server =>
{
    server.AddServerHeader = false;
    server.Limits.MaxRequestBodySize = 128 * 1024;
    server.Listen(IPAddress.Loopback, settings.Port);
});

using var store = new Store(settings.Root, settings.Test);
var controller = new Controller(store, new AgentHub(settings.Test));
var archive = new ArchiveModule(store);
var access = new Access(settings);
var iosFleet = new IOSFleet(settings, store);
var machine = new Machine();
var discord = new DiscordBridge(store, controller, settings);
builder.Services.AddSingleton(controller);
builder.Services.AddSingleton(store);
builder.Services.AddSingleton(machine);
builder.Services.AddSingleton(discord);
builder.Services.AddHostedService<LocalRunner>();
builder.Services.AddHostedService(_ => discord);
var app = builder.Build();
var stopRegistration = ThreadPool.RegisterWaitForSingleObject(shutdown,
    (_, _) => app.Lifetime.StopApplication(), null, Timeout.Infinite, true);
controller.Recover();
app.Lifetime.ApplicationStopping.Register(() =>
{
    try { controller.Stop(false); }
    finally { iosFleet.Cancel(); archive.Stop(); }
});

app.Use(async (ctx, next) =>
{
    try { await next(ctx); }
    catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { }
    catch (Exception ex) when (!ctx.Response.HasStarted)
    {
        var status = ex switch
        {
            BadHttpRequestException bad => bad.StatusCode,
            System.Text.Json.JsonException or ArgumentException or FormatException => 400,
            InvalidOperationException => 409,
            _ => 500
        };
        var safe = (ex is ArgumentException or InvalidOperationException) && ex.Message.Any(c => c is >= '가' and <= '힣')
            && ex.Message.Length < 160 && !ex.Message.Contains('\\');
        var message = safe ? ex.Message : status == 400 ? "입력 형식을 확인하세요." : "요청을 처리하지 못했습니다.";
        ctx.Response.StatusCode = status;
        if (status >= 500) store.Log("ERROR", null, "HTTP · " + ex.GetType().Name);
        await ctx.Response.WriteAsJsonAsync(new { message });
    }
});
app.Use(access.Check);
app.UseDefaultFiles();
app.UseStaticFiles();
var api = app.MapGroup("/api");
api.MapGet("/ios/fleet", () => iosFleet.Snapshot());
api.MapPost("/ios/fleet/refresh", (IOSFleet.RefreshInput input, CancellationToken token) =>
    iosFleet.RefreshAsync(input, token, app.Lifetime.ApplicationStopping));
api.MapGet("/state", () =>
{
    var state = controller.Snapshot;
    return new
    {
        now = DateTimeOffset.UtcNow, settings.Test, state.StartedAt, stopped = store.Emergency || state.Stopped, state.Tasks, state.Notes, state.Usage,
        controller.Agents, state.UsageFailures, events = store.Events(limit: 100), system = machine.Snapshot(store.Root),
        archive = archive.Summary(), finance = FinanceModule.Summary(store),
        discord = new { discord.PresenceEnabled, discord.WebhookEnabled }
    };
});
api.MapPost("/tasks", (NewJob input) => controller.Create(input));
api.MapPost("/tasks/{id}", (string id, ActionInput input) => controller.Act(id, input));
api.MapGet("/results/{id}", (string id) =>
    controller.Snapshot.Tasks.Find(t => t.Id == id)?.Result is string output
        ? Results.File(Encoding.UTF8.GetBytes(output), "text/plain", id + ".txt") : Results.NotFound());
api.MapPost("/notes", (NoteInput input) => controller.AddNote(input));
api.MapPost("/usage/{agent}", (string agent, UsageInput input) => controller.Observe(agent, input));
api.MapPost("/usage/{agent}/read", (string agent, CancellationToken token) => controller.QueryUsage(agent, token));
api.MapPost("/stop", () =>
{
    try { controller.Stop(); }
    finally { iosFleet.Cancel(); archive.Stop(); }
    return Results.Ok(new { stopped = true });
});
api.MapPost("/resume", () => controller.Resume());
api.MapGet("/events", (string? agent, string? type, DateTimeOffset? from, DateTimeOffset? to, string? format, long? before) =>
{
    if (from > to) throw new ArgumentException("시작일과 종료일을 확인하세요.");
    var events = store.Events(agent, type, from, to, format == null ? 500 : 100000, before);
    if (format == "csv")
    {
        static string Cell(string? value)
        {
            var s = (value ?? "").Replace("\"", "\"\"");
            if (s.TrimStart().FirstOrDefault() is '=' or '-' or '+' or '@') s = "'" + s;
            return "\"" + s + "\"";
        }
        var csv = new StringBuilder("\uFEFFid,at,type,agent,detail,taskId\r\n");
        foreach (var a in events)
            csv.AppendLine($"{a.Id},{a.At:O},{Cell(a.Type)},{Cell(a.Agent)},{Cell(a.Detail)},{Cell(a.TaskId)}");
        return Results.File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv", "activity.csv");
    }
    if (format == "json")
        return Results.File(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(events,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)), "application/json", "activity.json");
    return Results.Ok(events);
});
FinanceModule.Map(api, store);
archive.Map(api);
Console.WriteLine($"GPT Controller · {(settings.Test ? "TEST" : "LIVE")} · http://127.0.0.1:{settings.Port}");
try { await app.RunAsync(); }
finally { stopRegistration.Unregister(null); }
