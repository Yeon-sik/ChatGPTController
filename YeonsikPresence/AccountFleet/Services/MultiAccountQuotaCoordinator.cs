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
    private readonly TimeSpan _profilePollTimeout;
    private readonly TimeSpan _profilePollShutdownTimeout;
    private readonly TimeSpan _resetCreditFallbackCacheTtl;
    private readonly Func<DateTimeOffset> _nowProvider;
    private readonly QuotaSnapshotStore _quotaSnapshotStore;
    private readonly SemaphoreSlim _queryConcurrency;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, QuotaAccountSnapshot> _lastSnapshots = new();
    private readonly ConcurrentDictionary<Guid, string> _cleanupPendingDetails = new();
    private readonly ConcurrentDictionary<Guid, ProfilePollControl> _inFlightPolls = new();
    private readonly ConcurrentDictionary<FallbackCacheKey, FallbackCacheEntry>
        _resetCreditFallbackCache = new();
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
        Func<DateTimeOffset>? nowProvider = null,
        TimeSpan? profilePollTimeout = null,
        TimeSpan? profilePollShutdownTimeout = null,
        TimeSpan? resetCreditFallbackCacheTtl = null,
        QuotaSnapshotStore? quotaSnapshotStore = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _quotaReader = quotaReader;
        _resetCreditFallbackFactory = resetCreditFallbackFactory;
        _loginLauncher = loginLauncher;
        _executableResult = executableResult;
        _codexCliAvailable = codexCliAvailable;
        _maxConcurrentQueries = Math.Max(1, maxConcurrentQueries);
        _profilePollTimeout = AccountFleetSettings.ResolvePositiveTimeout(
            profilePollTimeout,
            AccountFleetSettings.DefaultProfilePollTimeout,
            nameof(profilePollTimeout));
        _profilePollShutdownTimeout = AccountFleetSettings.ResolvePositiveTimeout(
            profilePollShutdownTimeout,
            AccountFleetSettings.DefaultProfilePollShutdownTimeout,
            nameof(profilePollShutdownTimeout));
        _resetCreditFallbackCacheTtl = AccountFleetSettings.ResolvePositiveTimeout(
            resetCreditFallbackCacheTtl,
            AccountFleetSettings.DefaultResetCreditFallbackCacheTtl,
            nameof(resetCreditFallbackCacheTtl));
        _nowProvider = nowProvider ?? (() => DateTimeOffset.Now);
        _quotaSnapshotStore = quotaSnapshotStore ??
                              new QuotaSnapshotStore(_registry.RootPath);
        _queryConcurrency = new SemaphoreSlim(
            _maxConcurrentQueries,
            _maxConcurrentQueries);
        HydrateQuotaSnapshots();
        Current = BuildSnapshot(_registry.Profiles, _nowProvider());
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

    public TimeSpan ProfilePollTimeout => _profilePollTimeout;

    public TimeSpan ResetCreditFallbackCacheTtl =>
        _resetCreditFallbackCacheTtl;

    public int ResetCreditFallbackCacheEntryCount =>
        _resetCreditFallbackCache.Count;

    public string QuotaSnapshotPath => _quotaSnapshotStore.FilePath;

    private void HydrateQuotaSnapshots()
    {
        var profiles = _registry.Profiles.ToDictionary(
            profile => profile.ProfileId);
        foreach (var cached in _quotaSnapshotStore.Load())
        {
            if (!profiles.TryGetValue(cached.ProfileId, out var profile) ||
                !HasMatchingIdentity(profile, cached))
            {
                TryRemoveQuotaSnapshot(cached.ProfileId);
                continue;
            }

            _lastSnapshots[profile.ProfileId] = cached.ToStaleSnapshot(
                profile,
                _nowProvider());
        }
    }

    private static bool HasMatchingIdentity(
        CodexAccountProfile profile,
        QuotaSnapshotCacheEntry cached) =>
        !string.IsNullOrWhiteSpace(profile.IdentityFingerprint) &&
        !string.IsNullOrWhiteSpace(cached.IdentityFingerprint) &&
        string.Equals(
            profile.IdentityFingerprint,
            cached.IdentityFingerprint,
            StringComparison.Ordinal);

    private bool TrySaveQuotaSnapshot(QuotaAccountSnapshot snapshot)
    {
        if (_quotaSnapshotStore.TrySave(snapshot))
        {
            return true;
        }

        ReportQuotaSnapshotStorageFailure("저장", snapshot.Profile.ProfileId);
        return false;
    }

    private bool TryRemoveQuotaSnapshot(Guid profileId)
    {
        if (_quotaSnapshotStore.TryRemove(profileId))
        {
            return true;
        }

        ReportQuotaSnapshotStorageFailure("삭제", profileId);
        return false;
    }

    private void ReportQuotaSnapshotStorageFailure(
        string operation,
        Guid profileId)
    {
        _lastError =
            $"Account Fleet quota snapshot {operation} 실패 (profile {profileId:N})";
        var notice =
            $"quota snapshot {operation} 실패 · 사용량 polling은 계속됩니다.";
        _notice = string.IsNullOrWhiteSpace(_notice)
            ? notice
            : $"{_notice} · {notice}";
    }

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
            var pollProfiles = profiles
                .Where(profile => !IsCleanupPending(profile.ProfileId))
                .ToArray();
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
                foreach (var profile in pollProfiles)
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

            var outcomes = await Task.WhenAll(
                    pollProfiles.Select(profile =>
                        PollProfileAsync(profile, cancellationToken)))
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

    public CodexAccountProfile AddAccountAndStartLogin(string? displayName = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var profile = _registry.CreateIndependentProfile(
            _nowProvider(),
            displayName);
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

    public CodexAccountProfile AddIndependentAccount(string? displayName = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return AddAccountAndStartLogin(displayName);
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

        ClearFallbackCache(profileId);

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

    public bool RemoveAccount(Guid profileId) =>
        RemoveAccountAsync(profileId).GetAwaiter().GetResult().Succeeded;

    public async Task<AccountRemovalResult> RemoveAccountAsync(
        Guid profileId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var profile = _registry.Find(profileId);
        if (profile is null)
        {
            return new AccountRemovalResult
            {
                Status = AccountRemovalStatus.NotFound
            };
        }

        ClearFallbackCache(profileId);
        StopLoginProcess(profileId);
        if (!await StopInFlightPollAsync(profileId, cancellationToken)
                .ConfigureAwait(false))
        {
            const string pollDetail =
                "계정 quota poll이 아직 종료되지 않아 CODEX_HOME 정리를 보류했습니다.";
            _registry.TryMarkRemovalPending(profileId);
            MarkCleanupPending(profile, pollDetail, _nowProvider());
            return new AccountRemovalResult
            {
                Status = AccountRemovalStatus.CleanupPending,
                Profile = profile,
                Detail = pollDetail,
                HomeDeletionConfirmed = false
            };
        }

        var result = _registry.RemoveProfileWithCleanup(
            profileId,
            deleteHome: true);
        if (result.Succeeded)
        {
            _lastSnapshots.TryRemove(profileId, out _);
            _cleanupPendingDetails.TryRemove(profileId, out _);
            ClearFallbackCache(profileId);
            TryRemoveQuotaSnapshot(profileId);
            RefreshRegistrySnapshot();
            return result;
        }

        var detail = result.Detail ??
                     "계정 정리가 완료되지 않아 프로필을 유지합니다.";
        MarkCleanupPending(profile, detail, _nowProvider());
        _notice = $"{profile.DisplayName}: {detail}";
        Publish(BuildSnapshot(_registry.Profiles, _nowProvider()));
        return result;
    }

    private async Task<PollOutcome> PollProfileAsync(
        CodexAccountProfile profile,
        CancellationToken cancellationToken)
    {
        var control = new ProfilePollControl(cancellationToken);
        if (!_inFlightPolls.TryAdd(profile.ProfileId, control))
        {
            control.Dispose();
            return new PollOutcome(
                profile,
                new AccountQuotaReadResult
                {
                    TransportError =
                        "이전 계정 quota poll이 아직 종료되지 않았습니다."
                },
                ResetCreditDataSource.Unavailable,
                FallbackStatus: null,
                FallbackError: null,
                TimedOut: true);
        }

        var acquired = false;
        Task<PollOutcome>? pollTask = null;
        var detached = false;
        var holdPermitUntilCleanup = false;
        try
        {
            await _queryConcurrency.WaitAsync(control.Token)
                .ConfigureAwait(false);
            acquired = true;
            Interlocked.Increment(ref _activeQueries);
            pollTask = PollProfileCoreAsync(profile, control.Token);
            try
            {
                return await pollTask
                    .WaitAsync(_profilePollTimeout, control.Token)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                control.CancelForTimeout();
                if (_quotaReader is IAccountQuotaReaderHardStop)
                {
                    var cleanupCompleted =
                        await StopProductionPollAsync(profile.ProfileId)
                            .ConfigureAwait(false);
                    detached = pollTask is not null &&
                               (!pollTask.IsCompleted || !cleanupCompleted);
                    holdPermitUntilCleanup = !cleanupCompleted || detached;
                }
                else
                {
                    detached = pollTask is not null && !pollTask.IsCompleted;
                }

                return new PollOutcome(
                    profile,
                    new AccountQuotaReadResult
                    {
                        TransportError =
                            $"계정 quota poll 시간이 초과되었습니다 ({_profilePollTimeout.TotalSeconds:0.#}초)."
                    },
                    ResetCreditDataSource.Unavailable,
                    FallbackStatus: null,
                    FallbackError: null,
                    TimedOut: true);
            }
            catch (OperationCanceledException)
                when (control.RemovalRequested)
            {
                if (_quotaReader is IAccountQuotaReaderHardStop)
                {
                    var cleanupCompleted =
                        await StopProductionPollAsync(profile.ProfileId)
                            .ConfigureAwait(false);
                    detached = pollTask is not null &&
                               (!pollTask.IsCompleted || !cleanupCompleted);
                    holdPermitUntilCleanup = !cleanupCompleted || detached;
                }
                else
                {
                    detached = pollTask is not null && !pollTask.IsCompleted;
                }

                return new PollOutcome(
                    profile,
                    new AccountQuotaReadResult(),
                    ResetCreditDataSource.Unavailable,
                    FallbackStatus: null,
                    FallbackError: null,
                    Cancelled: true);
            }
        }
        catch (OperationCanceledException)
            when (control.RemovalRequested)
        {
            if (_quotaReader is IAccountQuotaReaderHardStop)
            {
                var cleanupCompleted =
                    await StopProductionPollAsync(profile.ProfileId)
                        .ConfigureAwait(false);
                detached = pollTask is not null &&
                           (!pollTask.IsCompleted || !cleanupCompleted);
                holdPermitUntilCleanup = !cleanupCompleted || detached;
            }
            else
            {
                detached = pollTask is not null && !pollTask.IsCompleted;
            }

            return new PollOutcome(
                profile,
                new AccountQuotaReadResult(),
                ResetCreditDataSource.Unavailable,
                FallbackStatus: null,
                FallbackError: null,
                Cancelled: true);
        }
        catch
        {
            detached = pollTask is not null && !pollTask.IsCompleted;
            holdPermitUntilCleanup =
                _quotaReader is IAccountQuotaReaderHardStop && detached;
            throw;
        }
        finally
        {
            if (acquired && !holdPermitUntilCleanup)
            {
                ReleaseQueryPermit();
            }

            if (detached && pollTask is not null)
            {
                _ = FinalizeDetachedPollAsync(
                    profile.ProfileId,
                    control,
                    pollTask,
                    holdPermitUntilCleanup);
            }
            else
            {
                CompletePollControl(profile.ProfileId, control);
            }
        }
    }

    private async Task<PollOutcome> PollProfileCoreAsync(
        CodexAccountProfile profile,
        CancellationToken cancellationToken)
    {
        try
        {
            var read = await _quotaReader!.ReadAsync(profile, cancellationToken)
                .ConfigureAwait(false);
            var rateLimits = read.RateLimits;
            var officialCredits = rateLimits?.ResetCredits;
            InvalidateFallbackCacheForOfficialCount(
                profile.ProfileId,
                officialCredits?.AvailableCount);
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
                var fallback = await GetFallbackCreditsAsync(
                        profile,
                        read.Account,
                        officialCredits?.AvailableCount,
                        cancellationToken)
                    .ConfigureAwait(false);
                mergedCredits = MergeResetCredits(
                    officialCredits,
                    fallback.Credits);
                creditSource = officialCredits is null
                    ? fallback.Credits is null
                        ? ResetCreditDataSource.Unavailable
                        : ResetCreditDataSource.BestEffortBackend
                    : fallback.Credits is null
                        ? ResetCreditDataSource.OfficialAppServer
                        : ResetCreditDataSource.OfficialAppServerWithBestEffortDetails;
                fallbackStatus = fallback.Status;
                fallbackError = fallback.Error;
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

        if (outcome.Cancelled)
        {
            return;
        }

        if (outcome.TimedOut)
        {
            _lastSnapshots[profile.ProfileId] = BuildFailureSnapshot(
                profile,
                previous,
                account,
                AccountFleetStatus.QueryFailed,
                statusDetail ??
                "계정 quota poll 시간이 초과되어 이전 정상 데이터를 유지합니다.",
                now);
            return;
        }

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
            var previousAccountId = profile.AccountId;
            var previousIdentityFingerprint = profile.IdentityFingerprint;
            var binding = _registry.BindAuthenticatedAccount(
                profile.ProfileId,
                account,
                now);
            if (binding.Status == AccountBindingStatus.Bound &&
                binding.Profile is not null &&
                (previousAccountId is not null &&
                     !string.Equals(
                         previousAccountId,
                         binding.Profile.AccountId,
                         StringComparison.Ordinal) ||
                 previousIdentityFingerprint is not null &&
                     !string.Equals(
                         previousIdentityFingerprint,
                         binding.Profile.IdentityFingerprint,
                         StringComparison.Ordinal)))
            {
                ClearFallbackCache(profile.ProfileId);
            }

            switch (binding.Status)
            {
                case AccountBindingStatus.Duplicate:
                    ClearFallbackCache(profile.ProfileId);
                    if (profile.IsPending && binding.ExistingProfile is not null)
                    {
                        var removal = _registry.RemoveProfileWithCleanup(
                            profile.ProfileId,
                            deleteHome: true);
                        if (removal.Succeeded)
                        {
                            _lastSnapshots.TryRemove(profile.ProfileId, out _);
                            ClearFallbackCache(profile.ProfileId);
                            _notice =
                                $"이미 등록된 계정입니다: {binding.ExistingProfile.DisplayName}";
                            TryRemoveQuotaSnapshot(profile.ProfileId);
                        }
                        else
                        {
                            var detail = removal.Detail ??
                                         "중복 프로필의 CODEX_HOME 정리가 보류되었습니다.";
                            _cleanupPendingDetails[profile.ProfileId] = detail;
                            _lastSnapshots[profile.ProfileId] = BuildFailureSnapshot(
                                profile,
                                previous,
                                account,
                                AccountFleetStatus.CleanupPending,
                                detail,
                                now);
                            _notice =
                                $"중복 프로필 정리 보류: {detail}";
                        }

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
                    ClearFallbackCache(profile.ProfileId);
                    // The profile is intentionally not rebound to a different
                    // identity. Do not display the old account's quota while
                    // the new authentication is being rejected, and remove
                    // its persistent projection so it cannot be hydrated on
                    // the next app start.
                    _lastSnapshots[profile.ProfileId] = new QuotaAccountSnapshot
                    {
                        Profile = profile,
                        Account = account,
                        Status = AccountFleetStatus.IdentityConflict,
                        StatusDetail =
                            "기존 프로필의 계정 identity가 변경되었습니다. 중복 방지를 위해 갱신하지 않았습니다.",
                        IsStale = true,
                        CapturedAt = now
                    };
                    TryRemoveQuotaSnapshot(profile.ProfileId);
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
        var successfulSnapshot = new QuotaAccountSnapshot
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
        _lastSnapshots[profile.ProfileId] = successfulSnapshot;
        TrySaveQuotaSnapshot(successfulSnapshot);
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
            Account = MergeAccountDisplay(baseline.Account, account),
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

    private static AccountSnapshot? MergeAccountDisplay(
        AccountSnapshot? previous,
        AccountSnapshot? current)
    {
        if (current is null)
        {
            return previous;
        }

        if (previous is null)
        {
            return current;
        }

        return current with
        {
            AccountId = current.AccountId ?? previous.AccountId,
            Email = current.Email ?? previous.Email,
            PlanType = current.PlanType ?? previous.PlanType,
            AccountType = current.AccountType ?? previous.AccountType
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
                Status = IsCleanupPending(profile.ProfileId)
                    ? AccountFleetStatus.CleanupPending
                    : profile.IsPending
                        ? AccountFleetStatus.PendingLogin
                        : AccountFleetStatus.Connecting,
                StatusDetail = IsCleanupPending(profile.ProfileId)
                    ? _cleanupPendingDetails.TryGetValue(
                          profile.ProfileId,
                          out var detail)
                        ? detail
                        : "CODEX_HOME 정리 보류 · 삭제 확인 필요"
                    : null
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
                if (IsCleanupPending(profile.ProfileId))
                {
                    snapshot = snapshot with
                    {
                        Status = AccountFleetStatus.CleanupPending,
                        StatusDetail = _cleanupPendingDetails.TryGetValue(
                                           profile.ProfileId,
                                           out var detail)
                            ? detail
                            : snapshot.StatusDetail ??
                              "CODEX_HOME 정리 보류 · 삭제 확인 필요",
                        IsStale = true
                    };
                }
                else if (useConnectingStatus && !snapshot.IsStale)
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
            Diagnostics = new AccountFleetDiagnostics
            {
                CodexCliAvailable = _codexCliAvailable,
                ExecutableResult = _executableResult,
                MaxConcurrentQueries = _maxConcurrentQueries,
                ProfilePollTimeout = _profilePollTimeout,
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

    private async Task<ResetCreditFallbackResult> GetFallbackCreditsAsync(
        CodexAccountProfile profile,
        AccountSnapshot? account,
        long? officialAvailableCount,
        CancellationToken cancellationToken)
    {
        var cacheKey = CreateFallbackCacheKey(profile, account);
        var now = _nowProvider();
        if (_resetCreditFallbackCache.TryGetValue(cacheKey, out var cached))
        {
            if (!IsFallbackCountCompatible(
                    cached.OfficialAvailableCount,
                    officialAvailableCount))
            {
                _resetCreditFallbackCache.TryRemove(cacheKey, out _);
            }
            else if (now >= cached.CapturedAt &&
                     now - cached.CapturedAt <= _resetCreditFallbackCacheTtl)
            {
                return cached.Result with
                {
                    Status = string.IsNullOrWhiteSpace(cached.Result.Status)
                        ? "fallback 캐시 사용"
                        : $"{cached.Result.Status} · 캐시 사용"
                };
            }
            else
            {
                _resetCreditFallbackCache.TryRemove(cacheKey, out _);
            }
        }

        IResetCreditSource? fallback = null;
        try
        {
            fallback = _resetCreditFallbackFactory!(profile);
            var credits = await fallback
                .GetResetCreditsAsync(cancellationToken)
                .ConfigureAwait(false);
            var result = new ResetCreditFallbackResult(
                credits,
                fallback.Status,
                (fallback as ChatGptResetCreditClient)?.LastError);
            if (credits is not null)
            {
                _resetCreditFallbackCache[cacheKey] = new FallbackCacheEntry(
                    now,
                    officialAvailableCount,
                    result);
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ResetCreditFallbackResult(
                Credits: null,
                Status: fallback?.Status,
                Error: DiagnosticSanitizer.Summarize(ex.Message));
        }
        finally
        {
            if (fallback is IAsyncDisposable disposable)
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static FallbackCacheKey CreateFallbackCacheKey(
        CodexAccountProfile profile,
        AccountSnapshot? account)
    {
        var identityKey = account is not null &&
                           AccountIdentity.TryCreateFingerprint(
                               account,
                               out var fingerprint) &&
                           !string.IsNullOrWhiteSpace(fingerprint)
            ? fingerprint!
            : profile.IdentityFingerprint ??
              $"profile:{profile.ProfileId:D}";
        return new FallbackCacheKey(profile.ProfileId, identityKey);
    }

    private void ClearFallbackCache(Guid profileId)
    {
        foreach (var key in _resetCreditFallbackCache.Keys)
        {
            if (key.ProfileId == profileId)
            {
                _resetCreditFallbackCache.TryRemove(key, out _);
            }
        }
    }

    private void InvalidateFallbackCacheForOfficialCount(
        Guid profileId,
        long? officialAvailableCount)
    {
        if (officialAvailableCount is not long currentCount)
        {
            return;
        }

        foreach (var pair in _resetCreditFallbackCache)
        {
            if (pair.Key.ProfileId == profileId &&
                (pair.Value.OfficialAvailableCount is not long cachedCount ||
                 cachedCount != currentCount))
            {
                _resetCreditFallbackCache.TryRemove(pair.Key, out _);
            }
        }
    }

    private static bool IsFallbackCountCompatible(
        long? cachedAvailableCount,
        long? officialAvailableCount) =>
        officialAvailableCount is not long currentCount ||
        cachedAvailableCount is long cachedCount &&
        cachedCount == currentCount;

    private static bool NeedsResetCreditFallback(ResetCreditCollection? official) =>
        official is null ||
        official.AvailableCount is > 0 && official.Credits is null;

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
            Credits = official.Credits ??
                      LimitFallbackCredits(
                          fallback.Credits,
                          official.AvailableCount)
        };
    }

    private static IReadOnlyList<ResetCreditSnapshot>? LimitFallbackCredits(
        IReadOnlyList<ResetCreditSnapshot>? credits,
        long? officialAvailableCount)
    {
        if (credits is null || officialAvailableCount is not long count)
        {
            return credits;
        }

        var take = count <= 0
            ? 0
            : count >= int.MaxValue
                ? int.MaxValue
                : (int)count;
        return credits.Take(take).ToArray();
    }

    private async Task<bool> StopInFlightPollAsync(
        Guid profileId,
        CancellationToken cancellationToken)
    {
        if (!_inFlightPolls.TryGetValue(profileId, out var control))
        {
            return true;
        }

        control.RequestRemoval();
        if (!await StopProductionPollAsync(profileId).ConfigureAwait(false))
        {
            return false;
        }

        try
        {
            await control.Completion.Task
                .WaitAsync(_profilePollShutdownTimeout, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private async Task<bool> StopProductionPollAsync(Guid profileId)
    {
        if (_quotaReader is not IAccountQuotaReaderHardStop hardStop)
        {
            return true;
        }

        try
        {
            return await hardStop.StopAsync(
                    profileId,
                    _profilePollShutdownTimeout,
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _lastError = DiagnosticSanitizer.Summarize(exception.Message);
            return false;
        }
    }

    private void ReleaseQueryPermit()
    {
        Interlocked.Decrement(ref _activeQueries);
        try
        {
            _queryConcurrency.Release();
        }
        catch (ObjectDisposedException)
        {
            // A production resource that did not finish cleanup keeps the
            // coordinator gate alive; this is only defensive for shutdown.
        }
    }

    private void StopLoginProcess(Guid profileId)
    {
        Process? process = null;
        lock (_loginGate)
        {
            if (_loginProcesses.Remove(profileId, out process))
            {
                process.Exited -= LoginProcessExited;
            }
        }

        if (process is null)
        {
            return;
        }

        StopLoginProcess(process);
        process.Dispose();
    }

    private void MarkCleanupPending(
        CodexAccountProfile profile,
        string detail,
        DateTimeOffset now)
    {
        _cleanupPendingDetails[profile.ProfileId] = detail;
        var previous = GetOrCreateSnapshot(profile);
        _lastSnapshots[profile.ProfileId] = BuildFailureSnapshot(
            profile,
            previous,
            account: null,
            AccountFleetStatus.CleanupPending,
            detail,
            now);
        Publish(BuildSnapshot(_registry.Profiles, now));
    }

    private bool IsCleanupPending(Guid profileId) =>
        _cleanupPendingDetails.ContainsKey(profileId) ||
        _registry.IsRemovalPending(profileId);

    private async Task FinalizeDetachedPollAsync(
        Guid profileId,
        ProfilePollControl control,
        Task<PollOutcome> pollTask,
        bool holdPermitUntilCleanup)
    {
        try
        {
            await pollTask.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The visible timeout/cancellation outcome was already published.
            // This await only observes late transport cleanup and prevents an
            // unobserved exception from escaping the bounded poll.
        }
        if (holdPermitUntilCleanup &&
            !await StopProductionPollAsync(profileId).ConfigureAwait(false))
        {
            _lastError =
                "Codex App Server 정리가 완료되지 않아 동시성 슬롯을 유지합니다.";
            return;
        }

        if (holdPermitUntilCleanup)
        {
            ReleaseQueryPermit();
        }

        CompletePollControl(profileId, control);
    }

    private void CompletePollControl(
        Guid profileId,
        ProfilePollControl control)
    {
        _inFlightPolls.TryRemove(
            new KeyValuePair<Guid, ProfilePollControl>(
                profileId,
                control));
        control.Complete();
        control.Dispose();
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
        var inFlightPolls = _inFlightPolls.ToArray();
        foreach (var pair in inFlightPolls)
        {
            pair.Value.RequestRemoval();
        }

        if (_quotaReader is IAccountQuotaReaderHardStop)
        {
            await Task.WhenAll(
                    inFlightPolls.Select(pair =>
                        StopProductionPollAsync(pair.Key)))
                .ConfigureAwait(false);
        }

        try
        {
            await Task.WhenAll(
                    inFlightPolls.Select(pair => pair.Value.Completion.Task))
                .WaitAsync(_profilePollShutdownTimeout)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // A non-cooperative third-party reader cannot be awaited forever
            // during app shutdown. The normal App Server reader observes
            // cancellation and disposes its process/transport here.
        }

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

        if (_inFlightPolls.IsEmpty)
        {
            _queryConcurrency.Dispose();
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
        string? FallbackError,
        bool TimedOut = false,
        bool Cancelled = false);

    private sealed record ResetCreditFallbackResult(
        ResetCreditCollection? Credits,
        string? Status,
        string? Error);

    private readonly record struct FallbackCacheKey(
        Guid ProfileId,
        string IdentityKey);

    private sealed record FallbackCacheEntry(
        DateTimeOffset CapturedAt,
        long? OfficialAvailableCount,
        ResetCreditFallbackResult Result);

    private sealed class ProfilePollControl : IDisposable
    {
        private readonly CancellationTokenSource _removalCancellation = new();
        private readonly CancellationTokenSource _linkedCancellation;
        private int _removalRequested;
        private int _disposed;

        public ProfilePollControl(CancellationToken lifetimeToken)
        {
            _linkedCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(
                    lifetimeToken,
                    _removalCancellation.Token);
        }

        public CancellationToken Token => _linkedCancellation.Token;

        public TaskCompletionSource<bool> Completion { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public bool RemovalRequested =>
            Volatile.Read(ref _removalRequested) != 0;

        public void RequestRemoval()
        {
            Volatile.Write(ref _removalRequested, 1);
            try
            {
                _removalCancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void CancelForTimeout()
        {
            try
            {
                _linkedCancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Complete() => Completion.TrySetResult(true);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _linkedCancellation.Dispose();
            _removalCancellation.Dispose();
        }
    }
}
