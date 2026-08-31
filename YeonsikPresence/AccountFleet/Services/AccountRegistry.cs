using System.Text.Json;
using System.Text.Json.Serialization;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;

namespace YeonsikPresence.AccountFleet.Services;

/// <summary>
/// Owns the durable list of account profiles. It deliberately persists only
/// profile metadata and never parses or stores access/refresh tokens.
/// </summary>
public sealed class AccountRegistry
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _gate = new();
    private readonly List<CodexAccountProfile> _profiles = [];
    private readonly HashSet<Guid> _pendingRemovalProfileIds = [];
    private readonly Func<string, bool> _deleteDirectory;

    public AccountRegistry(
        string rootPath,
        Func<string, bool>? deleteDirectory = null)
    {
        RootPath = Path.GetFullPath(rootPath);
        _deleteDirectory = deleteDirectory ?? DeleteDirectory;
        Directory.CreateDirectory(RootPath);
        Load();
    }

    public string RootPath { get; }

    public string RegistryPath => Path.Combine(RootPath, "registry.json");

    public static AccountRegistry CreateDefault() =>
        new(GetDefaultRootPath());

    public static string GetDefaultRootPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "YeonsikPresence",
            "codex-accounts");

    public IReadOnlyList<CodexAccountProfile> Profiles
    {
        get
        {
            lock (_gate)
            {
                return OrderProfiles(_profiles).ToArray();
            }
        }
    }

    public bool DefaultCodexHomeAvailable
    {
        get
        {
            var home = GetDefaultCodexHomePath();
            return home is not null &&
                   File.Exists(Path.Combine(home, "auth.json"));
        }
    }

    public bool IsRemovalPending(Guid profileId)
    {
        lock (_gate)
        {
            return _pendingRemovalProfileIds.Contains(profileId);
        }
    }

    public bool TryMarkRemovalPending(Guid profileId)
    {
        lock (_gate)
        {
            if (!_profiles.Any(profile => profile.ProfileId == profileId))
            {
                return false;
            }

            if (_pendingRemovalProfileIds.Contains(profileId))
            {
                return true;
            }

            _pendingRemovalProfileIds.Add(profileId);
            try
            {
                SaveUnsafe();
                return true;
            }
            catch (Exception ex) when (IsRegistryStorageFailure(ex))
            {
                _pendingRemovalProfileIds.Remove(profileId);
                return false;
            }
        }
    }

    public CodexAccountProfile CreatePendingProfile(
        DateTimeOffset? createdAt = null)
    {
        lock (_gate)
        {
            var profileId = Guid.NewGuid();
            var profileHome = Path.Combine(RootPath, profileId.ToString("D"));
            Directory.CreateDirectory(profileHome);

            var profile = new CodexAccountProfile
            {
                ProfileId = profileId,
                DisplayName = $"계정 {_profiles.Count + 1}",
                SortOrder = _profiles.Count,
                CodexHomePath = profileHome,
                CreatedAt = createdAt ?? DateTimeOffset.Now
            };

            try
            {
                _profiles.Add(profile);
                NormalizeOrderUnsafe();
                SaveUnsafe();
                return profile;
            }
            catch
            {
                _profiles.RemoveAll(item => item.ProfileId == profileId);
                TryDeleteOwnedHome(profile);
                throw;
            }
        }
    }

    public CodexAccountProfile ImportDefaultProfile(
        DateTimeOffset? createdAt = null)
    {
        var defaultHome = GetDefaultCodexHomePath();
        if (defaultHome is null)
        {
            throw new FileNotFoundException("기본 Codex CODEX_HOME을 찾지 못했습니다.");
        }

        var sourceAuthPath = Path.Combine(defaultHome, "auth.json");
        if (!File.Exists(sourceAuthPath))
        {
            throw new FileNotFoundException("기본 Codex auth.json을 찾지 못했습니다.");
        }

        var profile = CreatePendingProfile(createdAt);
        try
        {
            File.Copy(
                sourceAuthPath,
                Path.Combine(profile.CodexHomePath, "auth.json"),
                overwrite: false);
            return profile;
        }
        catch
        {
            RemoveProfile(profile.ProfileId, deleteHome: true);
            throw;
        }
    }

    public AccountBindingResult BindAuthenticatedAccount(
        Guid profileId,
        AccountSnapshot account,
        DateTimeOffset? validatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(account);

        if (!AccountIdentity.TryCreateFingerprint(account, out var fingerprint) ||
            string.IsNullOrWhiteSpace(fingerprint))
        {
            return new AccountBindingResult
            {
                Status = AccountBindingStatus.NoStableIdentity
            };
        }

        lock (_gate)
        {
            var index = _profiles.FindIndex(
                profile => profile.ProfileId == profileId);
            if (index < 0)
            {
                return new AccountBindingResult
                {
                    Status = AccountBindingStatus.NotFound
                };
            }

            var profile = _profiles[index];
            var duplicate = _profiles.FirstOrDefault(candidate =>
                candidate.ProfileId != profileId &&
                IsSameIdentity(candidate, account, fingerprint));
            if (duplicate is not null)
            {
                return new AccountBindingResult
                {
                    Status = AccountBindingStatus.Duplicate,
                    Profile = profile,
                    ExistingProfile = duplicate
                };
            }

            if (!profile.IsPending &&
                !IsSameIdentity(profile, account, fingerprint))
            {
                return new AccountBindingResult
                {
                    Status = AccountBindingStatus.IdentityChanged,
                    Profile = profile
                };
            }

            var updated = profile with
            {
                AccountId = string.IsNullOrWhiteSpace(account.AccountId)
                    ? profile.AccountId
                    : account.AccountId.Trim(),
                IdentityFingerprint = fingerprint,
                Email = account.Email ?? profile.Email,
                PlanType = account.PlanType ?? profile.PlanType,
                AccountType = account.AccountType ?? profile.AccountType,
                LastValidatedAt = validatedAt ?? DateTimeOffset.Now
            };
            _profiles[index] = updated;
            SaveUnsafe();
            return new AccountBindingResult
            {
                Status = AccountBindingStatus.Bound,
                Profile = updated
            };
        }
    }

    public bool TryRenameProfile(Guid profileId, string displayName)
    {
        var normalizedName = displayName.Trim();
        if (normalizedName.Length is < 1 or > 80)
        {
            return false;
        }

        lock (_gate)
        {
            var index = _profiles.FindIndex(
                profile => profile.ProfileId == profileId);
            if (index < 0)
            {
                return false;
            }

            _profiles[index] = _profiles[index] with
            {
                DisplayName = normalizedName
            };
            SaveUnsafe();
            return true;
        }
    }

    public bool TryMoveProfile(Guid profileId, int offset)
    {
        if (offset is not (-1 or 1))
        {
            return false;
        }

        lock (_gate)
        {
            var ordered = OrderProfiles(_profiles).ToList();
            var index = ordered.FindIndex(
                profile => profile.ProfileId == profileId);
            var targetIndex = index + offset;
            if (index < 0 || targetIndex < 0 || targetIndex >= ordered.Count)
            {
                return false;
            }

            (ordered[index], ordered[targetIndex]) =
                (ordered[targetIndex], ordered[index]);
            _profiles.Clear();
            _profiles.AddRange(ordered.Select((profile, order) =>
                profile with { SortOrder = order }));
            SaveUnsafe();
            return true;
        }
    }

    public bool RemoveProfile(Guid profileId, bool deleteHome) =>
        RemoveProfileWithCleanup(profileId, deleteHome).Succeeded;

    public AccountRemovalResult RemoveProfileWithCleanup(
        Guid profileId,
        bool deleteHome)
    {
        lock (_gate)
        {
            var index = _profiles.FindIndex(
                profile => profile.ProfileId == profileId);
            if (index < 0)
            {
                return new AccountRemovalResult
                {
                    Status = AccountRemovalStatus.NotFound
                };
            }

            var removed = _profiles[index];
            if (!deleteHome)
            {
                _profiles.RemoveAt(index);
                NormalizeOrderUnsafe();
                try
                {
                    SaveUnsafe();
                    return new AccountRemovalResult
                    {
                        Status = AccountRemovalStatus.Removed,
                        Profile = removed
                    };
                }
                catch
                {
                    _profiles.Insert(index, removed);
                    NormalizeOrderUnsafe();
                    throw;
                }
            }

            // Persist the removal intent before touching the owned home. If
            // the final registry commit fails after deletion, the durable
            // pending marker keeps the state recoverable instead of making a
            // deleted credential home look like an ordinary registered one.
            if (!_pendingRemovalProfileIds.Contains(profileId))
            {
                _pendingRemovalProfileIds.Add(profileId);
                try
                {
                    SaveUnsafe();
                }
                catch (Exception ex) when (IsRegistryStorageFailure(ex))
                {
                    _pendingRemovalProfileIds.Remove(profileId);
                    return new AccountRemovalResult
                    {
                        Status = AccountRemovalStatus.RegistryUpdateFailed,
                        Profile = removed,
                        Detail =
                            "계정 제거 의도를 Registry에 기록하지 못했습니다.",
                        HomeDeletionConfirmed = false
                    };
                }
            }

            var homeCleanup = TryDeleteOwnedHome(removed);
            if (!homeCleanup.Succeeded)
            {
                return new AccountRemovalResult
                {
                    Status = AccountRemovalStatus.CleanupPending,
                    Profile = removed,
                    Detail = homeCleanup.Detail,
                    HomeDeletionConfirmed = false
                };
            }

            _profiles.RemoveAt(index);
            NormalizeOrderUnsafe();
            _pendingRemovalProfileIds.Remove(profileId);
            try
            {
                SaveUnsafe();
                return new AccountRemovalResult
                {
                    Status = AccountRemovalStatus.Removed,
                    Profile = removed,
                    HomeDeletionConfirmed = true
                };
            }
            catch (Exception ex) when (IsRegistryStorageFailure(ex))
            {
                // The pending marker was durably written before deletion. Put
                // the profile back in memory and retain that marker so a
                // later retry can reconcile the already-cleaned home.
                _profiles.Insert(index, removed);
                NormalizeOrderUnsafe();
                _pendingRemovalProfileIds.Add(profileId);
                return new AccountRemovalResult
                {
                    Status = AccountRemovalStatus.CleanupPending,
                    Profile = removed,
                    Detail =
                        "CODEX_HOME은 삭제됐지만 Registry 최종 반영이 보류되었습니다.",
                    HomeDeletionConfirmed = true
                };
            }
        }
    }

    public CodexAccountProfile? Find(Guid profileId)
    {
        lock (_gate)
        {
            return _profiles.FirstOrDefault(
                profile => profile.ProfileId == profileId);
        }
    }

    public static string? GetDefaultCodexHomePath()
    {
        var configuredHome = Environment.GetEnvironmentVariable("CODEX_HOME");
        var home = string.IsNullOrWhiteSpace(configuredHome)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".codex")
            : Environment.ExpandEnvironmentVariables(configuredHome);
        try
        {
            return Path.GetFullPath(home);
        }
        catch (Exception ex) when (
            ex is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private void Load()
    {
        if (!File.Exists(RegistryPath))
        {
            return;
        }

        AccountRegistryDocument? document;
        try
        {
            var json = File.ReadAllText(RegistryPath);
            document = JsonSerializer.Deserialize<AccountRegistryDocument>(
                json,
                JsonOptions);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Do not guess or repair an unreadable registry. The UI can still
            // start, but this instance exposes an empty fleet rather than
            // inventing account identity or path data.
            return;
        }

        if (document?.Profiles is null)
        {
            return;
        }

        foreach (var profile in document.Profiles)
        {
            if (profile.ProfileId == Guid.Empty ||
                string.IsNullOrWhiteSpace(profile.CodexHomePath) ||
                !IsOwnedHome(profile))
            {
                continue;
            }

            _profiles.Add(profile with
            {
                DisplayName = string.IsNullOrWhiteSpace(profile.DisplayName)
                    ? $"계정 {_profiles.Count + 1}"
                    : profile.DisplayName.Trim()
            });
        }

        foreach (var profileId in document.PendingRemovalProfileIds ?? [])
        {
            if (profileId != Guid.Empty &&
                _profiles.Any(profile => profile.ProfileId == profileId))
            {
                _pendingRemovalProfileIds.Add(profileId);
            }
        }

        lock (_gate)
        {
            NormalizeOrderUnsafe();
        }
    }

    private void SaveUnsafe()
    {
        Directory.CreateDirectory(RootPath);
        var document = new AccountRegistryDocument
        {
            Version = 1,
            Profiles = OrderProfiles(_profiles).ToArray(),
            PendingRemovalProfileIds = _pendingRemovalProfileIds
                .OrderBy(profileId => profileId)
                .ToArray()
        };
        var temporaryPath = RegistryPath + ".tmp";
        var json = JsonSerializer.Serialize(document, JsonOptions);
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, RegistryPath, overwrite: true);
    }

    private void NormalizeOrderUnsafe()
    {
        var ordered = OrderProfiles(_profiles)
            .Select((profile, order) => profile with { SortOrder = order })
            .ToArray();
        _profiles.Clear();
        _profiles.AddRange(ordered);
    }

    private IEnumerable<CodexAccountProfile> OrderProfiles(
        IEnumerable<CodexAccountProfile> profiles) =>
        profiles
            .OrderBy(profile => profile.SortOrder)
            .ThenBy(profile => profile.CreatedAt)
            .ThenBy(profile => profile.ProfileId);

    private static bool IsSameIdentity(
        CodexAccountProfile profile,
        AccountSnapshot account,
        string fingerprint)
    {
        var accountId = NormalizeIdentityPart(account.AccountId);
        var profileAccountId = NormalizeIdentityPart(profile.AccountId);
        if (accountId is not null && profileAccountId is not null)
        {
            // Once both sides have a server account ID, a changed ID is an
            // identity change even if an email happens to remain the same.
            return string.Equals(
                accountId,
                profileAccountId,
                StringComparison.Ordinal);
        }

        var email = NormalizeIdentityPart(account.Email);
        var profileEmail = NormalizeIdentityPart(profile.Email);
        if (email is not null && profileEmail is not null &&
            string.Equals(email, profileEmail, StringComparison.Ordinal))
        {
            // This also upgrades a legacy/email-only profile when a later
            // account/read response begins supplying its stable account ID.
            return true;
        }

        return string.Equals(
            profile.IdentityFingerprint,
            fingerprint,
            StringComparison.Ordinal);
    }

    private static string? NormalizeIdentityPart(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim().ToUpperInvariant();

    private bool IsOwnedHome(CodexAccountProfile profile)
    {
        var expected = Path.Combine(
            RootPath,
            profile.ProfileId.ToString("D"));
        try
        {
            return string.Equals(
                Path.GetFullPath(profile.CodexHomePath),
                Path.GetFullPath(expected),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (
            ex is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private HomeCleanupResult TryDeleteOwnedHome(CodexAccountProfile profile)
    {
        if (!IsOwnedHome(profile))
        {
            return new HomeCleanupResult(
                false,
                "전용 CODEX_HOME 소유권 검증에 실패해 삭제를 중단했습니다.");
        }

        var authPath = Path.Combine(profile.CodexHomePath, "auth.json");
        if (!Directory.Exists(profile.CodexHomePath) &&
            !File.Exists(profile.CodexHomePath) &&
            !File.Exists(authPath))
        {
            return new HomeCleanupResult(true, null);
        }

        try
        {
            if (Directory.Exists(profile.CodexHomePath))
            {
                if (!_deleteDirectory(profile.CodexHomePath))
                {
                    return new HomeCleanupResult(
                        false,
                        "전용 CODEX_HOME 삭제가 완료되지 않았습니다.");
                }
            }
            else if (File.Exists(profile.CodexHomePath))
            {
                return new HomeCleanupResult(
                    false,
                    "전용 CODEX_HOME 경로가 디렉터리가 아니어서 삭제를 중단했습니다.");
            }

            var deleted = !Directory.Exists(profile.CodexHomePath) &&
                          !File.Exists(profile.CodexHomePath) &&
                          !File.Exists(authPath);
            return deleted
                ? new HomeCleanupResult(true, null)
                : new HomeCleanupResult(
                    false,
                    "전용 CODEX_HOME 또는 auth.json 삭제 여부를 확인하지 못했습니다.");
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
            return new HomeCleanupResult(
                false,
                $"전용 CODEX_HOME 삭제 실패: {DiagnosticSanitizer.Summarize(ex.Message)}");
        }
    }

    private static bool DeleteDirectory(string path)
    {
        Directory.Delete(path, recursive: true);
        return true;
    }

    private static bool IsRegistryStorageFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException;

    private sealed record HomeCleanupResult(bool Succeeded, string? Detail);

    private sealed class AccountRegistryDocument
    {
        public int Version { get; init; }
        public IReadOnlyList<CodexAccountProfile> Profiles { get; init; } = [];
        public IReadOnlyList<Guid>? PendingRemovalProfileIds { get; init; }
    }
}
