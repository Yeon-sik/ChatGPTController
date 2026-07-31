using System.Text.Json;
using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.ControlTower.Services;

public sealed class ControlTowerCoordinator : IAsyncDisposable
{
    private const int MaxVisibleLocalChats = 10;
    private static readonly TimeSpan[] RetryBackoff =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30)
    ];

    private readonly IWorkSource? _localWorkSource;
    private readonly IUsageSource? _usageSource;
    private readonly IWorkSource? _cloudWorkSource;
    private readonly IResetCreditSource? _resetCreditSource;
    private readonly string _executableResult;
    private readonly TimeSpan _refreshInterval;
    private readonly TimeSpan _taskDiscoveryInterval;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly SemaphoreSlim _refreshSignal = new(0, 1);
    private Task? _runTask;
    private Task? _taskDiscoveryTask;
    private int _started;
    private int _disposed;
    private int _debounceScheduled;
    private int _consecutiveFailures;
    private DateTimeOffset? _lastSuccessfulSync;
    private IReadOnlyList<TaskSnapshot> _lastCloudTasks =
        Array.Empty<TaskSnapshot>();

    public ControlTowerCoordinator(
        IWorkSource? localWorkSource,
        IUsageSource? usageSource,
        IWorkSource? cloudWorkSource,
        string executableResult,
        TimeSpan? refreshInterval = null,
        TimeSpan? taskDiscoveryInterval = null,
        IResetCreditSource? resetCreditSource = null)
    {
        _localWorkSource = localWorkSource;
        _usageSource = usageSource;
        _cloudWorkSource = cloudWorkSource;
        _resetCreditSource = resetCreditSource;
        _executableResult = executableResult;
        _refreshInterval = refreshInterval ?? TimeSpan.FromSeconds(30);
        _taskDiscoveryInterval =
            taskDiscoveryInterval ?? TimeSpan.FromSeconds(5);
        if (_refreshInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(refreshInterval));
        if (_taskDiscoveryInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(taskDiscoveryInterval));

        if (localWorkSource is CodexAppServerClient appClient)
            appClient.LiveDataChanged += OnLiveDataChanged;
    }

    public ControlTowerSnapshot Current { get; private set; } = ControlTowerSnapshot.Empty;
    public event EventHandler<ControlTowerSnapshot>? SnapshotChanged;

    public static ControlTowerCoordinator CreateDefault()
    {
        var resetCreditClient = ChatGptResetCreditClient.CreateDefault();
        if (!CodexAppServerClient.TryCreateDefault(
                out var appClient,
                out var executableDiagnostic) ||
            appClient is null)
        {
            return new ControlTowerCoordinator(
                null,
                null,
                null,
                executableDiagnostic,
                resetCreditSource: resetCreditClient);
        }

        CodexCloudClient.TryCreateDefault(out var cloudClient, out _);
        return new ControlTowerCoordinator(
            appClient,
            appClient,
            cloudClient,
            executableDiagnostic,
            resetCreditSource: resetCreditClient);
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;
        _runTask = Task.Run(() => RunAsync(_lifetime.Token));
        _taskDiscoveryTask = Task.Run(
            () => RunTaskDiscoveryAsync(_lifetime.Token));
    }

    public void RequestRefresh()
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        try
        {
            _refreshSignal.Release();
        }
        catch (SemaphoreFullException)
        {
            // A refresh signal is already pending.
        }
        catch (ObjectDisposedException)
        {
            // Disposal won the race after the disposed check.
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Publish(Current with
            {
                Diagnostics = Current.Diagnostics with
                {
                    ConnectionState = _localWorkSource is null
                        ? CodexConnectionState.CliMissing
                        : CodexConnectionState.Connecting,
                    ExecutableResult = _executableResult
                },
                CapturedAt = DateTimeOffset.Now
            });

            var tasks = new List<TaskSnapshot>();
            AccountSnapshot? account = null;
            RateLimitCollection? rates = null;
            UsageSnapshot? usage = null;
            ResetCreditCollection? detailedResetCredits = null;
            Exception? localError = null;
            Exception? accountError = null;
            Exception? resetCreditError = null;
            var taskListSucceeded = false;

            if (_localWorkSource is not null)
            {
                try
                {
                    tasks.AddRange(await _localWorkSource
                        .GetTasksAsync(cancellationToken)
                        .ConfigureAwait(false));
                    taskListSucceeded = true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    localError = ex;
                }
            }

            if (_usageSource is not null)
            {
                try
                {
                    account = await _usageSource
                        .GetAccountAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    accountError = ex;
                    localError ??= ex;
                }

                try
                {
                    rates = await _usageSource
                        .GetRateLimitsAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    localError ??= ex;
                }

                try
                {
                    usage = await _usageSource
                        .GetUsageAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    localError ??= ex;
                }
            }

            if (_resetCreditSource is not null)
            {
                try
                {
                    detailedResetCredits = await _resetCreditSource
                        .GetResetCreditsAsync(cancellationToken)
                        .ConfigureAwait(false);
                    rates = MergeResetCredits(rates, detailedResetCredits);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    resetCreditError = ex;
                }
            }

            var authRequired = account?.RequiresOpenAiAuth == true &&
                               account.Authenticated != true;
            if (taskListSucceeded)
            {
                _lastSuccessfulSync = DateTimeOffset.Now;
                _consecutiveFailures = 0;
            }
            else if (_localWorkSource is not null)
            {
                _consecutiveFailures++;
            }

            var appClient = _localWorkSource as CodexAppServerClient;
            var cloudClient = _cloudWorkSource as CodexCloudClient;
            var connectionState = _localWorkSource is null
                ? CodexConnectionState.CliMissing
                : authRequired
                    ? CodexConnectionState.AuthenticationRequired
                    : taskListSucceeded
                        ? CodexConnectionState.Connected
                        : ClassifyConnectionFailure(localError);

            var diagnostics = new ControlTowerDiagnostics
            {
                ConnectionState = connectionState,
                LastSuccessfulSync = _lastSuccessfulSync,
                ExecutableResult = _executableResult,
                ConnectionMethod = appClient?.ConnectionMethod ?? "stdio JSON-RPC",
                CloudCliStatus = cloudClient?.Status ??
                                 (_cloudWorkSource is null ? "CLI 미설치" : "사용 가능 여부 미확인"),
                CloudCliAvailable = cloudClient?.IsAvailable,
                UsageApiAvailable = appClient?.UsageApiAvailable,
                ResetCreditDetailsStatus =
                    _resetCreditSource?.Status ?? "사용 안 함",
                LoadedThreadCount = appClient?.LoadedThreadCount,
                AuthenticationError = authRequired
                    ? "Codex 인증이 필요합니다."
                    : IsAuthenticationFailure(accountError ?? localError)
                        ? DiagnosticSanitizer.Summarize(
                            (accountError ?? localError)?.Message)
                        : IsAuthenticationFailure(resetCreditError)
                            ? DiagnosticSanitizer.Summarize(
                                resetCreditError?.Message)
                            : null,
                JsonRpcError = appClient?.LastJsonRpcError ??
                               appClient?.LastPartialDataError ??
                               DiagnosticSanitizer.Summarize(localError?.Message),
                LastStderrSummary = appClient?.LastStderrSummary
            };

            var localSnapshot = new ControlTowerSnapshot
            {
                Tasks = MergeAndOrderTasks(tasks, _lastCloudTasks),
                Account = account,
                Usage = usage,
                RateLimits = rates,
                Diagnostics = diagnostics,
                CapturedAt = DateTimeOffset.Now
            };

            // Local App Server data is the primary control-tower signal. Publish
            // it before invoking the slower, optional Cloud CLI so a Cloud timeout
            // cannot hold back an otherwise healthy local refresh.
            Publish(localSnapshot);

            if (_cloudWorkSource is not null)
            {
                string? cloudRefreshError = null;
                try
                {
                    var refreshedCloudTasks = await _cloudWorkSource
                        .GetTasksAsync(cancellationToken)
                        .ConfigureAwait(false);
                    if (cloudClient is null ||
                        cloudClient.LastError is null ||
                        cloudClient.IsAvailable == false ||
                        refreshedCloudTasks.Count > 0)
                    {
                        _lastCloudTasks = refreshedCloudTasks
                            .Where(task => task.IsCloud)
                            .ToArray();
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    cloudRefreshError = DiagnosticSanitizer.Summarize(ex.Message);
                }

                diagnostics = diagnostics with
                {
                    CloudCliStatus = cloudRefreshError is null
                        ? cloudClient?.Status ?? "사용 가능 여부 미확인"
                        : $"Cloud 조회 실패: {cloudRefreshError}",
                    CloudCliAvailable = cloudClient?.IsAvailable
                };

                Publish(localSnapshot with
                {
                    Tasks = MergeAndOrderTasks(tasks, _lastCloudTasks),
                    Diagnostics = diagnostics,
                    CapturedAt = DateTimeOffset.Now
                });
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await RefreshAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _consecutiveFailures++;
                Publish(Current with
                {
                    Diagnostics = Current.Diagnostics with
                    {
                        ConnectionState = CodexConnectionState.Offline,
                        JsonRpcError = DiagnosticSanitizer.Summarize(ex.Message)
                    },
                    CapturedAt = DateTimeOffset.Now
                });
            }

            var delay = _consecutiveFailures == 0
                ? _refreshInterval
                : RetryBackoff[Math.Min(_consecutiveFailures - 1, RetryBackoff.Length - 1)];
            try
            {
                using var waitSource =
                    CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var delayTask = Task.Delay(delay, waitSource.Token);
                var signalTask = _refreshSignal.WaitAsync(waitSource.Token);
                await Task.WhenAny(delayTask, signalTask).ConfigureAwait(false);
                waitSource.Cancel();
                try { await Task.WhenAll(delayTask, signalTask).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task RunTaskDiscoveryAsync(
        CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_taskDiscoveryInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken)
                       .ConfigureAwait(false))
            {
                await RefreshTasksOnlyAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task RefreshTasksOnlyAsync(
        CancellationToken cancellationToken)
    {
        if (_localWorkSource is null)
        {
            return;
        }

        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<TaskSnapshot> tasks;
            try
            {
                tasks = await _localWorkSource
                    .GetTasksAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _consecutiveFailures++;
                Publish(Current with
                {
                    Diagnostics = Current.Diagnostics with
                    {
                        ConnectionState = ClassifyConnectionFailure(ex),
                        JsonRpcError = DiagnosticSanitizer.Summarize(ex.Message)
                    },
                    CapturedAt = DateTimeOffset.Now
                });
                return;
            }

            _lastSuccessfulSync = DateTimeOffset.Now;
            _consecutiveFailures = 0;
            var appClient = _localWorkSource as CodexAppServerClient;
            var connectionState =
                Current.Diagnostics.ConnectionState ==
                CodexConnectionState.AuthenticationRequired
                    ? CodexConnectionState.AuthenticationRequired
                    : CodexConnectionState.Connected;

            Publish(Current with
            {
                Tasks = MergeAndOrderTasks(tasks, _lastCloudTasks),
                Diagnostics = Current.Diagnostics with
                {
                    ConnectionState = connectionState,
                    LastSuccessfulSync = _lastSuccessfulSync,
                    ExecutableResult = _executableResult,
                    ConnectionMethod =
                        appClient?.ConnectionMethod ??
                        Current.Diagnostics.ConnectionMethod,
                    LoadedThreadCount = appClient?.LoadedThreadCount,
                    JsonRpcError =
                        appClient?.LastJsonRpcError ??
                        appClient?.LastPartialDataError
                },
                CapturedAt = DateTimeOffset.Now
            });
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private void OnLiveDataChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _debounceScheduled, 1) != 0)
            return;
        _ = DebouncedRefreshAsync();
    }

    private async Task DebouncedRefreshAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(750), _lifetime.Token)
                .ConfigureAwait(false);
            RequestRefresh();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Volatile.Write(ref _debounceScheduled, 0);
        }
    }

    private void Publish(ControlTowerSnapshot snapshot)
    {
        Current = snapshot;
        SnapshotChanged?.Invoke(this, snapshot);
    }

    private static IReadOnlyList<TaskSnapshot> MergeAndOrderTasks(
        IEnumerable<TaskSnapshot> localTasks,
        IEnumerable<TaskSnapshot> cloudTasks)
    {
        var visibleLocalChats = localTasks
            .Where(task => task.IsLocal)
            .OrderByDescending(task => task.UpdatedAt)
            .ThenBy(task => task.Name, StringComparer.CurrentCultureIgnoreCase)
            .DistinctBy(task =>
                task.Id ??
                $"{task.Cwd}\u001f{task.Name}")
            .Take(MaxVisibleLocalChats);

        return visibleLocalChats
            .Concat(cloudTasks)
            .OrderByDescending(task => task.UpdatedAt)
            .ThenBy(task => task.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private static RateLimitCollection? MergeResetCredits(
        RateLimitCollection? rateLimits,
        ResetCreditCollection? detailedResetCredits)
    {
        if (detailedResetCredits is null)
        {
            return rateLimits;
        }

        var existing = rateLimits?.ResetCredits;
        var merged = new ResetCreditCollection
        {
            AvailableCount =
                detailedResetCredits.AvailableCount ??
                existing?.AvailableCount,
            Credits =
                detailedResetCredits.Credits ??
                existing?.Credits
        };

        return (rateLimits ?? new RateLimitCollection()) with
        {
            ResetCredits = merged
        };
    }

    private static CodexConnectionState ClassifyConnectionFailure(Exception? error)
    {
        if (IsAuthenticationFailure(error))
            return CodexConnectionState.AuthenticationRequired;
        if (error is JsonRpcException or JsonException)
            return CodexConnectionState.ProtocolError;
        if (error is FileNotFoundException or System.ComponentModel.Win32Exception)
            return CodexConnectionState.StartFailed;
        return CodexConnectionState.Offline;
    }

    private static bool IsAuthenticationFailure(Exception? error)
    {
        if (error is UnauthorizedAccessException)
            return true;

        var message = error?.Message;
        return message?.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) == true ||
               message?.Contains("authentication", StringComparison.OrdinalIgnoreCase) == true ||
               message?.Contains("login", StringComparison.OrdinalIgnoreCase) == true;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        if (_localWorkSource is CodexAppServerClient appClient)
            appClient.LiveDataChanged -= OnLiveDataChanged;

        _lifetime.Cancel();
        if (_runTask is not null)
        {
            try { await _runTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        if (_taskDiscoveryTask is not null)
        {
            try { await _taskDiscoveryTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        var disposables = new HashSet<IAsyncDisposable>(ReferenceEqualityComparer.Instance);
        if (_localWorkSource is IAsyncDisposable localDisposable)
            disposables.Add(localDisposable);
        if (_usageSource is IAsyncDisposable usageDisposable)
            disposables.Add(usageDisposable);
        if (_cloudWorkSource is IAsyncDisposable cloudDisposable)
            disposables.Add(cloudDisposable);
        if (_resetCreditSource is IAsyncDisposable resetCreditDisposable)
            disposables.Add(resetCreditDisposable);
        foreach (var disposable in disposables)
            await disposable.DisposeAsync().ConfigureAwait(false);

        _refreshSignal.Dispose();
        _refreshGate.Dispose();
        _lifetime.Dispose();
    }
}
