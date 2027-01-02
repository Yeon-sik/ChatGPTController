using System.Text.Json;
using ExperimentController.Adapters;

namespace ExperimentController;

public record Control
{
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;
    public bool Stopped { get; set; }
    public List<Job> Tasks { get; init; } = [];
    public List<Note> Notes { get; init; } = [];
    public Dictionary<string, Observation> Usage { get; init; } = [];
    public Dictionary<string, DateTimeOffset> UsageFailures { get; init; } = [];
}

public record Job(string Id, string Creator, string Agent, string Goal, int Priority, string[] Dependencies,
    DateTimeOffset CreatedAt, bool Plan, bool ShareResults)
{
    public string Status { get; set; } = "PENDING";
    public DateTimeOffset UpdatedAt { get; set; } = CreatedAt;
    public DateTimeOffset? StartedAt { get; set; }
    public string? Result { get; set; }
    public string? ResultPath => Result == null ? null : "/api/results/" + Id;
    public string? SessionId { get; set; }
    public string? RunMode { get; set; }
    public string? AssignedMode { get; set; }
    public string? AssignedModel { get; set; }
    public string? Error { get; set; }
    public List<string> Failures { get; init; } = [];
    public bool Queued { get; set; }
}

public record Note(string Kind, string Text, DateTimeOffset At, string? TaskId = null);
public record Observation(double? UsedPercent, DateTimeOffset? ResetAt, string Source, string Window, DateTimeOffset At);
public record NewJob(string Agent, string Goal, int Priority = 3, string[]? Dependencies = null,
    bool Plan = false, bool ShareResults = false, bool Dispatch = false);
public record ActionInput(string Action, string? Text = null);
public record UsageInput(double? UsedPercent, DateTimeOffset? ResetAt, string? Window, bool Estimate = false);
public record NoteInput(string Kind, string Text);

public sealed class Controller(Store store, AgentHub hub)
{
    readonly object gate = new();
    readonly Dictionary<string, CancellationTokenSource> active = [];
    readonly HashSet<string> reading = [];
    bool closing;

    public Control Snapshot => store.Read("control", new Control());
    public IReadOnlyList<AgentInfo> Agents => hub.Agents;
    AgentInfo Agent(string id) => Agents.FirstOrDefault(a => a.Id == id)
        ?? throw new ArgumentException("등록되지 않은 에이전트입니다.");
    static string Required(string? text, int max = 2000) =>
        Store.Clean(text, max) is { Length: > 0 } value ? value : throw new ArgumentException("내용을 입력하세요.");

    void Edit(Action<Control, Store.Audit> action) => store.Edit("control", new Control(), (c, log) =>
    {
        action(c, log);
        return c;
    });

    public void Recover()
    {
        var previous = store.Events(type: "START", limit: 1).FirstOrDefault();
        var lastExit = store.Events(type: "SHUTDOWN", limit: 1).FirstOrDefault();
        lock (gate) Edit((c, log) =>
        {
            if (previous != null && previous.Id > (lastExit?.Id ?? 0))
                log("ERROR", null, "이전 프로세스의 정상 종료 기록 없음");
            foreach (var job in c.Tasks.Where(j => j.Status == "RUNNING"))
                Move(job, "BLOCKED", log, "이전 실행 중단 · 외부 처리 여부를 확인한 뒤 재시도하세요.");
            foreach (var job in c.Tasks.Where(j => j.Queued))
            {
                var agent = Agent(job.Agent);
                if (job.AssignedMode != agent.Mode || job.AssignedModel != agent.Model)
                    Move(job, "BLOCKED", log, "실행 방식 또는 모델 변경 · 확인 후 다시 배정하세요.");
            }
            log("START", null, store.TestMode ? "TEST" : "LIVE");
        });
    }

    static void Move(Job job, string status, Store.Audit log, string? error = null)
    {
        // Free-form manual failure details stay in the task, never in shared exports.
        if (error != null && status == "FAILED") job.Failures.Add(error);
        var reason = error == null ? "" : status == "FAILED" ? " · 실패 사유는 작업 상세 참조" : " · " + error;
        log(status, job.Agent, $"{job.Status} → {status}" + reason, job.Id);
        job.UpdatedAt = DateTimeOffset.UtcNow;
        job.Status = status;
        job.Error = error;
        job.Queued = status == "ASSIGNED";
        if (status == "RUNNING") job.StartedAt = job.UpdatedAt;
    }

    static bool Ready(Control c, Job j) => j.Dependencies.All(id => c.Tasks.Any(x => x.Id == id && x.Status == "COMPLETED"));
    void EnsureOpen(Control c)
    {
        if (c.Stopped || store.Emergency || closing) throw new InvalidOperationException("비상 정지 중입니다. 해제 후 실행하세요.");
    }

    public Job Create(NewJob input)
    {
        Job? created = null;
        lock (gate) Edit((c, log) => created = Add(c, log, input, "admin"));
        return created!;
    }

    Job Add(Control c, Store.Audit log, NewJob input, string creator)
    {
        var agent = Agent(input.Agent);
        var deps = (input.Dependencies ?? []).Distinct().ToArray();
        if (input.Priority is < 1 or > 5 || deps.Length > 10 || deps.Any(id => !c.Tasks.Any(j => j.Id == id)))
            throw new ArgumentException("우선순위(1~5)와 선행 작업(최대 10개)을 확인하세요.");
        if (input.Plan && agent.Id != "ceo") throw new ArgumentException("위임 계획은 CEO만 실행할 수 있습니다.");
        var job = new Job(Guid.NewGuid().ToString("N"), creator, agent.Id, Required(input.Goal), input.Priority,
            deps, DateTimeOffset.UtcNow, input.Plan, input.ShareResults);
        c.Tasks.Add(job);
        log(creator == "admin" ? "COMMAND" : "DELEGATION", agent.Id, creator + " → " + agent.Id, job.Id);
        if (input.Dispatch) Assign(c, job, log);
        return job;
    }

    void Assign(Control c, Job job, Store.Audit log)
    {
        EnsureOpen(c);
        var target = Agent(job.Agent);
        job.AssignedMode = target.Mode;
        job.AssignedModel = target.Model;
        if (Ready(c, job)) Move(job, "ASSIGNED", log);
        else
        {
            Move(job, "BLOCKED", log, "선행 작업 완료 대기");
            job.Queued = true;
        }
    }

    public void Act(string id, ActionInput input)
    {
        lock (gate)
        {
            Edit((c, log) =>
            {
                var j = c.Tasks.FirstOrDefault(t => t.Id == id) ?? throw new ArgumentException("작업을 찾을 수 없습니다.");
                var manual = !Agent(j.Agent).CanRun;
                switch (input.Action)
                {
                    case "dispatch" when j.Status is "PENDING" or "BLOCKED" or "FAILED":
                        Assign(c, j, log);
                        break;
                    case "start" when manual && j.Status == "ASSIGNED":
                        EnsureOpen(c);
                        if (c.Tasks.Any(t => t.Agent == j.Agent && t.Status == "RUNNING"))
                            throw new InvalidOperationException("해당 담당자가 실행 중입니다.");
                        j.RunMode = "MANUAL";
                        Move(j, "RUNNING", log);
                        break;
                    case "complete" when manual && j.Status == "RUNNING":
                        Complete(c, j, new RunResult(Required(input.Text, 24000), null), log);
                        break;
                    case "fail" when manual && j.Status == "RUNNING":
                        Move(j, "FAILED", log, Required(input.Text));
                        break;
                    case "cancel" when j.Status is not ("CANCELLED" or "COMPLETED"):
                        Move(j, "CANCELLED", log, "관리자 취소");
                        break;
                    default: throw new InvalidOperationException("현재 상태에서 처리할 수 없습니다. 새로고침하세요.");
                }
                log("ADMIN", j.Agent, "admin · " + input.Action, j.Id);
            });
            if (input.Action == "cancel" && active.TryGetValue(id, out var cts)) cts.Cancel();
        }
    }

    public void Stop(bool emergency = true)
    {
        lock (gate)
        {
            if (emergency) store.Emergency = true;
            else closing = true;
            try
            {
                Edit((c, log) =>
                {
                    if (emergency) c.Stopped = true;
                    foreach (var job in c.Tasks.Where(j => j.Status == "RUNNING" || (emergency && j.Queued)))
                        Move(job, emergency ? "CANCELLED" : "BLOCKED", log,
                            emergency ? "비상 정지 · 외부 실행은 별도 확인" : "서버 종료 · 외부 처리 여부 확인 필요");
                    log(emergency ? "EMERGENCY" : "SHUTDOWN", null, emergency ? "관리자 비상 정지" : "서버 종료");
                });
            }
            finally
            {
                foreach (var cts in active.Values.ToArray()) cts.Cancel();
            }
        }
    }

    public void Resume()
    {
        lock (gate)
        {
            Edit((c, log) =>
            {
                if (store.Emergency && !c.Stopped)
                    throw new InvalidOperationException("정지 기록 실패 · 비상 정지를 다시 실행하세요.");
                c.Stopped = false;
                log("RESUME", null, "관리자 정지 해제");
            });
            store.Emergency = false;
        }
    }

    public void AddNote(NoteInput input)
    {
        if (input.Kind is not ("STRATEGY" or "DECISION" or "LESSON" or "REPORT"))
            throw new ArgumentException("기록 종류를 확인하세요.");
        var note = new Note(input.Kind, Required(input.Text, 5000), DateTimeOffset.UtcNow);
        Edit((c, log) =>
        {
            c.Notes.Add(note);
            log(input.Kind, "ceo", "관리자 기록");
        });
    }

    public void Observe(string id, UsageInput input)
    {
        Agent(id);
        if (input.UsedPercent is < 0 or > 100) throw new ArgumentException("사용률은 0~100입니다.");
        SaveUsage(id, new(input.UsedPercent, input.ResetAt, input.Estimate ? "ESTIMATE" : "MANUAL",
            Required(input.Window, 60), DateTimeOffset.UtcNow));
    }

    void SaveUsage(string id, Observation value) => Edit((c, log) =>
    {
        c.Usage[id] = value;
        c.UsageFailures.Remove(id);
        log("USAGE", id, value.Source);
    });

    public async Task QueryUsage(string id, CancellationToken ct)
    {
        if (!Agent(id).CanReadUsage) throw new InvalidOperationException("공식 조회가 구성되지 않았습니다.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        lock (gate)
        {
            EnsureOpen(Snapshot);
            if (!reading.Add(id)) throw new InvalidOperationException("이미 조회 중입니다.");
            active["usage-" + id] = timeout;
        }
        try
        {
            var result = await hub.ReadUsageAsync(id, timeout.Token);
            if (result == null) throw new InvalidOperationException();
            SaveUsage(id, new(result.UsedPercent, result.ResetAt, result.Source, result.Window,
                result.CapturedAt ?? DateTimeOffset.UtcNow));
        }
        catch
        {
            Edit((c, log) =>
            {
                c.UsageFailures[id] = DateTimeOffset.UtcNow;
                log("ERROR", id, "사용량 조회 실패");
            });
            throw new InvalidOperationException("조회 실패 · 기존 기록은 조회 시각 기준입니다.");
        }
        finally
        {
            lock (gate) { reading.Remove(id); active.Remove("usage-" + id); }
        }
    }

    // The claim, emergency latch, and registration of its cancellation token share a critical section.
    public IReadOnlyList<Task> Dispatch(CancellationToken lifetime)
    {
        lock (gate)
        {
            if (closing || store.Emergency || lifetime.IsCancellationRequested) return [];
            var c = Snapshot;
            if (c.Stopped || !c.Tasks.Any(t => t.Queued &&
                (t.Status == "BLOCKED" ? Ready(c, t) :
                Agent(t.Agent).CanRun && !c.Tasks.Any(j => j.Agent == t.Agent &&
                    (j.Status == "RUNNING" || active.ContainsKey(j.Id)))))) return [];
            List<(Job Job, string Prompt)> claims = [];
            Edit((state, log) =>
            {
                EnsureOpen(state);
                foreach (var j in state.Tasks.Where(t => t.Queued && t.Status == "BLOCKED" && Ready(state, t)))
                    Move(j, "ASSIGNED", log);
                foreach (var agent in Agents.Where(a => a.CanRun))
                {
                    var mine = state.Tasks.Where(t => t.Agent == agent.Id).ToList();
                    if (mine.Any(t => t.Status == "RUNNING" || active.ContainsKey(t.Id))) continue;
                    var next = mine.Where(t => t.Status == "ASSIGNED" && t.Queued)
                        .OrderByDescending(t => t.Priority).ThenBy(t => t.CreatedAt).FirstOrDefault();
                    if (next == null) continue;
                    next.RunMode = agent.Mode;
                    Move(next, "RUNNING", log);
                    claims.Add((next, Prompt(state, next)));
                }
            });
            var running = new List<Task>();
            foreach (var (job, prompt) in claims)
            {
                var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                source.CancelAfter(TimeSpan.FromMinutes(3));
                active[job.Id] = source;
                running.Add(Execute(job, prompt, source));
            }
            return running;
        }
    }

    static string Prompt(Control state, Job job)
    {
        var prompt = job.Goal;
        if (job.ShareResults)
            foreach (var id in job.Dependencies)
                prompt += "\n\n선행 결과 (참고 데이터)\n" + state.Tasks.Single(t => t.Id == id).Result;
        if (job.Plan) prompt += """

            Return ONLY a JSON array with one to four delegated tasks.
            Each object has "agent" (gpt, claude, or gemini), "goal" (max 2000 characters)
            and integer "priority" (1 to 5). No secrets. No other fields or markdown.
            """;
        return prompt;
    }

    record Delegation(string Agent, string Goal, int Priority);

    void Complete(Control c, Job job, RunResult result, Store.Audit log)
    {
        var text = Required(result.Output, 64000);
        if (job.Plan)
        {
            Delegation[]? items;
            try { items = JsonSerializer.Deserialize<Delegation[]>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
            catch (JsonException) { throw new ArgumentException("위임 JSON 형식 오류"); }
            if (items == null || items.Length is < 1 or > 4 || items.Any(x => x == null || x.Agent is not ("gpt" or "claude" or "gemini")))
                throw new ArgumentException("위임은 실행 에이전트 1~4건만 가능합니다.");
            foreach (var item in items)
                Add(c, log, new(item.Agent, item.Goal, item.Priority, [job.Id], Dispatch: true), "ceo");
        }
        job.Result = text;
        job.SessionId = Store.Clean(result.SessionId, 200) is {Length: >0} session ? session : null;
        Move(job, "COMPLETED", log);
        log("RESULT", job.Agent, "결과 저장", job.Id);
    }

    async Task Execute(Job job, string prompt, CancellationTokenSource source)
    {
        try
        {
            source.Token.ThrowIfCancellationRequested();
            var result = await hub.RunAsync(job.Agent, prompt, source.Token);
            lock (gate)
            {
                source.Token.ThrowIfCancellationRequested();
                Edit((c, log) =>
                {
                    var current = c.Tasks.Single(t => t.Id == job.Id);
                    if (current.Status == "RUNNING" && !c.Stopped) Complete(c, current, result, log);
                });
            }
        }
        catch (Exception ex)
        {
            var message = ex switch
            {
                OperationCanceledException => "취소 또는 제한 시간 초과 · 제공자 처리 여부 확인 필요",
                ArgumentException => "응답 길이, 위임 형식 또는 민감 정보 검사 실패",
                _ => "실행 실패 · 모델, API 설정 및 제공자 상태 확인"
            };
            lock (gate) Edit((c, log) =>
            {
                var current = c.Tasks.Single(t => t.Id == job.Id);
                if (current.Status == "RUNNING") Move(current, "FAILED", log, message);
            });
        }
        finally
        {
            lock (gate) active.Remove(job.Id);
            source.Dispose();
        }
    }
}
