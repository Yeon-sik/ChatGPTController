using System.Text.Json;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.AccountFleet.Services;
using YeonsikPresence.ControlTower.Models;

/// <summary>
/// Runs the language-neutral Account Fleet v1 fixture suite against the
/// desktop mapper. Keep this adapter independent from the KMP test adapter:
/// the fixture and semantic contract, not shared runtime code, provide parity.
/// </summary>
internal static class AccountFleetContractParity
{
    public static void Run(Action<bool, string> check)
    {
        var fixturesPath = FindFixturesPath();
        foreach (var fixturePath in Directory.EnumerateFiles(fixturesPath, "*.json")
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(fixturePath));
            var root = document.RootElement;
            var fixtureName = root.GetProperty("name").GetString() ??
                              Path.GetFileNameWithoutExtension(fixturePath);
            check(root.GetProperty("schemaVersion").GetInt32() == 1,
                $"Account Fleet v1 fixture schema: {fixtureName}");

            var input = root.GetProperty("input");
            var limits = BuildRateLimits(input);
            var previous = root.TryGetProperty("previous", out var previousElement)
                ? BuildPrevious(previousElement)
                : (FiveHour: (QuotaWindowSnapshot?)null,
                   Weekly: (QuotaWindowSnapshot?)null);
            var expected = root.GetProperty("expected");

            AssertWindow(
                check,
                fixtureName,
                "fiveHour",
                QuotaWindowMapper.Find(
                    limits,
                    QuotaWindowKind.FiveHour,
                    previous.FiveHour),
                expected.GetProperty("fiveHour"));
            AssertWindow(
                check,
                fixtureName,
                "weekly",
                QuotaWindowMapper.Find(
                    limits,
                    QuotaWindowKind.Weekly,
                    previous.Weekly),
                expected.GetProperty("weekly"));

            var expectedCredits = expected.GetProperty("resetCredits");
            long? expectedCreditCount = expectedCredits.ValueKind == JsonValueKind.Null
                ? null
                : expectedCredits.GetProperty("availableCount").GetInt64();
            check(limits.ResetCredits?.AvailableCount == expectedCreditCount,
                $"Account Fleet v1 reset credits: {fixtureName}");
        }
    }

    private static (QuotaWindowSnapshot? FiveHour, QuotaWindowSnapshot? Weekly)
        BuildPrevious(JsonElement previous)
    {
        var limits = BuildRateLimits(previous, propertyName: "windows");
        return (
            QuotaWindowMapper.Find(limits, QuotaWindowKind.FiveHour),
            QuotaWindowMapper.Find(limits, QuotaWindowKind.Weekly));
    }

    private static RateLimitCollection BuildRateLimits(
        JsonElement source,
        string propertyName = "defaultQuota")
    {
        var windowsOwner = propertyName == "defaultQuota"
            ? source.GetProperty(propertyName)
            : source;
        var canonical = new RateLimitSnapshot
        {
            LimitId = "codex",
            Primary = ReadWindow(windowsOwner, "windows", 0),
            Secondary = ReadWindow(windowsOwner, "windows", 1)
        };
        var byId = new Dictionary<string, RateLimitSnapshot>(StringComparer.Ordinal)
        {
            ["codex"] = canonical
        };
        if (propertyName == "defaultQuota" &&
            source.TryGetProperty("additionalQuota", out var additional) &&
            additional.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var window in additional.EnumerateArray())
            {
                byId[$"additional-{index++}"] = new RateLimitSnapshot
                {
                    LimitId = $"additional-{index}",
                    Primary = ReadWindow(window)
                };
            }
        }

        return new RateLimitCollection
        {
            RateLimitsByLimitId = byId,
            ResetCredits = propertyName == "defaultQuota" &&
                           source.TryGetProperty("resetCredits", out var credits)
                ? ReadCredits(credits)
                : null
        };
    }

    private static RateLimitWindow? ReadWindow(
        JsonElement owner,
        string propertyName = "",
        int index = 0)
    {
        JsonElement element;
        if (string.IsNullOrEmpty(propertyName))
        {
            element = owner;
        }
        else if (!owner.TryGetProperty(propertyName, out var windows) ||
                 windows.ValueKind != JsonValueKind.Array ||
                 windows.GetArrayLength() <= index)
        {
            return null;
        }
        else
        {
            element = windows[index];
        }

        return new RateLimitWindow
        {
            UsedPercent = GetDoubleOrNull(element, "usedPercent"),
            ReportedRemainingPercent = GetDoubleOrNull(element, "remainingPercent"),
            WindowDurationMins = GetLongOrNull(element, "windowDurationMins"),
            ResetsAtUnixSeconds = GetLongOrNull(element, "resetsAtUnixSeconds")
        };
    }

    private static ResetCreditCollection? ReadCredits(JsonElement credits) =>
        credits.ValueKind == JsonValueKind.Null
            ? null
            : new ResetCreditCollection
            {
                AvailableCount = GetLongOrNull(credits, "availableCount")
            };

    private static void AssertWindow(
        Action<bool, string> check,
        string fixtureName,
        string windowName,
        QuotaWindowSnapshot? actual,
        JsonElement expected)
    {
        if (expected.ValueKind == JsonValueKind.Null)
        {
            check(actual is null,
                $"Account Fleet v1 {windowName} absent: {fixtureName}");
            return;
        }

        var expectedState = Enum.Parse<QuotaResetTimingState>(
            expected.GetProperty("timingState").GetString()!,
            ignoreCase: false);
        var expectedReset = GetLongOrNull(expected, "resetsAtUnixSeconds");
        var expectedObserved = GetLongOrNull(expected, "observedResetsAtUnixSeconds");
        check(
            actual is not null &&
            actual.WindowDurationMins == ExpectedDuration(windowName) &&
            actual.UsedPercent == GetDoubleOrNull(expected, "usedPercent") &&
            actual.RemainingPercent == GetDoubleOrNull(expected, "remainingPercent") &&
            actual.ResetsAt?.ToUnixTimeSeconds() == expectedReset &&
            actual.ObservedResetsAt?.ToUnixTimeSeconds() == expectedObserved &&
            actual.ResetTimingState == expectedState,
            $"Account Fleet v1 {windowName}: {fixtureName}");
    }

    private static long ExpectedDuration(string windowName) =>
        windowName == "fiveHour"
            ? QuotaWindowMapper.FiveHourWindowMinutes
            : QuotaWindowMapper.WeeklyWindowMinutes;

    private static double? GetDoubleOrNull(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) &&
        value.ValueKind != JsonValueKind.Null
            ? value.GetDouble()
            : null;

    private static long? GetLongOrNull(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) &&
        value.ValueKind != JsonValueKind.Null
            ? value.GetInt64()
            : null;

    private static string FindFixturesPath()
    {
        foreach (var start in new[]
                 {
                     new DirectoryInfo(AppContext.BaseDirectory),
                     new DirectoryInfo(Directory.GetCurrentDirectory())
                 })
        {
            for (var directory = start; directory is not null; directory = directory.Parent)
            {
                var candidate = Path.Combine(
                    directory.FullName,
                    "contracts",
                    "account-fleet",
                    "v1",
                    "fixtures");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new DirectoryNotFoundException("Account Fleet v1 fixtures were not found.");
    }
}
