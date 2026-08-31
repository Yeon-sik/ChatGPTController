using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.AccountFleet.Services;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;

internal sealed class ChannelTextReader : TextReader
{
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();

    public void WriteLine(string line) => _lines.Writer.TryWrite(line);
    public void Complete() => _lines.Writer.TryComplete();

    public override async ValueTask<string?> ReadLineAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            return await _lines.Reader.ReadAsync(cancellationToken);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Complete();
        base.Dispose(disposing);
    }
}

internal sealed class ChannelTextWriter : TextWriter
{
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    public override Encoding Encoding => Encoding.UTF8;

    public async Task<string> ReadLineAsync(
        CancellationToken cancellationToken = default) =>
        await _lines.Reader.ReadAsync(cancellationToken);

    public override Task WriteLineAsync(string? value)
    {
        _lines.Writer.TryWrite(value ?? string.Empty);
        return Task.CompletedTask;
    }

    public override Task WriteLineAsync(
        ReadOnlyMemory<char> buffer,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _lines.Writer.TryWrite(buffer.ToString());
        return Task.CompletedTask;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _lines.Writer.TryComplete();
        base.Dispose(disposing);
    }
}

internal sealed class JsonRpcTransportFixture : IAsyncDisposable
{
    public JsonRpcTransportFixture()
    {
        Reader = new ChannelTextReader();
        Writer = new ChannelTextWriter();
        Transport = new JsonRpcTransport(Reader, Writer);
    }

    public ChannelTextReader Reader { get; }
    public ChannelTextWriter Writer { get; }
    public JsonRpcTransport Transport { get; }

    public async ValueTask DisposeAsync() => await Transport.DisposeAsync();
}

internal sealed record FakeRpcRequest(string Method, JsonElement Parameters);

internal sealed class FakeJsonRpcTransport : IJsonRpcTransport
{
    private readonly Func<string, JsonElement, JsonElement> _handler;

    public FakeJsonRpcTransport(Func<string, JsonElement, JsonElement> handler)
    {
        _handler = handler;
    }

    public bool IsRunning { get; private set; }
    public List<FakeRpcRequest> Requests { get; } = [];

    public event Action<JsonRpcNotification>? NotificationReceived;
    public event Action<string>? StderrReceived;
    public event Action<Exception>? Faulted;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsRunning = true;
        return Task.CompletedTask;
    }

    public Task<JsonElement> SendRequestAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var parameterElement = JsonSerializer.SerializeToElement(parameters ?? new { });
        Requests.Add(new FakeRpcRequest(method, parameterElement));
        return Task.FromResult(_handler(method, parameterElement));
    }

    public Task SendNotificationAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public void RaiseNotification(string method, string json)
    {
        using var document = JsonDocument.Parse(json);
        NotificationReceived?.Invoke(
            new JsonRpcNotification(method, document.RootElement.Clone()));
    }

    public ValueTask DisposeAsync()
    {
        IsRunning = false;
        return ValueTask.CompletedTask;
    }

    // These helpers make all interface events observable to analyzers without
    // requiring tests to synthesize irrelevant process diagnostics.
    public void RaiseStderr(string line) => StderrReceived?.Invoke(line);
    public void RaiseFault(Exception exception) => Faulted?.Invoke(exception);
}

internal sealed class BlockingQuotaTransport : IJsonRpcTransport
{
    private readonly TaskCompletionSource<bool> _disposedSignal = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _disposeStarted = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _disposeFinished = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _releaseDispose = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly bool _blockDispose;
    private readonly Action? _onStarted;
    private readonly Action? _onDisposed;
    private int _disposeCount;
    private int _disposed;

    public BlockingQuotaTransport(
        bool blockDispose = false,
        Action? onStarted = null,
        Action? onDisposed = null)
    {
        _blockDispose = blockDispose;
        _onStarted = onStarted;
        _onDisposed = onDisposed;
    }

    public bool IsRunning { get; private set; }
    public int DisposeCount => Volatile.Read(ref _disposeCount);
    public Task DisposeStarted => _disposeStarted.Task;
    public Task DisposeFinished => _disposeFinished.Task;

    public event Action<JsonRpcNotification>? NotificationReceived;
    public event Action<string>? StderrReceived;
    public event Action<Exception>? Faulted;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsRunning = true;
        _onStarted?.Invoke();
        return Task.CompletedTask;
    }

    public async Task<JsonElement> SendRequestAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(method, "initialize", StringComparison.Ordinal))
        {
            return JsonSerializer.SerializeToElement(new { });
        }

        await _disposedSignal.Task.ConfigureAwait(false);
        throw new IOException("테스트 transport가 종료되었습니다.");
    }

    public Task SendNotificationAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Interlocked.Increment(ref _disposeCount);
            _disposeStarted.TrySetResult(true);
            _disposedSignal.TrySetResult(true);
        }

        if (_blockDispose)
        {
            await _releaseDispose.Task.ConfigureAwait(false);
        }

        if (_disposeFinished.TrySetResult(true))
        {
            IsRunning = false;
            _onDisposed?.Invoke();
        }
    }

    public void ReleaseDispose() => _releaseDispose.TrySetResult(true);

    public void RaiseNotification(string method, string json)
    {
        using var document = JsonDocument.Parse(json);
        NotificationReceived?.Invoke(
            new JsonRpcNotification(method, document.RootElement.Clone()));
    }

    public void RaiseStderr(string line) => StderrReceived?.Invoke(line);
    public void RaiseFault(Exception exception) => Faulted?.Invoke(exception);
}

internal sealed class HardStopTrackingQuotaTransport :
    IJsonRpcTransport,
    IHardStopJsonRpcTransport
{
    private readonly TaskCompletionSource<bool> _releaseRead = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private int _disposed;
    private int _disposeCount;
    private int _hardStopCount;

    public bool IsRunning { get; private set; }
    public int DisposeCount => Volatile.Read(ref _disposeCount);
    public int HardStopCount => Volatile.Read(ref _hardStopCount);

    public event Action<JsonRpcNotification>? NotificationReceived;
    public event Action<string>? StderrReceived;
    public event Action<Exception>? Faulted;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsRunning = true;
        return Task.CompletedTask;
    }

    public async Task<JsonElement> SendRequestAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(method, "initialize", StringComparison.Ordinal))
        {
            return JsonSerializer.SerializeToElement(new { });
        }

        // Ignore cancellation until the production hard-stop releases the
        // transport. This verifies that process lifecycle control, rather
        // than a cooperative reader, completes the cleanup.
        await _releaseRead.Task.ConfigureAwait(false);
        throw new IOException("테스트 transport가 hard-stop 되었습니다.");
    }

    public Task SendNotificationAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<bool> HardStopAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _hardStopCount);
        return Task.FromResult(true);
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Interlocked.Increment(ref _disposeCount);
            _releaseRead.TrySetResult(true);
            IsRunning = false;
        }

        return ValueTask.CompletedTask;
    }

    public void RaiseNotification(string method, string json)
    {
        using var document = JsonDocument.Parse(json);
        NotificationReceived?.Invoke(
            new JsonRpcNotification(method, document.RootElement.Clone()));
    }

    public void RaiseStderr(string line) => StderrReceived?.Invoke(line);
    public void RaiseFault(Exception exception) => Faulted?.Invoke(exception);
}

internal sealed class DelegateAccountQuotaReader : IAccountQuotaReader
{
    private readonly Func<CodexAccountProfile, CancellationToken, Task<AccountQuotaReadResult>>
        _read;

    public DelegateAccountQuotaReader(
        Func<CodexAccountProfile, CancellationToken, Task<AccountQuotaReadResult>> read)
    {
        _read = read;
    }

    public Task<AccountQuotaReadResult> ReadAsync(
        CodexAccountProfile profile,
        CancellationToken cancellationToken = default) =>
        _read(profile, cancellationToken);
}

internal sealed class StaticFleetResetCreditSource : IResetCreditSource
{
    private readonly ResetCreditCollection? _credits;

    public StaticFleetResetCreditSource(
        ResetCreditCollection? credits,
        string status = "테스트 fallback")
    {
        _credits = credits;
        Status = status;
    }

    public string Status { get; }

    public Task<ResetCreditCollection?> GetResetCreditsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_credits);
    }
}

internal sealed class ThrowingControlTowerSource : IWorkSource, IUsageSource
{
    public Task<IReadOnlyList<TaskSnapshot>> GetTasksAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromException<IReadOnlyList<TaskSnapshot>>(
            new IOException("App Server unavailable"));

    public Task<AccountSnapshot?> GetAccountAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromException<AccountSnapshot?>(
            new IOException("App Server unavailable"));

    public Task<RateLimitCollection?> GetRateLimitsAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromException<RateLimitCollection?>(
            new IOException("App Server unavailable"));

    public Task<UsageSnapshot?> GetUsageAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromException<UsageSnapshot?>(
            new IOException("App Server unavailable"));
}

internal sealed class FailingWorkSuccessfulUsageSource : IWorkSource, IUsageSource
{
    public Task<IReadOnlyList<TaskSnapshot>> GetTasksAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromException<IReadOnlyList<TaskSnapshot>>(
            new IOException("thread/list failed"));

    public Task<AccountSnapshot?> GetAccountAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<AccountSnapshot?>(
            new AccountSnapshot
            {
                Authenticated = true,
                RequiresOpenAiAuth = false,
                AccountType = "chatgpt",
                PlanType = "plus"
            });

    public Task<RateLimitCollection?> GetRateLimitsAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<RateLimitCollection?>(null);

    public Task<UsageSnapshot?> GetUsageAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<UsageSnapshot?>(null);
}

internal sealed class StaticControlTowerSource : IWorkSource, IUsageSource
{
    public Task<IReadOnlyList<TaskSnapshot>> GetTasksAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<TaskSnapshot>>(
        [
            new TaskSnapshot
            {
                Source = TaskSource.Local,
                Id = "local-one",
                Name = "Local task",
                Status = YeonsikPresence.ControlTower.Models.TaskStatus.Unknown,
                Confidence = DataConfidence.Persisted,
                UpdatedAt = DateTimeOffset.Parse("2026-07-31T02:00:00+09:00")
            },
            new TaskSnapshot
            {
                Source = TaskSource.Local,
                Id = "local-older",
                Name = "Older local task",
                Status = YeonsikPresence.ControlTower.Models.TaskStatus.Unknown,
                Confidence = DataConfidence.Persisted,
                UpdatedAt = DateTimeOffset.Parse("2026-07-30T02:00:00+09:00")
            }
        ]);
    }

    public Task<AccountSnapshot?> GetAccountAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<AccountSnapshot?>(null);

    public Task<RateLimitCollection?> GetRateLimitsAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<RateLimitCollection?>(
            new RateLimitCollection
            {
                Fallback = new RateLimitSnapshot
                {
                    LimitId = "codex",
                    Primary = new RateLimitWindow
                    {
                        UsedPercent = 25,
                        ResetsAtUnixSeconds = 1785452400
                    }
                }
            });

    public Task<UsageSnapshot?> GetUsageAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<UsageSnapshot?>(null);
}

internal sealed class ProgressiveControlTowerSource : IWorkSource
{
    private int _requestCount;

    public Task<IReadOnlyList<TaskSnapshot>> GetTasksAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var requestCount = Interlocked.Increment(ref _requestCount);
        IReadOnlyList<TaskSnapshot> tasks =
        [
            new TaskSnapshot
            {
                Source = TaskSource.Local,
                Id = "local-initial",
                Name = "Initial chat",
                Status = YeonsikPresence.ControlTower.Models.TaskStatus.Unknown,
                Confidence = DataConfidence.Persisted,
                UpdatedAt = DateTimeOffset.Parse("2026-07-31T02:00:00+09:00")
            },
            .. (requestCount > 1
                ? new[]
                  {
                      new TaskSnapshot
                      {
                          Source = TaskSource.Local,
                          Id = "local-new",
                          Name = "New chat",
                          Status = YeonsikPresence.ControlTower.Models.TaskStatus.Running,
                          Confidence = DataConfidence.Live,
                          UpdatedAt = DateTimeOffset.Parse("2026-07-31T02:01:00+09:00")
                      }
                  }
                : Array.Empty<TaskSnapshot>())
        ];

        return Task.FromResult(tasks);
    }
}

internal sealed class BlockingCloudSource : IWorkSource
{
    private readonly TaskCompletionSource<bool> _started = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _release = new(
        TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Started => _started.Task;

    public void Release() => _release.TrySetResult(true);

    public async Task<IReadOnlyList<TaskSnapshot>> GetTasksAsync(
        CancellationToken cancellationToken = default)
    {
        _started.TrySetResult(true);
        await _release.Task.WaitAsync(cancellationToken);
        return
        [
            new TaskSnapshot
            {
                Source = TaskSource.Cloud,
                Id = "cloud-one",
                Name = "Cloud task",
                Status = YeonsikPresence.ControlTower.Models.TaskStatus.Completed,
                Confidence = DataConfidence.Cloud
            }
        ];
    }
}

internal sealed class FakeCodexCommandRunner : ICodexCommandRunner
{
    private readonly Queue<CodexCommandResult> _results;

    public FakeCodexCommandRunner(IEnumerable<CodexCommandResult> results)
    {
        _results = new Queue<CodexCommandResult>(results);
    }

    public Task<CodexCommandResult> RunAsync(
        CodexCliCommand command,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_results.Count == 0)
        {
            throw new InvalidOperationException("가짜 Codex 명령 결과가 부족합니다.");
        }

        return Task.FromResult(_results.Dequeue());
    }
}

internal sealed class RecordingResetCreditHttpHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

    public RecordingResetCreditHttpHandler(
        Func<HttpRequestMessage, HttpResponseMessage> handler)
    {
        _handler = handler;
    }

    public Uri? RequestedUri { get; private set; }
    public bool HadBearerAuthorization { get; private set; }
    public bool HadAccountHeader { get; private set; }
    public bool HadCookieHeader { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequestedUri = request.RequestUri;
        HadBearerAuthorization =
            string.Equals(
                request.Headers.Authorization?.Scheme,
                "Bearer",
                StringComparison.OrdinalIgnoreCase) &&
            string.Equals(
                request.Headers.Authorization?.Parameter,
                "test-access-token",
                StringComparison.Ordinal);
        HadAccountHeader =
            request.Headers.TryGetValues(
                "ChatGPT-Account-Id",
                out var accountValues) &&
            accountValues.SequenceEqual(["test-account-id"]);
        HadCookieHeader = request.Headers.Contains("Cookie");
        return Task.FromResult(_handler(request));
    }
}

internal sealed class StaticResetCreditSource : IResetCreditSource
{
    private readonly ResetCreditCollection? _resetCredits;

    public StaticResetCreditSource(
        ResetCreditCollection? resetCredits,
        string status)
    {
        _resetCredits = resetCredits;
        Status = status;
    }

    public string Status { get; }

    public Task<ResetCreditCollection?> GetResetCreditsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_resetCredits);
    }
}

internal sealed class ThrowingResetCreditSource : IResetCreditSource
{
    public string Status => "HTTP 503 · 조회 실패";

    public Task<ResetCreditCollection?> GetResetCreditsAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromException<ResetCreditCollection?>(
            new HttpRequestException(
                "초기화권 상세 서버에 연결하지 못했습니다."));
}

internal static class StaTest
{
    public static Task<T> RunAsync<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.TrySetResult(action());
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return completion.Task;
    }
}
