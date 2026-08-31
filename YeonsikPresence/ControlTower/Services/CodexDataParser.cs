using System.Globalization;
using System.Text.Json;
using YeonsikPresence.ControlTower.Models;
using ControlTowerTaskStatus = YeonsikPresence.ControlTower.Models.TaskStatus;

namespace YeonsikPresence.ControlTower.Services;

/// <summary>
/// Lenient, side-effect-free parsers for the supported Codex app-server read APIs.
/// The parsers accept either a full JSON-RPC response or its result payload.
/// </summary>
public static class CodexDataParser
{
    private delegate bool ElementParser<T>(
        JsonElement root,
        out T? value,
        out string? error)
        where T : class;

    public static bool TryParseAccount(
        string json,
        out AccountSnapshot? snapshot,
        out string? error) =>
        TryParseJson(json, TryParseAccount, out snapshot, out error);

    public static bool TryParseAccount(
        JsonElement root,
        out AccountSnapshot? snapshot,
        out string? error)
    {
        snapshot = null;
        if (!TryUnwrapResponse(root, out var payload, out error))
        {
            return false;
        }

        if (payload.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            snapshot = new AccountSnapshot();
            error = null;
            return true;
        }

        if (payload.ValueKind != JsonValueKind.Object)
        {
            error = "Account payload must be a JSON object.";
            return false;
        }

        var authenticated = ReadBooleanProperty(payload, "authenticated");
        var requiresOpenAiAuth = ReadBooleanProperty(
            payload,
            "requiresOpenaiAuth",
            "requiresOpenAIAuth");
        var authMode = ReadStringProperty(payload, "authMode");
        var accountId = ReadStringProperty(payload, "accountId", "id");
        var planType = ReadStringProperty(payload, "planType");
        var email = ReadStringProperty(payload, "email");
        var accountType = ReadStringProperty(payload, "accountType", "type");
        var usesCodexManagedCredentials = ReadBooleanProperty(
            payload,
            "usesCodexManagedCredentials");

        if (TryGetProperty(payload, out var accountElement, "account"))
        {
            if (accountElement.ValueKind == JsonValueKind.Null)
            {
                authenticated ??= false;
            }
            else if (accountElement.ValueKind == JsonValueKind.Object)
            {
                authenticated ??= true;
                accountId ??= ReadStringProperty(
                    accountElement,
                    "accountId",
                    "id");
                accountType ??= ReadStringProperty(accountElement, "type");
                authMode ??= accountType;
                planType ??= ReadStringProperty(accountElement, "planType");
                email ??= ReadStringProperty(accountElement, "email");
                usesCodexManagedCredentials ??= ReadBooleanProperty(
                    accountElement,
                    "usesCodexManagedCredentials");
            }
        }
        else if (TryGetProperty(payload, out _, "type"))
        {
            // Also accept the account object itself rather than the response wrapper.
            authenticated ??= true;
            accountId ??= ReadStringProperty(payload, "accountId", "id");
            accountType ??= ReadStringProperty(payload, "type");
            authMode ??= accountType;
            planType ??= ReadStringProperty(payload, "planType");
            email ??= ReadStringProperty(payload, "email");
            usesCodexManagedCredentials ??= ReadBooleanProperty(
                payload,
                "usesCodexManagedCredentials");
        }

        snapshot = new AccountSnapshot
        {
            Authenticated = authenticated,
            RequiresOpenAiAuth = requiresOpenAiAuth,
            AuthMode = authMode,
            AccountId = accountId,
            PlanType = planType,
            Email = email,
            AccountType = accountType,
            UsesCodexManagedCredentials = usesCodexManagedCredentials
        };
        error = null;
        return true;
    }

    public static bool TryParseAccountRead(
        string json,
        out AccountSnapshot? snapshot,
        out string? error) =>
        TryParseAccount(json, out snapshot, out error);

    public static bool TryParseAccountRead(
        JsonElement root,
        out AccountSnapshot? snapshot,
        out string? error) =>
        TryParseAccount(root, out snapshot, out error);

    public static bool TryParseRateLimits(
        string json,
        out RateLimitCollection? snapshot,
        out string? error) =>
        TryParseJson(json, TryParseRateLimits, out snapshot, out error);

    public static bool TryParseRateLimits(
        JsonElement root,
        out RateLimitCollection? snapshot,
        out string? error)
    {
        snapshot = null;
        if (!TryUnwrapResponse(root, out var payload, out error))
        {
            return false;
        }

        if (payload.ValueKind != JsonValueKind.Object)
        {
            error = "Rate-limit payload must be a JSON object.";
            return false;
        }

        RateLimitSnapshot? fallback = null;
        JsonElement rateLimitElement = default;
        var hasRateLimitElement = false;
        if (TryGetProperty(payload, out var fallbackElement, "rateLimits", "rateLimit"))
        {
            rateLimitElement = fallbackElement;
            hasRateLimitElement = true;
            if (fallbackElement.ValueKind == JsonValueKind.Object)
            {
                fallback = ParseRateLimitSnapshot(fallbackElement);
            }
        }
        else if (LooksLikeRateLimitSnapshot(payload))
        {
            fallback = ParseRateLimitSnapshot(payload);
        }

        IReadOnlyDictionary<string, RateLimitSnapshot>? byLimitId = null;
        if (TryGetProperty(
                payload,
                out var byLimitIdElement,
                "rateLimitsByLimitId",
                "rateLimitsById"))
        {
            if (byLimitIdElement.ValueKind == JsonValueKind.Object)
            {
                var parsed = new Dictionary<string, RateLimitSnapshot>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var property in byLimitIdElement.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.Object)
                    {
                        var parsedItem = ParseRateLimitSnapshot(property.Value);
                        parsed[property.Name] = string.IsNullOrWhiteSpace(parsedItem.LimitId)
                            ? parsedItem with { LimitId = property.Name }
                            : parsedItem;
                    }
                }

                byLimitId = parsed;
            }
            else if (byLimitIdElement.ValueKind == JsonValueKind.Array)
            {
                var parsed = new Dictionary<string, RateLimitSnapshot>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var item in byLimitIdElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var parsedItem = ParseRateLimitSnapshot(item);
                    if (!string.IsNullOrWhiteSpace(parsedItem.LimitId))
                    {
                        parsed[parsedItem.LimitId] = parsedItem;
                    }
                }

                byLimitId = parsed;
            }
        }

        ResetCreditCollection? resetCredits = null;
        var hasResetCreditElement = TryGetProperty(
                payload,
                out var resetCreditsElement,
                "rateLimitResetCredits",
                "resetCredits",
                "reset_credits");
        if (!hasResetCreditElement &&
            hasRateLimitElement &&
            rateLimitElement.ValueKind == JsonValueKind.Object)
        {
            hasResetCreditElement = TryGetProperty(
                rateLimitElement,
                out resetCreditsElement,
                "rateLimitResetCredits",
                "resetCredits",
                "reset_credits");
        }

        if (hasResetCreditElement)
        {
            if (resetCreditsElement.ValueKind == JsonValueKind.Object)
            {
                resetCredits = ParseResetCreditCollection(resetCreditsElement);
            }
        }

        snapshot = new RateLimitCollection
        {
            Fallback = fallback,
            RateLimitsByLimitId = byLimitId,
            ResetCredits = resetCredits
        };
        error = null;
        return true;
    }

    public static bool TryParseRateLimitsRead(
        string json,
        out RateLimitCollection? snapshot,
        out string? error) =>
        TryParseRateLimits(json, out snapshot, out error);

    public static bool TryParseRateLimitsRead(
        JsonElement root,
        out RateLimitCollection? snapshot,
        out string? error) =>
        TryParseRateLimits(root, out snapshot, out error);

    public static bool TryParseUsage(
        string json,
        out UsageSnapshot? snapshot,
        out string? error) =>
        TryParseJson(json, TryParseUsage, out snapshot, out error);

    public static bool TryParseUsage(
        JsonElement root,
        out UsageSnapshot? snapshot,
        out string? error)
    {
        snapshot = null;
        if (!TryUnwrapResponse(root, out var payload, out error))
        {
            return false;
        }

        if (payload.ValueKind != JsonValueKind.Object)
        {
            error = "Usage payload must be a JSON object.";
            return false;
        }

        var summary = payload;
        if (TryGetProperty(payload, out var summaryElement, "summary")
            && summaryElement.ValueKind == JsonValueKind.Object)
        {
            summary = summaryElement;
        }

        IReadOnlyList<DailyUsageBucket>? buckets = null;
        if (TryGetProperty(
                payload,
                out var bucketsElement,
                "dailyUsageBuckets",
                "dailyBuckets"))
        {
            if (bucketsElement.ValueKind == JsonValueKind.Array)
            {
                var parsed = new List<DailyUsageBucket>();
                foreach (var item in bucketsElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var rawStartDate = ReadStringProperty(item, "startDate", "date");
                    parsed.Add(new DailyUsageBucket
                    {
                        StartDate = ParseDateOnly(rawStartDate),
                        RawStartDate = rawStartDate,
                        Tokens = ReadInt64Property(item, "tokens")
                    });
                }

                buckets = parsed;
            }
        }

        snapshot = new UsageSnapshot
        {
            LifetimeTokens = ReadInt64Property(summary, "lifetimeTokens"),
            PeakDailyTokens = ReadInt64Property(summary, "peakDailyTokens"),
            LongestRunningTurnSec = ReadInt64Property(summary, "longestRunningTurnSec"),
            CurrentStreakDays = ReadInt64Property(summary, "currentStreakDays"),
            LongestStreakDays = ReadInt64Property(summary, "longestStreakDays"),
            DailyUsageBuckets = buckets
        };
        error = null;
        return true;
    }

    public static bool TryParseUsageRead(
        string json,
        out UsageSnapshot? snapshot,
        out string? error) =>
        TryParseUsage(json, out snapshot, out error);

    public static bool TryParseUsageRead(
        JsonElement root,
        out UsageSnapshot? snapshot,
        out string? error) =>
        TryParseUsage(root, out snapshot, out error);

    public static bool TryParseThreadList(
        string json,
        out ThreadListParseResult? result,
        out string? error) =>
        TryParseJson(json, TryParseThreadList, out result, out error);

    public static bool TryParseThreadList(
        JsonElement root,
        out ThreadListParseResult? result,
        out string? error)
    {
        result = null;
        if (!TryUnwrapResponse(root, out var payload, out error))
        {
            return false;
        }

        JsonElement dataElement;
        string? nextCursor = null;
        string? backwardsCursor = null;

        if (payload.ValueKind == JsonValueKind.Array)
        {
            dataElement = payload;
        }
        else if (payload.ValueKind == JsonValueKind.Object
                 && TryGetProperty(payload, out dataElement, "data", "threads"))
        {
            nextCursor = ReadStringProperty(payload, "nextCursor");
            backwardsCursor = ReadStringProperty(payload, "backwardsCursor");
        }
        else
        {
            error = "Thread-list payload does not contain a data array.";
            return false;
        }

        if (dataElement.ValueKind != JsonValueKind.Array)
        {
            error = "Thread-list data must be a JSON array.";
            return false;
        }

        var snapshots = new List<TaskSnapshot>();
        foreach (var item in dataElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var thread = item;
            if (TryGetProperty(item, out var nestedThread, "thread")
                && nestedThread.ValueKind == JsonValueKind.Object)
            {
                thread = nestedThread;
            }

            snapshots.Add(ParseLocalThread(thread));
        }

        result = new ThreadListParseResult
        {
            Snapshots = snapshots,
            NextCursor = nextCursor,
            BackwardsCursor = backwardsCursor
        };
        error = null;
        return true;
    }

    public static bool TryParseLoadedThreadIds(
        string json,
        out IReadOnlySet<string>? threadIds,
        out string? error) =>
        TryParseJson(json, TryParseLoadedThreadIds, out threadIds, out error);

    public static bool TryParseLoadedThreadIds(
        JsonElement root,
        out IReadOnlySet<string>? threadIds,
        out string? error)
    {
        threadIds = null;
        if (!TryUnwrapResponse(root, out var payload, out error))
        {
            return false;
        }

        JsonElement dataElement;
        if (payload.ValueKind == JsonValueKind.Array)
        {
            dataElement = payload;
        }
        else if (payload.ValueKind == JsonValueKind.Object
                 && TryGetProperty(payload, out dataElement, "data", "threadIds"))
        {
        }
        else
        {
            error = "Loaded-thread payload does not contain a data array.";
            return false;
        }

        if (dataElement.ValueKind != JsonValueKind.Array)
        {
            error = "Loaded-thread data must be a JSON array.";
            return false;
        }

        var parsed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in dataElement.EnumerateArray())
        {
            var id = item.ValueKind == JsonValueKind.Object
                ? ReadStringProperty(item, "id", "threadId")
                : ReadString(item);
            if (!string.IsNullOrWhiteSpace(id))
            {
                parsed.Add(id);
            }
        }

        threadIds = parsed;
        error = null;
        return true;
    }

    public static bool TryParseThreadLoadedList(
        string json,
        out IReadOnlySet<string>? threadIds,
        out string? error) =>
        TryParseLoadedThreadIds(json, out threadIds, out error);

    public static bool TryParseThreadLoadedList(
        JsonElement root,
        out IReadOnlySet<string>? threadIds,
        out string? error) =>
        TryParseLoadedThreadIds(root, out threadIds, out error);

    public static bool TryParseGoal(
        string json,
        out GoalSnapshot? goal,
        out string? error) =>
        TryParseJson(json, TryParseGoal, out goal, out error);

    public static bool TryParseGoal(
        JsonElement root,
        out GoalSnapshot? goal,
        out string? error)
    {
        goal = null;
        if (!TryUnwrapResponse(root, out var payload, out error))
        {
            return false;
        }

        if (payload.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            error = null;
            return true;
        }

        if (payload.ValueKind != JsonValueKind.Object)
        {
            error = "Goal payload must be a JSON object or null.";
            return false;
        }

        if (TryGetProperty(payload, out var goalElement, "goal"))
        {
            if (goalElement.ValueKind == JsonValueKind.Null)
            {
                error = null;
                return true;
            }

            if (goalElement.ValueKind != JsonValueKind.Object)
            {
                error = "Goal value must be a JSON object or null.";
                return false;
            }

            goal = ParseGoalSnapshot(goalElement);
            error = null;
            return true;
        }

        if (LooksLikeGoal(payload))
        {
            goal = ParseGoalSnapshot(payload);
        }

        // A response without a goal field is treated as an unavailable goal,
        // not as an invented empty goal.
        error = null;
        return true;
    }

    public static bool TryParseThreadGoal(
        string json,
        out GoalSnapshot? goal,
        out string? error) =>
        TryParseGoal(json, out goal, out error);

    public static bool TryParseThreadGoal(
        JsonElement root,
        out GoalSnapshot? goal,
        out string? error) =>
        TryParseGoal(root, out goal, out error);

    private static RateLimitSnapshot ParseRateLimitSnapshot(JsonElement element)
    {
        return new RateLimitSnapshot
        {
            LimitId = ReadStringProperty(element, "limitId"),
            LimitName = ReadStringProperty(element, "limitName"),
            Primary = ParseRateLimitWindowProperty(element, "primary"),
            Secondary = ParseRateLimitWindowProperty(element, "secondary"),
            Credits = ParseCreditBalanceProperty(element, "credits"),
            IndividualLimit = ParseIndividualLimitProperty(element, "individualLimit"),
            SpendControlReached = ReadBooleanProperty(element, "spendControlReached"),
            PlanType = ReadStringProperty(element, "planType"),
            RateLimitReachedType = ReadStringProperty(element, "rateLimitReachedType")
        };
    }

    private static RateLimitWindow? ParseRateLimitWindowProperty(
        JsonElement parent,
        params string[] names)
    {
        if (!TryGetProperty(parent, out var element, names)
            || element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new RateLimitWindow
        {
            UsedPercent = ReadDoubleProperty(element, "usedPercent"),
            ReportedRemainingPercent = ReadPercentageProperty(
                element,
                "remainingPercent"),
            WindowDurationMins = ReadInt64Property(
                element,
                "windowDurationMins",
                "windowDurationMinutes",
                "windowMinutes"),
            ResetsAtUnixSeconds = ReadTimestampAsUnixSeconds(
                element,
                "resetsAt")
        };
    }

    private static CreditBalanceSnapshot? ParseCreditBalanceProperty(
        JsonElement parent,
        params string[] names)
    {
        if (!TryGetProperty(parent, out var element, names)
            || element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new CreditBalanceSnapshot
        {
            HasCredits = ReadBooleanProperty(element, "hasCredits"),
            Unlimited = ReadBooleanProperty(element, "unlimited"),
            Balance = ReadStringProperty(element, "balance")
        };
    }

    private static IndividualRateLimitSnapshot? ParseIndividualLimitProperty(
        JsonElement parent,
        params string[] names)
    {
        if (!TryGetProperty(parent, out var element, names)
            || element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new IndividualRateLimitSnapshot
        {
            Limit = ReadStringProperty(element, "limit"),
            Used = ReadStringProperty(element, "used"),
            RemainingPercent = ReadDoubleProperty(element, "remainingPercent"),
            ResetsAtUnixSeconds = ReadTimestampAsUnixSeconds(
                element,
                "resetsAt")
        };
    }

    private static ResetCreditCollection ParseResetCreditCollection(JsonElement element)
    {
        IReadOnlyList<ResetCreditSnapshot>? credits = null;
        if (TryGetProperty(
                element,
                out var creditsElement,
                "credits",
                "resetCredits",
                "reset_credits")
            && creditsElement.ValueKind == JsonValueKind.Array)
        {
            var parsed = new List<ResetCreditSnapshot>();
            foreach (var item in creditsElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                parsed.Add(new ResetCreditSnapshot
                {
                    Status = ReadStringProperty(item, "status"),
                    GrantedAtUnixSeconds = ReadTimestampAsUnixSeconds(
                        item,
                        "grantedAt"),
                    ExpiresAtUnixSeconds = ReadTimestampAsUnixSeconds(
                        item,
                        "expiresAt"),
                    Title = ReadStringProperty(item, "title")
                });
            }

            credits = parsed;
        }

        return new ResetCreditCollection
        {
            AvailableCount = ReadInt64Property(element, "availableCount"),
            Credits = credits
        };
    }

    private static TaskSnapshot ParseLocalThread(JsonElement thread)
    {
        var cwd = ReadStringProperty(thread, "cwd", "workingDirectory");
        var status = ParseLocalThreadStatus(thread);
        var goal = ParseNestedGoal(thread);

        return new TaskSnapshot
        {
            Source = TaskSource.Local,
            Id = ReadStringProperty(thread, "id", "threadId"),
            Url = ReadStringProperty(thread, "url"),
            Name = FirstNonBlank(
                ReadStringProperty(thread, "name"),
                ReadStringProperty(thread, "title"),
                ReadStringProperty(thread, "preview")),
            Cwd = cwd,
            Project = FirstNonBlank(
                ReadStringProperty(thread, "project", "projectName")),
            ThreadPath = ReadStringProperty(thread, "path"),
            Status = status.Status,
            RawStatus = status.RawStatus,
            Confidence = status.Confidence,
            Goal = goal,
            PlanProgressPercent = ReadPercentageProperty(
                thread,
                "planProgressPercent",
                "planProgress"),
            UsedTokens = ReadInt64Property(thread, "usedTokens", "tokensUsed")
                         ?? goal?.TokensUsed,
            TokenBudget = ReadInt64Property(thread, "tokenBudget")
                          ?? goal?.TokenBudget,
            ElapsedSeconds = ReadInt64Property(
                                 thread,
                                 "elapsedSeconds",
                                 "timeUsedSeconds")
                             ?? goal?.TimeUsedSeconds,
            CreatedAt = ReadDateTimeOffsetProperty(thread, "createdAt"),
            UpdatedAt = ReadDateTimeOffsetProperty(
                thread,
                "updatedAt",
                "lastUpdatedAt"),
            InputRequired = status.InputRequired,
            ApprovalRequired = status.ApprovalRequired,
            ErrorSummary = ReadErrorProperty(
                thread,
                "errorSummary",
                "lastError",
                "error")
        };
    }

    private static GoalSnapshot? ParseNestedGoal(JsonElement thread)
    {
        if (!TryGetProperty(thread, out var goalElement, "goal")
            || goalElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return ParseGoalSnapshot(goalElement);
    }

    private static GoalSnapshot ParseGoalSnapshot(JsonElement element)
    {
        var rawStatus = ReadStringProperty(element, "status");
        return new GoalSnapshot
        {
            ThreadId = ReadStringProperty(element, "threadId"),
            Objective = ReadStringProperty(element, "objective"),
            Status = MapGoalStatus(rawStatus),
            RawStatus = rawStatus,
            TokenBudget = ReadInt64Property(element, "tokenBudget"),
            TokensUsed = ReadInt64Property(element, "tokensUsed", "usedTokens"),
            TimeUsedSeconds = ReadInt64Property(
                element,
                "timeUsedSeconds",
                "elapsedSeconds"),
            CreatedAt = ReadDateTimeOffsetProperty(element, "createdAt"),
            UpdatedAt = ReadDateTimeOffsetProperty(element, "updatedAt")
        };
    }

    private static GoalStatus MapGoalStatus(string? rawStatus) =>
        NormalizeToken(rawStatus) switch
        {
            "active" => GoalStatus.Active,
            "paused" => GoalStatus.Paused,
            "complete" or "completed" => GoalStatus.Complete,
            "budgetlimited" => GoalStatus.BudgetLimited,
            "blocked" => GoalStatus.Blocked,
            "usagelimited" => GoalStatus.UsageLimited,
            _ => GoalStatus.Unknown
        };

    private static LocalStatusProjection ParseLocalThreadStatus(JsonElement thread)
    {
        if (!TryGetProperty(thread, out var statusElement, "status"))
        {
            return new LocalStatusProjection(
                ControlTowerTaskStatus.Unknown,
                DataConfidence.Persisted,
                null,
                null,
                null);
        }

        string? rawStatus;
        JsonElement activeFlags = default;
        var hasActiveFlags = false;

        if (statusElement.ValueKind == JsonValueKind.Object)
        {
            rawStatus = ReadStringProperty(statusElement, "type", "status");
            hasActiveFlags = TryGetProperty(
                statusElement,
                out activeFlags,
                "activeFlags",
                "flags");
        }
        else
        {
            rawStatus = ReadString(statusElement);
        }

        switch (NormalizeToken(rawStatus))
        {
            case "notloaded":
                // Persisted metadata is not evidence that a task is idle or complete.
                return new LocalStatusProjection(
                    ControlTowerTaskStatus.Unknown,
                    DataConfidence.Persisted,
                    null,
                    null,
                    rawStatus);

            case "idle":
                return new LocalStatusProjection(
                    ControlTowerTaskStatus.Idle,
                    DataConfidence.Persisted,
                    null,
                    null,
                    rawStatus);

            case "systemerror":
                return new LocalStatusProjection(
                    ControlTowerTaskStatus.Failed,
                    DataConfidence.Persisted,
                    null,
                    null,
                    rawStatus);

            case "active":
            {
                var approvalRequired = hasActiveFlags
                    ? ContainsActiveFlag(activeFlags, "waitingOnApproval")
                    : null;
                var inputRequired = hasActiveFlags
                    ? ContainsActiveFlag(activeFlags, "waitingOnUserInput")
                    : null;

                var mappedStatus = approvalRequired == true
                    ? ControlTowerTaskStatus.ApprovalRequired
                    : inputRequired == true
                        ? ControlTowerTaskStatus.InputRequired
                        : ControlTowerTaskStatus.Running;

                return new LocalStatusProjection(
                    mappedStatus,
                    DataConfidence.Persisted,
                    inputRequired,
                    approvalRequired,
                    rawStatus);
            }

            default:
                return new LocalStatusProjection(
                    ControlTowerTaskStatus.Unknown,
                    DataConfidence.Persisted,
                    null,
                    null,
                    rawStatus);
        }
    }

    private static bool? ContainsActiveFlag(JsonElement flags, string expected)
    {
        if (flags.ValueKind == JsonValueKind.Array)
        {
            foreach (var flag in flags.EnumerateArray())
            {
                var value = flag.ValueKind == JsonValueKind.Object
                    ? ReadStringProperty(flag, "type", "name")
                    : ReadString(flag);
                if (NormalizeToken(value) == NormalizeToken(expected))
                {
                    return true;
                }
            }

            return false;
        }

        if (flags.ValueKind == JsonValueKind.String)
        {
            return NormalizeToken(ReadString(flags)) == NormalizeToken(expected);
        }

        return null;
    }

    private static bool LooksLikeRateLimitSnapshot(JsonElement element) =>
        TryGetProperty(element, out _, "primary", "secondary", "limitId");

    private static bool LooksLikeGoal(JsonElement element) =>
        TryGetProperty(
            element,
            out _,
            "objective",
            "threadId",
            "tokenBudget",
            "tokensUsed");

    private static string? ReadErrorProperty(JsonElement element, params string[] names)
    {
        if (!TryGetProperty(element, out var errorElement, names)
            || errorElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (errorElement.ValueKind == JsonValueKind.Object)
        {
            return FirstNonBlank(
                ReadStringProperty(errorElement, "message"),
                ReadStringProperty(errorElement, "summary"),
                ReadStringProperty(errorElement, "details"));
        }

        return ReadString(errorElement);
    }

    private static double? ReadPercentageProperty(
        JsonElement element,
        params string[] names)
    {
        if (!TryGetProperty(element, out var value, names))
        {
            return null;
        }

        var parsed = ReadDouble(value);
        if (parsed is not null)
        {
            return Math.Clamp(parsed.Value, 0d, 100d);
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString()?.Trim().TrimEnd('%');
            if (double.TryParse(
                    text,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var percent)
                && double.IsFinite(percent))
            {
                return Math.Clamp(percent, 0d, 100d);
            }
        }

        return null;
    }

    private static DateTimeOffset? ReadDateTimeOffsetProperty(
        JsonElement element,
        params string[] names)
    {
        if (!TryGetProperty(element, out var value, names))
        {
            return null;
        }

        return ReadDateTimeOffset(value);
    }

    private static long? ReadTimestampAsUnixSeconds(
        JsonElement element,
        params string[] names)
    {
        var numeric = ReadInt64Property(element, names);
        if (numeric is not null)
        {
            return numeric;
        }

        return ReadDateTimeOffsetProperty(element, names)?.ToUnixTimeSeconds();
    }

    private static DateTimeOffset? ReadDateTimeOffset(JsonElement value)
    {
        if (ReadInt64(value) is long unixSeconds)
        {
            try
            {
                return DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            value.GetString(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    private static DateOnly? ParseDateOnly(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateOnly.TryParseExact(
                value,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var exact))
        {
            return exact;
        }

        return DateOnly.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces,
            out var parsed)
            ? parsed
            : null;
    }

    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static bool TryParseJson<T>(
        string json,
        ElementParser<T> parser,
        out T? value,
        out string? error)
        where T : class
    {
        value = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "JSON input is empty.";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return parser(document.RootElement, out value, out error);
        }
        catch (JsonException exception)
        {
            error = $"Invalid JSON: {exception.Message}";
            return false;
        }
        catch (ArgumentException exception)
        {
            error = $"Invalid JSON input: {exception.Message}";
            return false;
        }
    }

    private static bool TryUnwrapResponse(
        JsonElement root,
        out JsonElement payload,
        out string? error)
    {
        payload = default;
        error = null;

        if (root.ValueKind is JsonValueKind.Undefined)
        {
            error = "JSON value is undefined.";
            return false;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            payload = root;
            return true;
        }

        if (TryGetProperty(root, out var errorElement, "error")
            && errorElement.ValueKind is not JsonValueKind.Null
            and not JsonValueKind.Undefined)
        {
            error = ReadErrorProperty(root, "error")
                    ?? "Codex returned an error response.";
            return false;
        }

        if (TryGetProperty(root, out var resultElement, "result"))
        {
            payload = resultElement;
            return true;
        }

        // Notifications use params rather than result. Accepting them here also
        // makes the status parser reusable for captured notification payloads.
        if (TryGetProperty(root, out var paramsElement, "params")
            && TryGetProperty(root, out _, "method"))
        {
            payload = paramsElement;
            return true;
        }

        payload = root;
        return true;
    }

    private static bool TryGetProperty(
        JsonElement element,
        out JsonElement value,
        params string[] names)
    {
        value = default;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out value))
            {
                return true;
            }
        }

        foreach (var property in element.EnumerateObject())
        {
            var normalizedPropertyName = NormalizeToken(property.Name);
            foreach (var name in names)
            {
                if (normalizedPropertyName == NormalizeToken(name))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        return false;
    }

    private static string NormalizeToken(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return new string(
            value.Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant)
                .ToArray());
    }

    private static string? ReadStringProperty(
        JsonElement element,
        params string[] names) =>
        TryGetProperty(element, out var value, names)
            ? ReadString(value)
            : null;

    private static string? ReadString(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => bool.TrueString,
            JsonValueKind.False => bool.FalseString,
            _ => null
        };

    private static long? ReadInt64Property(
        JsonElement element,
        params string[] names) =>
        TryGetProperty(element, out var value, names)
            ? ReadInt64(value)
            : null;

    private static long? ReadInt64(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt64(out var integer))
            {
                return integer;
            }

            if (value.TryGetDecimal(out var decimalValue)
                && decimalValue >= long.MinValue
                && decimalValue <= long.MaxValue
                && decimal.Truncate(decimalValue) == decimalValue)
            {
                return decimal.ToInt64(decimalValue);
            }

            return null;
        }

        return value.ValueKind == JsonValueKind.String
               && long.TryParse(
                   value.GetString(),
                   NumberStyles.Integer,
                   CultureInfo.InvariantCulture,
                   out var parsed)
            ? parsed
            : null;
    }

    private static double? ReadDoubleProperty(
        JsonElement element,
        params string[] names) =>
        TryGetProperty(element, out var value, names)
            ? ReadDouble(value)
            : null;

    private static double? ReadDouble(JsonElement value)
    {
        double parsed;
        if (value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out parsed)
            && double.IsFinite(parsed))
        {
            return parsed;
        }

        if (value.ValueKind == JsonValueKind.String
            && double.TryParse(
                value.GetString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out parsed)
            && double.IsFinite(parsed))
        {
            return parsed;
        }

        return null;
    }

    private static bool? ReadBooleanProperty(
        JsonElement element,
        params string[] names) =>
        TryGetProperty(element, out var value, names)
            ? ReadBoolean(value)
            : null;

    private static bool? ReadBoolean(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.String
            && bool.TryParse(value.GetString(), out var parsed))
        {
            return parsed;
        }

        if (ReadInt64(value) is long integer && integer is 0 or 1)
        {
            return integer == 1;
        }

        return null;
    }

    private readonly record struct LocalStatusProjection(
        ControlTowerTaskStatus Status,
        DataConfidence Confidence,
        bool? InputRequired,
        bool? ApprovalRequired,
        string? RawStatus);
}
