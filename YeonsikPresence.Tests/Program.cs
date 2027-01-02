using System.Drawing;
using System.Net;
using System.Text.Json;
using YeonsikPresence;
using YeonsikPresence.Experiments;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.AccountFleet.Services;
using YeonsikPresence.AccountFleet.Views;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;
using YeonsikPresence.ControlTower.Views;
using YeonsikPresence.Models;
using YeonsikPresence.Services;
using YeonsikPresence.Validation;
using ControlTowerTaskStatus = YeonsikPresence.ControlTower.Models.TaskStatus;

if (args is ["--probe-experiment", var appDir, var output])
    return await ExperimentDesktopProbe.RunAsync(appDir, output);

if (args.Length == 2 &&
    string.Equals(args[0], "--render-control-tower", StringComparison.Ordinal))
{
    return await ControlTowerRenderProbe.RunAsync(args[1]);
}

if (args.Length == 2 &&
    string.Equals(args[0], "--render-minimal-mode", StringComparison.Ordinal))
{
    return await MinimalModeRenderProbe.RunAsync(args[1]);
}

if (args.Contains("--live-control-tower", StringComparer.Ordinal))
    return await LiveControlTowerProbe.RunAsync();

var failures = new List<string>();
var checkCount = 0;
void Check(bool condition, string name)
{
    checkCount++;
    if (!condition)
        failures.Add(name);
}

async Task CheckThrowsAsync<TException>(Func<Task> action, string name)
    where TException : Exception
{
    try
    {
        await action();
        Check(false, name);
    }
    catch (TException)
    {
        Check(true, name);
    }
}

// Existing Discord settings and validation regression checks.
var valid = new PresenceSettings
{
    DiscordApplicationId = "123456789012345678",
    LargeImageKey = "chatgpt",
    SmallImageKey = "yeonsik",
    StartWithWindows = true
};
Check(PresenceSettingsValidator.Validate(valid).IsValid, "valid settings accepted");
Check(
    !PresenceSettingsValidator.Validate(new PresenceSettings
    {
        DiscordApplicationId = "abc",
        LargeImageKey = "chatgpt",
        SmallImageKey = "yeonsik"
    }).IsValid,
    "invalid Application ID rejected");
Check(
    !PresenceSettingsValidator.Validate(new PresenceSettings
    {
        DiscordApplicationId = "1",
        LargeImageKey = "ChatGPT",
        SmallImageKey = "yeonsik"
    }).IsValid,
    "uppercase image key rejected");
Check(
    !PresenceSettingsValidator.Validate(new PresenceSettings
    {
        DiscordApplicationId = "1",
        LargeImageKey = "chatgpt",
        SmallImageKey = "yeonsik",
        Button1Label = "Open",
        Button1Url = "ftp://example.com"
    }).IsValid,
    "invalid button URL rejected");
Check(
    PresenceSettingsValidator.Validate(new PresenceSettings
    {
        DiscordApplicationId = "1",
        LargeImageKey = "chatgpt",
        SmallImageKey = "yeonsik",
        Button1Label = "Open"
    }).IsValid,
    "partial button ignored with warning");
var settingsJson = JsonSerializer.Serialize(valid);
var reloaded = JsonSerializer.Deserialize<PresenceSettings>(settingsJson);
Check(
    reloaded?.DiscordApplicationId == valid.DiscordApplicationId &&
    reloaded.Details == valid.Details &&
    reloaded.StartWithWindows,
    "settings JSON roundtrip");
Check(
    WindowsStartupService.BuildCommand(
        @"C:\Program Files\YeonsikPresence\YeonsikPresence.exe") ==
    "\"C:\\Program Files\\YeonsikPresence\\YeonsikPresence.exe\" --startup",
    "Windows startup command quotes the executable and requests minimal startup");
Check(
    PresenceStatusText.ToDisplay(PresenceStatus.PresenceActive) == "Presence active" &&
    PresenceStatusText.ToDisplay(PresenceStatus.DiscordNotDetected) == "Discord not detected",
    "presence status text transitions");

// Codex persisted settings must remain usable when the GUI is launched from a
// shortcut, startup entry, or another working directory with no Codex PATH.
var codexSettingsRoot = Path.Combine(
    Path.GetTempPath(),
    $"YeonsikPresence-codex-settings-{Guid.NewGuid():N}");
try
{
    var configDirectory = Path.Combine(codexSettingsRoot, "settings");
    var configuredHome = Path.Combine(codexSettingsRoot, "profile-home");
    var configuredCli = Path.Combine(codexSettingsRoot, "bin", "codex.exe");
    Directory.CreateDirectory(configDirectory);
    var configPath = Path.Combine(configDirectory, "config.toml");
    await File.WriteAllTextAsync(
        configPath,
        $"""
        [mcp_servers.node_repl.env]
        CODEX_HOME = '{configuredHome}'
        CODEX_CLI_PATH = '{configuredCli}' # persisted Codex executable
        """);
    Check(
        CodexSettingsLocator.TryRead(configPath, out var parsedCodexSettings) &&
        parsedCodexSettings?.CodexHomePath == Path.GetFullPath(configuredHome) &&
        parsedCodexSettings.CodexCliPath == Path.GetFullPath(configuredCli),
        "Codex config resolves CODEX_HOME and CODEX_CLI_PATH independently of the working directory");
}
finally
{
    if (Directory.Exists(codexSettingsRoot))
    {
        Directory.Delete(codexSettingsRoot, recursive: true);
    }
}

// Discord presence projection from the control-tower snapshot.
var presenceNow = DateTimeOffset.FromUnixTimeSeconds(1_785_452_400);
var presenceResetAt = presenceNow.AddHours(2).AddMinutes(14);
var presenceSnapshot = new ControlTowerSnapshot
{
    Diagnostics = new ControlTowerDiagnostics
    {
        ConnectionState = CodexConnectionState.Connected
    },
    Tasks =
    [
        new TaskSnapshot
        {
            Status = ControlTowerTaskStatus.Running,
            Confidence = DataConfidence.Live
        },
        new TaskSnapshot
        {
            Status = ControlTowerTaskStatus.Running,
            Confidence = DataConfidence.Cloud
        },
        new TaskSnapshot
        {
            Status = ControlTowerTaskStatus.RecentlyActive,
            Confidence = DataConfidence.Observed
        },
        new TaskSnapshot
        {
            Status = ControlTowerTaskStatus.InputRequired,
            Confidence = DataConfidence.Live,
            InputRequired = true
        },
        new TaskSnapshot
        {
            Status = ControlTowerTaskStatus.ApprovalRequired,
            Confidence = DataConfidence.Live,
            ApprovalRequired = true
        }
    ],
    RateLimits = new RateLimitCollection
    {
        RateLimitsByLimitId = new Dictionary<string, RateLimitSnapshot>
        {
            ["chatgpt_web"] = new()
            {
                LimitId = "chatgpt_web",
                Primary = new RateLimitWindow
                {
                    UsedPercent = 5,
                    ResetsAtUnixSeconds = presenceNow.AddMinutes(30).ToUnixTimeSeconds()
                }
            },
            ["codex"] = new()
            {
                LimitId = "codex",
                Primary = new RateLimitWindow
                {
                    UsedPercent = 32,
                    ResetsAtUnixSeconds = presenceResetAt.ToUnixTimeSeconds()
                },
                Secondary = new RateLimitWindow
                {
                    UsedPercent = 1,
                    ResetsAtUnixSeconds = presenceNow.AddMinutes(30).ToUnixTimeSeconds()
                }
            }
        }
    }
};
var projectedPresence = ControlTowerStatusProjector.Project(presenceSnapshot);
Check(
    projectedPresence.ActiveTaskCount == 3 &&
    projectedPresence.RemainingPercent == 68 &&
    projectedPresence.ResetsAtLocal == presenceResetAt.ToLocalTime(),
    "shared status projection uses active tasks and the CLI Codex account bucket");
var presenceContent = DiscordPresenceContentFormatter.Format(
    presenceSnapshot,
    presenceNow);
Check(
    presenceContent.Details == "진행 3",
    "Discord presence shows only the active work count");
Check(
    presenceContent.State == "한도 68% 남음 · 2시간 14분 후 초기화",
    "Discord presence pairs primary remaining limit with its reset countdown");
var unavailablePresenceContent = DiscordPresenceContentFormatter.Format(
    ControlTowerSnapshot.Empty,
    presenceNow);
Check(
    unavailablePresenceContent.Details == "진행 —" &&
    unavailablePresenceContent.State == "한도 — · —",
    "Discord presence does not present unavailable data as live");
var nonCliLimit = ControlTowerStatusProjector.Project(new ControlTowerSnapshot
{
    Diagnostics = new ControlTowerDiagnostics
    {
        ConnectionState = CodexConnectionState.Connected
    },
    RateLimits = new RateLimitCollection
    {
        Fallback = new RateLimitSnapshot
        {
            LimitId = "chatgpt_web",
            Primary = new RateLimitWindow { UsedPercent = 1 }
        }
    }
});
Check(
    nonCliLimit.RemainingPercent is null,
    "non-Codex fallback limit is never presented as the CLI account limit");
var legacyCliLimit = ControlTowerStatusProjector.Project(new ControlTowerSnapshot
{
    Diagnostics = new ControlTowerDiagnostics
    {
        ConnectionState = CodexConnectionState.Connected
    },
    RateLimits = new RateLimitCollection
    {
        Fallback = new RateLimitSnapshot
        {
            Primary = new RateLimitWindow { UsedPercent = 24 }
        }
    }
});
Check(
    legacyCliLimit.RemainingPercent == 76,
    "legacy unlabeled CLI fallback remains the canonical account limit");

var minimalModeContract = await StaTest.RunAsync(() =>
{
    using var form = new MinimalModeForm();
    form.Render(presenceSnapshot, presenceNow);
    var labels = Descendants(form)
        .OfType<Label>()
        .Select(label => label.Text)
        .ToArray();
    var progress = Descendants(form)
        .OfType<ProgressBar>()
        .Single();

    return labels.Contains("진행 3") &&
           labels.Contains("CLI Codex 한도 68% 남음") &&
           labels.Contains("2시간 14분 후 초기화") &&
           progress.Name == "remainingLimitProgressBar" &&
           progress.Minimum == 0 &&
           progress.Maximum == 100 &&
           progress.Value == 68;
});
Check(
    minimalModeContract,
    "minimal mode renders the shared task, CLI limit, gauge, and reset status");

var startupSettingContract = await StaTest.RunAsync(() =>
{
    using var form = new YeonsikPresence.SettingsForm(new PresenceSettings
    {
        StartWithWindows = true
    });
    return Descendants(form)
        .OfType<CheckBox>()
        .Any(checkBox =>
            checkBox.Text == "Windows 시작 시 자동 실행" &&
            checkBox.Checked);
});
Check(
    startupSettingContract,
    "settings form exposes and loads the Windows startup toggle");
var startupFailureKeepsDialogOpen = await StaTest.RunAsync(() =>
{
    var applyAttempts = 0;
    using var form = new YeonsikPresence.SettingsForm(
        new PresenceSettings
        {
            DiscordApplicationId = "123456789012345678",
            StartWithWindows = true
        },
        _ =>
        {
            applyAttempts++;
            return false;
        });
    typeof(YeonsikPresence.SettingsForm)
        .GetMethod(
            "SaveButton_Click",
            System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!
        .Invoke(form, [null, EventArgs.Empty]);
    return applyAttempts == 1 && form.DialogResult == DialogResult.None;
});
Check(
    startupFailureKeepsDialogOpen,
    "startup registration failure keeps settings open instead of dropping edits");

// Rate-limit and usage parsing.
const string ratesJson = """
{
  "rateLimits": {
    "limitId": "codex",
    "primary": { "usedPercent": 25, "remainingPercent": 74, "windowDurationMins": 15, "resetsAt": 1785452400 },
    "secondary": null
  },
  "rateLimitsByLimitId": {
    "codex": {
      "limitId": "codex",
      "limitName": "Codex",
      "primary": { "usedPercent": 25, "remainingPercent": 74, "windowDurationMins": 15, "resetsAt": 1785452400 },
      "secondary": { "usedPercent": 110, "windowDurationMins": 10080, "resetsAt": 1786057200 }
    },
    "codex_other": {
      "limitId": "codex_other",
      "primary": { "usedPercent": -5, "resetsAt": null }
    }
  },
  "rateLimitResetCredits": {
    "availableCount": 2,
    "credits": [
      { "id": "one", "status": "available", "expiresAt": null },
      { "id": "two", "status": "available", "expiresAt": 1786057200 }
    ]
  }
}
""";
Check(
    CodexDataParser.TryParseRateLimits(ratesJson, out var rates, out _),
    "rate-limit JSON parsed");
Check(rates?.EffectiveLimits.Count == 2, "multiple rate-limit buckets preserved");
Check(
    rates?.RateLimitsByLimitId?["codex"].Primary?.RemainingPercent == 74,
    "server-reported rate-limit remaining percent is preserved");
Check(
    rates?.RateLimitsByLimitId?["codex"].Secondary?.RemainingPercent == 0,
    "remaining percent lower clamp");
Check(
    rates?.RateLimitsByLimitId?["codex_other"].Primary?.RemainingPercent == 100,
    "remaining percent upper clamp");
Check(
    rates?.RateLimitsByLimitId?["codex_other"].LimitId == "codex_other",
    "rate-limit map key is preserved when nested limit id is absent");
Check(
    rates?.RateLimitsByLimitId?["codex"].Primary?.ResetsAtLocal is not null,
    "reset timestamp converted to local time");
Check(rates?.ResetCredits?.AvailableCount == 2, "reset credit count parsed");
Check(
    rates?.ResetCredits?.Credits?[0].ExpiresAtLocal is null,
    "null reset credit expiry preserved");

const string accountIdentityJson = """
{
  "account": {
    "id": "acct-reader-1",
    "type": "chatgpt",
    "email": "reader@example.com",
    "planType": "pro"
  }
}
""";
Check(
    CodexDataParser.TryParseAccount(
        accountIdentityJson,
        out var parsedAccount,
        out _),
    "account identity JSON parsed");
Check(
    parsedAccount?.AccountId == "acct-reader-1" &&
    parsedAccount.Email == "reader@example.com" &&
    parsedAccount.PlanType == "pro",
    "account id, email, and plan metadata are preserved");
Check(
    CodexDataParser.TryParseAccount(
        "{\"authenticated\":true,\"accountId\":\"flat-id\",\"email\":\"flat@example.com\",\"planType\":\"team\"}",
        out var flatAccount,
        out _) &&
    flatAccount?.AccountId == "flat-id" &&
    flatAccount.Email == "flat@example.com" &&
    flatAccount.PlanType == "team",
    "flat account metadata is preserved when the response has no nested account object");

const string alternateTimestampRatesJson = """
{
  "rateLimits": {
    "limitId": "codex",
    "primary": {
      "remainingPercent": 61,
      "windowDurationMins": 300,
      "resetsAt": "2026-09-01T00:00:00Z"
    }
  },
  "rateLimitResetCredits": {
    "availableCount": 1,
    "credits": [
      { "expiresAt": "2026-09-02T00:00:00Z" }
    ]
  }
}
""";
Check(
    CodexDataParser.TryParseRateLimits(
        alternateTimestampRatesJson,
        out var alternateTimestampRates,
        out _),
    "alternate rate-limit timestamp JSON parsed");
Check(
    alternateTimestampRates?.Fallback?.Primary?.RemainingPercent == 61 &&
    alternateTimestampRates?.Fallback?.Primary?.ResetsAtUnixSeconds ==
        DateTimeOffset.Parse(
            "2026-09-01T00:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture)
        .ToUnixTimeSeconds(),
    "reported remaining percent and ISO reset timestamp are preserved");
Check(
    alternateTimestampRates?.ResetCredits?.Credits?[0].ExpiresAtUnixSeconds ==
        DateTimeOffset.Parse(
            "2026-09-02T00:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture)
        .ToUnixTimeSeconds(),
    "official reset-credit ISO expiry is preserved exactly");

var fleetRegistryRoot = Path.Combine(
    Path.GetTempPath(),
    $"YeonsikPresence-account-fleet-{Guid.NewGuid():N}");
try
{
    var registry = new AccountRegistry(fleetRegistryRoot);
    var profileOne = registry.CreatePendingProfile(
        DateTimeOffset.Parse(
            "2026-08-31T01:00:00+09:00",
            System.Globalization.CultureInfo.InvariantCulture));
    var profileTwo = registry.CreatePendingProfile(
        DateTimeOffset.Parse(
            "2026-08-31T01:01:00+09:00",
            System.Globalization.CultureInfo.InvariantCulture));
    Check(
        profileOne.DisplayName == string.Empty &&
        profileTwo.DisplayName == string.Empty,
        "new registry profiles preserve an intentionally empty display name");
    var firstBinding = registry.BindAuthenticatedAccount(
        profileOne.ProfileId,
        new AccountSnapshot
        {
            Authenticated = true,
            AccountId = "fleet-account-one",
            Email = "one@example.com",
            PlanType = "plus"
        });
    var duplicateBinding = registry.BindAuthenticatedAccount(
        profileTwo.ProfileId,
        new AccountSnapshot
        {
            Authenticated = true,
            AccountId = "fleet-account-one",
            Email = "one@example.com",
            PlanType = "plus"
        });
    Check(
        firstBinding.Status == AccountBindingStatus.Bound &&
        !string.IsNullOrWhiteSpace(firstBinding.Profile?.IdentityFingerprint),
        "registry binds an authenticated account to a stable profile identity");
    Check(
        duplicateBinding.Status == AccountBindingStatus.Duplicate &&
        duplicateBinding.ExistingProfile?.ProfileId == profileOne.ProfileId,
        "registry detects same-account re-registration without display-name matching");

    var emailOnlyProfile = registry.CreatePendingProfile();
    var emailOnlyBinding = registry.BindAuthenticatedAccount(
        emailOnlyProfile.ProfileId,
        new AccountSnapshot
        {
            Authenticated = true,
            Email = "upgrade@example.com"
        });
    var accountIdUpgrade = registry.BindAuthenticatedAccount(
        emailOnlyProfile.ProfileId,
        new AccountSnapshot
        {
            Authenticated = true,
            AccountId = "upgrade-account-id",
            Email = "upgrade@example.com"
        });
    var upgradedDuplicateProfile = registry.CreatePendingProfile();
    var upgradedDuplicate = registry.BindAuthenticatedAccount(
        upgradedDuplicateProfile.ProfileId,
        new AccountSnapshot
        {
            Authenticated = true,
            AccountId = "upgrade-account-id",
            Email = "upgrade@example.com"
        });
    Check(
        emailOnlyBinding.Status == AccountBindingStatus.Bound &&
        accountIdUpgrade.Status == AccountBindingStatus.Bound &&
        accountIdUpgrade.Profile?.AccountId == "upgrade-account-id" &&
        upgradedDuplicate.Status == AccountBindingStatus.Duplicate,
        "email-only identity upgrades to account ID without creating a duplicate profile");
    Check(
        registry.RemoveProfile(emailOnlyProfile.ProfileId, deleteHome: true) &&
        registry.RemoveProfile(upgradedDuplicateProfile.ProfileId, deleteHome: true),
        "temporary identity-upgrade profiles can be removed with their isolated homes");
    Check(
        registry.TryRenameProfile(profileOne.ProfileId, "Primary account") &&
        registry.TryMoveProfile(profileTwo.ProfileId, -1) &&
        registry.Profiles[0].ProfileId == profileTwo.ProfileId,
        "registry supports rename and persistent sort-order changes");
    var registryJson = await File.ReadAllTextAsync(registry.RegistryPath);
    Check(
        registryJson.Contains("identityFingerprint", StringComparison.Ordinal) &&
        !registryJson.Contains("access_token", StringComparison.OrdinalIgnoreCase) &&
        !registryJson.Contains("refresh_token", StringComparison.OrdinalIgnoreCase) &&
        !registryJson.Contains("cookie", StringComparison.OrdinalIgnoreCase),
        "account registry persists metadata without credentials or cookies");
    var reloadedRegistry = new AccountRegistry(fleetRegistryRoot);
    Check(
        reloadedRegistry.Profiles.Count == 2 &&
        reloadedRegistry.Profiles[0].ProfileId == profileTwo.ProfileId &&
        reloadedRegistry.Profiles[0].DisplayName == string.Empty &&
        reloadedRegistry.Profiles[1].DisplayName == "Primary account",
        "account registry roundtrip preserves UUIDs, blank names, and display order");
    Check(
        reloadedRegistry.Profiles.All(profile =>
            Path.GetFullPath(profile.CodexHomePath)
                .StartsWith(
                    Path.GetFullPath(fleetRegistryRoot),
                    StringComparison.OrdinalIgnoreCase)),
        "all persisted Codex homes remain inside the fleet root");

    var windowNow = DateTimeOffset.Parse(
        "2026-08-31T02:00:00+09:00",
        System.Globalization.CultureInfo.InvariantCulture);
    var reversedWindowRates = new RateLimitCollection
    {
        RateLimitsByLimitId = new Dictionary<string, RateLimitSnapshot>
        {
            ["codex"] = new RateLimitSnapshot
            {
                LimitId = "codex",
                Primary = new RateLimitWindow
                {
                    UsedPercent = 8,
                    WindowDurationMins = QuotaWindowMapper.WeeklyWindowMinutes,
                    ResetsAtUnixSeconds = windowNow.AddDays(2).ToUnixTimeSeconds()
                },
                Secondary = new RateLimitWindow
                {
                    UsedPercent = 12,
                    WindowDurationMins = QuotaWindowMapper.FiveHourWindowMinutes,
                    ResetsAtUnixSeconds = windowNow.AddHours(4).ToUnixTimeSeconds()
                }
            }
        }
    };
    var fiveHourWindow = QuotaWindowMapper.Find(
        reversedWindowRates,
        QuotaWindowKind.FiveHour);
    var weeklyWindow = QuotaWindowMapper.Find(
        reversedWindowRates,
        QuotaWindowKind.Weekly);
    Check(
        fiveHourWindow?.WindowDurationMins ==
            QuotaWindowMapper.FiveHourWindowMinutes &&
        fiveHourWindow.UsedPercent == 12 &&
        weeklyWindow?.WindowDurationMins ==
            QuotaWindowMapper.WeeklyWindowMinutes &&
        weeklyWindow.UsedPercent == 8,
        "five-hour and weekly windows are classified by server duration, not field position");

    var movingResetFirst = QuotaWindowMapper.Find(
        new RateLimitCollection
        {
            Fallback = new RateLimitSnapshot
            {
                LimitId = "codex",
                Primary = new RateLimitWindow
                {
                    UsedPercent = 0,
                    WindowDurationMins = QuotaWindowMapper.FiveHourWindowMinutes,
                    ResetsAtUnixSeconds = windowNow.AddHours(5).ToUnixTimeSeconds()
                }
            }
        },
        QuotaWindowKind.FiveHour);
    var movingResetSecond = QuotaWindowMapper.Find(
        new RateLimitCollection
        {
            Fallback = new RateLimitSnapshot
            {
                LimitId = "codex",
                Primary = new RateLimitWindow
                {
                    UsedPercent = 0,
                    WindowDurationMins = QuotaWindowMapper.FiveHourWindowMinutes,
                    ResetsAtUnixSeconds = windowNow.AddHours(5).AddMinutes(1).ToUnixTimeSeconds()
                }
            }
        },
        QuotaWindowKind.FiveHour,
        movingResetFirst);
    Check(
        movingResetSecond?.ResetTimingState ==
            QuotaResetTimingState.NotStartedUnknown &&
        movingResetSecond.ResetsAt is null &&
        movingResetSecond.ResetTimingNote ==
            "미개시 / 초기화 시각 미확정",
        "moving unused reset timestamps remain semantically unknown");

    var appServerTransport = new FakeJsonRpcTransport((method, _) =>
        method switch
        {
            "account/read" => Json(accountIdentityJson),
            "account/rateLimits/read" => Json("""
            {
              "rateLimits": {
                "limitId": "codex",
                "primary": {
                  "usedPercent": 20,
                  "windowDurationMins": 300,
                  "resetsAt": 1788170400
                }
              }
            }
            """),
            _ => Json("{}")
        });
    var quotaReader = new AccountQuotaAppServerClient(
        (_, _) => Task.FromResult<IJsonRpcTransport>(appServerTransport));
    var quotaReaderResult = await quotaReader.ReadAsync(profileOne);
    Check(
        quotaReaderResult.Account?.AccountId == "acct-reader-1" &&
        quotaReaderResult.RateLimits?.Fallback?.LimitId == "codex" &&
        appServerTransport.Requests.Select(request => request.Method).SequenceEqual(
            ["initialize", "account/read", "account/rateLimits/read"]),
        "fleet App Server reader calls only account and rate-limit APIs");
    var isolatedStartInfo = new CodexCliCommand(
        "fake-codex",
        "fake-codex",
        Array.Empty<string>())
        .CreateStartInfo(["app-server"], profileOne.CodexHomePath);
    var interactiveStartInfo = new CodexCliCommand(
        "fake-codex",
        "fake-codex",
        Array.Empty<string>())
        .CreateInteractiveStartInfo(["login"], profileOne.CodexHomePath);
    Check(
        isolatedStartInfo.Environment["CODEX_HOME"] == profileOne.CodexHomePath &&
        interactiveStartInfo.Environment["CODEX_HOME"] == profileOne.CodexHomePath &&
        !interactiveStartInfo.CreateNoWindow &&
        !interactiveStartInfo.RedirectStandardInput,
        "fleet app-server and login processes receive only their profile CODEX_HOME");
    Check(
        interactiveStartInfo.StandardOutputEncoding is null &&
        interactiveStartInfo.StandardErrorEncoding is null,
        "interactive Codex login does not combine console output with redirected encoding");

    var fleetProfileThree = registry.CreatePendingProfile();
    var officialCredits = new ResetCreditCollection
    {
        AvailableCount = 4,
        Credits =
        [
            new ResetCreditSnapshot
            {
                Status = "available",
                ExpiresAtUnixSeconds = windowNow.AddDays(1).ToUnixTimeSeconds()
            }
        ]
    };
    var officialReader = new DelegateAccountQuotaReader((profile, cancellationToken) =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new AccountQuotaReadResult
        {
            Account = new AccountSnapshot
            {
                Authenticated = true,
                AccountId = profile.ProfileId == profileOne.ProfileId
                    ? "fleet-account-one"
                    : $"fleet-{profile.ProfileId:N}",
                Email = profile.ProfileId == profileOne.ProfileId
                    ? "one@example.com"
                    : "three@example.com",
                PlanType = "pro"
            },
            RateLimits = new RateLimitCollection
            {
                RateLimitsByLimitId = new Dictionary<string, RateLimitSnapshot>
                {
                    ["codex"] = new RateLimitSnapshot
                    {
                        LimitId = "codex",
                        Primary = new RateLimitWindow
                        {
                            UsedPercent = 25,
                            WindowDurationMins = 300,
                            ResetsAtUnixSeconds = windowNow.AddHours(2).ToUnixTimeSeconds()
                        },
                        Secondary = new RateLimitWindow
                        {
                            UsedPercent = 40,
                            WindowDurationMins = 10080,
                            ResetsAtUnixSeconds = windowNow.AddDays(3).ToUnixTimeSeconds()
                        }
                    }
                },
                ResetCredits = profile.ProfileId == profileOne.ProfileId
                    ? officialCredits
                    : null
            }
        });
    });
    var fallbackCalls = 0;
    await using (var fleetCoordinator = new MultiAccountQuotaCoordinator(
                     registry,
                     officialReader,
                     _ =>
                     {
                         Interlocked.Increment(ref fallbackCalls);
                         return new StaticFleetResetCreditSource(
                             new ResetCreditCollection
                             {
                                 AvailableCount = 9,
                                 Credits =
                                 [
                                     new ResetCreditSnapshot
                                     {
                                         Status = "available",
                                         ExpiresAtUnixSeconds = windowNow.AddDays(4).ToUnixTimeSeconds()
                                     }
                                 ]
                             });
                     },
                     maxConcurrentQueries: 2,
                     nowProvider: () => windowNow))
    {
        await fleetCoordinator.RefreshAsync();
        var officialAccount = fleetCoordinator.Current.Accounts
            .Single(account => account.Profile.ProfileId == profileOne.ProfileId);
        Check(
            officialAccount.ResetCredits?.AvailableCount == 4 &&
            officialAccount.ResetCreditSource ==
                ResetCreditDataSource.OfficialAppServer &&
            fallbackCalls == 2,
            "official reset-credit data wins and fallback is used only for missing details");
        Check(
            officialAccount.FiveHour?.WindowDurationMins == 300 &&
            officialAccount.Weekly?.WindowDurationMins == 10080,
            "fleet snapshot exposes duration-classified five-hour and weekly quotas");
        var pollStatuses = new List<AccountFleetStatus>();
        fleetCoordinator.SnapshotChanged += (_, snapshot) =>
        {
            var account = snapshot.Accounts.SingleOrDefault(
                item => item.Profile.ProfileId == profileOne.ProfileId);
            if (account is not null)
            {
                pollStatuses.Add(account.Status);
            }
        };
        await fleetCoordinator.RefreshAsync();
        Check(
            pollStatuses.Count >= 2 &&
            pollStatuses.All(status => status != AccountFleetStatus.Connecting) &&
            fleetCoordinator.Current.Accounts.Single(
                account => account.Profile.ProfileId == profileOne.ProfileId).Status ==
                AccountFleetStatus.Connected,
            "background quota polling preserves a connected account until a real result arrives");
    }

    var resetCreditSemanticRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-reset-credit-semantics-{Guid.NewGuid():N}");
    try
    {
        var semanticRegistry = new AccountRegistry(resetCreditSemanticRoot);
        var noCreditsProfile = semanticRegistry.CreatePendingProfile();
        var detailNeededProfile = semanticRegistry.CreatePendingProfile();
        var missingOfficialProfile = semanticRegistry.CreatePendingProfile();
        var fallbackSemanticCalls = 0;
        var semanticReader = new DelegateAccountQuotaReader(
            (profile, cancellationToken) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var officialCredits = profile.ProfileId == noCreditsProfile.ProfileId
                    ? new ResetCreditCollection
                    {
                        AvailableCount = 0,
                        Credits = []
                    }
                    : profile.ProfileId == detailNeededProfile.ProfileId
                        ? new ResetCreditCollection
                        {
                            AvailableCount = 2,
                            Credits = null
                        }
                        : null;
                return Task.FromResult(new AccountQuotaReadResult
                {
                    Account = new AccountSnapshot
                    {
                        Authenticated = true,
                        AccountId = $"semantic-{profile.ProfileId:N}",
                        Email = $"{profile.ProfileId:N}@example.com"
                    },
                    RateLimits = new RateLimitCollection
                    {
                        Fallback = new RateLimitSnapshot
                        {
                            LimitId = "codex",
                            Primary = new RateLimitWindow
                            {
                                UsedPercent = 20,
                                WindowDurationMins = 300
                            }
                        },
                        ResetCredits = officialCredits
                    }
                });
            });
        var semanticFallbackCredits = new ResetCreditCollection
        {
            AvailableCount = 9,
            Credits =
            [
                new ResetCreditSnapshot
                {
                    Status = "available",
                    ExpiresAtUnixSeconds = windowNow.AddDays(1).ToUnixTimeSeconds()
                },
                new ResetCreditSnapshot
                {
                    Status = "available",
                    ExpiresAtUnixSeconds = windowNow.AddDays(2).ToUnixTimeSeconds()
                },
                new ResetCreditSnapshot
                {
                    Status = "available",
                    ExpiresAtUnixSeconds = windowNow.AddDays(3).ToUnixTimeSeconds()
                }
            ]
        };
        await using (var semanticCoordinator = new MultiAccountQuotaCoordinator(
                         semanticRegistry,
                         semanticReader,
                         _ =>
                         {
                             Interlocked.Increment(ref fallbackSemanticCalls);
                             return new StaticFleetResetCreditSource(
                                 semanticFallbackCredits);
                         },
                         nowProvider: () => windowNow,
                         resetCreditFallbackCacheTtl: TimeSpan.FromSeconds(30)))
        {
            await semanticCoordinator.RefreshAsync();
            await semanticCoordinator.RefreshAsync();
            var noCredits = semanticCoordinator.Current.Accounts
                .Single(account => account.Profile.ProfileId ==
                                   noCreditsProfile.ProfileId);
            var detailNeeded = semanticCoordinator.Current.Accounts
                .Single(account => account.Profile.ProfileId ==
                                   detailNeededProfile.ProfileId);
            var missingOfficial = semanticCoordinator.Current.Accounts
                .Single(account => account.Profile.ProfileId ==
                                   missingOfficialProfile.ProfileId);
            Check(
                noCredits.ResetCredits?.AvailableCount == 0 &&
                noCredits.ResetCredits.Credits?.Count == 0 &&
                noCredits.ResetCreditSource ==
                    ResetCreditDataSource.OfficialAppServer &&
                fallbackSemanticCalls == 2,
                "official zero reset credits with an empty list does not call fallback");
            Check(
                detailNeeded.ResetCredits?.AvailableCount == 2 &&
                detailNeeded.ResetCredits.Credits?.Count == 2 &&
                detailNeeded.ResetCreditSource ==
                    ResetCreditDataSource.OfficialAppServerWithBestEffortDetails,
                "positive official reset-credit count is enriched only when details are null");
            Check(
                missingOfficial.ResetCredits?.AvailableCount == 9 &&
                missingOfficial.ResetCreditSource ==
                    ResetCreditDataSource.BestEffortBackend,
                "missing official reset-credit response uses best-effort fallback");
        }
    }
    finally
    {
        if (Directory.Exists(resetCreditSemanticRoot))
        {
            Directory.Delete(resetCreditSemanticRoot, recursive: true);
        }
    }

    var fallbackCacheRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-fallback-cache-{Guid.NewGuid():N}");
    try
    {
        var fallbackCacheRegistry = new AccountRegistry(fallbackCacheRoot);
        var fallbackCacheProfile = fallbackCacheRegistry.CreatePendingProfile();
        var fallbackCacheNow = windowNow;
        long fallbackCacheOfficialCount = 2;
        var fallbackCacheCalls = 0;
        var fallbackCacheReader = new DelegateAccountQuotaReader(
            (profile, cancellationToken) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(new AccountQuotaReadResult
                {
                    Account = new AccountSnapshot
                    {
                        Authenticated = true,
                        AccountId = "fallback-cache-account",
                        Email = "fallback-cache@example.com"
                    },
                    RateLimits = new RateLimitCollection
                    {
                        Fallback = new RateLimitSnapshot
                        {
                            LimitId = "codex",
                            Primary = new RateLimitWindow
                            {
                                UsedPercent = 25,
                                WindowDurationMins = 300
                            }
                        },
                        ResetCredits = new ResetCreditCollection
                        {
                            AvailableCount = fallbackCacheOfficialCount,
                            Credits = null
                        }
                    }
                });
            });
        var fallbackCacheCredits = new ResetCreditCollection
        {
            AvailableCount = 9,
            Credits =
            [
                new ResetCreditSnapshot
                {
                    Status = "available",
                    ExpiresAtUnixSeconds = windowNow.AddDays(1).ToUnixTimeSeconds()
                },
                new ResetCreditSnapshot
                {
                    Status = "available",
                    ExpiresAtUnixSeconds = windowNow.AddDays(2).ToUnixTimeSeconds()
                },
                new ResetCreditSnapshot
                {
                    Status = "available",
                    ExpiresAtUnixSeconds = windowNow.AddDays(3).ToUnixTimeSeconds()
                }
            ]
        };
        await using (var fallbackCacheCoordinator = new MultiAccountQuotaCoordinator(
                         fallbackCacheRegistry,
                         fallbackCacheReader,
                         _ =>
                         {
                             Interlocked.Increment(ref fallbackCacheCalls);
                             return new StaticFleetResetCreditSource(
                                 fallbackCacheCredits);
                         },
                         loginLauncher: new CodexLoginLauncher(
                             new CodexCliCommand(
                                 "test Codex",
                                 "definitely-missing-codex-executable",
                                 Array.Empty<string>())),
                         nowProvider: () => fallbackCacheNow))
        {
            Check(
                fallbackCacheCoordinator.ResetCreditFallbackCacheTtl ==
                    TimeSpan.FromMinutes(5),
                "reset-credit fallback cache defaults to five minutes");

            await fallbackCacheCoordinator.RefreshAsync();
            await fallbackCacheCoordinator.RefreshAsync();
            Check(
                fallbackCacheCalls == 1 &&
                fallbackCacheCoordinator.ResetCreditFallbackCacheEntryCount == 1,
                "repeated thirty-second polls reuse fallback cache within TTL");

            fallbackCacheNow = windowNow.AddMinutes(4).AddSeconds(59);
            await fallbackCacheCoordinator.RefreshAsync();
            Check(
                fallbackCacheCalls == 1,
                "fallback cache remains valid before the five-minute TTL");

            fallbackCacheOfficialCount = 3;
            await fallbackCacheCoordinator.RefreshAsync();
            var changedCountAccount = fallbackCacheCoordinator.Current.Accounts
                .Single(account => account.Profile.ProfileId ==
                                   fallbackCacheProfile.ProfileId);
            Check(
                fallbackCacheCalls == 2 &&
                changedCountAccount.ResetCredits?.AvailableCount == 3,
                "official available-count changes invalidate fallback cache before TTL expiry");

            fallbackCacheNow = windowNow.AddMinutes(10).AddSeconds(1);
            await fallbackCacheCoordinator.RefreshAsync();
            Check(
                fallbackCacheCalls == 3 &&
                fallbackCacheCoordinator.ResetCreditFallbackCacheEntryCount == 1,
                "expired fallback cache is refreshed after five minutes");

            fallbackCacheOfficialCount = 0;
            await fallbackCacheCoordinator.RefreshAsync();
            Check(
                fallbackCacheCalls == 3 &&
                fallbackCacheCoordinator.ResetCreditFallbackCacheEntryCount == 0,
                "official zero reset-credit response clears fallback cache without calling it");

            fallbackCacheOfficialCount = 2;
            await fallbackCacheCoordinator.RefreshAsync();
            Check(
                fallbackCacheCalls == 4 &&
                fallbackCacheCoordinator.ResetCreditFallbackCacheEntryCount == 1,
                "fallback cache is repopulated only when official details are missing");

            try
            {
                fallbackCacheCoordinator.StartLogin(fallbackCacheProfile.ProfileId);
            }
            catch (Exception)
            {
                // The intentionally missing executable is enough to exercise
                // the relogin cache invalidation before launch.
            }
            Check(
                fallbackCacheCoordinator.ResetCreditFallbackCacheEntryCount == 0,
                "relogin attempt invalidates the profile fallback cache");

            await fallbackCacheCoordinator.RefreshAsync();
            Check(
                fallbackCacheCalls == 5 &&
                fallbackCacheCoordinator.ResetCreditFallbackCacheEntryCount == 1,
                "manual refresh repopulates cache after relogin invalidation");

            var removal = await fallbackCacheCoordinator.RemoveAccountAsync(
                fallbackCacheProfile.ProfileId);
            Check(
                removal.Succeeded &&
                fallbackCacheCoordinator.ResetCreditFallbackCacheEntryCount == 0,
                "account removal deletes the profile fallback cache");
        }
    }
    finally
    {
        if (Directory.Exists(fallbackCacheRoot))
        {
            Directory.Delete(fallbackCacheRoot, recursive: true);
        }
    }

    var timeoutRegistryRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-timeout-{Guid.NewGuid():N}");
    try
    {
        var timeoutRegistry = new AccountRegistry(timeoutRegistryRoot);
        var slowProfile = timeoutRegistry.CreatePendingProfile();
        var healthyProfileOne = timeoutRegistry.CreatePendingProfile();
        var healthyProfileTwo = timeoutRegistry.CreatePendingProfile();
        var timeoutPhase = 0;
        var slowReadStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSlowRead = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var slowReadFinished = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var healthyReadsCompleted = 0;
        var timeoutReader = new DelegateAccountQuotaReader(
            async (profile, _) =>
            {
                try
                {
                    if (Volatile.Read(ref timeoutPhase) == 1 &&
                        profile.ProfileId == slowProfile.ProfileId)
                    {
                        // A generic reader only has a cancellation contract.
                        // Deliberately keep this read alive until the test
                        // releases it so the timeout condition is controlled
                        // by a gate, not by a second wall-clock delay.
                        slowReadStarted.TrySetResult(true);
                        await releaseSlowRead.Task.ConfigureAwait(false);
                    }
                    else if (Volatile.Read(ref timeoutPhase) == 1)
                    {
                        Interlocked.Increment(ref healthyReadsCompleted);
                    }

                    return new AccountQuotaReadResult
                    {
                        Account = new AccountSnapshot
                        {
                            Authenticated = true,
                            AccountId = $"timeout-{profile.ProfileId:N}",
                            Email = $"{profile.ProfileId:N}@example.com"
                        },
                        RateLimits = new RateLimitCollection
                        {
                            Fallback = new RateLimitSnapshot
                            {
                                LimitId = "codex",
                                Primary = new RateLimitWindow
                                {
                                    UsedPercent = 20,
                                    WindowDurationMins = 300
                                }
                            }
                        }
                    };
                }
                finally
                {
                    if (profile.ProfileId == slowProfile.ProfileId &&
                        Volatile.Read(ref timeoutPhase) == 1)
                    {
                        slowReadFinished.TrySetResult(true);
                    }
                }
            });
        await using (var timeoutCoordinator = new MultiAccountQuotaCoordinator(
                         timeoutRegistry,
                         timeoutReader,
                         maxConcurrentQueries: 2,
                         nowProvider: () => windowNow,
                         profilePollTimeout: TimeSpan.FromMilliseconds(250),
                         profilePollShutdownTimeout: TimeSpan.FromSeconds(1)))
        {
            await timeoutCoordinator.RefreshAsync();
            var slowBefore = timeoutCoordinator.Current.Accounts
                .Single(account => account.Profile.ProfileId ==
                                   slowProfile.ProfileId);
            Interlocked.Exchange(ref timeoutPhase, 1);
            var refreshTask = timeoutCoordinator.RefreshAsync();
            await slowReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
            await refreshTask;
            var slowAfter = timeoutCoordinator.Current.Accounts
                .Single(account => account.Profile.ProfileId ==
                                   slowProfile.ProfileId);
            var healthyAfter = timeoutCoordinator.Current.Accounts
                .Where(account =>
                    account.Profile.ProfileId == healthyProfileOne.ProfileId ||
                    account.Profile.ProfileId == healthyProfileTwo.ProfileId)
                .ToArray();
            Check(
                slowAfter.Status == AccountFleetStatus.QueryFailed &&
                slowAfter.IsStale &&
                slowAfter.FiveHour?.UsedPercent == slowBefore.FiveHour?.UsedPercent &&
                slowAfter.LastSuccessfulQueryAt ==
                    slowBefore.LastSuccessfulQueryAt &&
                healthyAfter.All(account =>
                    account.Status == AccountFleetStatus.Connected) &&
                Volatile.Read(ref healthyReadsCompleted) == 2,
                "one profile timeout keeps its stale snapshot while other profiles complete");
            Check(
                refreshTask.IsCompletedSuccessfully,
                "generic profile timeout does not stop the fleet refresh");

            releaseSlowRead.TrySetResult(true);
            await slowReadFinished.Task.WaitAsync(TimeSpan.FromSeconds(1));
        }
    }
    finally
    {
        if (Directory.Exists(timeoutRegistryRoot))
        {
            Directory.Delete(timeoutRegistryRoot, recursive: true);
        }
    }

    var productionTimeoutRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-production-timeout-{Guid.NewGuid():N}");
    try
    {
        var productionTimeoutRegistry = new AccountRegistry(
            productionTimeoutRoot);
        var productionTimeoutProfile =
            productionTimeoutRegistry.CreatePendingProfile();
        var firstProductionTransport = new BlockingQuotaTransport(
            blockDispose: true);
        var productionFactoryCalls = 0;
        var productionReader = new AccountQuotaAppServerClient(
            (_, _) =>
            {
                var call = Interlocked.Increment(ref productionFactoryCalls);
                IJsonRpcTransport transport = call == 1
                    ? firstProductionTransport
                    : new BlockingQuotaTransport();
                return Task.FromResult(transport);
            });
        await using (var productionCoordinator = new MultiAccountQuotaCoordinator(
                         productionTimeoutRegistry,
                         productionReader,
                         maxConcurrentQueries: 1,
                         nowProvider: () => windowNow,
                         profilePollTimeout: TimeSpan.FromMilliseconds(35),
                         profilePollShutdownTimeout: TimeSpan.FromMilliseconds(45)))
        {
            await productionCoordinator.RefreshAsync();
            await firstProductionTransport.DisposeStarted
                .WaitAsync(TimeSpan.FromSeconds(1));
            var timedOutAccount = productionCoordinator.Current.Accounts
                .Single(account => account.Profile.ProfileId ==
                                   productionTimeoutProfile.ProfileId);
            Check(
                firstProductionTransport.DisposeCount > 0 &&
                timedOutAccount.Status == AccountFleetStatus.QueryFailed &&
                timedOutAccount.IsStale,
                "production profile timeout requests transport disposal and keeps a stale result");

            await productionCoordinator.RefreshAsync();
            Check(
                productionFactoryCalls == 1,
                "same profile cannot start a new production poll before cleanup completes");

            firstProductionTransport.ReleaseDispose();
            await firstProductionTransport.DisposeFinished
                .WaitAsync(TimeSpan.FromSeconds(1));

            for (var attempt = 0;
                 attempt < 20 && productionFactoryCalls < 2;
                 attempt++)
            {
                await Task.Delay(10);
                await productionCoordinator.RefreshAsync();
            }

            Check(
                productionFactoryCalls == 2,
                "same profile can be polled again only after transport cleanup completes");
        }
    }
    finally
    {
        if (Directory.Exists(productionTimeoutRoot))
        {
            Directory.Delete(productionTimeoutRoot, recursive: true);
        }
    }

    var productionHardStopRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-production-hard-stop-{Guid.NewGuid():N}");
    try
    {
        var productionHardStopRegistry = new AccountRegistry(
            productionHardStopRoot);
        var productionHardStopProfile =
            productionHardStopRegistry.CreatePendingProfile();
        var hardStopTransport = new HardStopTrackingQuotaTransport();
        var hardStopFactoryCalls = 0;
        var hardStopReader = new AccountQuotaAppServerClient(
            (_, _) =>
            {
                Interlocked.Increment(ref hardStopFactoryCalls);
                return Task.FromResult<IJsonRpcTransport>(hardStopTransport);
            });
        await using (var hardStopCoordinator = new MultiAccountQuotaCoordinator(
                         productionHardStopRegistry,
                         hardStopReader,
                         maxConcurrentQueries: 1,
                         nowProvider: () => windowNow,
                         profilePollTimeout: TimeSpan.FromMilliseconds(250),
                         profilePollShutdownTimeout: TimeSpan.FromSeconds(1)))
        {
            await hardStopCoordinator.RefreshAsync();
            var hardStopAccount = hardStopCoordinator.Current.Accounts
                .Single(account => account.Profile.ProfileId ==
                                   productionHardStopProfile.ProfileId);
            Check(
                hardStopFactoryCalls == 1 &&
                hardStopTransport.HardStopCount == 1 &&
                hardStopTransport.DisposeCount == 1 &&
                hardStopAccount.Status == AccountFleetStatus.QueryFailed &&
                hardStopAccount.IsStale,
                "production timeout invokes hard-stop and confirms transport disposal");
        }
    }
    finally
    {
        if (Directory.Exists(productionHardStopRoot))
        {
            Directory.Delete(productionHardStopRoot, recursive: true);
        }
    }

    var productionBoundedRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-production-bounded-{Guid.NewGuid():N}");
    try
    {
        var productionBoundedRegistry = new AccountRegistry(productionBoundedRoot);
        for (var index = 0; index < 6; index++)
        {
            productionBoundedRegistry.CreatePendingProfile();
        }

        var liveProductionTransports = 0;
        var maxLiveProductionTransports = 0;
        var productionBoundedFactoryCalls = 0;
        var productionBoundedReader = new AccountQuotaAppServerClient(
            (_, _) =>
            {
                Interlocked.Increment(ref productionBoundedFactoryCalls);
                var transport = new BlockingQuotaTransport(
                    onStarted: () =>
                    {
                        var live = Interlocked.Increment(
                            ref liveProductionTransports);
                        while (true)
                        {
                            var previous = Volatile.Read(
                                ref maxLiveProductionTransports);
                            if (live <= previous ||
                                Interlocked.CompareExchange(
                                    ref maxLiveProductionTransports,
                                    live,
                                    previous) == previous)
                            {
                                break;
                            }
                        }
                    },
                    onDisposed: () =>
                        Interlocked.Decrement(ref liveProductionTransports));
                return Task.FromResult<IJsonRpcTransport>(transport);
            });
        await using (var productionBoundedCoordinator =
                     new MultiAccountQuotaCoordinator(
                         productionBoundedRegistry,
                         productionBoundedReader,
                         maxConcurrentQueries: 2,
                         nowProvider: () => windowNow,
                         profilePollTimeout: TimeSpan.FromMilliseconds(35),
                         profilePollShutdownTimeout: TimeSpan.FromSeconds(1)))
        {
            await productionBoundedCoordinator.RefreshAsync();
            Check(
                productionBoundedFactoryCalls == 6 &&
                maxLiveProductionTransports <= 2 &&
                liveProductionTransports == 0,
                "production App Server transports stay within maxConcurrentQueries");
        }
    }
    finally
    {
        if (Directory.Exists(productionBoundedRoot))
        {
            Directory.Delete(productionBoundedRoot, recursive: true);
        }
    }

    var removalRegistryRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-removal-{Guid.NewGuid():N}");
    try
    {
        var removalRegistry = new AccountRegistry(removalRegistryRoot);
        var removalProfile = removalRegistry.CreatePendingProfile();
        var pollStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var pollCancelled = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var removalReader = new DelegateAccountQuotaReader(
            async (_, cancellationToken) =>
            {
                pollStarted.TrySetResult(true);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    pollCancelled.TrySetResult(true);
                    throw;
                }

                return new AccountQuotaReadResult();
            });
        await using (var removalCoordinator = new MultiAccountQuotaCoordinator(
                         removalRegistry,
                         removalReader,
                         profilePollTimeout: TimeSpan.FromSeconds(5),
                         profilePollShutdownTimeout: TimeSpan.FromSeconds(1)))
        {
            var refreshTask = removalCoordinator.RefreshAsync();
            await pollStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
            var removalResult = await removalCoordinator.RemoveAccountAsync(
                removalProfile.ProfileId);
            await pollCancelled.Task.WaitAsync(TimeSpan.FromSeconds(1));
            await refreshTask;
            Check(
                removalResult.Succeeded &&
                removalResult.HomeDeletionConfirmed &&
                removalRegistry.Find(removalProfile.ProfileId) is null &&
                !Directory.Exists(removalProfile.CodexHomePath),
                "account removal stops the in-flight poll before deleting its CODEX_HOME");
        }
    }
    finally
    {
        if (Directory.Exists(removalRegistryRoot))
        {
            Directory.Delete(removalRegistryRoot, recursive: true);
        }
    }

    var readOnlyRemovalRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-readonly-removal-{Guid.NewGuid():N}");
    var readOnlyPackFile = Path.Combine(
        readOnlyRemovalRoot,
        "placeholder.idx");
    try
    {
        var readOnlyRegistry = new AccountRegistry(readOnlyRemovalRoot);
        var readOnlyProfile = readOnlyRegistry.CreatePendingProfile();
        readOnlyPackFile = Path.Combine(
            readOnlyProfile.CodexHomePath,
            ".tmp",
            "plugins-clone-test",
            ".git",
            "objects",
            "pack",
            "pack-test.idx");
        Directory.CreateDirectory(Path.GetDirectoryName(readOnlyPackFile)!);
        await File.WriteAllTextAsync(readOnlyPackFile, "pack");
        File.SetAttributes(
            readOnlyPackFile,
            File.GetAttributes(readOnlyPackFile) | FileAttributes.ReadOnly);

        await using (var readOnlyCoordinator =
                     new MultiAccountQuotaCoordinator(
                         readOnlyRegistry,
                         quotaReader: null))
        {
            var readOnlyResult = await readOnlyCoordinator.RemoveAccountAsync(
                readOnlyProfile.ProfileId);
            Check(
                readOnlyResult.Succeeded &&
                readOnlyResult.HomeDeletionConfirmed &&
                readOnlyRegistry.Find(readOnlyProfile.ProfileId) is null &&
                !readOnlyRegistry.IsRemovalPending(readOnlyProfile.ProfileId) &&
                !Directory.Exists(readOnlyProfile.CodexHomePath),
                "account removal clears read-only Git pack attributes before deleting its CODEX_HOME");
        }
    }
    finally
    {
        if (File.Exists(readOnlyPackFile))
        {
            File.SetAttributes(readOnlyPackFile, FileAttributes.Normal);
        }

        if (Directory.Exists(readOnlyRemovalRoot))
        {
            Directory.Delete(readOnlyRemovalRoot, recursive: true);
        }
    }

    var cleanupFailureRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-cleanup-failure-{Guid.NewGuid():N}");
    try
    {
        var cleanupRegistry = new AccountRegistry(
            cleanupFailureRoot,
            _ => false);
        var cleanupProfile = cleanupRegistry.CreatePendingProfile();
        var cleanupAuthPath = Path.Combine(
            cleanupProfile.CodexHomePath,
            "auth.json");
        await File.WriteAllTextAsync(cleanupAuthPath, "{\"tokens\":{}}");
        await using (var cleanupCoordinator = new MultiAccountQuotaCoordinator(
                         cleanupRegistry,
                         quotaReader: null))
        {
            var cleanupResult = await cleanupCoordinator.RemoveAccountAsync(
                cleanupProfile.ProfileId);
            var cleanupSnapshot = cleanupCoordinator.Current.Accounts
                .Single(account => account.Profile.ProfileId ==
                                   cleanupProfile.ProfileId);
            Check(
                !cleanupResult.Succeeded &&
                cleanupResult.Status == AccountRemovalStatus.CleanupPending &&
                cleanupRegistry.Find(cleanupProfile.ProfileId) is not null &&
                cleanupRegistry.IsRemovalPending(cleanupProfile.ProfileId) &&
                File.Exists(cleanupAuthPath) &&
                cleanupSnapshot.Status == AccountFleetStatus.CleanupPending,
                "cleanup failure remains visible and never reports successful removal");
        }
    }
    finally
    {
        if (Directory.Exists(cleanupFailureRoot))
        {
            Directory.Delete(cleanupFailureRoot, recursive: true);
        }
    }

    var boundedRegistryRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-bounded-{Guid.NewGuid():N}");
    try
    {
        var boundedRegistry = new AccountRegistry(boundedRegistryRoot);
        for (var index = 0; index < 8; index++)
        {
            boundedRegistry.CreatePendingProfile();
        }

        var activeQueries = 0;
        var maxObservedQueries = 0;
        var boundedReader = new DelegateAccountQuotaReader(
            async (profile, cancellationToken) =>
            {
                var active = Interlocked.Increment(ref activeQueries);
                while (true)
                {
                    var previousMaximum = Volatile.Read(ref maxObservedQueries);
                    if (active <= previousMaximum ||
                        Interlocked.CompareExchange(
                            ref maxObservedQueries,
                            active,
                            previousMaximum) == previousMaximum)
                    {
                        break;
                    }
                }

                try
                {
                    await Task.Delay(25, cancellationToken);
                    return new AccountQuotaReadResult
                    {
                        Account = new AccountSnapshot
                        {
                            Authenticated = true,
                            AccountId = $"bounded-{profile.ProfileId:N}",
                            Email = $"{profile.ProfileId:N}@example.com"
                        }
                    };
                }
                finally
                {
                    Interlocked.Decrement(ref activeQueries);
                }
            });
        await using var boundedCoordinator = new MultiAccountQuotaCoordinator(
            boundedRegistry,
            boundedReader,
            maxConcurrentQueries: 2,
            nowProvider: () => windowNow);
        await boundedCoordinator.RefreshAsync();
        Check(
            maxObservedQueries <= 2 &&
            boundedCoordinator.Current.Accounts.Count == 8 &&
            boundedCoordinator.Current.Diagnostics.MaxConcurrentQueries == 2,
            "fleet polling bounds concurrent account reads while retaining all profiles");
    }
    finally
    {
        if (Directory.Exists(boundedRegistryRoot))
        {
            Directory.Delete(boundedRegistryRoot, recursive: true);
        }
    }

    var identityRegistryRoot = Path.Combine(
        Path.GetTempPath(),
        $"YeonsikPresence-account-fleet-identity-{Guid.NewGuid():N}");
    try
    {
        var identityRegistry = new AccountRegistry(identityRegistryRoot);
        var identityProfile = identityRegistry.CreatePendingProfile();
        var identityReader = new DelegateAccountQuotaReader(
            (_, _) => Task.FromResult(new AccountQuotaReadResult
            {
                Account = new AccountSnapshot { Authenticated = true },
                RateLimits = new RateLimitCollection
                {
                    Fallback = new RateLimitSnapshot
                    {
                        LimitId = "codex",
                        Primary = new RateLimitWindow
                        {
                            UsedPercent = 25,
                            WindowDurationMins = 300
                        }
                    }
                }
            }));
        await using var identityCoordinator = new MultiAccountQuotaCoordinator(
            identityRegistry,
            identityReader,
            nowProvider: () => windowNow);
        await identityCoordinator.RefreshAsync();
        var identitySnapshot = identityCoordinator.Current.Accounts.Single();
        Check(
            identitySnapshot.Status == AccountFleetStatus.IdentityUnavailable &&
            identityRegistry.Find(identityProfile.ProfileId)?.IsPending == true,
            "missing stable account identity fails closed without registering the profile");
    }
    finally
    {
        if (Directory.Exists(identityRegistryRoot))
        {
            Directory.Delete(identityRegistryRoot, recursive: true);
        }
    }
}
finally
{
    if (Directory.Exists(fleetRegistryRoot))
    {
        Directory.Delete(fleetRegistryRoot, recursive: true);
    }
}

var independentAuthRoot = Path.Combine(
    Path.GetTempPath(),
    $"YeonsikPresence-account-fleet-independent-auth-{Guid.NewGuid():N}");
try
{
    var defaultAuthDirectory = Path.Combine(independentAuthRoot, "default");
    var monitorRegistryRoot = Path.Combine(independentAuthRoot, "fleet");
    Directory.CreateDirectory(defaultAuthDirectory);
    var defaultAuthPath = Path.Combine(defaultAuthDirectory, "auth.json");
    await File.WriteAllTextAsync(defaultAuthPath, "default-auth-v1");

    var independentRegistry = new AccountRegistry(monitorRegistryRoot);
    var independentProfile = independentRegistry.CreateIndependentProfile();
    var monitorAuthPath = Path.Combine(
        independentProfile.CodexHomePath,
        "auth.json");
    Check(
        !File.Exists(monitorAuthPath) &&
        !string.Equals(
            Path.GetFullPath(defaultAuthPath),
            Path.GetFullPath(monitorAuthPath),
            StringComparison.OrdinalIgnoreCase),
        "independent monitoring profile starts without copying default auth");

    await File.WriteAllTextAsync(monitorAuthPath, "monitor-auth-v1");
    await File.WriteAllTextAsync(defaultAuthPath, "default-auth-v2");
    File.Delete(defaultAuthPath);
    Check(
        File.Exists(monitorAuthPath) &&
        await File.ReadAllTextAsync(monitorAuthPath) == "monitor-auth-v1",
        "default auth changes or removal do not affect monitor auth");
}
finally
{
    if (Directory.Exists(independentAuthRoot))
    {
        Directory.Delete(independentAuthRoot, recursive: true);
    }
}

var quotaTestNow = DateTimeOffset.Parse(
    "2026-09-01T03:00:00+09:00",
    System.Globalization.CultureInfo.InvariantCulture);
var quotaPersistenceRoot = Path.Combine(
    Path.GetTempPath(),
    $"YeonsikPresence-account-fleet-quota-persistence-{Guid.NewGuid():N}");
try
{
    var persistenceNow = quotaTestNow;
    var persistenceRegistry = new AccountRegistry(quotaPersistenceRoot);
    var persistenceProfile = persistenceRegistry.CreatePendingProfile();
    var authenticationFailure = false;
    var usedPercent = 35d;
    var successfulAt = persistenceNow;

    AccountQuotaReadResult ReadPersistenceAccount(
        CodexAccountProfile profile,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (authenticationFailure)
        {
            return new AccountQuotaReadResult
            {
                Account = new AccountSnapshot
                {
                    Authenticated = false
                },
                AuthenticationFailure = true
            };
        }

        return new AccountQuotaReadResult
        {
            Account = new AccountSnapshot
            {
                Authenticated = true,
                AccountId = "persistent-account",
                Email = "persistent@example.com",
                PlanType = "plus",
                AccountType = "chatgpt"
            },
            RateLimits = new RateLimitCollection
            {
                Fallback = new RateLimitSnapshot
                {
                    LimitId = "codex",
                    Primary = new RateLimitWindow
                    {
                        UsedPercent = usedPercent,
                        WindowDurationMins = QuotaWindowMapper.FiveHourWindowMinutes,
                        ResetsAtUnixSeconds = persistenceNow
                            .AddMinutes(5)
                            .ToUnixTimeSeconds()
                    },
                    Secondary = new RateLimitWindow
                    {
                        UsedPercent = 12,
                        WindowDurationMins = QuotaWindowMapper.WeeklyWindowMinutes,
                        ResetsAtUnixSeconds = persistenceNow
                            .AddDays(2)
                            .ToUnixTimeSeconds()
                    }
                },
                ResetCredits = new ResetCreditCollection
                {
                    AvailableCount = 2,
                    Credits =
                    [
                        new ResetCreditSnapshot
                        {
                            Status = "available",
                            ExpiresAtUnixSeconds = persistenceNow
                                .AddDays(1)
                                .ToUnixTimeSeconds()
                        }
                    ]
                }
            }
        };
    }

    await using (var persistenceCoordinator = new MultiAccountQuotaCoordinator(
                     persistenceRegistry,
                     new DelegateAccountQuotaReader(
                         (profile, cancellationToken) =>
                             Task.FromResult(ReadPersistenceAccount(profile, cancellationToken))),
                     nowProvider: () => persistenceNow))
    {
        await persistenceCoordinator.RefreshAsync();
        var saved = persistenceCoordinator.Current.Accounts.Single();
        var persistedJson = await File.ReadAllTextAsync(
            persistenceCoordinator.QuotaSnapshotPath);
        Check(
            saved.Status == AccountFleetStatus.Connected &&
            !saved.IsStale &&
            saved.FiveHour?.UsedPercent == 35 &&
            saved.Weekly?.UsedPercent == 12 &&
            saved.ResetCredits?.AvailableCount == 2 &&
            new QuotaSnapshotStore(quotaPersistenceRoot).Load().Count == 1 &&
            !persistedJson.Contains("access_token", StringComparison.OrdinalIgnoreCase) &&
            !persistedJson.Contains("refresh_token", StringComparison.OrdinalIgnoreCase) &&
            !persistedJson.Contains("cookie", StringComparison.OrdinalIgnoreCase) &&
            !persistedJson.Contains("auth.json", StringComparison.OrdinalIgnoreCase) &&
            Directory.GetFiles(quotaPersistenceRoot, "*.tmp").Length == 0,
            "successful quota poll persists only non-secret data with atomic cache replacement");

        authenticationFailure = true;
        persistenceNow = persistenceNow.AddMinutes(10);
        await persistenceCoordinator.RefreshAsync();
        var failed = persistenceCoordinator.Current.Accounts.Single();
        Check(
            failed.Status == AccountFleetStatus.AuthenticationRequired &&
            failed.IsStale &&
            failed.FiveHour?.UsedPercent == 35 &&
            failed.Weekly?.UsedPercent == 12 &&
            failed.ResetCredits?.AvailableCount == 2 &&
            failed.LastSuccessfulQueryAt == successfulAt,
            "authentication failure preserves the previous quota and successful-query timestamp");
    }

    var restartedRegistry = new AccountRegistry(quotaPersistenceRoot);
    await using (var restartedCoordinator = new MultiAccountQuotaCoordinator(
                     restartedRegistry,
                     new DelegateAccountQuotaReader(
                         (profile, cancellationToken) =>
                             Task.FromResult(ReadPersistenceAccount(profile, cancellationToken))),
                     nowProvider: () => persistenceNow))
    {
        var hydrated = restartedCoordinator.Current.Accounts.Single();
        Check(
            hydrated.IsStale &&
            hydrated.LastSuccessfulQueryAt == successfulAt &&
            hydrated.FiveHour?.UsedPercent == 35 &&
            hydrated.Weekly?.UsedPercent == 12 &&
            hydrated.ResetCredits?.AvailableCount == 2 &&
            hydrated.Account?.Email == "persistent@example.com",
            "coordinator hydrates matching cache before the first server poll");

        authenticationFailure = false;
        usedPercent = 48;
        persistenceNow = persistenceNow.AddMinutes(1);
        await restartedCoordinator.RefreshAsync();
        var reauthenticated = restartedCoordinator.Current.Accounts.Single();
        Check(
            reauthenticated.Status == AccountFleetStatus.Connected &&
            !reauthenticated.IsStale &&
            reauthenticated.FiveHour?.UsedPercent == 48 &&
            reauthenticated.LastSuccessfulQueryAt == persistenceNow &&
            new QuotaSnapshotStore(quotaPersistenceRoot)
                .Load()
                .Single()
                .FiveHour?.UsedPercent == 48,
            "successful reauthentication replaces stale data and refreshes the persistent snapshot");

        var removal = await restartedCoordinator.RemoveAccountAsync(
            persistenceProfile.ProfileId);
        Check(
            removal.Succeeded &&
            new QuotaSnapshotStore(quotaPersistenceRoot).Load().Count == 0,
            "removing a profile removes its persisted quota snapshot");
    }
}
finally
{
    if (Directory.Exists(quotaPersistenceRoot))
    {
        Directory.Delete(quotaPersistenceRoot, recursive: true);
    }
}

var identityMismatchRoot = Path.Combine(
    Path.GetTempPath(),
    $"YeonsikPresence-account-fleet-quota-identity-{Guid.NewGuid():N}");
try
{
    var identityRegistry = new AccountRegistry(identityMismatchRoot);
    var identityProfile = identityRegistry.CreatePendingProfile();
    var identityBinding = identityRegistry.BindAuthenticatedAccount(
        identityProfile.ProfileId,
        new AccountSnapshot
        {
            Authenticated = true,
            AccountId = "current-account",
            Email = "current@example.com"
        });
    var currentProfile = identityBinding.Profile!;
    var mismatchedCacheProfile = currentProfile with
    {
        IdentityFingerprint = "different-identity-fingerprint"
    };
    var identityStore = new QuotaSnapshotStore(identityMismatchRoot);
    Check(
        identityStore.TrySave(new QuotaAccountSnapshot
        {
            Profile = mismatchedCacheProfile,
            FiveHour = new QuotaWindowSnapshot
            {
                Kind = QuotaWindowKind.FiveHour,
                UsedPercent = 91
            },
            LastSuccessfulQueryAt = quotaTestNow
        }),
        "test setup writes a mismatched identity cache");

    await using var identityMismatchCoordinator =
        new MultiAccountQuotaCoordinator(
            identityRegistry,
            new DelegateAccountQuotaReader(
                (_, _) => Task.FromResult(new AccountQuotaReadResult())),
            nowProvider: () => quotaTestNow);
    var identityMismatchSnapshot =
        identityMismatchCoordinator.Current.Accounts.Single();
    Check(
        identityMismatchSnapshot.FiveHour is null &&
        !identityMismatchSnapshot.IsStale &&
        new QuotaSnapshotStore(identityMismatchRoot).Load().Count == 0,
        "identity-mismatched cache is not hydrated and is removed");
}
finally
{
    if (Directory.Exists(identityMismatchRoot))
    {
        Directory.Delete(identityMismatchRoot, recursive: true);
    }
}

var runtimeIdentityRoot = Path.Combine(
    Path.GetTempPath(),
    $"YeonsikPresence-account-fleet-runtime-identity-{Guid.NewGuid():N}");
try
{
    var runtimeIdentityRegistry = new AccountRegistry(runtimeIdentityRoot);
    var runtimeIdentityProfile = runtimeIdentityRegistry.CreatePendingProfile();
    var runtimeIdentityVersion = 0;
    var runtimeIdentityReader = new DelegateAccountQuotaReader(
        (_, _) =>
        {
            var accountId = runtimeIdentityVersion == 0
                ? "runtime-old-account"
                : "runtime-new-account";
            return Task.FromResult(new AccountQuotaReadResult
            {
                Account = new AccountSnapshot
                {
                    Authenticated = true,
                    AccountId = accountId,
                    Email = $"{accountId}@example.com"
                },
                RateLimits = new RateLimitCollection
                {
                    Fallback = new RateLimitSnapshot
                    {
                        LimitId = "codex",
                        Primary = new RateLimitWindow
                        {
                            UsedPercent = runtimeIdentityVersion == 0 ? 21 : 88,
                            WindowDurationMins = QuotaWindowMapper.FiveHourWindowMinutes
                        }
                    }
                }
            });
        });

    await using var runtimeIdentityCoordinator =
        new MultiAccountQuotaCoordinator(
            runtimeIdentityRegistry,
            runtimeIdentityReader,
            nowProvider: () => quotaTestNow);
    await runtimeIdentityCoordinator.RefreshAsync();
    runtimeIdentityVersion = 1;
    await runtimeIdentityCoordinator.RefreshAsync();
    var runtimeIdentitySnapshot =
        runtimeIdentityCoordinator.Current.Accounts.Single();
    Check(
        runtimeIdentitySnapshot.Status == AccountFleetStatus.IdentityConflict &&
        runtimeIdentitySnapshot.IsStale &&
        runtimeIdentitySnapshot.FiveHour is null &&
        runtimeIdentitySnapshot.LastSuccessfulQueryAt is null &&
        new QuotaSnapshotStore(runtimeIdentityRoot).Load().Count == 0,
        "runtime identity changes do not reuse or persist the previous account quota");
}
finally
{
    if (Directory.Exists(runtimeIdentityRoot))
    {
        Directory.Delete(runtimeIdentityRoot, recursive: true);
    }
}

var corruptedQuotaCacheRoot = Path.Combine(
    Path.GetTempPath(),
    $"YeonsikPresence-account-fleet-quota-corrupt-{Guid.NewGuid():N}");
try
{
    var corruptedRegistry = new AccountRegistry(corruptedQuotaCacheRoot);
    var corruptedProfile = corruptedRegistry.CreatePendingProfile();
    var corruptedBinding = corruptedRegistry.BindAuthenticatedAccount(
        corruptedProfile.ProfileId,
        new AccountSnapshot
        {
            Authenticated = true,
            AccountId = "corrupt-cache-account",
            Email = "corrupt@example.com"
        });
    var corruptedStore = new QuotaSnapshotStore(corruptedQuotaCacheRoot);
    Directory.CreateDirectory(corruptedQuotaCacheRoot);
    await File.WriteAllTextAsync(corruptedStore.FilePath, "{ definitely not json");
    await using var corruptedCoordinator = new MultiAccountQuotaCoordinator(
        corruptedRegistry,
        new DelegateAccountQuotaReader(
            (_, _) => Task.FromResult(new AccountQuotaReadResult())),
        nowProvider: () => quotaTestNow);
    Check(
        corruptedCoordinator.Current.Accounts.Count == 1 &&
        !corruptedCoordinator.Current.Accounts.Single().IsStale,
        "corrupted quota cache is ignored without blocking startup");
}
finally
{
    if (Directory.Exists(corruptedQuotaCacheRoot))
    {
        Directory.Delete(corruptedQuotaCacheRoot, recursive: true);
    }
}

var quotaStorageFailureRoot = Path.Combine(
    Path.GetTempPath(),
    $"YeonsikPresence-account-fleet-quota-storage-failure-{Guid.NewGuid():N}");
try
{
    var storageFailureRegistry = new AccountRegistry(quotaStorageFailureRoot);
    var storageFailureProfile = storageFailureRegistry.CreatePendingProfile();
    var storageFailureStore = new QuotaSnapshotStore(
        quotaStorageFailureRoot);
    Directory.CreateDirectory(storageFailureStore.FilePath);
    var storageFailureReader = new DelegateAccountQuotaReader(
        (_, _) => Task.FromResult(new AccountQuotaReadResult
        {
            Account = new AccountSnapshot
            {
                Authenticated = true,
                AccountId = "storage-failure-account",
                Email = "storage-failure@example.com"
            },
            RateLimits = new RateLimitCollection
            {
                Fallback = new RateLimitSnapshot
                {
                    LimitId = "codex",
                    Primary = new RateLimitWindow
                    {
                        UsedPercent = 27,
                        WindowDurationMins = QuotaWindowMapper.FiveHourWindowMinutes
                    }
                }
            }
        }));
    await using var storageFailureCoordinator =
        new MultiAccountQuotaCoordinator(
            storageFailureRegistry,
            storageFailureReader,
            quotaSnapshotStore: storageFailureStore,
            nowProvider: () => quotaTestNow);

    await storageFailureCoordinator.RefreshAsync();
    var storageFailureSnapshot =
        storageFailureCoordinator.Current.Accounts.Single();
    Check(
        storageFailureSnapshot.Status == AccountFleetStatus.Connected &&
        storageFailureSnapshot.FiveHour?.UsedPercent == 27 &&
        storageFailureCoordinator.Current.Diagnostics.LastError?
            .Contains("quota snapshot 저장 실패", StringComparison.Ordinal) == true &&
        storageFailureCoordinator.Current.Notice?
            .Contains("사용량 polling은 계속됩니다", StringComparison.Ordinal) == true,
        "quota snapshot write failure is diagnosed while polling continues");

    var storageFailureRemoval = await storageFailureCoordinator.RemoveAccountAsync(
        storageFailureProfile.ProfileId);
    Check(
        storageFailureRemoval.Succeeded &&
        storageFailureCoordinator.Current.Diagnostics.LastError?
            .Contains("quota snapshot 삭제 실패", StringComparison.Ordinal) == true &&
        storageFailureCoordinator.Current.Notice?
            .Contains("사용량 polling은 계속됩니다", StringComparison.Ordinal) == true,
        "quota snapshot remove failure is diagnosed without blocking account cleanup");
}
finally
{
    if (Directory.Exists(quotaStorageFailureRoot))
    {
        Directory.Delete(quotaStorageFailureRoot, recursive: true);
    }
}

var resetCreditAuthDirectory = Path.Combine(
    Path.GetTempPath(),
    $"YeonsikPresence-reset-credit-{Guid.NewGuid():N}");
Directory.CreateDirectory(resetCreditAuthDirectory);
var resetCreditAuthPath = Path.Combine(
    resetCreditAuthDirectory,
    "auth.json");
await File.WriteAllTextAsync(
    resetCreditAuthPath,
    """
    {
      "tokens": {
        "access_token": "test-access-token",
        "refresh_token": "must-not-be-used",
        "account_id": "test-account-id"
      }
    }
    """);
try
{
    var resetCreditHandler = new RecordingResetCreditHttpHandler(
        _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                {
                  "available_count": 2,
                  "reset_credits": [
                    {
                      "id": "opaque-one",
                      "status": "available",
                      "title": "Full reset",
                      "granted_at": "2026-07-01T19:54:14Z",
                      "expires_at": "2026-07-31T19:54:14Z"
                    },
                    {
                      "id": "opaque-two",
                      "status": "available",
                      "title": "Full reset",
                      "granted_at": "2026-07-13T17:35:04Z",
                      "expires_at": "2026-08-12T17:35:04Z"
                    }
                  ]
                }
                """)
        });
    using var resetCreditHttpClient = new HttpClient(resetCreditHandler);
    await using (var resetCreditClient = new ChatGptResetCreditClient(
                     resetCreditHttpClient,
                     resetCreditAuthPath))
    {
        var resetCreditDetails =
            await resetCreditClient.GetResetCreditsAsync();
        Check(
            resetCreditDetails?.AvailableCount == 2 &&
            resetCreditDetails.Credits?.Count == 2 &&
            resetCreditDetails.Credits.All(
                credit =>
                    credit.Status == "available" &&
                    credit.Title == "Full reset" &&
                    credit.GrantedAtUnixSeconds is not null &&
                    credit.ExpiresAtUnixSeconds is not null),
            "authenticated reset-credit details parsed without retaining opaque ids");
        Check(
            resetCreditDetails?.Credits?[0].ExpiresAtUnixSeconds ==
            DateTimeOffset.Parse(
                "2026-07-31T19:54:14Z",
                System.Globalization.CultureInfo.InvariantCulture)
            .ToUnixTimeSeconds(),
            "ISO UTC reset-credit expiry converts to the exact instant");
        Check(
            !typeof(ResetCreditSnapshot)
                .GetProperties()
                .Any(property => property.Name == "Id"),
            "reset-credit snapshots cannot retain opaque ids");
        Check(
            resetCreditHandler.RequestedUri?.AbsoluteUri ==
            "https://chatgpt.com/backend-api/wham/rate-limit-reset-credits" &&
            resetCreditHandler.HadBearerAuthorization &&
            resetCreditHandler.HadAccountHeader &&
            !resetCreditHandler.HadCookieHeader,
            "reset-credit request uses bearer and account headers without cookies");
        Check(
            resetCreditClient.LastHttpStatusCode == 200 &&
            resetCreditClient.Status == "정확한 만료 2건" &&
            resetCreditClient.LastError is null,
            "successful reset-credit detail lookup exposes safe diagnostics");
    }

    var unauthorizedHandler = new RecordingResetCreditHttpHandler(
        _ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
    using var unauthorizedHttpClient = new HttpClient(unauthorizedHandler);
    await using (var unauthorizedClient = new ChatGptResetCreditClient(
                     unauthorizedHttpClient,
                     resetCreditAuthPath))
    {
        string? unauthorizedMessage = null;
        try
        {
            await unauthorizedClient.GetResetCreditsAsync();
        }
        catch (UnauthorizedAccessException ex)
        {
            unauthorizedMessage = ex.Message;
        }

        Check(
            unauthorizedClient.LastHttpStatusCode == 401 &&
            unauthorizedClient.Status.Contains(
                "HTTP 401",
                StringComparison.Ordinal) &&
            unauthorizedMessage?.Contains(
                "자격 증명",
                StringComparison.Ordinal) == true &&
            !unauthorizedMessage.Contains(
                "test-access-token",
                StringComparison.Ordinal),
            "HTTP 401 reports stale credentials without disclosing the token");
    }
}
finally
{
    if (File.Exists(resetCreditAuthPath))
    {
        File.Delete(resetCreditAuthPath);
    }

    if (Directory.Exists(resetCreditAuthDirectory))
    {
        Directory.Delete(resetCreditAuthDirectory);
    }
}

const string usageJson = """
{
  "summary": {
    "lifetimeTokens": 1000,
    "peakDailyTokens": 300,
    "longestRunningTurnSec": 120,
    "currentStreakDays": 2,
    "longestStreakDays": 5
  },
  "dailyUsageBuckets": [
    { "startDate": "2026-07-25", "tokens": 10 },
    { "startDate": "2026-07-30", "tokens": 20 },
    { "startDate": "2026-07-31", "tokens": 30 }
  ]
}
""";
Check(
    CodexDataParser.TryParseUsage(usageJson, out var usage, out _),
    "account usage JSON parsed");
Check(usage?.LifetimeTokens == 1000, "lifetime tokens parsed");
Check(
    usage?.GetTodayTokens(new DateOnly(2026, 7, 31)) == 30,
    "today usage calculated from buckets");
Check(
    usage?.GetLastSevenDaysTokens(new DateOnly(2026, 7, 31)) == 60,
    "seven-day usage calculated from buckets");
Check(
    CodexDataParser.TryParseUsage(
        """{"summary":{"lifetimeTokens":null},"dailyUsageBuckets":null}""",
    out var nullUsage,
        out _) &&
    nullUsage?.LifetimeTokens is null &&
    nullUsage?.DailyUsageBuckets is null,
    "missing usage remains unknown");

// Thread state, goal, and pagination semantics.
const string threadJson = """
{
  "data": [
    {
      "id": "persisted",
      "name": "Persisted task",
      "cwd": "C:\\Repo\\Persisted",
      "path": "C:\\Sessions\\persisted.jsonl",
      "status": { "type": "notLoaded" },
      "createdAt": 1785450000,
      "updatedAt": 1785450100
    },
    {
      "id": "active",
      "preview": "Active task",
      "cwd": "C:\\Repo\\Active",
      "status": { "type": "active", "activeFlags": ["waitingOnApproval"] },
      "createdAt": 1785450000,
      "updatedAt": 1785450100
    }
  ],
  "nextCursor": null
}
""";
Check(
    CodexDataParser.TryParseThreadList(threadJson, out var threadPage, out _),
    "thread list parsed");
var persistedTask = threadPage?.Snapshots.Single(task => task.Id == "persisted");
var listedActiveTask = threadPage?.Snapshots.Single(task => task.Id == "active");
Check(
    persistedTask?.Status == ControlTowerTaskStatus.Unknown &&
    persistedTask.Confidence == DataConfidence.Persisted,
    "notLoaded remains persisted unknown");
Check(
    persistedTask?.Project is null &&
    persistedTask?.Cwd == @"C:\Repo\Persisted" &&
    persistedTask?.ThreadPath == @"C:\Sessions\persisted.jsonl",
    "cwd and thread path are preserved without inventing a project name");
Check(
    listedActiveTask?.Status == ControlTowerTaskStatus.ApprovalRequired,
    "approval flag mapped");
Check(
    listedActiveTask?.Confidence == DataConfidence.Persisted,
    "list status alone is not live");
Check(
    listedActiveTask?.UsedTokens is null &&
    listedActiveTask?.TokenBudget is null,
    "missing goal tokens remain unknown");
Check(
    CodexDataParser.TryParseGoal(
        """{"goal":null}""",
        out var absentGoal,
        out _) &&
    absentGoal is null,
    "absent goal remains null");
Check(
    CodexDataParser.TryParseGoal(
        """{"goal":{"threadId":"active","objective":"Ship","status":"active","tokenBudget":500,"tokensUsed":125,"timeUsedSeconds":60}}""",
        out var parsedGoal,
        out _) &&
    parsedGoal?.ProgressPercent == 25,
    "goal usage parsed without invention");
Check(
    CodexDataParser.TryParseGoal(
        """{"goal":{"threadId":"active","objective":"Wait","status":"paused","tokensUsed":125,"timeUsedSeconds":60}}""",
        out var pausedGoal,
        out _) &&
    pausedGoal?.Status == GoalStatus.Paused,
    "paused goal status remains paused");

// Real cloud-list wrapper shape and conservative metadata parsing.
const string cloudJson = """
{
  "tasks": [
    {
      "id": "task_1",
      "url": "https://chatgpt.com/codex/tasks/task_1",
      "title": "Cloud task",
      "status": "ready",
      "updated_at": "2026-07-09T16:53:08Z",
      "environment_id": null,
      "environment_label": "lab",
      "summary": { "files_changed": 3, "lines_added": 10, "lines_removed": 2 },
      "is_review": true,
      "attempt_total": 1
    }
  ],
  "cursor": null
}
""";
Check(
    CodexCloudParser.TryParse(cloudJson, out var cloudTasks, out _),
    "cloud tasks wrapper parsed");
var cloudTask = cloudTasks?.Single();
Check(
    cloudTask?.Status == ControlTowerTaskStatus.Completed &&
    cloudTask.Confidence == DataConfidence.Cloud,
    "cloud ready status mapped");
Check(
    cloudTask?.UsedTokens is null && cloudTask?.TokenBudget is null,
    "cloud token values are not estimated");
Check(
    cloudTask?.Summary?.Contains("3 files", StringComparison.Ordinal) == true,
    "cloud object summary reduced safely");
Check(
    cloudTask?.Project is null &&
    cloudTask?.ErrorSummary is null,
    "cloud environment and diff summary are not relabeled as project or error");
Check(
    CodexCloudParser.TryParse(
        """{"tasks":[{"id":"partial","summary":{"lines_added":5}}]}""",
        out var partialCloudTasks,
        out _) &&
    partialCloudTasks?.Single().Summary == "+5 lines",
    "cloud partial diff summary does not invent a missing zero value");
Check(
    !CodexCloudParser.TryParse("{bad", out _, out var cloudParseError) &&
    !string.IsNullOrWhiteSpace(cloudParseError),
    "malformed cloud JSON handled");

var cloudCommand = new CodexCliCommand(
    "fake codex",
    "fake-codex",
    Array.Empty<string>());
var duplicateCursorRunner = new FakeCodexCommandRunner(
[
    new CodexCommandResult(0, "--json", string.Empty),
    new CodexCommandResult(0, """{"tasks":[],"cursor":"same"}""", string.Empty),
    new CodexCommandResult(0, """{"tasks":[],"cursor":"same"}""", string.Empty)
]);
var duplicateCursorClient = new CodexCloudClient(
    cloudCommand,
    duplicateCursorRunner);
await duplicateCursorClient.GetTasksAsync();
Check(
    duplicateCursorClient.Status == "Cloud 페이지네이션 오류" &&
    !string.IsNullOrWhiteSpace(duplicateCursorClient.LastError),
    "duplicate cloud cursor remains a visible pagination error");

// JSON-RPC request/response matching, malformed input, EOF, and cancellation.
await using (var fixture = new JsonRpcTransportFixture())
{
    await fixture.Transport.StartAsync();
    var firstTask = fixture.Transport.SendRequestAsync("first");
    var secondTask = fixture.Transport.SendRequestAsync("second");
    var firstRequest = await fixture.Writer.ReadLineAsync();
    var secondRequest = await fixture.Writer.ReadLineAsync();
    var firstId = JsonDocument.Parse(firstRequest).RootElement.GetProperty("id").GetInt64();
    var secondId = JsonDocument.Parse(secondRequest).RootElement.GetProperty("id").GetInt64();
    fixture.Reader.WriteLine(JsonSerializer.Serialize(new
    {
        id = secondId,
        result = new { value = "second" }
    }));
    fixture.Reader.WriteLine(JsonSerializer.Serialize(new
    {
        id = firstId,
        result = new { value = "first" }
    }));
    Check(
        (await firstTask).GetProperty("value").GetString() == "first",
        "JSON-RPC first response matched by id");
    Check(
        (await secondTask).GetProperty("value").GetString() == "second",
        "JSON-RPC out-of-order response matched by id");
}

await using (var fixture = new JsonRpcTransportFixture())
{
    await fixture.Transport.StartAsync();
    var request = fixture.Transport.SendRequestAsync("malformed");
    await fixture.Writer.ReadLineAsync();
    fixture.Reader.WriteLine("{bad");
    await CheckThrowsAsync<JsonException>(
        async () => await request,
        "malformed JSON completes pending request");
}

await using (var fixture = new JsonRpcTransportFixture())
{
    await fixture.Transport.StartAsync();
    var request = fixture.Transport.SendRequestAsync("exit");
    await fixture.Writer.ReadLineAsync();
    fixture.Reader.Complete();
    await CheckThrowsAsync<EndOfStreamException>(
        async () => await request,
        "process stdout exit completes pending request");
}

await using (var fixture = new JsonRpcTransportFixture())
{
    await fixture.Transport.StartAsync();
    using var cancellation = new CancellationTokenSource();
    var request = fixture.Transport.SendRequestAsync(
        "cancel",
        cancellationToken: cancellation.Token);
    await fixture.Writer.ReadLineAsync();
    cancellation.Cancel();
    await CheckThrowsAsync<OperationCanceledException>(
        async () => await request,
        "JSON-RPC request honors cancellation");
}

var commandShell = Environment.GetEnvironmentVariable("ComSpec") ??
                   Path.Combine(Environment.SystemDirectory, "cmd.exe");
JsonRpcTransport? forceKillTransport = null;
var forceKillConfirmed = false;
var forceKillDisposed = false;
var forceKillElapsed = TimeSpan.Zero;
try
{
    forceKillTransport = await JsonRpcTransport.StartProcessAsync(
        new CodexCliCommand("cmd.exe", commandShell, Array.Empty<string>()),
        ["/c", "ping", "127.0.0.1", "-n", "30", ">nul"]);
    await forceKillTransport.StartAsync();
    var forceKillStartedAt = System.Diagnostics.Stopwatch.GetTimestamp();
    forceKillConfirmed = await forceKillTransport.HardStopAsync(
        TimeSpan.FromMilliseconds(100));
    forceKillElapsed = System.Diagnostics.Stopwatch.GetElapsedTime(
        forceKillStartedAt);
    await forceKillTransport.DisposeAsync();
    forceKillDisposed = true;
}
catch
{
    // The assertion below reports any process-start or shutdown failure.
}
finally
{
    if (forceKillTransport is not null && !forceKillDisposed)
    {
        try
        {
            await forceKillTransport.DisposeAsync();
        }
        catch
        {
            // Keep the failure visible through the deterministic assertion.
        }
    }
}
Check(
    forceKillConfirmed &&
    forceKillDisposed &&
    forceKillTransport is not null &&
    !forceKillTransport.IsRunning &&
    forceKillElapsed < TimeSpan.FromSeconds(5),
    "JSON-RPC force-kill confirms process exit and stays bounded");

// App-server bounded chat discovery, goal merge, capability fallback, and Live boundary.
var fakeTransport = new FakeJsonRpcTransport((method, parameters) =>
{
    return method switch
    {
        "initialize" => Json("""{"userAgent":"test"}"""),
        "thread/list" => Json("""
          {
            "data": [
              {"id":"one","name":"One","cwd":"C:\\One","status":{"type":"active","activeFlags":[]},"createdAt":2,"updatedAt":2},
              {"id":"two","name":"Two","cwd":"C:\\Two","status":{"type":"notLoaded"},"createdAt":1,"updatedAt":1}
            ],
            "nextCursor":"ignored"
          }
          """),
        "thread/loaded/list" => Json("""{"data":[]}"""),
        "thread/goal/get" => parameters.GetProperty("threadId").GetString() == "one"
            ? Json("""{"goal":{"threadId":"one","objective":"Finish","status":"active","tokenBudget":1000,"tokensUsed":250,"timeUsedSeconds":30}}""")
            : throw new IOException("one goal could not be read"),
        "account/read" => throw new JsonRpcException(-32601, "method not found"),
        "account/rateLimits/read" => throw new JsonRpcException(-32601, "method not found"),
        "account/usage/read" => throw new JsonRpcException(-32600, "unknown variant"),
        _ => Json("{}")
    };
});
await using (var client = new CodexAppServerClient(
                 _ => Task.FromResult<IJsonRpcTransport>(fakeTransport),
                 "fake codex"))
{
    var singleChatTasks = await client.GetTasksAsync();
    Check(
        singleChatTasks.Count == 1 &&
        singleChatTasks[0].Id == "one",
        "first refresh seeds only the newest interactive chat");
    Check(
        fakeTransport.Requests.Count(request => request.Method == "thread/list") == 1,
        "thread/list does not paginate through historical chats");
    var threadListRequest = fakeTransport.Requests
        .Single(request => request.Method == "thread/list");
    Check(
        threadListRequest.Parameters.GetProperty("limit").GetInt32() == 20 &&
        threadListRequest.Parameters.GetProperty("sortKey").GetString() == "updated_at" &&
        threadListRequest.Parameters.GetProperty("sortDirection").GetString() == "desc" &&
        threadListRequest.Parameters.GetProperty("useStateDbOnly").GetBoolean() &&
        !threadListRequest.Parameters.TryGetProperty("sourceKinds", out _) &&
        !threadListRequest.Parameters.TryGetProperty("cursor", out _),
        "thread/list requests one bounded newest interactive page from the state DB");
    Check(
        fakeTransport.Requests.Count(request => request.Method == "thread/goal/get") == 1,
        "goal lookup is bounded to one chat");
    var goalTask = singleChatTasks.Single();
    Check(
        goalTask.Goal?.Objective == "Finish" &&
        goalTask.UsedTokens == 250 &&
        goalTask.TokenBudget == 1000,
        "thread goal merged into task");
    Check(
        goalTask.Confidence == DataConfidence.Persisted,
        "active list result remains persisted before event");

    fakeTransport.RaiseNotification(
        "thread/status/changed",
        """{"threadId":"one","status":{"type":"active","activeFlags":["waitingOnUserInput"]}}""");
    var liveTasks = await client.GetTasksAsync();
    var liveTask = liveTasks.Single(task => task.Id == "one");
    Check(
        liveTask.Confidence == DataConfidence.Live &&
        liveTask.Status == ControlTowerTaskStatus.InputRequired &&
        liveTask.RawStatus == "active",
        "received status event promotes task to live");

    fakeTransport.RaiseNotification(
        "thread/status/changed",
        """{"threadId":"one","status":{"type":"notLoaded"}}""");
    var notLoadedLiveTask = (await client.GetTasksAsync())
        .Single(task => task.Id == "one");
    Check(
        notLoadedLiveTask.Confidence == DataConfidence.Persisted &&
        notLoadedLiveTask.Status == ControlTowerTaskStatus.Unknown &&
        notLoadedLiveTask.RawStatus == "notLoaded" &&
        notLoadedLiveTask.InputRequired is null &&
        notLoadedLiveTask.ApprovalRequired is null,
        "notLoaded event clears stale live flags without inventing false values");

    fakeTransport.RaiseNotification(
        "turn/started",
        """{"threadId":"one","turn":{"status":"inProgress"}}""");
    var startedTurnTask = (await client.GetTasksAsync())
        .Single(task => task.Id == "one");
    Check(
        startedTurnTask.Status == ControlTowerTaskStatus.Running &&
        startedTurnTask.RawStatus == "turn/inProgress",
        "turn-started status keeps the turn namespace");

    fakeTransport.RaiseNotification(
        "turn/completed",
        """{"threadId":"one","turn":{"status":"completed"}}""");
    var completedLiveTask = (await client.GetTasksAsync())
        .Single(task => task.Id == "one");
    Check(
        completedLiveTask.Status == ControlTowerTaskStatus.Unknown &&
        completedLiveTask.RawStatus == "turn/completed" &&
        completedLiveTask.InputRequired is null &&
        completedLiveTask.ApprovalRequired is null,
        "completed turn does not invent thread or wait state");

    fakeTransport.RaiseNotification(
        "thread/status/changed",
        """{"threadId":"one","status":{"type":"active","activeFlags":["waitingOnApproval"]}}""");
    fakeTransport.RaiseNotification(
        "turn/completed",
        """{"threadId":"one","turn":{"status":"interrupted"}}""");
    var interruptedLiveTask = (await client.GetTasksAsync())
        .Single(task => task.Id == "one");
    Check(
        interruptedLiveTask.Status == ControlTowerTaskStatus.Unknown &&
        interruptedLiveTask.RawStatus == "turn/interrupted" &&
        interruptedLiveTask.InputRequired is null &&
        interruptedLiveTask.ApprovalRequired is null,
        "interrupted turn remains distinct from thread runtime state");

    fakeTransport.RaiseNotification(
        "thread/status/changed",
        """{"threadId":"one","status":{"type":"active","activeFlags":["waitingOnUserInput"]}}""");
    Check(
        (await client.GetTasksAsync())
            .Single(task => task.Id == "one")
            .Confidence == DataConfidence.Live,
        "current connection event marks task live");
    fakeTransport.RaiseNotification(
        "thread/closed",
        """{"threadId":"one"}""");
    var closedThreadTask = (await client.GetTasksAsync())
        .Single(task => task.Id == "one");
    Check(
        closedThreadTask.Confidence == DataConfidence.Persisted &&
        closedThreadTask.InputRequired == false,
        "thread closed removes the current connection live projection");
    fakeTransport.RaiseNotification(
        "thread/status/changed",
        """{"threadId":"one","status":{"type":"active","activeFlags":["waitingOnUserInput"]}}""");
    fakeTransport.RaiseFault(new IOException("transport ended"));
    var reconnectedTask = (await client.GetTasksAsync())
        .Single(task => task.Id == "one");
    Check(
        reconnectedTask.Confidence == DataConfidence.Persisted &&
        reconnectedTask.InputRequired == false,
        "reconnection clears live state from the previous transport");

    Check(
        await client.GetAccountAsync() is null &&
        client.LastJsonRpcError is null,
        "unsupported account API is isolated");
    Check(
        await client.GetRateLimitsAsync() is null &&
        client.LastJsonRpcError is null,
        "unsupported rate-limit API is isolated");
    Check(
        await client.GetUsageAsync() is null &&
        client.UsageApiAvailable == false &&
        client.LastJsonRpcError is null,
        "unsupported account usage API isolated");
}

var observedNow = new DateTimeOffset(2026, 7, 31, 3, 0, 0, TimeSpan.Zero);
var observedFileTime = observedNow.AddSeconds(-5);
var observedClock = observedNow;
var observedTransport = new FakeJsonRpcTransport((method, _) =>
{
    return method switch
    {
        "initialize" => Json("""{"userAgent":"test"}"""),
        "thread/list" => Json("""
          {"data":[
            {
              "id":"observed",
              "name":"Observed chat",
              "path":"C:\\Sessions\\observed.jsonl",
              "status":{"type":"notLoaded"},
              "updatedAt":1
            }
          ],"nextCursor":null}
          """),
        "thread/loaded/list" => Json("""{"data":[]}"""),
        "thread/goal/get" => Json("""{"goal":null}"""),
        _ => Json("{}")
    };
});
await using (var client = new CodexAppServerClient(
                 _ => Task.FromResult<IJsonRpcTransport>(observedTransport),
                 "fake codex",
                 _ => observedFileTime,
                 () => observedClock))
{
    var observedTask = (await client.GetTasksAsync()).Single();
    Check(
        observedTask.Status == ControlTowerTaskStatus.RecentlyActive &&
        observedTask.Confidence == DataConfidence.Observed &&
        observedTask.RawStatus == "notLoaded" &&
        observedTask.UpdatedAt == observedFileTime,
        "recent rollout file metadata marks a persisted chat as recently active");

    observedClock = observedNow.AddSeconds(56);
    var expiredObservedTask = (await client.GetTasksAsync()).Single();
    Check(
        expiredObservedTask.Status == ControlTowerTaskStatus.Unknown &&
        expiredObservedTask.Confidence == DataConfidence.Persisted,
        "observed activity expires instead of becoming permanent live state");

    observedClock = observedNow;
    observedTransport.RaiseNotification(
        "turn/started",
        """{"threadId":"observed","turn":{"status":"inProgress"}}""");
    var liveObservedTask = (await client.GetTasksAsync()).Single();
    Check(
        liveObservedTask.Status == ControlTowerTaskStatus.Running &&
        liveObservedTask.Confidence == DataConfidence.Live,
        "same-transport turn event takes precedence over observed activity");
}

var staleObservedTransport = new FakeJsonRpcTransport((method, _) =>
{
    return method switch
    {
        "initialize" => Json("""{"userAgent":"test"}"""),
        "thread/list" => Json("""
          {"data":[
            {
              "id":"stale",
              "name":"Stale chat",
              "path":"C:\\Sessions\\stale.jsonl",
              "status":{"type":"notLoaded"},
              "updatedAt":1
            }
          ],"nextCursor":null}
          """),
        "thread/loaded/list" => Json("""{"data":[]}"""),
        "thread/goal/get" => Json("""{"goal":null}"""),
        _ => Json("{}")
    };
});
await using (var client = new CodexAppServerClient(
                 _ => Task.FromResult<IJsonRpcTransport>(staleObservedTransport),
                 "fake codex",
                 _ => observedNow.AddSeconds(-61),
                 () => observedNow))
{
    var staleTask = (await client.GetTasksAsync()).Single();
    Check(
        staleTask.Status == ControlTowerTaskStatus.Unknown &&
        staleTask.Confidence == DataConfidence.Persisted,
        "stale file metadata remains persisted unknown");
}

var discoveryListCall = 0;
var discoveryTransport = new FakeJsonRpcTransport((method, _) =>
{
    return method switch
    {
        "initialize" => Json("""{"userAgent":"test"}"""),
        "thread/list" => ++discoveryListCall switch
        {
            1 => Json("""
              {"data":[
                {"id":"one","name":"One","status":{"type":"notLoaded"},"updatedAt":2},
                {"id":"two","name":"Two","status":{"type":"notLoaded"},"updatedAt":1}
              ],"nextCursor":null}
              """),
            2 => Json("""
              {"data":[
                {"id":"three","name":"Three","status":{"type":"notLoaded"},"updatedAt":3},
                {"id":"one","name":"One","status":{"type":"notLoaded"},"updatedAt":2},
                {"id":"two","name":"Two","status":{"type":"notLoaded"},"updatedAt":1}
              ],"nextCursor":null}
              """),
            _ => Json("""
              {"data":[
                {"id":"two","name":"Two resumed","status":{"type":"active","activeFlags":[]},"updatedAt":4},
                {"id":"three","name":"Three","status":{"type":"notLoaded"},"updatedAt":3},
                {"id":"one","name":"One","status":{"type":"notLoaded"},"updatedAt":2}
              ],"nextCursor":null}
              """)
        },
        "thread/loaded/list" => Json("""{"data":[]}"""),
        "thread/goal/get" => Json("""{"goal":null}"""),
        _ => Json("{}")
    };
});
await using (var client = new CodexAppServerClient(
                 _ => Task.FromResult<IJsonRpcTransport>(discoveryTransport),
                 "fake codex"))
{
    var liveChangeCount = 0;
    client.LiveDataChanged += (_, _) => liveChangeCount++;

    var first = await client.GetTasksAsync();
    Check(
        first.Select(task => task.Id).SequenceEqual(["one"]),
        "discovery baseline hides older history");

    discoveryTransport.RaiseNotification(
        "thread/started",
        """{"thread":{"id":"three"}}""");
    Check(
        liveChangeCount == 1,
        "thread-started notification requests an immediate refresh");

    var second = await client.GetTasksAsync();
    Check(
        second.Select(task => task.Id).SequenceEqual(["three", "one"]),
        "new chat is appended once without restoring old history");

    var third = await client.GetTasksAsync();
    Check(
        third.Select(task => task.Id).SequenceEqual(["two", "three", "one"]),
        "an older chat is added when it becomes active again");

    var fourth = await client.GetTasksAsync();
    Check(
        fourth.Count == 3 &&
        fourth.Select(task => task.Id).Distinct().Count() == 3,
        "repeated discovery does not duplicate chat rows");
    Check(
        discoveryTransport.Requests.Count(
            request => request.Method == "thread/goal/get") == 3,
        "goal lookup runs only for seeded or newly active chats");
}

var capListCall = 0;
var cappedThreads = Enumerable.Range(1, 12)
    .Select(index => new
    {
        id = $"new-{index}",
        name = $"New {index}",
        status = new { type = "notLoaded" },
        updatedAt = 100 + index
    })
    .ToArray();
var capTransport = new FakeJsonRpcTransport((method, _) =>
{
    return method switch
    {
        "initialize" => Json("""{"userAgent":"test"}"""),
        "thread/list" => ++capListCall == 1
            ? Json("""
              {"data":[{"id":"baseline","name":"Baseline","status":{"type":"notLoaded"},"updatedAt":1}],"nextCursor":null}
              """)
            : JsonSerializer.SerializeToElement(new
            {
                data = cappedThreads,
                nextCursor = (string?)null
            }),
        "thread/loaded/list" => Json("""{"data":[]}"""),
        "thread/goal/get" => Json("""{"goal":null}"""),
        _ => Json("{}")
    };
});
await using (var client = new CodexAppServerClient(
                 _ => Task.FromResult<IJsonRpcTransport>(capTransport),
                 "fake codex"))
{
    Check(
        (await client.GetTasksAsync()).Count == 1,
        "bounded discovery starts with one baseline chat");
    var capped = await client.GetTasksAsync();
    Check(
        capped.Count == 10 &&
        capped.Select(task => task.Id).Distinct().Count() == 10,
        "automatic chat tracking remains capped at ten rows");
    Check(
        capTransport.Requests.Count(
            request => request.Method == "thread/goal/get") == 11,
        "goal fan-out excludes chats pruned by the display cap");
}

var optionalGoalFailureTransport = new FakeJsonRpcTransport((method, _) =>
{
    return method switch
    {
        "initialize" => Json("""{"userAgent":"test"}"""),
        "thread/list" => Json("""
          {"data":[{"id":"goal-failure","name":"Still visible","status":{"type":"notLoaded"}}],"nextCursor":null}
          """),
        "thread/loaded/list" => Json("""{"data":[]}"""),
        "thread/goal/get" => throw new IOException("goal unavailable"),
        _ => Json("{}")
    };
});
await using (var client = new CodexAppServerClient(
                 _ => Task.FromResult<IJsonRpcTransport>(
                     optionalGoalFailureTransport),
                 "fake codex"))
{
    var tasksWithoutGoal = await client.GetTasksAsync();
    Check(
        tasksWithoutGoal.Count == 1 &&
        tasksWithoutGoal[0].Id == "goal-failure" &&
        tasksWithoutGoal[0].Goal is null &&
        client.LastPartialDataError?.Contains(
            "thread/goal/get",
            StringComparison.Ordinal) == true,
        "one chat remains visible when its optional goal lookup fails");
}

// Coordinator failure isolation: a broken Codex source must not mutate Discord settings behavior.
var failingSource = new ThrowingControlTowerSource();
await using (var coordinator = new ControlTowerCoordinator(
                 failingSource,
                 failingSource,
                 null,
                 "fake missing",
                 TimeSpan.FromHours(1)))
{
    await coordinator.RefreshAsync();
    Check(
        coordinator.Current.Diagnostics.ConnectionState is
            CodexConnectionState.Offline or
            CodexConnectionState.ProtocolError,
        "control tower connection failure becomes offline state");
    var settingsAfterFailure = JsonSerializer.Deserialize<PresenceSettings>(settingsJson);
    Check(
        settingsAfterFailure is not null &&
        PresenceSettingsValidator.Validate(settingsAfterFailure).IsValid &&
        settingsAfterFailure.DiscordApplicationId == valid.DiscordApplicationId,
        "control tower failure leaves Discord settings compatible");
}

var staticSource = new StaticControlTowerSource();
var blockingCloud = new BlockingCloudSource();
var staticResetCreditSource = new StaticResetCreditSource(
    new ResetCreditCollection
    {
        AvailableCount = 2,
        Credits =
        [
            new ResetCreditSnapshot
            {
                Status = "available",
                Title = "Full reset",
                ExpiresAtUnixSeconds = 1785537254
            },
            new ResetCreditSnapshot
            {
                Status = "available",
                Title = "Full reset",
                ExpiresAtUnixSeconds = 1786581304
            }
        ]
    },
    "정확한 만료 2건");
await using (var coordinator = new ControlTowerCoordinator(
                 staticSource,
                 staticSource,
                 blockingCloud,
                 "fake codex",
                 TimeSpan.FromHours(1),
                 resetCreditSource: staticResetCreditSource))
{
    var localPublished = new TaskCompletionSource<bool>(
        TaskCreationOptions.RunContinuationsAsynchronously);
    coordinator.SnapshotChanged += (_, snapshot) =>
    {
        if (snapshot.Tasks.Any(task => task.Id == "local-one") &&
            snapshot.Tasks.All(task => !task.IsCloud))
        {
            localPublished.TrySetResult(true);
        }
    };

    var refresh = coordinator.RefreshAsync();
    try
    {
        await blockingCloud.Started.WaitAsync(TimeSpan.FromSeconds(3));
        await localPublished.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Check(
            !refresh.IsCompleted &&
            coordinator.Current.Tasks.Count(task => task.IsLocal) == 2 &&
            coordinator.Current.Tasks.Any(task => task.Id == "local-one") &&
            coordinator.Current.Tasks.Any(task => task.Id == "local-older") &&
            coordinator.Current.RateLimits?.Fallback?.LimitId == "codex" &&
            coordinator.Current.RateLimits?.ResetCredits?.AvailableCount == 2 &&
            coordinator.Current.RateLimits.ResetCredits.Credits?.Count == 2 &&
            coordinator.Current.Diagnostics.ResetCreditDetailsStatus ==
            "정확한 만료 2건",
            "local snapshot publishes chat and exact reset-credit details before cloud completes");
    }
    finally
    {
        blockingCloud.Release();
    }

    await refresh;
    Check(
        coordinator.Current.Tasks.Any(task => task.Id == "cloud-one"),
        "cloud snapshot merges after the local-first publish");
}

await using (var coordinator = new ControlTowerCoordinator(
                 new StaticControlTowerSource(),
                 new StaticControlTowerSource(),
                 null,
                 "fake codex",
                 TimeSpan.FromHours(1),
                 resetCreditSource: new ThrowingResetCreditSource()))
{
    await coordinator.RefreshAsync();
    Check(
        coordinator.Current.Diagnostics.ConnectionState ==
        CodexConnectionState.Connected &&
        coordinator.Current.RateLimits?.Fallback?.LimitId == "codex" &&
        coordinator.Current.RateLimits.ResetCredits is null &&
        coordinator.Current.Diagnostics.ResetCreditDetailsStatus ==
        "HTTP 503 · 조회 실패",
        "reset-credit detail failure preserves the connected control tower and base limits");
}

var progressiveSource = new ProgressiveControlTowerSource();
await using (var coordinator = new ControlTowerCoordinator(
                 progressiveSource,
                 null,
                 null,
                 "fake codex",
                 TimeSpan.FromHours(1),
                 TimeSpan.FromMilliseconds(50)))
{
    var newChatPublished = new TaskCompletionSource<bool>(
        TaskCreationOptions.RunContinuationsAsynchronously);
    coordinator.SnapshotChanged += (_, snapshot) =>
    {
        if (snapshot.Tasks.Count(task => task.IsLocal) == 2 &&
            snapshot.Tasks.Any(task => task.Id == "local-new"))
        {
            newChatPublished.TrySetResult(true);
        }
    };

    coordinator.Start();
    await newChatPublished.Task.WaitAsync(TimeSpan.FromSeconds(3));
    Check(
        coordinator.Current.Tasks.Count(task => task.IsLocal) == 2,
        "lightweight discovery poll automatically publishes a new chat");
}

Check(
    !typeof(ControlTowerCoordinator)
        .GetFields(System.Reflection.BindingFlags.Instance |
                   System.Reflection.BindingFlags.NonPublic |
                   System.Reflection.BindingFlags.Public)
        .Any(field => field.FieldType == typeof(DiscordPresenceService)),
    "control tower has no Discord service dependency");

var tabShell = await StaTest.RunAsync(() =>
{
    using var form = new YeonsikPresence.MainForm();
    var tabs = form.Controls.OfType<TabControl>().SingleOrDefault();
    return new
    {
        Count = tabs?.TabPages.Count ?? 0,
        FirstName = tabs?.TabPages[0].Text,
        SecondName = tabs?.TabPages[1].Text,
        ThirdName = tabs?.TabPages[2].Text,
        SelectedIndex = tabs?.SelectedIndex,
        HasControlTower = tabs?.TabPages[0].Controls
            .OfType<ControlTowerView>()
            .Any() == true,
        HasAccountFleet = tabs?.TabPages[1].Controls
            .OfType<YeonsikPresence.AccountFleet.Views.AccountFleetView>()
            .Any() == true,
        HasOriginalDiscordRoot = tabs?.TabPages[2].Controls
            .OfType<TableLayoutPanel>()
            .Any() == true,
        HasMinimalModeButton = Descendants(form)
            .OfType<Button>()
            .Any(button => button.Text == "최소 모드")
    };
});
Check(
    tabShell.Count == 3 &&
    tabShell.FirstName == "작업 관제탑" &&
    tabShell.SecondName == "계정 Fleet" &&
    tabShell.ThirdName == "디스코드 송신" &&
    tabShell.SelectedIndex == 0,
    "main form opens with ordered work/fleet/Discord shell");
Check(
    tabShell.HasControlTower,
    "work control tower view is hosted in first tab");
Check(
    tabShell.HasAccountFleet,
    "account fleet view is hosted in second tab");
Check(
    tabShell.HasOriginalDiscordRoot,
    "original Discord root layout is hosted in third tab");
Check(
    tabShell.HasMinimalModeButton,
    "main form exposes the minimal-mode action");

var fullShell = await StaTest.RunAsync(() =>
{
    using var form = new MainForm(LaunchMode.Full);
    var tabs = form.Controls.OfType<TabControl>().Single();
    return tabs.TabPages.Count == 4 && tabs.SelectedIndex == 3 &&
           tabs.SelectedTab?.Text == "수익화 실험" &&
           tabs.SelectedTab.Controls.OfType<ExperimentView>().Count() == 1 &&
           tabs.TabPages[0].Text == "작업 관제탑" && tabs.TabPages[1].Text == "계정 Fleet" &&
           tabs.TabPages[2].Text == "디스코드 송신";
});
Check(fullShell, "full controller starts on the experiment tab alongside all three original tabs");
var experimentOrigin = new Uri("http://127.0.0.1:5138");
Check(ExperimentDashboard.AllowsNavigation(experimentOrigin, "http://127.0.0.1:5138/#finance") &&
    !ExperimentDashboard.AllowsNavigation(experimentOrigin, "http://127.0.0.1:5139/") &&
    !ExperimentDashboard.AllowsNavigation(experimentOrigin, "https://example.com") &&
    !ExperimentDashboard.AllowsNavigation(experimentOrigin, "http://example.com@127.0.0.1:5138/"),
    "embedded dashboard accepts only the verified loopback server");
ExperimentServerTests.Run(Check);

var fleetCardRendered = await StaTest.RunAsync(() =>
{
    using var view = new AccountFleetView();
    view.Render(new AccountFleetSnapshot
    {
        Accounts =
        [
            new QuotaAccountSnapshot
            {
                Profile = new CodexAccountProfile
                {
                    ProfileId = Guid.NewGuid(),
                    DisplayName = "Billing account"
                },
                Account = new AccountSnapshot
                {
                    Authenticated = true,
                    Email = "billing@example.com",
                    PlanType = "pro"
                },
                FiveHour = new QuotaWindowSnapshot
                {
                    Kind = QuotaWindowKind.FiveHour,
                    WindowDurationMins = 300,
                    UsedPercent = 35,
                    RemainingPercent = 65,
                    ResetsAt = DateTimeOffset.Now.AddHours(2),
                    ResetTimingState = QuotaResetTimingState.Exact
                },
                Weekly = new QuotaWindowSnapshot
                {
                    Kind = QuotaWindowKind.Weekly,
                    WindowDurationMins = 10080,
                    UsedPercent = 10,
                    RemainingPercent = 90,
                    ResetTimingState = QuotaResetTimingState.NotStartedUnknown,
                    ResetTimingNote = "미개시 / 초기화 시각 미확정"
                },
                ResetCredits = new ResetCreditCollection
                {
                    AvailableCount = 2,
                    Credits =
                    [
                        new ResetCreditSnapshot
                        {
                            ExpiresAtUnixSeconds =
                                DateTimeOffset.Now.AddDays(2).ToUnixTimeSeconds()
                        }
                    ]
                },
                Status = AccountFleetStatus.AuthenticationRequired,
                StatusDetail = "HTTP 401"
            }
        ]
    });
    var labels = Descendants(view)
        .OfType<Label>()
        .Select(label => label.Text)
        .ToArray();
    var buttons = Descendants(view)
        .OfType<Button>()
        .Select(button => button.Text)
        .ToArray();
    var card = Descendants(view)
        .OfType<Panel>()
        .SingleOrDefault(panel => panel.AccessibleRole == AccessibleRole.PushButton);
    return labels.Contains("5시간 한도") &&
           labels.Contains("7일 한도") &&
           labels.Contains("리셋 미확정") &&
           labels.Contains("Billing account") &&
           labels.Contains("상태 · 로그인 필요") &&
           buttons.Contains("+ 계정 추가") &&
           !buttons.Contains("다시 로그인") &&
           !buttons.Contains("이름 변경") &&
           !buttons.Contains("제거") &&
           !labels.Any(label => label.Contains("HTTP 401", StringComparison.Ordinal)) &&
           card is { Width: >= 260 and <= 280, Height: >= 260 and <= 280 };
});
Check(
    fleetCardRendered,
    "account fleet card renders square quota summary and keeps actions out of the card");

var fleetCardReuse = await StaTest.RunAsync(() =>
{
    using var view = new AccountFleetView();
    var profileId = Guid.NewGuid();
    var initial = new QuotaAccountSnapshot
    {
        Profile = new CodexAccountProfile
        {
            ProfileId = profileId,
            DisplayName = "Reusable account"
        },
        FiveHour = new QuotaWindowSnapshot
        {
            Kind = QuotaWindowKind.FiveHour,
            RemainingPercent = 80,
            ResetTimingState = QuotaResetTimingState.Exact,
            ResetsAt = DateTimeOffset.Now.AddHours(1)
        },
        Status = AccountFleetStatus.Connected
    };
    view.Render(new AccountFleetSnapshot { Accounts = [initial] });
    var firstCard = Descendants(view)
        .Single(control => control.AccessibleRole == AccessibleRole.PushButton);
    var firstDescendantCount = Descendants(firstCard).Count();

    view.Render(new AccountFleetSnapshot
    {
        Accounts =
        [
            initial with
            {
                FiveHour = initial.FiveHour with { RemainingPercent = 79 }
            }
        ]
    });
    var secondCard = Descendants(view)
        .Single(control => control.AccessibleRole == AccessibleRole.PushButton);
    var labels = Descendants(secondCard)
        .OfType<Label>()
        .Select(label => label.Text)
        .ToArray();
    return ReferenceEquals(firstCard, secondCard) &&
           firstDescendantCount == Descendants(secondCard).Count() &&
           labels.Contains("잔여 79%");
});
Check(
    fleetCardReuse,
    "account fleet reuses the ProfileId card and updates only changed values");

var staleFleetCardRendered = await StaTest.RunAsync(() =>
{
    using var view = new AccountFleetView();
    view.Render(new AccountFleetSnapshot
    {
        Diagnostics = new AccountFleetDiagnostics
        {
            CodexCliAvailable = true
        },
        Accounts =
        [
            new QuotaAccountSnapshot
            {
                Profile = new CodexAccountProfile
                {
                    ProfileId = Guid.NewGuid(),
                    DisplayName = "Stale account"
                },
                Account = new AccountSnapshot
                {
                    Email = "stale@example.com",
                    PlanType = "plus"
                },
                FiveHour = new QuotaWindowSnapshot
                {
                    Kind = QuotaWindowKind.FiveHour,
                    UsedPercent = 35,
                    RemainingPercent = 65,
                    ResetsAt = DateTimeOffset.Now.AddMinutes(-1),
                    ResetTimingState = QuotaResetTimingState.Exact
                },
                ResetCredits = new ResetCreditCollection
                {
                    AvailableCount = 2,
                    Credits =
                    [
                        new ResetCreditSnapshot
                        {
                            Status = "available",
                            ExpiresAtUnixSeconds =
                                DateTimeOffset.Now.AddDays(1).ToUnixTimeSeconds()
                        }
                    ]
                },
                Status = AccountFleetStatus.AuthenticationRequired,
                LastSuccessfulQueryAt = DateTimeOffset.Now.AddMinutes(-10),
                IsStale = true
            }
        ]
    });
    var labels = Descendants(view)
        .OfType<Label>()
        .Select(label => label.Text)
        .ToArray();
    return labels.Any(label =>
               label.Contains("상태 · 로그인 필요", StringComparison.Ordinal)) &&
           labels.Any(label =>
               label.Contains(
                    "마지막 확인 잔여 65%",
                    StringComparison.Ordinal)) &&
           labels.All(label =>
               !label.Contains(
                    "남은 2개",
                    StringComparison.Ordinal)) &&
           labels.Any(label =>
               label.Contains(
                    "예정 시각 경과 · 현재 미확인",
                    StringComparison.Ordinal));
});
Check(
    staleFleetCardRendered,
    "stale fleet card preserves quota values without inferring a reset");

var staleFutureResetRendered = await StaTest.RunAsync(() =>
{
    using var view = new AccountFleetView();
    var resetAt = DateTimeOffset.Now.AddHours(4).AddMinutes(1);
    view.Render(new AccountFleetSnapshot
    {
        Accounts =
        [
            new QuotaAccountSnapshot
            {
                Profile = new CodexAccountProfile
                {
                    ProfileId = Guid.NewGuid(),
                    DisplayName = "Future reset"
                },
                FiveHour = new QuotaWindowSnapshot
                {
                    Kind = QuotaWindowKind.FiveHour,
                    RemainingPercent = 92,
                    ResetsAt = resetAt,
                    ResetTimingState = QuotaResetTimingState.Exact
                },
                Status = AccountFleetStatus.AuthenticationRequired,
                LastSuccessfulQueryAt = DateTimeOffset.Now.AddMinutes(-5),
                IsStale = true
            }
        ]
    });
    var labels = Descendants(view)
        .OfType<Label>()
        .Select(label => label.Text)
        .ToArray();
    var expectedReset = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(
        resetAt,
        "Korea Standard Time").ToString("MM/dd HH:mm:ss");
    return labels.Any(label => label.Contains(
               $"이전 예정 {expectedReset} (KST)",
               StringComparison.Ordinal)) &&
           labels.All(label => !label.Contains("현재 상태 미확인", StringComparison.Ordinal));
});
Check(
    staleFutureResetRendered,
    "stale fleet card describes a future reset without estimating current usage");

var staleRecoveryRendered = await StaTest.RunAsync(() =>
{
    using var view = new AccountFleetView();
    var stale = new QuotaAccountSnapshot
    {
        Profile = new CodexAccountProfile
        {
            ProfileId = Guid.NewGuid(),
            DisplayName = "Reauthenticated account"
        },
        FiveHour = new QuotaWindowSnapshot
        {
            Kind = QuotaWindowKind.FiveHour,
            RemainingPercent = 92,
            ResetsAt = DateTimeOffset.Now.AddHours(2),
            ResetTimingState = QuotaResetTimingState.Exact
        },
        Status = AccountFleetStatus.AuthenticationRequired,
        LastSuccessfulQueryAt = DateTimeOffset.Now.AddMinutes(-10),
        IsStale = true
    };
    view.Render(new AccountFleetSnapshot { Accounts = [stale] });
    view.Render(new AccountFleetSnapshot
    {
        Accounts =
        [
            stale with
            {
                Status = AccountFleetStatus.Connected,
                IsStale = false,
                FiveHour = stale.FiveHour with
                {
                    UsedPercent = 8,
                    RemainingPercent = 92,
                    ResetsAt = DateTimeOffset.Now.AddHours(2)
                }
            }
        ]
    });
    var labels = Descendants(view)
        .OfType<Label>()
        .Select(label => label.Text)
        .ToArray();
    return labels.Any(label => label.Contains("상태 · 정상", StringComparison.Ordinal)) &&
           labels.Any(label => label == "잔여 92%") &&
           labels.All(label => !label.Contains("마지막 확인 잔여", StringComparison.Ordinal));
});
Check(
    staleRecoveryRendered,
    "successful reauthentication returns the card to live data wording");

var liveFleetStatusRendered = await StaTest.RunAsync(() =>
{
    using var view = new AccountFleetView();
    view.Render(new AccountFleetSnapshot
    {
        Accounts =
        [
            new QuotaAccountSnapshot
            {
                Profile = new CodexAccountProfile
                {
                    ProfileId = Guid.NewGuid(),
                    DisplayName = "Live account"
                },
                Account = new AccountSnapshot
                {
                    Authenticated = true,
                    Email = "live@example.com"
                },
                Status = AccountFleetStatus.Connected,
                FiveHour = new QuotaWindowSnapshot
                {
                    Kind = QuotaWindowKind.FiveHour,
                    UsedPercent = 5,
                    RemainingPercent = 95,
                    ResetsAt = DateTimeOffset.Now.AddMinutes(30),
                    ResetTimingState = QuotaResetTimingState.Exact
                }
            }
        ]
    });
    var hasLiveStatus = Descendants(view)
        .OfType<Label>()
        .Any(label => label.Text.Contains(
            "상태 · 정상",
            StringComparison.Ordinal));
    var hasIndependentLoginButton = Descendants(view)
        .OfType<Button>()
        .Any(button => button.Text == "독립 모니터링 계정 추가");
    return hasLiveStatus && hasIndependentLoginButton;
});
Check(
    liveFleetStatusRendered,
    "fresh fleet card reports a live monitoring status");

var remainingOnlyQuotaRendered = await StaTest.RunAsync(() =>
{
    using var view = new AccountFleetView();
    view.Render(new AccountFleetSnapshot
    {
        Accounts =
        [
            new QuotaAccountSnapshot
            {
                Profile = new CodexAccountProfile
                {
                    ProfileId = Guid.NewGuid(),
                    DisplayName = "Remaining only"
                },
                FiveHour = new QuotaWindowSnapshot
                {
                    Kind = QuotaWindowKind.FiveHour,
                    RemainingPercent = 72
                }
            }
        ]
    });
    var quotaLabels = Descendants(view)
        .OfType<Label>()
        .Select(label => label.Text)
        .Where(label => label.Contains("잔여 72%", StringComparison.Ordinal))
        .ToArray();
    return quotaLabels.Length == 1;
});
Check(
    remainingOnlyQuotaRendered,
    "remaining-only quota is not displayed twice");

var fleetGridContract = await StaTest.RunAsync(() =>
{
    using var host = new Form { ClientSize = new Size(650, 760) };
    using var view = new AccountFleetView { Dock = DockStyle.Fill };
    host.Controls.Add(view);
    host.Show();
    var accounts = Enumerable.Range(0, 8)
        .Select(index => new QuotaAccountSnapshot
        {
            Profile = new CodexAccountProfile
            {
                ProfileId = Guid.NewGuid(),
                DisplayName = index is 0 or 1 ? string.Empty : $"Account {index + 1}",
                Email = index == 0 ? "fallback@example.com" : null
            },
            FiveHour = new QuotaWindowSnapshot
            {
                Kind = QuotaWindowKind.FiveHour,
                RemainingPercent = 25 + index,
                ResetsAt = index == 7 ? DateTimeOffset.Now.AddMinutes(-1) : null,
                ResetTimingState = index == 7
                    ? QuotaResetTimingState.Exact
                    : QuotaResetTimingState.Unknown
            },
            Weekly = new QuotaWindowSnapshot
            {
                Kind = QuotaWindowKind.Weekly,
                RemainingPercent = 75 - index
            },
            Status = AccountFleetStatus.Connected
        })
        .ToArray();
    view.Render(new AccountFleetSnapshot { Accounts = accounts });
    host.PerformLayout();
    Application.DoEvents();

    var flow = Descendants(view).OfType<FlowLayoutPanel>()
        .Single(panel => panel.AutoScroll);
    var cards = flow.Controls.Cast<Control>()
        .Where(control => control.AccessibleRole == AccessibleRole.PushButton)
        .ToArray();
    var firstSevenColors = cards.Take(7).Select(card => card.BackColor).ToArray();
    var labels = Descendants(view).OfType<Label>().Select(label => label.Text).ToArray();
    var progressBars = Descendants(view)
        .Where(control => control.AccessibleName?.Contains("잔여량", StringComparison.Ordinal) == true)
        .ToArray();
    return flow.FlowDirection == FlowDirection.LeftToRight &&
           flow.WrapContents &&
           cards.Length == 8 &&
           cards.All(card => card.Width == card.Height && card.Width is >= 260 and <= 280) &&
           cards[1].Left > cards[0].Left &&
           cards[2].Top > cards[0].Top &&
           firstSevenColors.Distinct().Count() == 7 &&
           cards[0].BackColor == cards[7].BackColor &&
           labels.Contains("fallback@example.com") &&
           labels.Contains("새 계정") &&
           labels.Contains("상태 · 리셋됨/만료") &&
           progressBars.Length == 16 &&
           progressBars.All(progress => progress.AccessibleDescription?.Contains("잔여", StringComparison.Ordinal) == true);
});
Check(
    fleetGridContract,
    "account fleet uses wrapping square rainbow cards, email fallback, and remaining-percent bars");

var fleetDetailContract = await StaTest.RunAsync(() =>
{
    using var host = new Form { ClientSize = new Size(720, 760) };
    using var view = new AccountFleetView { Dock = DockStyle.Fill };
    host.Controls.Add(view);
    var loginRequested = false;
    view.LoginRequested += (_, _) => loginRequested = true;
    // The detail view renders a live countdown, so the fixture must still be in the future.
    var firstExpiry = DateTimeOffset.UtcNow.AddDays(1);
    var secondExpiry = firstExpiry.AddDays(3);
    view.Render(new AccountFleetSnapshot
    {
        Accounts =
        [
            new QuotaAccountSnapshot
            {
                Profile = new CodexAccountProfile
                {
                    ProfileId = Guid.NewGuid(),
                    DisplayName = "Detail account"
                },
                Account = new AccountSnapshot
                {
                    Email = "detail@example.com",
                    PlanType = "pro"
                },
                FiveHour = new QuotaWindowSnapshot
                {
                    Kind = QuotaWindowKind.FiveHour,
                    UsedPercent = 20,
                    RemainingPercent = 80,
                    ResetsAt = firstExpiry,
                    ResetTimingState = QuotaResetTimingState.Exact
                },
                Weekly = new QuotaWindowSnapshot
                {
                    Kind = QuotaWindowKind.Weekly,
                    UsedPercent = 45,
                    RemainingPercent = 55,
                    ResetTimingState = QuotaResetTimingState.NotStartedUnknown,
                    ResetTimingNote = "미개시 / reset 시각 미확정"
                },
                ResetCredits = new ResetCreditCollection
                {
                    AvailableCount = 2,
                    Credits =
                    [
                        new ResetCreditSnapshot
                        {
                            Title = "Credit A",
                            ExpiresAtUnixSeconds = firstExpiry.ToUnixTimeSeconds()
                        },
                        new ResetCreditSnapshot
                        {
                            Title = "Credit B",
                            ExpiresAtUnixSeconds = secondExpiry.ToUnixTimeSeconds()
                        }
                    ]
                },
                Status = AccountFleetStatus.AuthenticationRequired,
                LastSuccessfulQueryAt = firstExpiry.AddHours(-1),
                IsStale = true,
                StatusDetail = "HTTP 401"
            }
        ]
    });
    host.Show();
    Application.DoEvents();

    var card = Descendants(view)
        .Single(control => control.AccessibleRole == AccessibleRole.PushButton);
    var cardLabels = Descendants(card)
        .OfType<Label>()
        .Select(label => label.Text)
        .ToArray();
    var firstExpiryKst = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(
        firstExpiry,
        "Korea Standard Time").ToString("MM/dd HH:mm:ss");
    var secondExpiryKst = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(
        secondExpiry,
        "Korea Standard Time").ToString("MM/dd HH:mm:ss");
    var cardShowsNearestExpiryOnly =
        cardLabels.Any(label => label.Contains(firstExpiryKst, StringComparison.Ordinal)) &&
        cardLabels.All(label => !label.Contains(secondExpiryKst, StringComparison.Ordinal));
    var detailOpened = false;
    var hasAllDetails = false;
    var hasAllActions = false;
    using var dialogProbe = new System.Windows.Forms.Timer { Interval = 50 };
    dialogProbe.Tick += (_, _) =>
    {
        var detail = Application.OpenForms.Cast<Form>()
            .FirstOrDefault(form => form.Text.Contains("계정 상세", StringComparison.Ordinal));
        if (detail is null)
        {
            return;
        }

        dialogProbe.Stop();
        detailOpened = true;
        var labels = Descendants(detail).OfType<Label>().Select(label => label.Text).ToArray();
        var buttons = Descendants(detail).OfType<Button>().Select(button => button.Text).ToArray();
        hasAllDetails = new[]
        {
            "이름",
            "이메일",
            "Plan",
            "인증 상태",
            "데이터 상태 / stale",
            "마지막 정상 조회",
            "5시간 한도",
            "7일 한도",
            "Reset Credit 전체",
            "StatusDetail"
        }.All(labels.Contains) &&
        labels.Any(label => label.Contains("Credit A", StringComparison.Ordinal)) &&
        labels.Any(label => label.Contains("Credit B", StringComparison.Ordinal)) &&
        labels.Any(label => label.Contains("HTTP 401", StringComparison.Ordinal)) &&
        labels.Any(label => label.Contains("(KST)", StringComparison.Ordinal)) &&
        labels.Any(label => label.Contains("후", StringComparison.Ordinal));
        hasAllActions = new[]
        {
            "다시 로그인",
            "이름 변경",
            "위로",
            "아래로",
            "제거",
            "닫기"
        }.All(buttons.Contains);
        Descendants(detail).OfType<Button>()
            .Single(button => button.Text == "다시 로그인")
            .PerformClick();
    };
    dialogProbe.Start();
    typeof(Control)
        .GetMethod(
            "OnClick",
            System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!
        .Invoke(card, [EventArgs.Empty]);
    return cardShowsNearestExpiryOnly &&
           detailOpened &&
           hasAllDetails &&
           hasAllActions &&
           loginRequested;
});
Check(
    fleetDetailContract,
    "clicking a fleet card opens full account details and routes existing management actions");

var authenticatedAccountRendered = await StaTest.RunAsync(() =>
{
    using var view = new ControlTowerView();
    view.Render(new ControlTowerSnapshot
    {
        Account = new AccountSnapshot
        {
            Authenticated = true,
            RequiresOpenAiAuth = true,
            AuthMode = "chatgpt",
            PlanType = "pro"
        }
    });

    return Descendants(view)
        .OfType<Label>()
        .Any(label => label.Text == "인증됨 (chatgpt)");
});
Check(
    authenticatedAccountRendered,
    "authenticated account takes precedence over auth capability flag");

var missingCreditExpiryRendered = await StaTest.RunAsync(() =>
{
    using var view = new ControlTowerView();
    view.Render(new ControlTowerSnapshot
    {
        RateLimits = new RateLimitCollection(),
        Diagnostics = new ControlTowerDiagnostics
        {
            ResetCreditDetailsStatus = "서버 상세 미제공"
        }
    });

    var labels = Descendants(view)
        .OfType<Label>()
        .Select(label => label.Text)
        .ToArray();
    return labels.Contains("정확한 만료 시각 미제공") &&
           labels.Contains("초기화권 상세: 서버 상세 미제공");
});
Check(
    missingCreditExpiryRendered,
    "missing reset-credit details remain explicit without inventing an expiry");

var uiContract = await StaTest.RunAsync(() =>
{
    using var form = new Form
    {
        ClientSize = new Size(1200, 700),
        Location = new Point(-32000, -32000),
        ShowInTaskbar = false,
        StartPosition = FormStartPosition.Manual
    };
    using var view = new ControlTowerView { Dock = DockStyle.Fill };
    form.Controls.Add(view);
    form.Show();
    Application.DoEvents();
    view.Render(new ControlTowerSnapshot
    {
        Tasks =
        [
            new TaskSnapshot
            {
                Source = TaskSource.Cloud,
                Id = "cloud-one",
                Url = "https://chatgpt.com/codex/tasks/cloud-one",
                Name = "Cloud task",
                Status = ControlTowerTaskStatus.Completed,
                Confidence = DataConfidence.Cloud,
                EnvironmentId = "env-one",
                EnvironmentLabel = "review",
                Summary = "3 files",
                IsReview = true,
                AttemptTotal = 2
            },
            new TaskSnapshot
            {
                Source = TaskSource.Local,
                Id = "local-observed",
                Name = "Observed chat",
                Status = ControlTowerTaskStatus.RecentlyActive,
                RawStatus = "recentFileActivity",
                Confidence = DataConfidence.Observed
            }
        ],
        RateLimits = new RateLimitCollection
        {
            RateLimitsByLimitId = new Dictionary<string, RateLimitSnapshot>
            {
                ["codex_bengalfox"] = new RateLimitSnapshot
                {
                    LimitId = "codex_bengalfox",
                    LimitName = "GPT-5.3-Codex-Spark",
                    Primary = new RateLimitWindow { UsedPercent = 80 }
                },
                ["codex"] = new RateLimitSnapshot
                {
                    LimitId = "codex",
                    Primary = new RateLimitWindow { UsedPercent = 25 }
                }
            },
            ResetCredits = new ResetCreditCollection
            {
                AvailableCount = 2,
                Credits =
                [
                    new ResetCreditSnapshot
                    {
                        Status = "available",
                        Title = "Full reset",
                        GrantedAtUnixSeconds = 1782945254,
                        ExpiresAtUnixSeconds = 1785537254
                    },
                    new ResetCreditSnapshot
                    {
                        Status = "available",
                        Title = "Full reset",
                        GrantedAtUnixSeconds = 1783989304,
                        ExpiresAtUnixSeconds = 1786581304
                    }
                ]
            }
        },
        Diagnostics = new ControlTowerDiagnostics
        {
            ResetCreditDetailsStatus = "정확한 만료 2건"
        }
    });
    Application.DoEvents();

    var controls = Descendants(view).ToArray();
    var labels = controls
        .OfType<Label>()
        .Select(label => label.Text)
        .ToHashSet(StringComparer.Ordinal);
    var taskGrid = controls
        .OfType<DataGridView>()
        .Single(grid => grid.Name == "tasksDataGridView");
    var rateLimitGrid = controls
        .OfType<DataGridView>()
        .Single(grid => grid.Name == "rateLimitsDataGridView");
    var filterPanel = controls
        .OfType<FlowLayoutPanel>()
        .Single(panel => panel.Name == "tasksFilterPanel");
    var filterButtons = filterPanel.Controls
        .OfType<Button>()
        .ToArray();
    var detailTabs = controls
        .OfType<TabControl>()
        .Single(tabControl => tabControl.Name == "mainTabControl");
    var countdownTimer = (System.Windows.Forms.Timer?)typeof(ControlTowerView)
        .GetField(
            "countdownTimer",
            System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)
        ?.GetValue(view);
    var cloudMetadataIsAccurate =
        taskGrid.Rows[0].Cells["goal"].Value?.ToString() == "정보 없음" &&
        taskGrid.Rows[0].Cells["project"].Value?.ToString() == "정보 없음" &&
        taskGrid.Rows[0].Cells["needsInput"].Value?.ToString() == "정보 없음" &&
        taskGrid.Rows[0].Cells["error"].Value?.ToString() == "정보 없음" &&
        taskGrid.Rows[0].Cells["cloudMetadata"].Value?.ToString()
            ?.Contains("URL: https://chatgpt.com/codex/tasks/cloud-one", StringComparison.Ordinal) == true &&
        taskGrid.Rows[0].Cells["cloudMetadata"].Value?.ToString()
            ?.Contains("요약: 3 files", StringComparison.Ordinal) == true;
    var recentlyActiveIsExplicit =
        taskGrid.Rows[1].Cells["status"].Value?.ToString() == "최근 활동" &&
        taskGrid.Rows[1].Cells["confidence"].Value?.ToString() == "Observed" &&
        taskGrid.Rows[1].Cells["status"].Style.ForeColor == Color.Teal;
    var expectedNearestExpiry = DateTimeOffset
        .FromUnixTimeSeconds(1785537254)
        .ToLocalTime()
        .ToString("MM/dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    var failedFilter = filterButtons.Single(button => Equals(button.Tag, "failed"));
    failedFilter.PerformClick();
    var failedFilterExcludesCompleted = taskGrid.Rows.Count == 0;
    var completedFilter = filterButtons.Single(button => Equals(button.Tag, "completed"));
    completedFilter.PerformClick();
    var completedFilterIncludesCompleted = taskGrid.Rows.Count == 1;
    var completedFilterShowsSelectedState =
        completedFilter.BackColor == Color.SeaGreen &&
        completedFilter.ForeColor == Color.White &&
        completedFilter.FlatAppearance.BorderSize == 2;
    var runningFilter = filterButtons.Single(button => Equals(button.Tag, "running"));
    runningFilter.PerformClick();
    var runningFilterIncludesRecentActivity =
        taskGrid.Rows.Count == 1 &&
        taskGrid.Rows[0].Cells["status"].Value?.ToString() == "최근 활동";

    return new
    {
        SummaryLabels = new[]
        {
            "Codex 연결",
            "인증",
            "ChatGPT 플랜",
            "로컬 채팅",
            "실행/최근 활동",
            "입력/승인 대기",
            "실패",
            "Cloud 작업",
            "현재 사용률",
            "잔여율",
            "다음 초기화",
            "남은 시간",
            "초기화권 수",
            "가장 가까운 초기화권 만료"
        }.All(labels.Contains),
        TaskColumns =
            new[]
            {
                "source",
                "name",
                "project",
                "status",
                "confidence",
                "goal",
                "progress",
                "usedTokens",
                "tokenBudget",
                "elapsed",
                "updatedAt",
                "needsInput",
                "error",
                "cloudMetadata"
            }.All(taskGrid.Columns.Contains),
        Filters = filterButtons
            .Select(button => button.Text)
            .SequenceEqual(
            [
                "전체",
                "진행 · 실행/최근 활동",
                "대기 · 입력 필요",
                "대기 · 승인 필요",
                "종료 · 완료",
                "문제 · 실패",
                "기타 · 상태 불명"
            ]),
        FailedFilterExcludesCompleted = failedFilterExcludesCompleted,
        CompletedFilterIncludesCompleted = completedFilterIncludesCompleted,
        CompletedFilterShowsSelectedState = completedFilterShowsSelectedState,
        RecentlyActiveIsExplicit = recentlyActiveIsExplicit,
        RunningFilterIncludesRecentActivity = runningFilterIncludesRecentActivity,
        DetailTabs = detailTabs.TabPages
            .Cast<TabPage>()
            .Select(page => page.Text)
            .SequenceEqual(["작업", "사용량", "진단"]),
        DiagnosticsActions =
            controls.OfType<Button>().Any(button => button.Text == "수동 새로고침") &&
            controls.OfType<Button>().Any(button => button.Text == "로그 폴더 열기") &&
            labels.Contains("일반 ChatGPT/예약 작업: 공식 외부 조회 미지원"),
        CountdownTimer = countdownTimer is { Enabled: true, Interval: 1000 },
        ExactCreditExpiryIsRendered =
            labels.Any(label =>
                label.Contains(
                    expectedNearestExpiry,
                    StringComparison.Ordinal)) &&
            labels.Contains("초기화권 상세: 정확한 만료 2건"),
        CloudMetadata = cloudMetadataIsAccurate,
        AccountRateLimitOnly =
            rateLimitGrid.Rows.Count == 1 &&
            rateLimitGrid.Rows[0].Cells["bucket"].Value?.ToString() == "codex" &&
            rateLimitGrid.Rows[0].Cells["used"].Value?.ToString() == "25%",
        UsageScopeIsExplicit = labels.Contains(
            "기본 계정 한도(codex)만 표시합니다. 모델별 보조 버킷은 숨깁니다. 토큰 사용량은 계정 전체 집계이며 서브에이전트 사용분을 분리할 수 없습니다.")
    };
});
Check(uiContract.SummaryLabels, "control tower summary exposes all required fields");
Check(uiContract.TaskColumns, "task grid exposes all required columns");
Check(uiContract.Filters, "task filter exposes all required states");
Check(
    uiContract.FailedFilterExcludesCompleted,
    "failed task filter excludes completed rows");
Check(
    uiContract.CompletedFilterIncludesCompleted,
    "completed task filter includes completed rows");
Check(
    uiContract.CompletedFilterShowsSelectedState,
    "selected task filter button is visually distinct");
Check(
    uiContract.RecentlyActiveIsExplicit,
    "recently active task has an explicit observed label and distinct style");
Check(
    uiContract.RunningFilterIncludesRecentActivity,
    "running filter includes recently active chats");
Check(uiContract.DetailTabs, "control tower detail tabs are ordered");
Check(
    uiContract.DiagnosticsActions,
    "diagnostics actions and unsupported ChatGPT notice exposed");
Check(uiContract.CountdownTimer, "countdown refresh uses a one-second UI timer");
Check(
    uiContract.ExactCreditExpiryIsRendered,
    "exact reset-credit expiry and authenticated detail status are rendered");
Check(
    uiContract.CloudMetadata,
    "cloud metadata is displayed without relabeling it as goal or error");
Check(
    uiContract.AccountRateLimitOnly,
    "usage UI displays only the canonical account rate-limit bucket");
Check(
    uiContract.UsageScopeIsExplicit,
    "usage UI explains account aggregation and hidden auxiliary buckets");

var failingTasksOnly = new FailingWorkSuccessfulUsageSource();
await using (var coordinator = new ControlTowerCoordinator(
                 failingTasksOnly,
                 failingTasksOnly,
                 null,
                 "fake codex",
                 TimeSpan.FromHours(1)))
{
    await coordinator.RefreshAsync();
    Check(
        coordinator.Current.Diagnostics.ConnectionState !=
        CodexConnectionState.Connected,
        "account success cannot hide thread-list failure");
    Check(
        coordinator.Current.Diagnostics.LastSuccessfulSync is null,
        "thread-list failure does not record successful sync");
}

AccountFleetContractParity.Run(Check);

if (failures.Count > 0)
{
    Console.Error.WriteLine("FAILED: " + string.Join(", ", failures));
    return 1;
}

Console.WriteLine($"All {checkCount} checks passed.");
return 0;

static JsonElement Json(string json)
{
    using var document = JsonDocument.Parse(json);
    return document.RootElement.Clone();
}

static IEnumerable<Control> Descendants(Control root)
{
    foreach (Control child in root.Controls)
    {
        yield return child;

        foreach (var descendant in Descendants(child))
        {
            yield return descendant;
        }
    }
}
