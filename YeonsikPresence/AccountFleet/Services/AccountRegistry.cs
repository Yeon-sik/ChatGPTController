using System.Text.Json;
using System.Text.Json.Serialization;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;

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

    public AccountRegistry(string rootPath)
    {
        RootPath = Path.GetFullPath(rootPath);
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

    public bool RemoveProfile(Guid profileId, bool deleteHome)
    {
        lock (_gate)
        {
            var index = _profiles.FindIndex(
                profile => profile.ProfileId == profileId);
            if (index < 0)
            {
                return false;
            }

            var removed = _profiles[index];
            _profiles.RemoveAt(index);
            NormalizeOrderUnsafe();
            try
            {
                SaveUnsafe();
            }
            catch
            {
                _profiles.Insert(index, removed);
                NormalizeOrderUnsafe();
                throw;
            }

            if (deleteHome)
            {
                TryDeleteOwnedHome(removed);
            }

            return true;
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
            Profiles = OrderProfiles(_profiles).ToArray()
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

    private void TryDeleteOwnedHome(CodexAccountProfile profile)
    {
        if (!IsOwnedHome(profile) || !Directory.Exists(profile.CodexHomePath))
        {
            return;
        }

        try
        {
            Directory.Delete(profile.CodexHomePath, recursive: true);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
            // Registry removal remains durable; a locked profile home is left
            // for a later cleanup instead of risking a broader path deletion.
        }
    }

    private sealed class AccountRegistryDocument
    {
        public int Version { get; init; }
        public IReadOnlyList<CodexAccountProfile> Profiles { get; init; } = [];
    }
}
