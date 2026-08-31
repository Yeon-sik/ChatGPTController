using System.Collections.Concurrent;
using System.Diagnostics;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;

namespace YeonsikPresence.AccountFleet.Services;

/// <summary>
/// Coordinates account-only polling for an arbitrary number of profiles. It
/// owns no Discord or work/task source and never keeps an App Server alive
/// between bounded reads.
/// </summary>
public sealed class MultiAccountQuotaCoordinator : IAsyncDisposable
{
    private readonly AccountRegistry _registry;
    private readonly IAccountQuotaReader? _quotaReader;
    private readonly Func<CodexAccountProfile, IResetCreditSource>?
        _resetCreditFallbackFactory;
    private readonly CodexLoginLauncher? _loginLauncher;
    private readonly string _executableResult;
    private readonly bool? _codexCliAvailable;
    private readonly int _maxConcurrentQueries;
    private readonly Func<DateTimeOffset> _nowProvider;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, QuotaAccountSnapshot> _lastSnapshots = new();
    private readonly object _loginGate = new();
    private readonly Dictionary<Guid, Process> _loginProcesses = [];
    private readonly QuotaPollScheduler _scheduler;
    private int _activeQueries;
    private int _started;
    private int _disposed;
    private DateTimeOffset? _lastPollAt;
    private string? _lastError;
    private string? _notice;

    public MultiAccountQuotaCoordinator(
        AccountRegistry registry,
        IAccountQuotaReader? quotaReader,
        Func<CodexAccountProfile, IResetCreditSource>?
            resetCreditFallbackFactory = null,
        CodexLoginLauncher? loginLauncher = null,
        string executableResult = "Codex CLI 탐지 결과 없음",
        bool? codexCliAvailable = null,
        int maxConcurrentQueries = 3,
        TimeSpan? pollInterval = null,
        Func<DateTimeOffset>? nowProvider = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _quotaReader = quotaReader;
        _resetCreditFallbackFactory = resetCreditFallbackFactory;
        _loginLauncher = loginLauncher;
        _executableResult = executableResult;
        _codexCliAvailable = codexCliAvailable;
        _maxConcurrentQueries = Math.Max(1, maxConcurrentQueries);
        _nowProvider = nowProvider ?? (() => DateTimeOffset.Now);
        _scheduler = new QuotaPollScheduler(
            RefreshAsync,
            pollInterval ?? TimeSpan.FromSeconds(30));
        _scheduler.PollFaulted += OnSchedulerFaulted;
    }

    public static MultiAccountQuotaCoordinator CreateDefault()
    {
        var registry = AccountRegistry.CreateDefault();
        if (!CodexCliLocator.TryLocate(out var command, out var diagnostic) ||
            command is null)
        {
            return new MultiAccountQuotaCoordinator(
                registry,
                quotaReader: null,
                executableResult: diagnostic,
                codexCliAvailable: false);
        }

        return new MultiAccountQuotaCoordinator(
            registry,
            AccountQuotaAppServerClient.CreateDefault(command),
            resetCreditFallbackFactory: profile =>
                ChatGptResetCreditClient.CreateForCodexHome(
                    profile.CodexHomePath),
            loginLauncher: new CodexLoginLauncher(command),
            executableResult: diagnostic,
            codexCliAvailable: true);
    }

    public AccountFleetSnapshot Current { get; private set; } =
        AccountFleetSnapshot.Empty;

    public event EventHandler<AccountFleetSnapshot>? SnapshotChanged;

    public AccountRegistry Registry => _registry;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            _scheduler.Start();
        }
    }

    public void RequestRefresh()
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            _scheduler.RequestRefresh();
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var profiles = _registry.Profiles;
            var now = _nowProvider();
            _lastError = null;
            _notice = null;
            Publish(BuildSnapshot(
                profiles,
                now,
                useConnectingStatus: true));

            if (profiles.Count == 0)
            {
                _lastPollAt = now;
                Publish(BuildSnapshot(profiles, now));
                return;
            }

            if (_quotaReader is null)
            {
                foreach (var profile in profiles)
                {
                    _lastSnapshots[profile.ProfileId] = BuildUnavailableSnapshot(
                        profile,
                        AccountFleetStatus.CliMissing,
                        "Codex CLI를 찾지 못했습니다.",
                        now);
                }

                _lastPollAt = now;
                Publish(BuildSnapshot(profiles, now));
                return;
            }

            using var concurrency = new SemaphoreSlim(
                _maxConcurrentQueries,
                _maxConcurrentQueries);
            var outcomes = await Task.WhenAll(
                    profiles.Select(profile =>
                        PollProfileAsync(profile, concurrency, cancellationToken)))
                .ConfigureAwait(false);

            foreach (var outcome in outcomes)
            {
                ApplyOutcome(outcome, now);
            }

            _lastPollAt = now;
            Publish(BuildSnapshot(_registry.Profiles, now));
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public CodexAccountProfile AddAccountAndStartLogin()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var profile = _registry.CreatePendingProfile(_nowProvider());
        try
        {
            _lastSnapshots[profile.ProfileId] = new QuotaAccountSnapshot
            {
                Profile = profile,
                Status = AccountFleetStatus.PendingLogin,
                StatusDetail = "Codex 로그인 대기",
                CapturedAt = _nowProvider()
            };
            Publish(BuildSnapshot(_registry.Profiles, _nowProvider()));
            StartLogin(profile.ProfileId);
            RequestRefresh();
            return profile;
        }
        catch
        {
            _lastSnapshots.TryRemove(profile.ProfileId, out _);
            _registry.RemoveProfile(profile.ProfileId, deleteHome: true);
            Publish(BuildSnapshot(_registry.Profiles, _nowProvider()));
            throw;
        }
    }

    public CodexAccountProfile ImportDefaultAccount()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var profile = _registry.ImportDefaultProfile(_nowProvider());
        _lastSnapshots[profile.ProfileId] = new QuotaAccountSnapshot
        {
            Profile = profile,
            Status = AccountFleetStatus.Connecting,
            StatusDetail = "기본 CODEX_HOME 인증 가져옴 · 검증 대기",
            CapturedAt = _nowProvider()
        };
        Publish(BuildSnapshot(_registry.Profiles, _nowProvider()));
        RequestRefresh();
        return profile;
    }

    public void StartLogin(Guid profileId)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var profile = _registry.Find(profileId) ??
                      throw new InvalidOperationException("계정 프로필을 찾지 못했습니다.");
        if (_loginLauncher is null)
        {
            throw new InvalidOperationException(
                "Codex CLI가 없어 로그인 절차를 열 수 없습니다.");
        }

        lock (_loginGate)
        {
            if (_loginProcesses.TryGetValue(profileId, out var existing))
            {
                try
                {
                    if (!existing.HasExited)
                    {
                        return;
                    }
                }
                catch (InvalidOperationException)
                {
                }

                _loginProcesses.Remove(profileId);
                existing.Dispose();
            }

            var process = _loginLauncher.StartLogin(profile);
            process.Exited += LoginProcessExited;
            _loginProcesses[profileId] = process;
        }

        _lastSnapshots[profileId] = GetOrCreateSnapshot(profile) with
        {
            Status = AccountFleetStatus.PendingLogin,
            StatusDetail = "Codex 로그인 진행 중",
            IsStale = true,
            CapturedAt = _nowProvider()
        };
        Publish(BuildSnapshot(_registry.Profiles, _nowProvider()));
    }

    public bool RenameAccount(Guid profileId, string displayName)
    {
        var changed = _registry.TryRenameProfile(profileId, displayName);
        if (changed)
        {
            RefreshRegistrySnapshot();
        }

        return changed;
    }

    public bool MoveAccount(Guid profileId, int offset)
    {
        var changed = _registry.TryMoveProfile(profileId, offset);
        if (changed)
        {
            RefreshRegistrySnapshot();
        }

        return changed;
    }

    public bool RemoveAccount(Guid profileId)
    {
        lock (_loginGate)
        {
            if (_loginProcesses.Remove(profileId, out var process))
            {
                process.Exited -= LoginProcessExited;
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(3000);
                    }
                }
                catch (InvalidOperationException)
                {
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
                process.Dispose();
            }
        }

        var removed = _registry.RemoveProfile(profileId, deleteHome: true);
        if (removed)
        {
            _lastSnapshots.TryRemove(profileId, out _);
            RefreshRegistrySnapshot();
        }

        return removed;
    }

    private async Task<PollOutcome> PollProfileAsync(
        CodexAccountProfile profile,
        SemaphoreSlim concurrency,
        CancellationToken cancellationToken)
    {
        await concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _activeQueries);
        try
        {
            var read = await _quotaReader!.ReadAsync(profile, cancellationToken)
                .ConfigureAwait(false);
            var rateLimits = read.RateLimits;
            var officialCredits = rateLimits?.ResetCredits;
            var mergedCredits = officialCredits;
            var creditSource = officialCredits is null
                ? ResetCreditDataSource.Unavailable
                : ResetCreditDataSource.OfficialAppServer;
            string? fallbackStatus = null;
            string? fallbackError = null;

            if (!read.AuthenticationFailure &&
                _resetCreditFallbackFactory is not null &&
                NeedsResetCreditFallback(officialCredits))
            {
                IResetCreditSource? fallback = null;
                try
                {
                    fallback = _resetCreditFallbackFactory(profile);
                    var fallbackCredits = await fallback
                        .GetResetCreditsAsync(cancellationToken)
                        .ConfigureAwait(false);
                    mergedCredits = MergeResetCredits(
                        officialCredits,
                        fallbackCredits);
                    creditSource = officialCredits is null
                        ? fallbackCredits is null
                            ? ResetCreditDataSource.Unavailable
                            : ResetCreditDataSource.BestEffortBackend
                        : fallbackCredits is null
                            ? ResetCreditDataSource.OfficialAppServer
                            : ResetCreditDataSource.OfficialAppServerWithBestEffortDetails;
                    fallbackStatus = fallback.Status;
                    fallbackError = (fallback as ChatGptResetCreditClient)?.LastError;
                }
                catch (Exception ex) when (
                    ex is not OperationCanceledException)
                {
                    fallbackError = DiagnosticSanitizer.Summarize(ex.Message);
                    fallbackStatus = fallback?.Status;
                }
                finally
                {
                    if (fallback is IAsyncDisposable disposable)
                    {
                        await disposable.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }

            if (mergedCredits is not null)
            {
                rateLimits = (rateLimits ?? new RateLimitCollection()) with
                {
                    ResetCredits = mergedCredits
                };
            }

            return new PollOutcome(
                profile,
                read with { RateLimits = rateLimits },
                creditSource,
                fallbackStatus,
                fallbackError);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new PollOutcome(
                profile,
                new AccountQuotaReadResult
                {
                    TransportError = DiagnosticSanitizer.Summarize(ex.Message),
                    AuthenticationFailure = IsAuthenticationFailure(ex)
                },
                ResetCreditDataSource.Unavailable,
                FallbackStatus: null,
                FallbackError: null);
        }
        finally
        {
            Interlocked.Decrement(ref _activeQueries);
            concurrency.Release();
        }
    }

    private void ApplyOutcome(PollOutcome outcome, DateTimeOffset now)
    {
        var profile = _registry.Find(outcome.Profile.ProfileId);
        if (profile is null)
        {
            return;
        }

        var read = outcome.Read;
        var account = read.Account;
        var previous = _lastSnapshots.TryGetValue(
            profile.ProfileId,
            out var previousSnapshot)
            ? previousSnapshot
            : null;
        var statusDetail = BuildStatusDetail(read, outcome);

        if (read.AuthenticationFailure ||
            account?.Authenticated == false ||
            account?.RequiresOpenAiAuth == true && account.Authenticated != true)
        {
            _lastSnapshots[profile.ProfileId] = BuildFailureSnapshot(
                profile,
                previous,
                account,
                AccountFleetStatus.AuthenticationRequired,
                statusDetail ?? "Codex 인증이 필요합니다.",
                now);
            return;
        }

        if (account?.Authenticated == true)
        {
            var binding = _registry.BindAuthenticatedAccount(
                profile.ProfileId,
                account,
                now);
            switch (binding.Status)
            {
                case AccountBindingStatus.Duplicate:
                    if (profile.IsPending && binding.ExistingProfile is not null)
                    {
                        _registry.RemoveProfile(profile.ProfileId, deleteHome: true);
                        _lastSnapshots.TryRemove(profile.ProfileId, out _);
                        _notice =
                            $"이미 등록된 계정입니다: {binding.ExistingProfile.DisplayName}";
                        return;
                    }

                    _lastSnapshots[profile.ProfileId] = BuildFailureSnapshot(
                        profile,
                        previous,
                        account,
                        AccountFleetStatus.IdentityConflict,
                        "같은 계정이 다른 프로필에 이미 등록되어 있습니다.",
                        now);
                    return;

                case AccountBindingStatus.IdentityChanged:
                    _lastSnapshots[profile.ProfileId] = BuildFailureSnapshot(
                        profile,
                        previous,
                        account,
                        AccountFleetStatus.IdentityConflict,
                        "기존 프로필의 계정 identity가 변경되었습니다. 중복 방지를 위해 갱신하지 않았습니다.",
                        now);
                    return;

                case AccountBindingStatus.NoStableIdentity:
                    _lastSnapshots[profile.ProfileId] = BuildFailureSnapshot(
                        profile,
                        previous,
                        account,
                        AccountFleetStatus.IdentityUnavailable,
                        "account/read에 중복 방지용 account ID 또는 이메일이 없습니다. 등록을 보류합니다.",
                        now);
                    return;

                case AccountBindingStatus.NotFound:
                    return;
            }

            profile = _registry.Find(profile.ProfileId) ?? profile;
        }

        if (account?.Authenticated != true)
        {
            var unavailableStatus = profile.IsPending
                ? AccountFleetStatus.PendingLogin
                : AccountFleetStatus.QueryFailed;
            _lastSnapshots[profile.ProfileId] = BuildFailureSnapshot(
                profile,
                previous,
                account,
                unavailableStatus,
                statusDetail ?? "account/read에서 인증된 계정을 확인하지 못했습니다.",
                now);
            return;
        }

        var hasSuccessfulRateRead = read.RateLimits is not null &&
                                    string.IsNullOrWhiteSpace(read.RateLimitError) &&
                                    string.IsNullOrWhiteSpace(read.AccountError);
        if (!hasSuccessfulRateRead)
        {
            _lastSnapshots[profile.ProfileId] = BuildFailureSnapshot(
                profile,
                previous,
                account,
                AccountFleetStatus.QueryFailed,
                statusDetail ?? "account/rateLimits/read에서 quota를 확인하지 못했습니다.",
                now,
                read.RateLimits,
                outcome.CreditSource);
            return;
        }

        var fiveHour = QuotaWindowMapper.Find(
            read.RateLimits,
            QuotaWindowKind.FiveHour,
            previous?.FiveHour);
        var weekly = QuotaWindowMapper.Find(
            read.RateLimits,
            QuotaWindowKind.Weekly,
            previous?.Weekly);
        _lastSnapshots[profile.ProfileId] = new QuotaAccountSnapshot
        {
            Profile = profile,
            Account = account ?? previous?.Account,
            FiveHour = fiveHour,
            Weekly = weekly,
            ResetCredits = read.RateLimits?.ResetCredits,
            ResetCreditSource = outcome.CreditSource,
            Status = AccountFleetStatus.Connected,
            StatusDetail = statusDetail,
            LastSuccessfulQueryAt = now,
            IsStale = false,
            CapturedAt = now
        };
    }

    private QuotaAccountSnapshot BuildFailureSnapshot(
        CodexAccountProfile profile,
        QuotaAccountSnapshot? previous,
        AccountSnapshot? account,
        AccountFleetStatus status,
        string detail,
        DateTimeOffset now,
        RateLimitCollection? rateLimits = null,
        ResetCreditDataSource? resetCreditSource = null)
    {
        var baseline = previous ?? new QuotaAccountSnapshot
        {
            Profile = profile
        };
        var hasFreshCredits = rateLimits?.ResetCredits is not null;
        return baseline with
        {
            Profile = profile,
            Account = account ?? previous?.Account,
            ResetCredits = hasFreshCredits
                ? rateLimits!.ResetCredits
                : baseline.ResetCredits,
            ResetCreditSource = hasFreshCredits
                ? resetCreditSource ?? baseline.ResetCreditSource
                : baseline.ResetCreditSource,
            Status = status,
            StatusDetail = detail,
            IsStale = true,
            CapturedAt = now
        };
    }

    private QuotaAccountSnapshot BuildUnavailableSnapshot(
        CodexAccountProfile profile,
        AccountFleetStatus status,
        string detail,
        DateTimeOffset now) =>
        GetOrCreateSnapshot(profile) with
        {
            Profile = profile,
            Status = status,
            StatusDetail = detail,
            IsStale = true,
            CapturedAt = now
        };

    private QuotaAccountSnapshot GetOrCreateSnapshot(CodexAccountProfile profile) =>
        _lastSnapshots.TryGetValue(profile.ProfileId, out var snapshot)
            ? snapshot
            : new QuotaAccountSnapshot
            {
                Profile = profile,
                Status = profile.IsPending
                    ? AccountFleetStatus.PendingLogin
                    : AccountFleetStatus.Connecting
            };

    private AccountFleetSnapshot BuildSnapshot(
        IReadOnlyList<CodexAccountProfile> profiles,
        DateTimeOffset now,
        bool useConnectingStatus = false)
    {
        var accounts = profiles
            .Select(profile =>
            {
                var snapshot = GetOrCreateSnapshot(profile) with
                {
                    Profile = profile,
                    CapturedAt = now
                };
                if (useConnectingStatus)
                {
                    snapshot = snapshot with
                    {
                        Status = profile.IsPending
                            ? AccountFleetStatus.PendingLogin
                            : AccountFleetStatus.Connecting,
                        StatusDetail = profile.IsPending
                            ? snapshot.StatusDetail ?? "Codex 로그인 대기"
                            : "계정 quota 조회 중"
                    };
                }

                return snapshot;
            })
            .ToArray();
        return new AccountFleetSnapshot
        {
            Accounts = accounts,
            DefaultCodexHomeAvailable = _registry.DefaultCodexHomeAvailable,
            Diagnostics = new AccountFleetDiagnostics
            {
                CodexCliAvailable = _codexCliAvailable,
                ExecutableResult = _executableResult,
                MaxConcurrentQueries = _maxConcurrentQueries,
                ActiveQueries = Math.Max(0, Volatile.Read(ref _activeQueries)),
                LastPollAt = _lastPollAt,
                LastError = _lastError
            },
            Notice = _notice,
            CapturedAt = now
        };
    }

    private void RefreshRegistrySnapshot()
    {
        Publish(BuildSnapshot(_registry.Profiles, _nowProvider()));
        RequestRefresh();
    }

    private void Publish(AccountFleetSnapshot snapshot)
    {
        Current = snapshot;
        SnapshotChanged?.Invoke(this, snapshot);
    }

    private void OnSchedulerFaulted(Exception exception)
    {
        _lastError = DiagnosticSanitizer.Summarize(exception.Message);
        Publish(BuildSnapshot(_registry.Profiles, _nowProvider()));
    }

    private void LoginProcessExited(object? sender, EventArgs e)
    {
        if (sender is not Process process)
        {
            return;
        }

        lock (_loginGate)
        {
            var profileId = _loginProcesses
                .FirstOrDefault(pair => ReferenceEquals(pair.Value, process))
                .Key;
            if (profileId != Guid.Empty)
            {
                _loginProcesses.Remove(profileId);
            }
        }

        process.Exited -= LoginProcessExited;
        process.Dispose();
        RequestRefresh();
    }

    private static bool NeedsResetCreditFallback(ResetCreditCollection? official) =>
        official is null ||
        official.Credits is null ||
        official.Credits.Count == 0;

    private static ResetCreditCollection? MergeResetCredits(
        ResetCreditCollection? official,
        ResetCreditCollection? fallback)
    {
        if (official is null)
        {
            return fallback;
        }

        if (fallback is null)
        {
            return official;
        }

        return new ResetCreditCollection
        {
            AvailableCount = official.AvailableCount ?? fallback.AvailableCount,
            Credits = official.Credits is { Count: > 0 }
                ? official.Credits
                : fallback.Credits ?? official.Credits
        };
    }

    private static string? BuildStatusDetail(
        AccountQuotaReadResult read,
        PollOutcome outcome)
    {
        var details = new List<string>();
        if (!string.IsNullOrWhiteSpace(read.AccountError))
        {
            details.Add($"account/read: {read.AccountError}");
        }

        if (!string.IsNullOrWhiteSpace(read.RateLimitError))
        {
            details.Add($"account/rateLimits/read: {read.RateLimitError}");
        }

        if (!string.IsNullOrWhiteSpace(read.TransportError))
        {
            details.Add(read.TransportError!);
        }

        if (!string.IsNullOrWhiteSpace(outcome.FallbackError))
        {
            details.Add($"초기화권 fallback: {outcome.FallbackError}");
        }
        else if (!string.IsNullOrWhiteSpace(outcome.FallbackStatus) &&
                 outcome.CreditSource != ResetCreditDataSource.OfficialAppServer)
        {
            details.Add($"초기화권: {outcome.FallbackStatus}");
        }

        return details.Count == 0 ? null : string.Join(" · ", details);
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

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _scheduler.PollFaulted -= OnSchedulerFaulted;
        await _scheduler.DisposeAsync().ConfigureAwait(false);
        lock (_loginGate)
        {
            foreach (var process in _loginProcesses.Values)
            {
                process.Exited -= LoginProcessExited;
                StopLoginProcess(process);
                process.Dispose();
            }

            _loginProcesses.Clear();
        }

        _refreshGate.Dispose();
    }

    private static void StopLoginProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(3000);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private sealed record PollOutcome(
        CodexAccountProfile Profile,
        AccountQuotaReadResult Read,
        ResetCreditDataSource CreditSource,
        string? FallbackStatus,
        string? FallbackError);
}
