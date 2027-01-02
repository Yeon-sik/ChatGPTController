using System.Security.Cryptography;
using System.Text.Json.Serialization;
using ExperimentController.Adapters;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.AccountFleet.Services;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;

namespace ExperimentController;

/// <summary>Read-only projection of official App Server quota responses. Never serialize the source profiles.</summary>
internal sealed class IOSFleet
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record RefreshInput(string? Id = null);

    private sealed record Profile(string Id, string Name, string? RequiredPlan, CodexAccountProfile Local);
    private sealed record Window(double? Used, double? Remaining, DateTimeOffset? ResetAt, string Timing);
    private sealed record Credits(int? Available, DateTimeOffset[] Expiries);
    private sealed record Sample(string? Plan, DateTimeOffset? LastSuccessAt, QuotaWindowSnapshot? FiveHour,
        QuotaWindowSnapshot? Weekly, Credits? Credits, bool Failed = false)
    {
        public long AttemptedAt { get; init; }
        public static Sample Empty { get; } = new(null, null, null, null, null);
    }

    private readonly Store store;
    private readonly Settings settings;
    private readonly object gate = new();
    private readonly Dictionary<string, Sample> cache = [];
    private List<Profile> profiles;
    private DateTimeOffset capturedAt = DateTimeOffset.UtcNow;
    private long? lastRefresh;
    private CancellationTokenSource? active;
    private bool cleanupFailed;

    public IOSFleet(Settings settings, Store store)
    {
        this.settings = settings;
        this.store = store;
        profiles = Discover();
    }

    private List<Profile> Discover()
    {
        var result = new List<Profile>();
        if (store.TestMode || settings.IOSReadKey is null) return result;
        var homes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ceo = QuotaPath.Local(Environment.GetEnvironmentVariable("EXP_CEO_CODEX_HOME")?.Trim());
        var gpt = QuotaPath.Local(Environment.GetEnvironmentVariable("EXP_GPT_CODEX_HOME")?.Trim());
        if (!string.Equals(ceo, gpt, StringComparison.OrdinalIgnoreCase))
        {
            AddRole("ceo", "CEO", "pro", ceo);
            AddRole("gpt", "GPT", "plus", gpt);
        }
        if (!settings.IncludeIOSFleet) return result;
        try
        {
            var root = AccountRegistry.GetDefaultRootPath();
            if (!File.Exists(Path.Combine(root, "registry.json"))) return result;
            var registry = new AccountRegistry(root);
            foreach (var profile in registry.Profiles)
            {
                if (profile.IsPending || registry.IsRemovalPending(profile.ProfileId) ||
                    QuotaPath.Local(profile.CodexHomePath) is not string home || !homes.Add(home)) continue;
                var alias = Convert.ToHexString(SHA256.HashData(profile.ProfileId.ToByteArray()))[..12].ToLowerInvariant();
                result.Add(new Profile("fleet-" + alias, "Fleet · " + alias[..6], null, profile));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A missing/unreadable desktop registry must not become a remote diagnostic or be repaired.
        }
        return result;

        void AddRole(string id, string name, string plan, string? home)
        {
            if (home is not null && homes.Add(home))
                result.Add(new Profile(id, name, plan,
                    new CodexAccountProfile { ProfileId = Guid.NewGuid(), CodexHomePath = home }));
        }
    }

    public IResult Snapshot()
    {
        lock (gate)
        {
            var now = DateTimeOffset.UtcNow;
            var accounts = profiles.Select(profile =>
            {
                var sample = cache.GetValueOrDefault(profile.Id, Sample.Empty);
                var stale = sample.Failed || sample.LastSuccessAt is not { } last ||
                    now < last || now - last >= TimeSpan.FromMinutes(5) ||
                    sample.FiveHour?.ResetsAt <= now || sample.Weekly?.ResetsAt <= now ||
                    sample.Credits?.Expiries.Any(at => at > last && at <= now) == true;
                return new
                {
                    profile.Id, profile.Name, sample.Plan,
                    status = sample.Failed ? "ERROR" : sample.LastSuccessAt is null ? "UNKNOWN" : "CONNECTED",
                    stale, sample.LastSuccessAt, fiveHour = View(sample.FiveHour), weekly = View(sample.Weekly),
                    sample.Credits
                };
            }).ToArray();
            return Results.Ok(new { capturedAt, accounts });
        }
    }

    private static Window? View(QuotaWindowSnapshot? window)
    {
        if (window is null) return null;
        var timing = window.ResetTimingState switch
        {
            QuotaResetTimingState.Exact when window.ResetsAt is not null => "EXACT",
            QuotaResetTimingState.NotStartedUnknown => "NOT_STARTED",
            _ => "UNKNOWN"
        };
        return new Window(window.UsedPercent, window.RemainingPercent, window.ResetsAt?.ToUniversalTime(), timing);
    }

    public void Cancel()
    {
        lock (gate) active?.Cancel();
    }

    public async Task<IResult> RefreshAsync(RefreshInput input, CancellationToken request, CancellationToken stopping)
    {
        if (store.TestMode || settings.IOSReadKey is null) return Results.NotFound();
        using var batch = CancellationTokenSource.CreateLinkedTokenSource(request, stopping);
        List<Profile> targets;
        lock (gate)
        {
            if (cleanupFailed || store.Stopped || stopping.IsCancellationRequested) return Results.Conflict();
            if (active is not null || (lastRefresh is long previous && Environment.TickCount64 - previous < 15000))
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            lastRefresh = Environment.TickCount64;
            profiles = Discover();
            var aliases = profiles.Select(p => p.Id).ToHashSet();
            foreach (var id in cache.Keys.Where(id => !aliases.Contains(id)).ToArray()) cache.Remove(id);
            // A slow or broken profile must not starve later accounts when the batch times out.
            targets = profiles.Where(p => input.Id is null || p.Id == input.Id)
                .OrderBy(p => cache.GetValueOrDefault(p.Id)?.AttemptedAt).ToList();
            if (input.Id is not null && targets.Count == 0) return Results.NotFound();
            active = batch;
        }
        try
        {
            batch.CancelAfter(TimeSpan.FromSeconds(30));
            foreach (var profile in targets)
            {
                if (batch.IsCancellationRequested || store.Stopped || cleanupFailed) break;
                var prior = cache.GetValueOrDefault(profile.Id, Sample.Empty);
                var sample = await ReadAsync(profile, prior, batch.Token);
                lock (gate)
                {
                    if (store.Stopped || stopping.IsCancellationRequested || request.IsCancellationRequested) break;
                    cache[profile.Id] = sample with { AttemptedAt = Environment.TickCount64 };
                    capturedAt = DateTimeOffset.UtcNow;
                }
            }
            request.ThrowIfCancellationRequested();
            return store.Stopped || cleanupFailed || stopping.IsCancellationRequested ? Results.Conflict() : Snapshot();
        }
        finally
        {
            lock (gate) active = null;
        }
    }

    private async Task<Sample> ReadAsync(Profile profile, Sample prior, CancellationToken batch)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(batch);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        AccountQuotaAppServerClient? reader = null;
        try
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (!Directory.Exists(profile.Local.CodexHomePath) ||
                !CodexCliLocator.TryLocate(out var command, out _) || command is null)
                return prior with { Failed = true };
            reader = AccountQuotaAppServerClient.CreateDefault(command);
            var result = await reader.ReadAsync(profile.Local, timeout.Token).WaitAsync(timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            if (result.AuthenticationFailure || result.RateLimits is null ||
                result.Account is not { Authenticated: true } account ||
                !string.Equals(account.AccountType, "chatgpt", StringComparison.OrdinalIgnoreCase))
                return prior with { Failed = true };
            if ((profile.RequiredPlan is string plan && !string.Equals(plan, account.PlanType, StringComparison.OrdinalIgnoreCase)) ||
                (profile.Local.IdentityFingerprint is string expected &&
                 (!AccountIdentity.TryCreateFingerprint(account, out var verified) || verified != expected)))
                return Sample.Empty with { Failed = true };
            return Project(result.RateLimits, account.PlanType, prior);
        }
        catch (Exception)
        {
            // Force termination if normal cancellation did not finish the stdio transport.
            if (reader is not null && !await reader.StopAsync(profile.Local.ProfileId, TimeSpan.FromSeconds(3)))
                lock (gate) cleanupFailed = true;
            return prior with { Failed = true };
        }
    }

    private static Sample Project(RateLimitCollection limits, string? plan, Sample previous)
    {
        var safePlan = plan?.ToLowerInvariant() switch
        {
            "pro" => "Pro", "plus" => "Plus", "free" => "Free", "go" => "Go",
            "business" => "Business", "team" => "Team", "enterprise" => "Enterprise", "edu" => "Edu",
            _ => null
        };
        Credits? credits = null;
        if (limits.ResetCredits is { } official)
        {
            int? count = official.AvailableCount is long n and >= 0 and <= int.MaxValue ? (int)n : null;
            var expiries = (official.Credits ?? []).Where(c => c.Status is null ||
                    string.Equals(c.Status, "available", StringComparison.OrdinalIgnoreCase))
                .Select(c => c.ExpiresAtLocal).OfType<DateTimeOffset>().Select(at => at.ToUniversalTime()).Order().ToArray();
            if (count is not null || expiries.Length > 0) credits = new Credits(count, expiries);
        }
        return new Sample(safePlan, DateTimeOffset.UtcNow,
            Find(QuotaWindowKind.FiveHour, previous.FiveHour), Find(QuotaWindowKind.Weekly, previous.Weekly), credits);

        QuotaWindowSnapshot? Find(QuotaWindowKind kind, QuotaWindowSnapshot? prior)
        {
            var window = QuotaWindowMapper.Find(limits, kind, prior);
            if (window is null || window.SourceLimitId is { Length: > 0 } id &&
                !id.Equals("codex", StringComparison.OrdinalIgnoreCase)) return null;
            if (window.UsedPercent is double value && (!double.IsFinite(value) || value is < 0 or > 100)) return null;
            if (window.RemainingPercent is double remaining && !double.IsFinite(remaining)) return null;
            return window;
        }
    }
}
