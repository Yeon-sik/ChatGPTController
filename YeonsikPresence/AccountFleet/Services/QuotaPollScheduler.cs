namespace YeonsikPresence.AccountFleet.Services;

/// <summary>
/// Periodically invokes a fleet poll and coalesces manual/event refreshes.
/// The coordinator supplies the bounded per-account concurrency.
/// </summary>
public sealed class QuotaPollScheduler : IAsyncDisposable
{
    private readonly Func<CancellationToken, Task> _pollAsync;
    private readonly TimeSpan _pollInterval;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _refreshSignal = new(0, 1);
    private Task? _runTask;
    private int _started;
    private int _disposed;

    public QuotaPollScheduler(
        Func<CancellationToken, Task> pollAsync,
        TimeSpan pollInterval)
    {
        _pollAsync = pollAsync ?? throw new ArgumentNullException(nameof(pollAsync));
        if (pollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pollInterval));
        }

        _pollInterval = pollInterval;
    }

    public event Action<Exception>? PollFaulted;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            _runTask = Task.Run(() => RunAsync(_lifetime.Token));
        }
    }

    public void RequestRefresh()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            _refreshSignal.Release();
        }
        catch (SemaphoreFullException)
        {
            // A refresh is already queued.
        }
        catch (ObjectDisposedException)
        {
            // Disposal won the race.
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _pollAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                PollFaulted?.Invoke(ex);
            }

            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken);
                var delayTask = Task.Delay(_pollInterval, linked.Token);
                var refreshTask = _refreshSignal.WaitAsync(linked.Token);
                await Task.WhenAny(delayTask, refreshTask).ConfigureAwait(false);
                linked.Cancel();
                try
                {
                    await Task.WhenAll(delayTask, refreshTask).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (!cancellationToken.IsCancellationRequested)
                {
                    // The other wait completed first.
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _lifetime.Cancel();
        try
        {
            _refreshSignal.Release();
        }
        catch (SemaphoreFullException)
        {
        }

        if (_runTask is not null)
        {
            try
            {
                await _runTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _refreshSignal.Dispose();
        _lifetime.Dispose();
    }
}
