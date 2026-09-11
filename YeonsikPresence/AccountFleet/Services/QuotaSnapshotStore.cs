using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.AccountFleet.Services;

/// <summary>
/// Persists the last known non-secret quota projection for each registered
/// profile. Codex credentials remain exclusively under the profile's
/// CODEX_HOME and are never represented by this store.
/// </summary>
public sealed class QuotaSnapshotStore
{
    private const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _gate = new();
    private readonly Dictionary<Guid, QuotaSnapshotCacheEntry> _entries;

    public QuotaSnapshotStore(string rootPath)
    {
        RootPath = Path.GetFullPath(rootPath);
        FilePath = Path.Combine(RootPath, "quota-snapshots.json");
        _entries = LoadUnsafe();
    }

    public string RootPath { get; }

    public string FilePath { get; }

    public IReadOnlyList<QuotaSnapshotCacheEntry> Load()
    {
        lock (_gate)
        {
            return _entries.Values
                .OrderBy(entry => entry.ProfileId)
                .ToArray();
        }
    }

    public bool TrySave(QuotaAccountSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var entry = QuotaSnapshotCacheEntry.FromSnapshot(snapshot);
        if (entry is null)
        {
            return false;
        }

        lock (_gate)
        {
            _entries[entry.ProfileId] = entry;
            return TryPersistUnsafe();
        }
    }

    public bool TryRemove(Guid profileId)
    {
        lock (_gate)
        {
            if (!_entries.Remove(profileId))
            {
                return true;
            }

            return TryPersistUnsafe();
        }
    }

    private Dictionary<Guid, QuotaSnapshotCacheEntry> LoadUnsafe()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return [];
            }

            var json = File.ReadAllText(FilePath);
            var payload = JsonSerializer.Deserialize<QuotaSnapshotCacheFile>(
                json,
                JsonOptions);
            if (payload is null || payload.Version != CurrentVersion)
            {
                return [];
            }

            var entries = payload.Entries ??
                          Array.Empty<QuotaSnapshotCacheEntry>();
            return entries
                .Where(entry => entry is not null && IsUsableEntry(entry))
                .GroupBy(entry => entry.ProfileId)
                .ToDictionary(
                    group => group.Key,
                    group => group.Last());
        }
        catch (Exception ex) when (IsCacheReadFailure(ex))
        {
            // A stale or corrupt cache must never prevent the Account Fleet
            // from starting. The next successful poll can replace it.
            return [];
        }
    }

    private bool TryPersistUnsafe()
    {
        var temporaryPath = $"{FilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(RootPath);
            var payload = new QuotaSnapshotCacheFile
            {
                Version = CurrentVersion,
                Entries = _entries.Values
                    .OrderBy(entry => entry.ProfileId)
                    .ToArray()
            };
            var json = JsonSerializer.Serialize(payload, JsonOptions);
            File.WriteAllText(
                temporaryPath,
                json,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            if (File.Exists(FilePath))
            {
                try
                {
                    File.Replace(temporaryPath, FilePath, destinationBackupFileName: null);
                }
                catch (PlatformNotSupportedException)
                {
                    File.Move(temporaryPath, FilePath, overwrite: true);
                }
            }
            else
            {
                File.Move(temporaryPath, FilePath);
            }

            return true;
        }
        catch (Exception ex) when (IsCacheWriteFailure(ex))
        {
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static bool IsUsableEntry(QuotaSnapshotCacheEntry entry) =>
        entry.ProfileId != Guid.Empty &&
        !string.IsNullOrWhiteSpace(entry.IdentityFingerprint) &&
        entry.LastSuccessfulQueryAt is not null;

    private static bool IsCacheReadFailure(Exception exception) =>
        exception is IOException or
        UnauthorizedAccessException or
        JsonException or
        NotSupportedException or
        DecoderFallbackException;

    private static bool IsCacheWriteFailure(Exception exception) =>
        exception is IOException or
        UnauthorizedAccessException or
        JsonException or
        NotSupportedException;
}

public sealed record QuotaSnapshotCacheFile
{
    public int Version { get; init; }

    public IReadOnlyList<QuotaSnapshotCacheEntry> Entries { get; init; } =
        Array.Empty<QuotaSnapshotCacheEntry>();
}

/// <summary>
/// Non-secret persisted projection of one successful Account Fleet read.
/// The identity fingerprint prevents a cache for a previous account from
/// being reused after a profile's authentication identity changes.
/// </summary>
public sealed record QuotaSnapshotCacheEntry
{
    public Guid ProfileId { get; init; }
    public string? IdentityFingerprint { get; init; }
    public string? AccountId { get; init; }
    public string? Email { get; init; }
    public string? PlanType { get; init; }
    public string? AccountType { get; init; }
    public QuotaWindowSnapshot? FiveHour { get; init; }
    public QuotaWindowSnapshot? Weekly { get; init; }
    public ResetCreditCollection? ResetCredits { get; init; }
    public DateTimeOffset? LastSuccessfulQueryAt { get; init; }

    public static QuotaSnapshotCacheEntry? FromSnapshot(
        QuotaAccountSnapshot snapshot)
    {
        if (snapshot.Profile.ProfileId == Guid.Empty ||
            string.IsNullOrWhiteSpace(snapshot.Profile.IdentityFingerprint) ||
            snapshot.LastSuccessfulQueryAt is null)
        {
            return null;
        }

        var account = snapshot.Account;
        return new QuotaSnapshotCacheEntry
        {
            ProfileId = snapshot.Profile.ProfileId,
            IdentityFingerprint = snapshot.Profile.IdentityFingerprint,
            AccountId = account?.AccountId ?? snapshot.Profile.AccountId,
            Email = account?.Email ?? snapshot.Profile.Email,
            PlanType = account?.PlanType ?? snapshot.Profile.PlanType,
            AccountType = account?.AccountType ?? snapshot.Profile.AccountType,
            FiveHour = snapshot.FiveHour,
            Weekly = snapshot.Weekly,
            ResetCredits = snapshot.ResetCredits,
            LastSuccessfulQueryAt = snapshot.LastSuccessfulQueryAt
        };
    }

    public QuotaAccountSnapshot ToStaleSnapshot(
        CodexAccountProfile profile,
        DateTimeOffset capturedAt) =>
        new()
        {
            Profile = profile,
            Account = new AccountSnapshot
            {
                AccountId = AccountId,
                Email = Email,
                PlanType = PlanType,
                AccountType = AccountType
            },
            FiveHour = FiveHour,
            Weekly = Weekly,
            ResetCredits = ResetCredits,
            ResetCreditSource = ResetCreditDataSource.Unavailable,
            Status = AccountFleetStatus.Connected,
            LastSuccessfulQueryAt = LastSuccessfulQueryAt,
            IsStale = true,
            CapturedAt = capturedAt
        };
}
