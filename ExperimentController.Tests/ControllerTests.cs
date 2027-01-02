using System.Net;
using ExperimentController.Adapters;

namespace ExperimentController.Tests;

public static class ControllerTests
{
    public static async Task Run(Store store)
    {
        Check(store.TestMode && !store.Stopped, "expected fresh TEST store");
        var controller = new Controller(store, new AgentHub(true));
        controller.Recover();
        await Queue(store, controller);
        await Observations(store, controller);
        ManualAndRecovery(Path.Combine(store.Root, "manual"));
        await EmergencyAndLateResult(Path.Combine(store.Root, "cancel"));
    }

    private static async Task Queue(Store store, Controller controller)
    {
        Job Current(Job job) => controller.Snapshot.Tasks.Single(t => t.Id == job.Id);
        var low = controller.Create(new("gpt", "후순위", Priority: 1));
        Check(low.Status == "PENDING" && controller.Dispatch(default).Count == 0, "pending is not executable");
        controller.Act(low.Id, new("dispatch"));
        var high = controller.Create(new("gpt", "우선 처리", Priority: 5, Dispatch: true));
        var parallel = controller.Create(new("gemini", "독립 작업", Dispatch: true));
        var plan = controller.Create(new("ceo", "위임", Plan: true, Dispatch: true));
        var blocked = controller.Create(new("claude", "선행 작업 대기", Dependencies: [high.Id, high.Id, plan.Id], Dispatch: true));
        Check(blocked is { Status: "BLOCKED", Queued: true, Dependencies.Length: 2 }, "dependency gate");
        Reject<ArgumentException>(() => controller.Create(new("gpt", "잘못된 선행 작업", Dependencies: ["missing"])));
        Reject<ArgumentException>(() => controller.Create(new("gpt", "잘못된 우선순위", Priority: 6)));
        Reject<ArgumentException>(() => controller.Create(new("gpt", "하위 위임", Plan: true)));
        Reject<InvalidOperationException>(() => controller.Act(low.Id, new("complete", "관리자 덮어쓰기")));

        var first = controller.Dispatch(default);
        Check(first.Count == 3, "one claim per ready agent");
        await Task.WhenAll(first);
        Check(Current(high) is { Status: "COMPLETED", StartedAt: not null, Result: not null } &&
              Current(high).ResultPath == "/api/results/" + high.Id && Current(low).Status == "ASSIGNED",
            "priority, result URI and timestamps");
        Check(Current(parallel).Status == "COMPLETED" && Current(plan).Status == "COMPLETED", "parallel completion");
        var child = controller.Snapshot.Tasks.Single(j => j.Creator == "ceo");
        Check(!child.Plan && child.Agent == "gpt" && child.Dependencies.SequenceEqual([plan.Id]) &&
              child.Queued, "bounded one-level delegation");

        var second = controller.Dispatch(default);
        Check(second.Count == 2, "ready dependencies released");
        await Task.WhenAll(second);
        Check(Current(blocked).Status == "COMPLETED" && Current(child).Status == "COMPLETED", "child and dependent finish");
        await Task.WhenAll(controller.Dispatch(default));
        Check(Current(low).Status == "COMPLETED" && controller.Snapshot.Tasks.Count == 6 &&
              controller.Dispatch(default).Count == 0, "drained without duplicate or recursive work");
        var history = store.Events("claude").Where(e => e.TaskId == blocked.Id).Reverse().ToArray();
        Check(history.Select(e => e.Type).SequenceEqual(["COMMAND", "BLOCKED", "ASSIGNED", "RUNNING", "COMPLETED", "RESULT"]),
            "transition history");
        var audit = store.Events("gpt", "DELEGATION").Single();
        Check(audit.TaskId == child.Id && store.Events("gpt", "DELEGATION", audit.At, audit.At).Single().Id == audit.Id &&
              store.Events(before: audit.Id, limit: 2).All(e => e.Id < audit.Id), "event filters and cursor");
    }

    private static async Task Observations(Store store, Controller controller)
    {
        var before = store.Events().Count;
        foreach (var secret in new[] { "password=fixture", "private_key:fixture", new string('f', 64), "Bearer fixture", "a\0b" })
        {
            Reject<ArgumentException>(() => controller.Create(new("gpt", secret)));
            Reject<ArgumentException>(() => controller.AddNote(new("STRATEGY", secret)));
            Reject<ArgumentException>(() => store.Log("UNSAFE", null, secret));
        }
        Check(store.Events().Count == before && controller.Snapshot.Notes.Count == 0, "no sensitive history");
        controller.AddNote(new("STRATEGY", "첫 기록"));
        controller.AddNote(new("STRATEGY", "수정 기록"));
        var strategies = store.Events("ceo", "STRATEGY");
        Check(controller.Snapshot.Notes.Select(n => n.Text).SequenceEqual(["첫 기록", "수정 기록"]) &&
              strategies.Count == 2 && strategies.All(e => !e.Detail.Contains("첫 기록") && !e.Detail.Contains("수정 기록")),
            "strategy history without content in activity log");
        Check(!controller.Snapshot.Usage.ContainsKey("gpt"), "unknown is not zero");
        controller.Observe("gpt", new(0, null, "5h"));
        Check(controller.Snapshot.Usage["gpt"] is { UsedPercent: 0, ResetAt: null, Source: "MANUAL" }, "observed zero");
        controller.Observe("gemini", new(31.5, null, "7d", Estimate: true));
        Reject<ArgumentException>(() => controller.Observe("gemini", new(101, null, "7d")));
        try { await controller.QueryUsage("gemini", default); throw new Exception("TEST queried an external provider."); }
        catch (InvalidOperationException) { }
        Check(controller.Snapshot.Usage["gemini"] is { UsedPercent: 31.5, Source: "ESTIMATE" }, "retain labelled estimate");
    }

    private static void ManualAndRecovery(string root)
    {
        using var client = new HttpClient(new LateResponse());
        var hub = new AgentHub(false, _ => null, client);
        string id;
        using (var db = new Store(root, false))
        {
            var controller = new Controller(db, hub);
            controller.Recover();
            var manual = controller.Create(new("ceo", "계획 검토", Plan: true, Dispatch: true));
            id = manual.Id;
            Check(controller.Dispatch(default).Count == 0, "manual job must not run automatically");
            controller.Act(id, new("start"));
            var events = db.Events().Count;
            const string badPlan = """
                [{"agent":"gpt","goal":"유효한 첫 항목","priority":3},
                 {"agent":"claude","goal":"잘못된 두 번째 항목","priority":8}]
                """;
            Reject<ArgumentException>(() => controller.Act(id, new("complete", badPlan)));
            Check(controller.Snapshot.Tasks.Single().Status == "RUNNING" && db.Events().Count == events,
                "entire delegation batch and audit roll back");
            // Simulate loss of process state without a graceful Stop call.
        }
        // A refused TEST open of LIVE data must release both SQLite and the runner lease.
        Reject<InvalidOperationException>(() => { using var wrongMode = new Store(root, true); });
        using var reopened = new Store(root, false);
        Reject<IOException>(() => { using var duplicate = new Store(root, false); });
        var recovered = new Controller(reopened, hub);
        recovered.Recover();
        Check(recovered.Snapshot.Tasks.Single() is { Status: "BLOCKED", Queued: false, Error: not null } &&
              recovered.Dispatch(default).Count == 0, "interrupted job needs explicit retry");
        recovered.Act(id, new("dispatch"));
        recovered.Act(id, new("start"));
        recovered.Act(id, new("fail", "수동 실패 기록"));
        Check(recovered.Snapshot.Tasks.Single() is { Status: "FAILED", Error: "수동 실패 기록" }, "manual error");
        recovered.Act(id, new("dispatch"));
        recovered.Act(id, new("start"));
        recovered.Act(id, new("complete", """[{"agent":"claude","goal":"수동 후속 작업","priority":3}]"""));
        Check(recovered.Dispatch(default).Count == 0, "runner releases but does not execute manual work");
        var child = recovered.Snapshot.Tasks.Single(t => t.Creator == "ceo");
        Check(child.Status == "ASSIGNED", "completed plan unblocks manual child");
        recovered.Act(child.Id, new("start"));
        recovered.Act(child.Id, new("complete", "보고서"));
        Check(recovered.Snapshot.Tasks.Single(t => t.Id == child.Id).Result == "보고서", "manual result");
    }

    private static async Task EmergencyAndLateResult(string root)
    {
        var provider = new LateResponse();
        using var client = new HttpClient(provider);
        var hub = new AgentHub(false, name => name switch
        {
            "EXP_GPT_MODEL" => "fixture",
            "EXP_GPT_API_KEY" => "offline-fixture",
            _ => null
        }, client);
        using (var db = new Store(root, false))
        {
            var controller = new Controller(db, hub);
            controller.Recover();
            var active = controller.Create(new("gpt", "중지 대상", Dispatch: true));
            controller.Create(new("gpt", "대기 대상", Dependencies: [active.Id], Dispatch: true));
            var task = controller.Dispatch(default).Single();
            await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            controller.Stop();
            provider.Release.TrySetResult();
            await task.WaitAsync(TimeSpan.FromSeconds(5));
            Check(db.Stopped && provider.Cancelled && controller.Snapshot.Tasks.All(t =>
                t is { Status: "CANCELLED", Queued: false, Result: null }), "stop cancels queue, discards late output");
            Check(db.Events(type: "RESULT").Count == 0 && db.Events(type: "FAILED").Count == 0, "no stale terminal events");
            var count = db.Events().Count;
            Reject<InvalidOperationException>(() => controller.Create(new("gpt", "정지 중 실행 시도", Dispatch: true)));
            Check(db.Events().Count == count && controller.Snapshot.Tasks.Count == 2, "stop rolls back command");
        }
        using var reopened = new Store(root, false);
        var restored = new Controller(reopened, hub);
        restored.Recover();
        Check(reopened.Stopped && restored.Dispatch(default).Count == 0, "emergency persists after restart");
        restored.Resume();
        Check(!reopened.Stopped && restored.Dispatch(default).Count == 0 &&
              reopened.Events(type: "EMERGENCY").Count == 1 && reopened.Events(type: "RESUME").Count == 1,
            "resume does not replay cancelled jobs");
    }

    private sealed class LateResponse : HttpMessageHandler
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Cancelled { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Started.TrySetResult();
            await Release.Task;
            Cancelled = ct.IsCancellationRequested;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"late"}]}]}
                    """)
            };
        }
    }

    private static void Check(bool passed, string label)
    {
        if (!passed) throw new Exception("Controller assertion failed: " + label);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); throw new Exception("Expected rejection: " + typeof(T).Name); }
        catch (T) { }
    }
}
