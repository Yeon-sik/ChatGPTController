using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace YeonsikPresence.ControlTower.Services;

public sealed class JsonRpcTransport : IJsonRpcTransport, IHardStopJsonRpcTransport
{
    private static readonly TimeSpan DefaultProcessShutdownTimeout =
        TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MinimumForceKillConfirmationTimeout =
        TimeSpan.FromMilliseconds(500);
    private const double GracefulShutdownBudgetFraction = 0.45;
    private readonly TextReader _reader;
    private readonly TextWriter _writer;
    private readonly TextReader? _stderr;
    private readonly Func<ValueTask>? _stopAsync;
    private readonly Func<TimeSpan, CancellationToken, Task<bool>>?
        _stopWithResultAsync;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _readTask;
    private Task? _stderrTask;
    private long _nextRequestId;
    private int _started;
    private int _disposed;

    public JsonRpcTransport(
        TextReader reader,
        TextWriter writer,
        TextReader? stderr = null,
        Func<ValueTask>? stopAsync = null,
        Func<TimeSpan, CancellationToken, Task<bool>>?
            stopWithResultAsync = null)
    {
        _reader = reader;
        _writer = writer;
        _stderr = stderr;
        _stopAsync = stopAsync;
        _stopWithResultAsync = stopWithResultAsync;
    }

    public bool IsRunning =>
        Volatile.Read(ref _started) == 1 &&
        Volatile.Read(ref _disposed) == 0 &&
        _readTask is { IsCompleted: false };

    public event Action<JsonRpcNotification>? NotificationReceived;
    public event Action<string>? StderrReceived;
    public event Action<Exception>? Faulted;

    public static Task<JsonRpcTransport> StartProcessAsync(
        CodexCliCommand command,
        IEnumerable<string> arguments,
        CancellationToken cancellationToken = default) =>
        StartProcessAsync(
            command,
            arguments,
            codexHomePath: null,
            cancellationToken: cancellationToken);

    public static Task<JsonRpcTransport> StartProcessAsync(
        CodexCliCommand command,
        IEnumerable<string> arguments,
        string? codexHomePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var process = new Process
        {
            StartInfo = command.CreateStartInfo(arguments, codexHomePath),
            EnableRaisingEvents = true
        };

        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Codex 프로세스를 시작하지 못했습니다.");
        }
        catch
        {
            process.Dispose();
            throw;
        }

        JsonRpcTransport? transport = null;
        transport = new JsonRpcTransport(
            process.StandardOutput,
            process.StandardInput,
            process.StandardError,
            async () =>
            {
                if (!await StopProcessAsync(
                            process,
                            DefaultProcessShutdownTimeout,
                            CancellationToken.None)
                        .ConfigureAwait(false))
                {
                    throw new InvalidOperationException(
                        "Codex App Server 프로세스 종료를 확인하지 못했습니다.");
                }

                process.Dispose();
            },
            (timeout, stopCancellationToken) =>
                StopProcessAsync(
                    process,
                    timeout,
                    stopCancellationToken));

        return Task.FromResult(transport);
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return Task.CompletedTask;

        _readTask = ReadLoopAsync(_lifetime.Token);
        if (_stderr is not null)
            _stderrTask = StderrLoopAsync(_lifetime.Token);
        return Task.CompletedTask;
    }

    public async Task<JsonElement> SendRequestAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        EnsureStarted();
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        cancellationToken.ThrowIfCancellationRequested();

        var id = Interlocked.Increment(ref _nextRequestId);
        var completion = new TaskCompletionSource<JsonElement>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(id, completion))
            throw new InvalidOperationException($"중복 JSON-RPC 요청 ID: {id}");

        using var cancellationRegistration = cancellationToken.Register(() =>
        {
            if (_pending.TryRemove(id, out var pending))
                pending.TrySetCanceled(cancellationToken);
        });

        try
        {
            await WriteMessageAsync(
                new Dictionary<string, object?>
                {
                    ["method"] = method,
                    ["id"] = id,
                    ["params"] = parameters ?? new { }
                },
                cancellationToken).ConfigureAwait(false);
            return await completion.Task.ConfigureAwait(false);
        }
        catch
        {
            _pending.TryRemove(id, out _);
            throw;
        }
    }

    public Task SendNotificationAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        EnsureStarted();
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        return WriteMessageAsync(
            new Dictionary<string, object?>
            {
                ["method"] = method,
                ["params"] = parameters ?? new { }
            },
            cancellationToken);
    }

    public async Task<bool> HardStopAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout <= TimeSpan.Zero || timeout == Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            return true;
        }

        _lifetime.Cancel();
        if (_stopWithResultAsync is not null)
        {
            try
            {
                return await _stopWithResultAsync(
                        timeout,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            await DisposeAsync()
                .AsTask()
                .WaitAsync(timeout, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private async Task WriteMessageAsync(object message, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(message);
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _writer.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
            await _writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        Exception? failure = null;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await _reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                    throw new EndOfStreamException("Codex App Server stdout가 종료되었습니다.");
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                RouteMessage(line);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected during disposal.
        }
        catch (Exception ex)
        {
            failure = ex;
            Faulted?.Invoke(ex);
        }
        finally
        {
            CompletePending(failure ?? new OperationCanceledException("JSON-RPC transport가 종료되었습니다."));
        }
    }

    private void RouteMessage(string line)
    {
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;

        if (root.TryGetProperty("id", out var idElement) &&
            TryReadRequestId(idElement, out var id) &&
            _pending.TryRemove(id, out var completion))
        {
            if (root.TryGetProperty("error", out var error))
            {
                int? code = error.TryGetProperty("code", out var codeElement) &&
                            codeElement.TryGetInt32(out var parsedCode)
                    ? parsedCode
                    : null;
                var message = error.TryGetProperty("message", out var messageElement)
                    ? messageElement.GetString() ?? "JSON-RPC 오류"
                    : "JSON-RPC 오류";
                var data = error.TryGetProperty("data", out var dataElement)
                    ? dataElement.Clone()
                    : (JsonElement?)null;
                completion.TrySetException(new JsonRpcException(code, message, data));
            }
            else if (root.TryGetProperty("result", out var result))
            {
                completion.TrySetResult(result.Clone());
            }
            else
            {
                completion.TrySetException(new JsonException("JSON-RPC 응답에 result/error가 없습니다."));
            }

            return;
        }

        if (root.TryGetProperty("method", out var methodElement))
        {
            var method = methodElement.GetString();
            if (!string.IsNullOrWhiteSpace(method))
            {
                var parameters = root.TryGetProperty("params", out var paramsElement)
                    ? paramsElement.Clone()
                    : EmptyObject();
                NotificationReceived?.Invoke(new JsonRpcNotification(method, parameters));
            }
        }
    }

    private async Task StderrLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await _stderr!.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                    return;
                if (!string.IsNullOrWhiteSpace(line))
                    StderrReceived?.Invoke(line);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Faulted?.Invoke(ex);
        }
    }

    private static bool TryReadRequestId(JsonElement idElement, out long id)
    {
        if (idElement.ValueKind == JsonValueKind.Number)
            return idElement.TryGetInt64(out id);
        if (idElement.ValueKind == JsonValueKind.String)
            return long.TryParse(idElement.GetString(), out id);
        id = 0;
        return false;
    }

    private static JsonElement EmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private void CompletePending(Exception exception)
    {
        foreach (var pair in _pending)
        {
            if (_pending.TryRemove(pair.Key, out var completion))
                completion.TrySetException(exception);
        }
    }

    private void EnsureStarted()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Volatile.Read(ref _started) == 0)
            throw new InvalidOperationException("JSON-RPC transport를 먼저 시작해야 합니다.");
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _lifetime.Cancel();
        try
        {
            if (_stopAsync is not null)
                await _stopAsync().ConfigureAwait(false);
        }
        finally
        {
            if (_readTask is not null)
            {
                await AwaitShutdownTaskAsync(_readTask).ConfigureAwait(false);
            }

            if (_stderrTask is not null)
            {
                await AwaitShutdownTaskAsync(_stderrTask).ConfigureAwait(false);
            }

            CompletePending(new ObjectDisposedException(nameof(JsonRpcTransport)));
            _writeGate.Dispose();
            _lifetime.Dispose();
            _reader.Dispose();
            _writer.Dispose();
            _stderr?.Dispose();
        }
    }

    private static async Task<bool> StopProcessAsync(
        Process process,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var boundedTimeout = timeout <= TimeSpan.Zero ||
                             timeout == Timeout.InfiniteTimeSpan
            ? DefaultProcessShutdownTimeout
            : timeout;
        var stopwatch = Stopwatch.StartNew();

        try
        {
            process.StandardInput.Close();
        }
        catch (Exception)
        {
            // The process may already have closed stdin while shutting down.
        }

        if (HasExited(process))
        {
            return true;
        }

        var gracefulBudget = CalculateGracefulShutdownBudget(boundedTimeout);
        await WaitForProcessExitAsync(
                process,
                gracefulBudget,
                cancellationToken)
            .ConfigureAwait(false);
        if (HasExited(process))
        {
            return true;
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }

        // Keep a meaningful confirmation window after force-kill. For very
        // short caller budgets this can extend the absolute wait by at most
        // the minimum confirmation window, but it avoids treating a 1 ms
        // observation as proof that the process tree is gone.
        var forceKillConfirmationBudget = RemainingAtLeast(
            boundedTimeout,
            stopwatch,
            MinimumForceKillConfirmationTimeout);
        await WaitForProcessExitAsync(
                process,
                forceKillConfirmationBudget,
                cancellationToken)
            .ConfigureAwait(false);
        return HasExited(process);
    }

    private static async Task WaitForProcessExitAsync(
        Process process,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (timeout <= TimeSpan.Zero || HasExited(process))
        {
            return;
        }

        using var timeoutCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCancellation.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCancellation.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            timeoutCancellation.IsCancellationRequested)
        {
            // The caller performs the bounded force-kill step after this.
        }
        catch (InvalidOperationException)
        {
            // The process exited between the checks.
        }
    }

    private static TimeSpan CalculateGracefulShutdownBudget(TimeSpan timeout)
    {
        var proportionalTicks = (long)(timeout.Ticks *
                                        GracefulShutdownBudgetFraction);
        var forceKillReserveTicks = Math.Max(
            0,
            timeout.Ticks - MinimumForceKillConfirmationTimeout.Ticks);
        return TimeSpan.FromTicks(Math.Min(
            proportionalTicks,
            forceKillReserveTicks));
    }

    private static TimeSpan RemainingAtLeast(
        TimeSpan timeout,
        Stopwatch stopwatch,
        TimeSpan minimum)
    {
        var remaining = timeout - stopwatch.Elapsed;
        return remaining >= minimum ? remaining : minimum;
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static async Task AwaitShutdownTaskAsync(Task task)
    {
        try
        {
            await task.WaitAsync(DefaultProcessShutdownTimeout)
                .ConfigureAwait(false);
        }
        catch
        {
            // Process/stream shutdown remains bounded. Pending RPC calls are
            // completed below, and the caller can surface the transport error.
        }
    }
}
