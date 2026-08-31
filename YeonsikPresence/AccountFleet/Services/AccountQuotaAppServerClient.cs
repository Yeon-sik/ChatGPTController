using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;

namespace YeonsikPresence.AccountFleet.Services;

/// <summary>
/// One bounded account read. A fresh App Server process is started for the
/// profile, only account/quota methods are called, and the process is closed
/// before the read completes.
/// </summary>
public sealed class AccountQuotaAppServerClient :
    IAccountQuotaReader,
    IAccountQuotaReaderHardStop
{
    private readonly Func<CodexAccountProfile, CancellationToken, Task<IJsonRpcTransport>>
        _transportFactory;
    private readonly ConcurrentDictionary<Guid, ActiveRead> _activeReads = new();

    public AccountQuotaAppServerClient(
        Func<CodexAccountProfile, CancellationToken, Task<IJsonRpcTransport>>
            transportFactory)
    {
        _transportFactory = transportFactory ??
                            throw new ArgumentNullException(nameof(transportFactory));
    }

    public static AccountQuotaAppServerClient CreateDefault(CodexCliCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new AccountQuotaAppServerClient(
            async (profile, cancellationToken) =>
                await JsonRpcTransport.StartProcessAsync(
                        command,
                        ["app-server", "--listen", "stdio://"],
                        profile.CodexHomePath,
                        cancellationToken)
                    .ConfigureAwait(false));
    }

    public async Task<AccountQuotaReadResult> ReadAsync(
        CodexAccountProfile profile,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);

        IJsonRpcTransport? transport = null;
        ActiveRead? activeRead = null;
        try
        {
            Directory.CreateDirectory(profile.CodexHomePath);
            transport = await _transportFactory(profile, cancellationToken)
                .ConfigureAwait(false);
            activeRead = new ActiveRead(transport);
            if (!_activeReads.TryAdd(profile.ProfileId, activeRead))
            {
                throw new InvalidOperationException(
                    "동일한 계정의 Codex App Server poll이 이미 실행 중입니다.");
            }

            await transport.StartAsync(cancellationToken).ConfigureAwait(false);
            await transport.SendRequestAsync(
                    "initialize",
                    new
                    {
                        clientInfo = new
                        {
                            name = "yeonsik_presence_account_fleet",
                            title = "Yeonsik Presence Account Fleet",
                            version = "1.0.0"
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            await transport.SendNotificationAsync(
                    "initialized",
                    new { },
                    cancellationToken)
                .ConfigureAwait(false);

            AccountSnapshot? account = null;
            RateLimitCollection? rateLimits = null;
            string? accountError = null;
            string? rateLimitError = null;
            var authenticationFailure = false;

            try
            {
                var accountResult = await transport.SendRequestAsync(
                        "account/read",
                        new { refreshToken = false },
                        cancellationToken)
                    .ConfigureAwait(false);
                if (!CodexDataParser.TryParseAccount(
                        accountResult,
                        out account,
                        out var parseError))
                {
                    throw new JsonException(
                        parseError ?? "account/read 응답을 해석하지 못했습니다.");
                }

                authenticationFailure = account?.Authenticated == false ||
                                         account?.RequiresOpenAiAuth == true &&
                                         account.Authenticated != true;
            }
            catch (Exception ex) when (ex is JsonRpcException or JsonException or IOException)
            {
                accountError = DiagnosticSanitizer.Summarize(ex.Message);
                authenticationFailure = IsAuthenticationFailure(ex);
            }

            if (!authenticationFailure)
            {
                try
                {
                    var rateLimitResult = await transport.SendRequestAsync(
                            "account/rateLimits/read",
                            new { },
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (!CodexDataParser.TryParseRateLimits(
                            rateLimitResult,
                            out rateLimits,
                            out var parseError))
                    {
                        throw new JsonException(
                            parseError ??
                            "account/rateLimits/read 응답을 해석하지 못했습니다.");
                    }
                }
                catch (Exception ex) when (
                    ex is JsonRpcException or JsonException or IOException)
                {
                    rateLimitError = DiagnosticSanitizer.Summarize(ex.Message);
                    authenticationFailure |= IsAuthenticationFailure(ex);
                }
            }

            return new AccountQuotaReadResult
            {
                Account = account,
                RateLimits = rateLimits,
                AccountError = accountError,
                RateLimitError = rateLimitError,
                AuthenticationFailure = authenticationFailure
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (
            ex is JsonRpcException or JsonException or IOException or
                UnauthorizedAccessException or InvalidOperationException or
                System.ComponentModel.Win32Exception)
        {
            var message = DiagnosticSanitizer.Summarize(ex.Message);
            return new AccountQuotaReadResult
            {
                TransportError = message,
                AuthenticationFailure = IsAuthenticationFailure(ex)
            };
        }
        finally
        {
            if (activeRead is not null)
            {
                var disposeSucceeded = false;
                try
                {
                    await activeRead.BeginDisposeAsync().ConfigureAwait(false);
                    disposeSucceeded = true;
                }
                finally
                {
                    activeRead.MarkReadCompleted(disposeSucceeded);
                    if (disposeSucceeded)
                    {
                        _activeReads.TryRemove(
                            new KeyValuePair<Guid, ActiveRead>(
                                profile.ProfileId,
                                activeRead));
                    }
                }
            }
            else if (transport is not null)
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public async Task<bool> StopAsync(
        Guid profileId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout <= TimeSpan.Zero || timeout == Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        if (!_activeReads.TryGetValue(profileId, out var activeRead))
        {
            return true;
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (activeRead.Transport is IHardStopJsonRpcTransport hardStop)
            {
                if (!await hardStop.HardStopAsync(
                            Remaining(timeout, stopwatch),
                            cancellationToken)
                        .ConfigureAwait(false))
                {
                    return false;
                }
            }

            await activeRead.BeginDisposeAsync()
                .WaitAsync(Remaining(timeout, stopwatch), cancellationToken)
                .ConfigureAwait(false);
            await activeRead.Completion.Task
                .WaitAsync(Remaining(timeout, stopwatch), cancellationToken)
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

    private static TimeSpan Remaining(TimeSpan timeout, Stopwatch stopwatch)
    {
        var remaining = timeout - stopwatch.Elapsed;
        return remaining > TimeSpan.Zero
            ? remaining
            : TimeSpan.FromMilliseconds(1);
    }

    private sealed class ActiveRead
    {
        private readonly object _gate = new();
        private Task? _disposeTask;
        private bool _readCompleted;

        public ActiveRead(IJsonRpcTransport transport)
        {
            Transport = transport;
        }

        public IJsonRpcTransport Transport { get; }

        public TaskCompletionSource<bool> Completion { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public Task BeginDisposeAsync()
        {
            lock (_gate)
            {
                if (_disposeTask is null)
                {
                    try
                    {
                        _disposeTask = Transport.DisposeAsync().AsTask();
                    }
                    catch (Exception exception)
                    {
                        _disposeTask = Task.FromException(exception);
                    }

                    _ = _disposeTask.ContinueWith(
                        _ => TryComplete(),
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                }

                return _disposeTask;
            }
        }

        public void MarkReadCompleted(bool disposeSucceeded)
        {
            lock (_gate)
            {
                _readCompleted = true;
                if (disposeSucceeded)
                {
                    TryComplete();
                }
            }
        }

        private void TryComplete()
        {
            lock (_gate)
            {
                if (_readCompleted &&
                    _disposeTask?.IsCompletedSuccessfully == true)
                {
                    Completion.TrySetResult(true);
                }
            }
        }
    }

    private static bool IsAuthenticationFailure(Exception exception)
    {
        if (exception is UnauthorizedAccessException)
        {
            return true;
        }

        var message = exception.Message;
        return message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("authentication", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("login", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("401", StringComparison.OrdinalIgnoreCase);
    }
}
