using System.Collections.Concurrent;
using System.Text.Json;
using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.ControlTower.Services;

public sealed class CodexAppServerClient : IWorkSource, IUsageSource, IAsyncDisposable
{
    private const int ThreadDiscoveryLimit = 20;
    private const int TrackedChatLimit = 10;
    private const int ObservedThreadLimit = 100;
    private static readonly TimeSpan RecentActivityWindow = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan FutureActivityTolerance = TimeSpan.FromSeconds(5);
    private readonly Func<CancellationToken, Task<IJsonRpcTransport>> _transportFactory;
    private readonly Func<string, DateTimeOffset?> _threadLastWriteTimeProvider;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private readonly ConcurrentDictionary<string, LiveTaskProjection> _liveTasks =
        new(StringComparer.Ordinal);
    private readonly object _chatTrackingGate = new();
    private readonly Dictionary<string, TaskSnapshot> _trackedChats =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset?> _observedThreadUpdates =
        new(StringComparer.Ordinal);
    private IJsonRpcTransport? _transport;
    private bool _chatDiscoverySeeded;
    private int _disposed;

    public CodexAppServerClient(
        Func<CancellationToken, Task<IJsonRpcTransport>> transportFactory,
        string executableResult,
        Func<string, DateTimeOffset?>? threadLastWriteTimeProvider = null,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        _transportFactory = transportFactory;
        _threadLastWriteTimeProvider =
            threadLastWriteTimeProvider ?? ReadThreadLastWriteTimeUtc;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        ExecutableResult = executableResult;
    }

    public bool IsConnected { get; private set; }
    public bool? UsageApiAvailable { get; private set; }
    public int? LoadedThreadCount { get; private set; }
    public string ExecutableResult { get; }
    public string ConnectionMethod => "codex app-server / stdio JSON-RPC";
    public string? LastJsonRpcError { get; private set; }
    public string? LastPartialDataError { get; private set; }
    public string? LastStderrSummary { get; private set; }

    public event EventHandler? LiveDataChanged;

    public static bool TryCreateDefault(
        out CodexAppServerClient? client,
        out string diagnostic)
    {
        if (!CodexCliLocator.TryLocate(out var command, out diagnostic) || command is null)
        {
            client = null;
            return false;
        }

        client = new CodexAppServerClient(
            async cancellationToken =>
            {
                var transport = await JsonRpcTransport.StartProcessAsync(
                    command,
                    ["app-server", "--listen", "stdio://"],
                    cancellationToken).ConfigureAwait(false);
                return transport;
            },
            diagnostic);
        return true;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (IsConnected && _transport is { IsRunning: true })
            return;

        await _connectionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsConnected && _transport is { IsRunning: true })
                return;

            await DisposeTransportAsync().ConfigureAwait(false);
            var transport = await _transportFactory(cancellationToken).ConfigureAwait(false);
            transport.NotificationReceived += OnNotification;
            transport.StderrReceived += OnStderr;
            transport.Faulted += OnTransportFaulted;
            _transport = transport;

            try
            {
                await transport.StartAsync(cancellationToken).ConfigureAwait(false);
                await transport.SendRequestAsync(
                    "initialize",
                    new
                    {
                        clientInfo = new
                        {
                            name = "yeonsik_presence",
                            title = "Yeonsik Presence Control Tower",
                            version = "1.0.0"
                        }
                    },
                    cancellationToken).ConfigureAwait(false);
                await transport.SendNotificationAsync(
                    "initialized",
                    new { },
                    cancellationToken).ConfigureAwait(false);
                IsConnected = true;
                LastJsonRpcError = null;
            }
            catch (Exception ex)
            {
                LastJsonRpcError = DiagnosticSanitizer.Summarize(ex.Message);
                await DisposeTransportAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _connectionGate.Release();
        }
    }

    public async Task<IReadOnlyList<TaskSnapshot>> GetTasksAsync(
        CancellationToken cancellationToken = default)
    {
        await ConnectAsync(cancellationToken).ConfigureAwait(false);
        var transport = RequireTransport();
        var partialErrors = new ConcurrentQueue<string>();
        LastPartialDataError = null;

        // A Thread is one Codex conversation. Read only a bounded newest page
        // and intentionally omit sourceKinds: app-server then applies its
        // interactive-source default instead of returning exec/sub-agent
        // sessions. The first refresh seeds one row; later refreshes add only
        // conversations that are new or have become active again.
        var result = await SendRequestAsync(
            transport,
            "thread/list",
            new
            {
                limit = ThreadDiscoveryLimit,
                sortKey = "updated_at",
                sortDirection = "desc",
                useStateDbOnly = true
            },
            cancellationToken).ConfigureAwait(false);
        if (!CodexDataParser.TryParseThreadList(
                result,
                out var page,
                out var parseError) ||
            page is null)
        {
            throw new JsonException(parseError ?? "thread/list 응답을 해석하지 못했습니다.");
        }

        var discoveredChats = page.Snapshots
            .Take(ThreadDiscoveryLimit)
            .Select(ApplyObservedActivity);
        var (_, goalCandidates) = TrackDiscoveredChats(discoveredChats);

        await ReadLoadedThreadsAsync(
            transport,
            partialErrors,
            cancellationToken).ConfigureAwait(false);
        var goals = await ReadGoalsAsync(
            transport,
            goalCandidates,
            partialErrors,
            cancellationToken).ConfigureAwait(false);
        LastPartialDataError = partialErrors.FirstOrDefault();
        var snapshots = MergeGoalsIntoTrackedChats(goals);

        var projected = new TaskSnapshot[snapshots.Length];
        for (var index = 0; index < snapshots.Length; index++)
        {
            // Re-evaluate tracked rows as well as the newest discovery page so
            // Observed never becomes a permanent pseudo-live state.
            var snapshot = ApplyObservedActivity(snapshots[index]);
            if (snapshot.Id is { } id && goals.TryGetValue(id, out var goal))
            {
                snapshot = snapshot with
                {
                    Goal = goal,
                    UsedTokens = goal?.TokensUsed,
                    TokenBudget = goal?.TokenBudget,
                    ElapsedSeconds = goal?.TimeUsedSeconds
                };
            }

            if (snapshot.Id is { } liveId &&
                _liveTasks.TryGetValue(liveId, out var live))
            {
                snapshot = ApplyLiveProjection(snapshot, live);
            }

            projected[index] = snapshot;
        }

        return projected;
    }

    private (
        TaskSnapshot[] TrackedSnapshots,
        TaskSnapshot[] GoalCandidates) TrackDiscoveredChats(
        IEnumerable<TaskSnapshot> discoveredSnapshots)
    {
        var discovered = discoveredSnapshots
            .Where(snapshot => !string.IsNullOrWhiteSpace(snapshot.Id))
            .Take(ThreadDiscoveryLimit)
            .ToArray();

        lock (_chatTrackingGate)
        {
            var goalCandidateIds = new HashSet<string>(StringComparer.Ordinal);

            if (!_chatDiscoverySeeded)
            {
                foreach (var snapshot in discovered)
                {
                    RememberObservedRevision(snapshot);
                }

                if (discovered.FirstOrDefault() is { Id: { } seedId } seed)
                {
                    _trackedChats[seedId] = seed;
                    goalCandidateIds.Add(seedId);
                }

                _chatDiscoverySeeded = true;
            }
            else
            {
                foreach (var snapshot in discovered)
                {
                    var id = snapshot.Id!;
                    var revision = GetThreadRevision(snapshot);
                    var wasObserved = _observedThreadUpdates.TryGetValue(
                        id,
                        out var previousRevision);
                    var isTracked = _trackedChats.TryGetValue(
                        id,
                        out var existing);
                    var becameActive = !wasObserved ||
                        IsNewerRevision(revision, previousRevision) ||
                        (!isTracked && _liveTasks.ContainsKey(id));

                    if (isTracked)
                    {
                        _trackedChats[id] = MergeTrackedChat(existing!, snapshot);
                        if (becameActive)
                        {
                            goalCandidateIds.Add(id);
                        }
                    }
                    else if (becameActive)
                    {
                        _trackedChats[id] = snapshot;
                        goalCandidateIds.Add(id);
                    }

                    RememberObservedRevision(snapshot);
                }
            }

            PruneTrackedChats(goalCandidateIds);
            PruneObservedThreads();

            var tracked = GetOrderedTrackedChats();
            var goalCandidates = tracked
                .Where(snapshot =>
                    snapshot.Id is { } id &&
                    goalCandidateIds.Contains(id))
                .ToArray();
            return (tracked, goalCandidates);
        }
    }

    private TaskSnapshot[] MergeGoalsIntoTrackedChats(
        IReadOnlyDictionary<string, GoalSnapshot> goals)
    {
        lock (_chatTrackingGate)
        {
            foreach (var (threadId, goal) in goals)
            {
                if (!_trackedChats.TryGetValue(threadId, out var snapshot))
                {
                    continue;
                }

                _trackedChats[threadId] = snapshot with
                {
                    Goal = goal,
                    UsedTokens = goal.TokensUsed,
                    TokenBudget = goal.TokenBudget,
                    ElapsedSeconds = goal.TimeUsedSeconds
                };
            }

            return GetOrderedTrackedChats();
        }
    }

    private TaskSnapshot[] GetOrderedTrackedChats()
    {
        return _trackedChats.Values
            .OrderByDescending(GetThreadRevision)
            .ThenBy(snapshot => snapshot.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(TrackedChatLimit)
            .ToArray();
    }

    private void PruneTrackedChats(ISet<string> goalCandidateIds)
    {
        var retainedIds = _trackedChats.Values
            .OrderByDescending(GetThreadRevision)
            .ThenBy(snapshot => snapshot.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(TrackedChatLimit)
            .Select(snapshot => snapshot.Id!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var threadId in _trackedChats.Keys
                     .Where(threadId => !retainedIds.Contains(threadId))
                     .ToArray())
        {
            _trackedChats.Remove(threadId);
            goalCandidateIds.Remove(threadId);
        }
    }

    private void PruneObservedThreads()
    {
        if (_observedThreadUpdates.Count <= ObservedThreadLimit)
        {
            return;
        }

        var retainedIds = _observedThreadUpdates
            .OrderByDescending(pair => pair.Value)
            .Take(ObservedThreadLimit)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var threadId in _observedThreadUpdates.Keys
                     .Where(threadId => !retainedIds.Contains(threadId))
                     .ToArray())
        {
            _observedThreadUpdates.Remove(threadId);
        }
    }

    private void RememberObservedRevision(TaskSnapshot snapshot)
    {
        var threadId = snapshot.Id!;
        var revision = GetThreadRevision(snapshot);
        if (!_observedThreadUpdates.TryGetValue(threadId, out var previous) ||
            IsNewerRevision(revision, previous))
        {
            _observedThreadUpdates[threadId] = revision;
        }
    }

    private static bool IsNewerRevision(
        DateTimeOffset? current,
        DateTimeOffset? previous)
    {
        return current is { } currentValue &&
               (previous is null || currentValue > previous.Value);
    }

    private static DateTimeOffset? GetThreadRevision(TaskSnapshot snapshot) =>
        snapshot.UpdatedAt ?? snapshot.CreatedAt;

    private TaskSnapshot ApplyObservedActivity(TaskSnapshot snapshot)
    {
        var canBecomeObserved =
            snapshot.Status == Models.TaskStatus.Unknown &&
            snapshot.Confidence == DataConfidence.Persisted;
        var isAlreadyObserved =
            snapshot.Status == Models.TaskStatus.RecentlyActive &&
            snapshot.Confidence == DataConfidence.Observed;
        if (!snapshot.IsLocal || (!canBecomeObserved && !isAlreadyObserved))
        {
            return snapshot;
        }

        DateTimeOffset? lastActivityAt = null;
        if (!string.IsNullOrWhiteSpace(snapshot.ThreadPath))
        {
            try
            {
                lastActivityAt = _threadLastWriteTimeProvider(snapshot.ThreadPath);
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException or
                    ArgumentException or NotSupportedException)
            {
                // A path reported by the unstable protocol field may disappear
                // between list and metadata lookup. Fall back to updatedAt.
            }

        }

        lastActivityAt ??= snapshot.UpdatedAt;
        if (lastActivityAt is not { } observedAt)
        {
            return isAlreadyObserved
                ? snapshot with
                {
                    Status = Models.TaskStatus.Unknown,
                    Confidence = DataConfidence.Persisted
                }
                : snapshot;
        }

        var now = _utcNowProvider();
        var age = now - observedAt.ToUniversalTime();
        if (age < -FutureActivityTolerance || age > RecentActivityWindow)
        {
            return isAlreadyObserved
                ? snapshot with
                {
                    Status = Models.TaskStatus.Unknown,
                    Confidence = DataConfidence.Persisted
                }
                : snapshot;
        }

        return snapshot with
        {
            Status = Models.TaskStatus.RecentlyActive,
            Confidence = DataConfidence.Observed,
            UpdatedAt = snapshot.UpdatedAt is { } updatedAt && updatedAt > observedAt
                ? updatedAt
                : observedAt
        };
    }

    private static DateTimeOffset? ReadThreadLastWriteTimeUtc(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            return new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or
                ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static TaskSnapshot MergeTrackedChat(
        TaskSnapshot existing,
        TaskSnapshot discovered)
    {
        return discovered with
        {
            Goal = discovered.Goal ?? existing.Goal,
            UsedTokens = discovered.UsedTokens ?? existing.UsedTokens,
            TokenBudget = discovered.TokenBudget ?? existing.TokenBudget,
            ElapsedSeconds = discovered.ElapsedSeconds ?? existing.ElapsedSeconds,
            PlanProgressPercent =
                discovered.PlanProgressPercent ?? existing.PlanProgressPercent
        };
    }

    public async Task<TaskSnapshot?> ReadThreadAsync(
        string threadId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        await ConnectAsync(cancellationToken).ConfigureAwait(false);
        var result = await SendRequestAsync(
            RequireTransport(),
            "thread/read",
            new { threadId, includeTurns = false },
            cancellationToken).ConfigureAwait(false);

        if (!result.TryGetProperty("thread", out var thread) ||
            thread.ValueKind != JsonValueKind.Object)
            return null;

        using var wrapper = JsonDocument.Parse(
            $"{{\"data\":[{thread.GetRawText()}]}}");
        if (!CodexDataParser.TryParseThreadList(
                wrapper.RootElement,
                out var parsed,
                out var error))
            throw new JsonException(error ?? "thread/read 응답을 해석하지 못했습니다.");
        return parsed?.Snapshots.FirstOrDefault();
    }

    public async Task<AccountSnapshot?> GetAccountAsync(
        CancellationToken cancellationToken = default)
    {
        await ConnectAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await SendRequestAsync(
                RequireTransport(),
                "account/read",
                new { refreshToken = false },
                cancellationToken).ConfigureAwait(false);
            if (!CodexDataParser.TryParseAccount(result, out var account, out var error))
                throw new JsonException(error ?? "account/read 응답을 해석하지 못했습니다.");
            return account;
        }
        catch (JsonRpcException ex) when (IsUnsupportedMethod(ex))
        {
            LastJsonRpcError = null;
            return null;
        }
    }

    public async Task<RateLimitCollection?> GetRateLimitsAsync(
        CancellationToken cancellationToken = default)
    {
        await ConnectAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await SendRequestAsync(
                RequireTransport(),
                "account/rateLimits/read",
                new { },
                cancellationToken).ConfigureAwait(false);
            if (!CodexDataParser.TryParseRateLimits(result, out var rates, out var error))
                throw new JsonException(error ?? "account/rateLimits/read 응답을 해석하지 못했습니다.");
            return rates;
        }
        catch (JsonRpcException ex) when (IsUnsupportedMethod(ex))
        {
            LastJsonRpcError = null;
            return null;
        }
    }

    public async Task<UsageSnapshot?> GetUsageAsync(
        CancellationToken cancellationToken = default)
    {
        await ConnectAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await SendRequestAsync(
                RequireTransport(),
                "account/usage/read",
                new { },
                cancellationToken).ConfigureAwait(false);
            if (!CodexDataParser.TryParseUsage(result, out var usage, out var error))
                throw new JsonException(error ?? "account/usage/read 응답을 해석하지 못했습니다.");
            UsageApiAvailable = true;
            return usage;
        }
        catch (JsonRpcException ex) when (IsUnsupportedMethod(ex))
        {
            UsageApiAvailable = false;
            LastJsonRpcError = null;
            return null;
        }
    }

    private async Task ReadLoadedThreadsAsync(
        IJsonRpcTransport transport,
        ConcurrentQueue<string> partialErrors,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await SendRequestAsync(
                transport,
                "thread/loaded/list",
                new { },
                cancellationToken).ConfigureAwait(false);
            if (CodexDataParser.TryParseLoadedThreadIds(
                    result,
                    out var ids,
                    out var parseError) &&
                ids is not null)
            {
                LoadedThreadCount = ids.Count;
            }
            else
            {
                LoadedThreadCount = null;
                partialErrors.Enqueue(
                    $"thread/loaded/list: {parseError ?? "응답 해석 실패"}");
            }
        }
        catch (JsonRpcException ex) when (IsUnsupportedMethod(ex))
        {
            LoadedThreadCount = null;
            LastJsonRpcError = null;
        }
        catch (Exception ex) when (ex is JsonRpcException or JsonException or IOException)
        {
            LoadedThreadCount = null;
            partialErrors.Enqueue(
                $"thread/loaded/list: {DiagnosticSanitizer.Summarize(ex.Message)}");
        }
    }

    private static async Task<Dictionary<string, GoalSnapshot>> ReadGoalsAsync(
        IJsonRpcTransport transport,
        IReadOnlyList<TaskSnapshot> snapshots,
        ConcurrentQueue<string> partialErrors,
        CancellationToken cancellationToken)
    {
        var goals = new ConcurrentDictionary<string, GoalSnapshot>(StringComparer.Ordinal);
        using var concurrency = new SemaphoreSlim(6, 6);
        var requests = snapshots
            .Where(snapshot => !string.IsNullOrWhiteSpace(snapshot.Id))
            .Select(async snapshot =>
            {
                var id = snapshot.Id!;
                await concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var result = await transport.SendRequestAsync(
                        "thread/goal/get",
                        new { threadId = id },
                        cancellationToken).ConfigureAwait(false);
                    if (!CodexDataParser.TryParseGoal(
                            result,
                            out var goal,
                            out var parseError))
                    {
                        partialErrors.Enqueue(
                            $"thread/goal/get ({id}): {parseError ?? "응답 해석 실패"}");
                    }
                    else if (goal is not null)
                    {
                        goals[id] = goal;
                    }
                }
                catch (JsonRpcException ex) when (IsUnsupportedMethod(ex))
                {
                    // Older app-server builds may not expose goals.
                }
                catch (Exception ex) when (ex is JsonRpcException or JsonException or IOException)
                {
                    partialErrors.Enqueue(
                        $"thread/goal/get ({id}): {DiagnosticSanitizer.Summarize(ex.Message)}");
                }
                finally
                {
                    concurrency.Release();
                }
            });

        await Task.WhenAll(requests).ConfigureAwait(false);
        return new Dictionary<string, GoalSnapshot>(goals, StringComparer.Ordinal);
    }

    private static TaskSnapshot ApplyLiveProjection(
        TaskSnapshot snapshot,
        LiveTaskProjection live)
    {
        return snapshot with
        {
            Status = live.Status ?? snapshot.Status,
            RawStatus = live.RawStatus ?? snapshot.RawStatus,
            Confidence = live.IsNotLoaded
                ? DataConfidence.Persisted
                : DataConfidence.Live,
            PlanProgressPercent = live.PlanProgressPercent ?? snapshot.PlanProgressPercent,
            UsedTokens = live.UsedTokens ?? snapshot.UsedTokens,
            UpdatedAt = live.UpdatedAt,
            InputRequired = live.OverridesWaitState
                ? live.InputRequired
                : snapshot.InputRequired,
            ApprovalRequired = live.OverridesWaitState
                ? live.ApprovalRequired
                : snapshot.ApprovalRequired,
            ErrorSummary = live.ErrorSummary ?? snapshot.ErrorSummary
        };
    }

    private async Task<JsonElement> SendRequestAsync(
        IJsonRpcTransport transport,
        string method,
        object parameters,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await transport.SendRequestAsync(
                method,
                parameters,
                cancellationToken).ConfigureAwait(false);
            LastJsonRpcError = null;
            return result;
        }
        catch (Exception ex) when (ex is JsonRpcException or JsonException or IOException)
        {
            LastJsonRpcError = DiagnosticSanitizer.Summarize(ex.Message);
            throw;
        }
    }

    private void OnNotification(JsonRpcNotification notification)
    {
        try
        {
            switch (notification.Method)
            {
                case "thread/started":
                    LiveDataChanged?.Invoke(this, EventArgs.Empty);
                    break;
                case "thread/status/changed":
                    HandleStatusChanged(notification.Parameters);
                    break;
                case "thread/archived":
                case "thread/deleted":
                    HandleThreadRemoved(notification.Parameters);
                    break;
                case "thread/closed":
                    HandleThreadClosed(notification.Parameters);
                    break;
                case "turn/started":
                    HandleTurnStarted(notification.Parameters);
                    break;
                case "turn/completed":
                    HandleTurnCompleted(notification.Parameters);
                    break;
                case "turn/plan/updated":
                    HandlePlanUpdated(notification.Parameters);
                    break;
                case "thread/tokenUsage/updated":
                    HandleTokenUsageUpdated(notification.Parameters);
                    break;
                case "account/rateLimits/updated":
                    LiveDataChanged?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            LastJsonRpcError = DiagnosticSanitizer.Summarize(ex.Message);
        }
    }

    private void HandleStatusChanged(JsonElement parameters)
    {
        var threadId = ReadString(parameters, "threadId");
        if (threadId is null ||
            !parameters.TryGetProperty("status", out var status) ||
            status.ValueKind != JsonValueKind.Object)
            return;

        var type = ReadString(status, "type");
        var projection = _liveTasks.GetOrAdd(threadId, _ => new LiveTaskProjection());
        projection.UpdatedAt = DateTimeOffset.Now;
        projection.IsNotLoaded = string.Equals(type, "notLoaded", StringComparison.Ordinal);
        projection.RawStatus = type;
        projection.OverridesWaitState = true;

        switch (type)
        {
            case "notLoaded":
                projection.Status = Models.TaskStatus.Unknown;
                projection.InputRequired = null;
                projection.ApprovalRequired = null;
                break;
            case "idle":
                projection.Status = Models.TaskStatus.Idle;
                projection.InputRequired = false;
                projection.ApprovalRequired = false;
                break;
            case "systemError":
                projection.Status = Models.TaskStatus.Failed;
                projection.InputRequired = false;
                projection.ApprovalRequired = false;
                break;
            case "active":
                projection.IsNotLoaded = false;
                var flags = status.TryGetProperty("activeFlags", out var activeFlags) &&
                            activeFlags.ValueKind == JsonValueKind.Array
                    ? activeFlags.EnumerateArray()
                        .Where(item => item.ValueKind == JsonValueKind.String)
                        .Select(item => item.GetString())
                        .Where(value => value is not null)
                        .ToHashSet(StringComparer.Ordinal)
                    : new HashSet<string?>(StringComparer.Ordinal);
                projection.ApprovalRequired = flags.Contains("waitingOnApproval");
                projection.InputRequired = flags.Contains("waitingOnUserInput");
                projection.Status = projection.ApprovalRequired == true
                    ? Models.TaskStatus.ApprovalRequired
                    : projection.InputRequired == true
                        ? Models.TaskStatus.InputRequired
                        : Models.TaskStatus.Running;
                break;
            default:
                projection.Status = Models.TaskStatus.Unknown;
                projection.InputRequired = null;
                projection.ApprovalRequired = null;
                break;
        }

        LiveDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private void HandleTurnStarted(JsonElement parameters)
    {
        var threadId = ReadString(parameters, "threadId");
        if (threadId is null)
            return;
        var projection = _liveTasks.GetOrAdd(threadId, _ => new LiveTaskProjection());
        projection.Status = Models.TaskStatus.Running;
        var turnStatus = parameters.TryGetProperty("turn", out var turn) &&
                         turn.ValueKind == JsonValueKind.Object
            ? ReadString(turn, "status")
            : null;
        projection.RawStatus = turnStatus is null
            ? "turn/started"
            : $"turn/{turnStatus}";
        projection.IsNotLoaded = false;
        projection.UpdatedAt = DateTimeOffset.Now;
        projection.ErrorSummary = null;
        projection.InputRequired = false;
        projection.ApprovalRequired = false;
        projection.OverridesWaitState = true;
        LiveDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private void HandleTurnCompleted(JsonElement parameters)
    {
        var threadId = ReadString(parameters, "threadId");
        if (threadId is null)
            return;

        var projection = _liveTasks.GetOrAdd(threadId, _ => new LiveTaskProjection());
        projection.IsNotLoaded = false;
        projection.UpdatedAt = DateTimeOffset.Now;
        projection.Status = Models.TaskStatus.Unknown;
        projection.RawStatus = "turn/completed";
        projection.InputRequired = null;
        projection.ApprovalRequired = null;
        projection.OverridesWaitState = true;
        projection.ErrorSummary = null;
        if (parameters.TryGetProperty("turn", out var turn) &&
            turn.ValueKind == JsonValueKind.Object)
        {
            var status = ReadString(turn, "status");
            projection.Status = status == "failed"
                ? Models.TaskStatus.Failed
                : status == "inProgress"
                    ? Models.TaskStatus.Running
                    : Models.TaskStatus.Unknown;
            projection.RawStatus = string.IsNullOrWhiteSpace(status)
                ? "turn/completed"
                : $"turn/{status}";
            if (turn.TryGetProperty("error", out var error) &&
                error.ValueKind == JsonValueKind.Object)
            {
                projection.ErrorSummary = DiagnosticSanitizer.Summarize(
                    ReadString(error, "message"));
            }
        }

        LiveDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private void HandleThreadClosed(JsonElement parameters)
    {
        var threadId = ReadString(parameters, "threadId");
        if (threadId is null)
        {
            return;
        }

        _liveTasks.TryRemove(threadId, out _);
        LiveDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private void HandleThreadRemoved(JsonElement parameters)
    {
        var threadId = ReadString(parameters, "threadId");
        if (threadId is null &&
            parameters.TryGetProperty("thread", out var thread) &&
            thread.ValueKind == JsonValueKind.Object)
        {
            threadId = ReadString(thread, "id");
        }

        if (threadId is null)
        {
            return;
        }

        _liveTasks.TryRemove(threadId, out _);
        lock (_chatTrackingGate)
        {
            _trackedChats.Remove(threadId);
            _observedThreadUpdates.Remove(threadId);
        }

        LiveDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private void HandlePlanUpdated(JsonElement parameters)
    {
        var threadId = ReadString(parameters, "threadId");
        if (threadId is null ||
            !parameters.TryGetProperty("plan", out var plan) ||
            plan.ValueKind != JsonValueKind.Array)
            return;

        var total = 0;
        var completed = 0;
        foreach (var step in plan.EnumerateArray())
        {
            if (step.ValueKind != JsonValueKind.Object)
                continue;
            total++;
            if (ReadString(step, "status") == "completed")
                completed++;
        }

        var projection = _liveTasks.GetOrAdd(threadId, _ => new LiveTaskProjection());
        projection.PlanProgressPercent = total == 0 ? null : completed * 100d / total;
        projection.IsNotLoaded = false;
        projection.UpdatedAt = DateTimeOffset.Now;
        LiveDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private void HandleTokenUsageUpdated(JsonElement parameters)
    {
        var threadId = ReadString(parameters, "threadId");
        if (threadId is null ||
            !parameters.TryGetProperty("tokenUsage", out var tokenUsage) ||
            tokenUsage.ValueKind != JsonValueKind.Object ||
            !tokenUsage.TryGetProperty("total", out var total) ||
            total.ValueKind != JsonValueKind.Object ||
            !total.TryGetProperty("totalTokens", out var totalTokens) ||
            !totalTokens.TryGetInt64(out var tokens))
            return;

        var projection = _liveTasks.GetOrAdd(threadId, _ => new LiveTaskProjection());
        projection.UsedTokens = tokens;
        projection.IsNotLoaded = false;
        projection.UpdatedAt = DateTimeOffset.Now;
        LiveDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnStderr(string line)
    {
        LastStderrSummary = DiagnosticSanitizer.Summarize(line);
    }

    private void OnTransportFaulted(Exception exception)
    {
        IsConnected = false;
        LastJsonRpcError = DiagnosticSanitizer.Summarize(exception.Message);
        LiveDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string? ReadString(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(propertyName, out var property) &&
               property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
    }

    private static bool IsUnsupportedMethod(JsonRpcException exception)
    {
        return exception.Code == -32601 ||
               exception.Message.Contains("unknown variant", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("method not found", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("not supported", StringComparison.OrdinalIgnoreCase);
    }

    private IJsonRpcTransport RequireTransport()
    {
        return IsConnected && _transport is not null
            ? _transport
            : throw new InvalidOperationException("Codex App Server가 연결되지 않았습니다.");
    }

    private async ValueTask DisposeTransportAsync()
    {
        var transport = Interlocked.Exchange(ref _transport, null);
        IsConnected = false;
        _liveTasks.Clear();
        if (transport is null)
            return;

        transport.NotificationReceived -= OnNotification;
        transport.StderrReceived -= OnStderr;
        transport.Faulted -= OnTransportFaulted;
        await transport.DisposeAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        await DisposeTransportAsync().ConfigureAwait(false);
        _connectionGate.Dispose();
    }

    private sealed class LiveTaskProjection
    {
        public Models.TaskStatus? Status { get; set; }
        public string? RawStatus { get; set; }
        public bool IsNotLoaded { get; set; }
        public double? PlanProgressPercent { get; set; }
        public long? UsedTokens { get; set; }
        public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
        public bool? InputRequired { get; set; }
        public bool? ApprovalRequired { get; set; }
        public bool OverridesWaitState { get; set; }
        public string? ErrorSummary { get; set; }
    }
}
