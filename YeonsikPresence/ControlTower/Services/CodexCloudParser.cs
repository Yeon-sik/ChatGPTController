using System.Globalization;
using System.Text.Json;
using YeonsikPresence.ControlTower.Models;
using ControlTowerTaskStatus = YeonsikPresence.ControlTower.Models.TaskStatus;

namespace YeonsikPresence.ControlTower.Services;

/// <summary>
/// Parses the JSON emitted by <c>codex cloud list --json</c>.
/// Cloud list output is metadata-only, so token and budget fields remain null.
/// </summary>
public static class CodexCloudParser
{
    private const int MaxSummaryLength = 512;

    public static bool TryParse(
        string json,
        out IReadOnlyList<TaskSnapshot>? snapshots,
        out string? error)
    {
        snapshots = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "JSON input is empty.";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return TryParse(document.RootElement, out snapshots, out error);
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

    public static bool TryParse(
        JsonElement root,
        out IReadOnlyList<TaskSnapshot>? snapshots,
        out string? error)
    {
        snapshots = null;
        error = null;

        if (!TryFindTaskArray(root, out var taskArray, out error))
        {
            return false;
        }

        var parsed = new List<TaskSnapshot>();
        foreach (var item in taskArray.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            parsed.Add(ParseTask(item));
        }

        snapshots = parsed;
        return true;
    }

    public static bool TryParseTasks(
        string json,
        out IReadOnlyList<TaskSnapshot>? snapshots,
        out string? error) =>
        TryParse(json, out snapshots, out error);

    public static bool TryParseTasks(
        JsonElement root,
        out IReadOnlyList<TaskSnapshot>? snapshots,
        out string? error) =>
        TryParse(root, out snapshots, out error);

    public static bool TryParseCloudTasks(
        string json,
        out IReadOnlyList<TaskSnapshot>? snapshots,
        out string? error) =>
        TryParse(json, out snapshots, out error);

    public static bool TryParseCloudTasks(
        JsonElement root,
        out IReadOnlyList<TaskSnapshot>? snapshots,
        out string? error) =>
        TryParse(root, out snapshots, out error);

    private static TaskSnapshot ParseTask(JsonElement item)
    {
        var rawStatus = ReadStringProperty(item, "status");
        var status = MapStatus(rawStatus);
        var summary = ReadSummary(item);
        var environmentLabel = ReadStringProperty(
            item,
            "environment_label",
            "environmentLabel");

        return new TaskSnapshot
        {
            Source = TaskSource.Cloud,
            Id = ReadStringProperty(item, "id"),
            Url = ReadStringProperty(item, "url"),
            Name = ReadStringProperty(item, "title", "name"),
            Cwd = null,
            Project = null,
            Status = status,
            RawStatus = rawStatus,
            Confidence = DataConfidence.Cloud,
            Goal = null,
            PlanProgressPercent = null,
            UsedTokens = null,
            TokenBudget = null,
            ElapsedSeconds = null,
            UpdatedAt = ReadDateTimeOffsetProperty(
                item,
                "updated_at",
                "updatedAt"),
            InputRequired = null,
            ApprovalRequired = null,
            ErrorSummary = null,
            Summary = summary,
            EnvironmentId = ReadStringProperty(
                item,
                "environment_id",
                "environmentId"),
            EnvironmentLabel = environmentLabel,
            IsReview = ReadBooleanProperty(item, "is_review", "isReview"),
            AttemptTotal = ReadInt64Property(
                item,
                "attempt_total",
                "attemptTotal")
        };
    }

    private static ControlTowerTaskStatus MapStatus(string? rawStatus) =>
        NormalizeToken(rawStatus) switch
        {
            "running" or "inprogress" => ControlTowerTaskStatus.Running,
            "failed" or "error" => ControlTowerTaskStatus.Failed,
            "completed" or "succeeded" or "success" or "ready" =>
                ControlTowerTaskStatus.Completed,
            _ => ControlTowerTaskStatus.Unknown
        };

    private static string? ReadSummary(JsonElement item)
    {
        if (!TryGetProperty(item, out var summary, "summary")
            || summary.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (summary.ValueKind == JsonValueKind.String)
        {
            return LimitLength(summary.GetString());
        }

        if (summary.ValueKind == JsonValueKind.Object)
        {
            var filesChanged = ReadInt64Property(
                summary,
                "files_changed",
                "filesChanged");
            var linesAdded = ReadInt64Property(
                summary,
                "lines_added",
                "linesAdded");
            var linesRemoved = ReadInt64Property(
                summary,
                "lines_removed",
                "linesRemoved");

            if (filesChanged is not null
                || linesAdded is not null
                || linesRemoved is not null)
            {
                var parts = new List<string>();
                if (filesChanged is long files)
                {
                    parts.Add($"{files.ToString(CultureInfo.InvariantCulture)} files");
                }

                if (linesAdded is long added && linesRemoved is long removed)
                {
                    parts.Add(
                        $"+{added.ToString(CultureInfo.InvariantCulture)}"
                        + $"/-{removed.ToString(CultureInfo.InvariantCulture)} lines");
                }
                else if (linesAdded is long addedOnly)
                {
                    parts.Add($"+{addedOnly.ToString(CultureInfo.InvariantCulture)} lines");
                }
                else if (linesRemoved is long removedOnly)
                {
                    parts.Add($"-{removedOnly.ToString(CultureInfo.InvariantCulture)} lines");
                }

                return string.Join(", ", parts);
            }
        }

        return LimitLength(summary.GetRawText());
    }

    private static string? LimitLength(string? value)
    {
        if (value is null || value.Length <= MaxSummaryLength)
        {
            return value;
        }

        return string.Concat(value.AsSpan(0, MaxSummaryLength - 1), "…");
    }

    private static bool TryFindTaskArray(
        JsonElement root,
        out JsonElement taskArray,
        out string? error)
    {
        taskArray = default;
        error = null;

        if (root.ValueKind == JsonValueKind.Array)
        {
            taskArray = root;
            return true;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            error = "Cloud task payload must be an array or JSON object.";
            return false;
        }

        if (TryGetProperty(root, out var errorElement, "error")
            && errorElement.ValueKind is not JsonValueKind.Null
            and not JsonValueKind.Undefined)
        {
            error = ReadError(errorElement) ?? "Codex Cloud returned an error response.";
            return false;
        }

        if (TryGetProperty(root, out var result, "result"))
        {
            return TryFindTaskArray(result, out taskArray, out error);
        }

        if (TryGetProperty(root, out var wrapped, "tasks", "data"))
        {
            if (wrapped.ValueKind == JsonValueKind.Array)
            {
                taskArray = wrapped;
                return true;
            }

            if (wrapped.ValueKind == JsonValueKind.Object)
            {
                return TryFindTaskArray(wrapped, out taskArray, out error);
            }
        }

        error = "Cloud task payload does not contain a tasks or data array.";
        return false;
    }

    private static string? ReadError(JsonElement error)
    {
        if (error.ValueKind == JsonValueKind.Object)
        {
            return ReadStringProperty(error, "message", "summary", "details");
        }

        return ReadString(error);
    }

    private static DateTimeOffset? ReadDateTimeOffsetProperty(
        JsonElement element,
        params string[] names)
    {
        if (!TryGetProperty(element, out var value, names))
        {
            return null;
        }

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

        return value.ValueKind == JsonValueKind.String
               && DateTimeOffset.TryParse(
                   value.GetString(),
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal,
                   out var parsed)
            ? parsed
            : null;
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

    private static bool? ReadBooleanProperty(
        JsonElement element,
        params string[] names)
    {
        if (!TryGetProperty(element, out var value, names))
        {
            return null;
        }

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
}
