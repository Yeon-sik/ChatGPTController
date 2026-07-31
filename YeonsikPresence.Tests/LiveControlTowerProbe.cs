using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;

internal static class LiveControlTowerProbe
{
    public static async Task<int> RunAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        if (!CodexAppServerClient.TryCreateDefault(
                out var appClient,
                out var executableResult) ||
            appClient is null)
        {
            Console.Error.WriteLine($"CLI: {executableResult}");
            return 2;
        }

        await using (appClient)
        {
            try
            {
                var tasks = await appClient.GetTasksAsync(timeout.Token);
                var account = await appClient.GetAccountAsync(timeout.Token);
                var rates = await appClient.GetRateLimitsAsync(timeout.Token);
                var usage = await appClient.GetUsageAsync(timeout.Token);

                Console.WriteLine($"CLI: {appClient.ExecutableResult}");
                Console.WriteLine($"AppServerConnected: {appClient.IsConnected}");
                Console.WriteLine($"Authenticated: {account?.Authenticated?.ToString() ?? "unknown"}");
                Console.WriteLine($"RequiresOpenAiAuth: {account?.RequiresOpenAiAuth?.ToString() ?? "unknown"}");
                Console.WriteLine($"Plan: {account?.PlanType ?? "unknown"}");
                Console.WriteLine($"LocalChats: {tasks.Count}");
                Console.WriteLine($"LiveTasks: {tasks.Count(task => task.Confidence == DataConfidence.Live)}");
                Console.WriteLine($"ObservedTasks: {tasks.Count(task => task.Confidence == DataConfidence.Observed)}");
                Console.WriteLine($"PersistedTasks: {tasks.Count(task => task.Confidence == DataConfidence.Persisted)}");
                Console.WriteLine($"LoadedThreads: {appClient.LoadedThreadCount?.ToString() ?? "unknown"}");
                Console.WriteLine($"RateBuckets: {rates?.EffectiveLimits.Count.ToString() ?? "unknown"}");
                foreach (var bucket in rates?.EffectiveLimits ?? Array.Empty<RateLimitSnapshot>())
                {
                    Console.WriteLine(
                        $"RateBucket: id={bucket.LimitId ?? "unknown"}; " +
                        $"name={bucket.LimitName ?? "unknown"}; " +
                        $"primary={FormatWindow(bucket.Primary)}; " +
                        $"secondary={FormatWindow(bucket.Secondary)}");
                }
                Console.WriteLine($"ResetCredits: {rates?.ResetCredits?.AvailableCount?.ToString() ?? "unknown"}");
                Console.WriteLine($"UsageApiAvailable: {appClient.UsageApiAvailable?.ToString() ?? "unknown"}");
                Console.WriteLine($"LifetimeTokens: {usage?.LifetimeTokens?.ToString() ?? "unknown"}");

                await using var resetCreditClient =
                    ChatGptResetCreditClient.CreateDefault();
                try
                {
                    var detailedResetCredits = await resetCreditClient
                        .GetResetCreditsAsync(timeout.Token);
                    var knownExpiries = detailedResetCredits?.Credits?
                        .Select(credit => credit.ExpiresAtLocal)
                        .Where(expiresAt => expiresAt is not null)
                        .Select(expiresAt => expiresAt!.Value)
                        .OrderBy(expiresAt => expiresAt)
                        .ToArray() ?? [];
                    Console.WriteLine(
                        $"DetailedResetCredits: " +
                        $"{detailedResetCredits?.AvailableCount?.ToString() ?? "unknown"}");
                    Console.WriteLine(
                        $"KnownResetCreditExpiries: {knownExpiries.Length}");
                    Console.WriteLine(
                        $"NearestResetCreditExpiry: " +
                        $"{(knownExpiries.Length > 0
                            ? knownExpiries[0].ToString("yyyy-MM-dd HH:mm:ss zzz")
                            : "unknown")}");
                    Console.WriteLine(
                        $"ResetCreditDetailsStatus: {resetCreditClient.Status}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"ResetCreditDetailsProbe: " +
                        $"{DiagnosticSanitizer.Summarize(ex.Message)}");
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"AppServerProbeFailed: {DiagnosticSanitizer.Summarize(ex.Message)}");
                return 3;
            }
        }

        if (CodexCloudClient.TryCreateDefault(
                out var cloudClient,
                out _) &&
            cloudClient is not null)
        {
            try
            {
                var cloudTasks = await cloudClient.GetTasksAsync(timeout.Token);
                Console.WriteLine($"CloudAvailable: {cloudClient.IsAvailable?.ToString() ?? "unknown"}");
                Console.WriteLine($"CloudTasks: {cloudTasks.Count}");
                Console.WriteLine($"CloudStatus: {cloudClient.Status}");
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"CloudProbe: {DiagnosticSanitizer.Summarize(ex.Message)}");
            }
        }

        await using (var coordinator = ControlTowerCoordinator.CreateDefault())
        {
            try
            {
                await coordinator.RefreshAsync(timeout.Token);
                var mergedResetCredits =
                    coordinator.Current.RateLimits?.ResetCredits;
                var mergedNearestExpiry = mergedResetCredits?.Credits?
                    .Select(credit => credit.ExpiresAtLocal)
                    .Where(expiresAt => expiresAt is not null)
                    .Select(expiresAt => expiresAt!.Value)
                    .OrderBy(expiresAt => expiresAt)
                    .FirstOrDefault();
                Console.WriteLine(
                    $"CoordinatorResetCredits: " +
                    $"{mergedResetCredits?.AvailableCount?.ToString() ?? "unknown"}");
                Console.WriteLine(
                    $"CoordinatorNearestResetCreditExpiry: " +
                    $"{(mergedNearestExpiry is { } expiry && expiry != default
                        ? expiry.ToString("yyyy-MM-dd HH:mm:ss zzz")
                        : "unknown")}");
                Console.WriteLine(
                    $"CoordinatorResetCreditStatus: " +
                    $"{coordinator.Current.Diagnostics.ResetCreditDetailsStatus ?? "unknown"}");
                var discordContent = DiscordPresenceContentFormatter.Format(
                    coordinator.Current);
                Console.WriteLine(
                    $"DiscordDetails: {discordContent.Details}");
                Console.WriteLine(
                    $"DiscordState: {discordContent.State}");
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"CoordinatorProbe: " +
                    $"{DiagnosticSanitizer.Summarize(ex.Message)}");
            }
        }

        return 0;
    }

    private static string FormatWindow(RateLimitWindow? window)
    {
        if (window is null)
        {
            return "unknown";
        }

        return
            $"used={window.UsedPercent?.ToString("0.##") ?? "unknown"}%;" +
            $"remaining={window.RemainingPercent?.ToString("0.##") ?? "unknown"}%;" +
            $"duration={window.WindowDurationMinutes?.ToString() ?? "unknown"}m;" +
            $"reset={window.ResetsAtLocal?.ToString("yyyy-MM-dd HH:mm:ss zzz") ?? "unknown"}";
    }
}
