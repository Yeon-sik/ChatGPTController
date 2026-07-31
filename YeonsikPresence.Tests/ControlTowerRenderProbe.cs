using System.Drawing.Imaging;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Views;
using ControlTowerTaskStatus = YeonsikPresence.ControlTower.Models.TaskStatus;

internal static class ControlTowerRenderProbe
{
    public static async Task<int> RunAsync(string outputPath)
    {
        return await StaTest.RunAsync(() =>
        {
            var fullOutputPath = Path.GetFullPath(outputPath);
            Directory.CreateDirectory(
                Path.GetDirectoryName(fullOutputPath)
                ?? throw new InvalidOperationException("출력 폴더를 확인할 수 없습니다."));

            using var form = new Form
            {
                ClientSize = new Size(1180, 660),
                Location = new Point(-32000, -32000),
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Text = "Yeonsik Presence"
            };
            using var tabs = new TabControl { Dock = DockStyle.Fill };
            var controlTowerPage = new TabPage("관제탑")
            {
                Padding = new Padding(3),
                UseVisualStyleBackColor = true
            };
            var discordPage = new TabPage("디스코드 송신")
            {
                Padding = new Padding(3),
                UseVisualStyleBackColor = true
            };
            using var view = new ControlTowerView { Dock = DockStyle.Fill };
            controlTowerPage.Controls.Add(view);
            tabs.TabPages.AddRange([controlTowerPage, discordPage]);
            tabs.SelectedIndex = 0;
            form.Controls.Add(tabs);
            view.Render(CreateSampleSnapshot());

            form.Show();
            Application.DoEvents();
            form.PerformLayout();
            SaveForm(form, fullOutputPath);

            var detailTabs = Descendants(view)
                .OfType<TabControl>()
                .Single();
            detailTabs.SelectedIndex = 1;
            Application.DoEvents();
            var usageOutputPath = AddSuffix(fullOutputPath, "-usage");
            SaveForm(form, usageOutputPath);

            detailTabs.SelectedIndex = 2;
            Application.DoEvents();
            var diagnosticsOutputPath = AddSuffix(fullOutputPath, "-diagnostics");
            SaveForm(form, diagnosticsOutputPath);

            form.Close();
            Console.WriteLine(fullOutputPath);
            Console.WriteLine(usageOutputPath);
            Console.WriteLine(diagnosticsOutputPath);
            return 0;
        });
    }

    private static void SaveForm(Form form, string outputPath)
    {
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
        bitmap.Save(outputPath, ImageFormat.Png);
    }

    private static string AddSuffix(string path, string suffix)
    {
        var directory = Path.GetDirectoryName(path) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        return Path.Combine(directory, $"{fileName}{suffix}{extension}");
    }

    private static ControlTowerSnapshot CreateSampleSnapshot()
    {
        var now = DateTimeOffset.Now;
        var today = DateOnly.FromDateTime(now.DateTime);
        var resetAt = now.AddMinutes(12).ToUnixTimeSeconds();
        var creditExpiry = now.AddDays(2).ToUnixTimeSeconds();

        return new ControlTowerSnapshot
        {
            Tasks =
            [
                new TaskSnapshot
                {
                    Source = TaskSource.Local,
                    Id = "local-live",
                    Name = "관제탑 최종 검증",
                    Cwd = @"C:\Github\디스코드표시용",
                    Status = ControlTowerTaskStatus.Running,
                    Confidence = DataConfidence.Live,
                    Goal = new GoalSnapshot
                    {
                        Objective = "Release 빌드와 회귀 검증",
                        TokenBudget = 1000,
                        TokensUsed = 620,
                        TimeUsedSeconds = 420
                    },
                    UpdatedAt = now
                },
                new TaskSnapshot
                {
                    Source = TaskSource.Local,
                    Id = "local-observed",
                    Name = "데스크톱 채팅 최근 활동",
                    Cwd = @"C:\Github\디스코드표시용",
                    Status = ControlTowerTaskStatus.RecentlyActive,
                    RawStatus = "notLoaded",
                    Confidence = DataConfidence.Observed,
                    UpdatedAt = now.AddSeconds(-8)
                },
                new TaskSnapshot
                {
                    Source = TaskSource.Local,
                    Id = "local-new-chat",
                    Name = "새 채팅 자동 추가",
                    Cwd = @"C:\Github\새로운작업",
                    Status = ControlTowerTaskStatus.InputRequired,
                    Confidence = DataConfidence.Live,
                    InputRequired = true,
                    UpdatedAt = now.AddMinutes(-2)
                },
                new TaskSnapshot
                {
                    Source = TaskSource.Cloud,
                    Id = "cloud-ready",
                    Url = "https://chatgpt.com/codex/tasks/cloud-ready",
                    Name = "Cloud 검토 작업",
                    Status = ControlTowerTaskStatus.Completed,
                    RawStatus = "ready",
                    Confidence = DataConfidence.Cloud,
                    EnvironmentId = "env-review",
                    EnvironmentLabel = "review",
                    Summary = "3 files, +10/-2",
                    IsReview = true,
                    AttemptTotal = 1,
                    UpdatedAt = now.AddMinutes(-30)
                }
            ],
            Account = new AccountSnapshot
            {
                Authenticated = true,
                RequiresOpenAiAuth = true,
                AuthMode = "chatgpt",
                PlanType = "pro"
            },
            Usage = new UsageSnapshot
            {
                LifetimeTokens = 125_000,
                PeakDailyTokens = 31_000,
                LongestRunningTurnSec = 3_600,
                CurrentStreakDays = 4,
                LongestStreakDays = 11,
                DailyUsageBuckets =
                [
                    new DailyUsageBucket
                    {
                        StartDate = today.AddDays(-2),
                        Tokens = 8_000
                    },
                    new DailyUsageBucket
                    {
                        StartDate = today.AddDays(-1),
                        Tokens = 12_000
                    },
                    new DailyUsageBucket
                    {
                        StartDate = today,
                        Tokens = 15_000
                    }
                ]
            },
            RateLimits = new RateLimitCollection
            {
                RateLimitsByLimitId = new Dictionary<string, RateLimitSnapshot>
                {
                    ["codex_bengalfox"] = new()
                    {
                        LimitId = "codex_bengalfox",
                        LimitName = "GPT-5.3-Codex-Spark",
                        Primary = new RateLimitWindow
                        {
                            UsedPercent = 81,
                            WindowDurationMins = 300,
                            ResetsAtUnixSeconds = now.AddMinutes(4).ToUnixTimeSeconds()
                        }
                    },
                    ["codex"] = new()
                    {
                        LimitId = "codex",
                        LimitName = "Codex",
                        PlanType = "pro",
                        Primary = new RateLimitWindow
                        {
                            UsedPercent = 38,
                            WindowDurationMins = 300,
                            ResetsAtUnixSeconds = resetAt
                        },
                        Secondary = new RateLimitWindow
                        {
                            UsedPercent = 14,
                            WindowDurationMins = 10080,
                            ResetsAtUnixSeconds = now.AddDays(5).ToUnixTimeSeconds()
                        }
                    }
                },
                ResetCredits = new ResetCreditCollection
                {
                    AvailableCount = 1,
                    Credits =
                    [
                        new ResetCreditSnapshot
                        {
                            Status = "available",
                            ExpiresAtUnixSeconds = creditExpiry
                        }
                    ]
                }
            },
            Diagnostics = new ControlTowerDiagnostics
            {
                ConnectionState = CodexConnectionState.Connected,
                LastSuccessfulSync = now,
                ExecutableResult = @"PATH에서 탐지: C:\Users\user\AppData\Roaming\npm\codex.cmd",
                ConnectionMethod = "codex app-server / stdio JSON-RPC",
                CloudCliAvailable = true,
                CloudCliStatus = "지원됨 · 1개",
                LoadedThreadCount = 1,
                UsageApiAvailable = true,
                ResetCreditDetailsStatus = "정확한 만료 1건"
            },
            CapturedAt = now
        };
    }

    private static IEnumerable<Control> Descendants(Control root)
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

}
