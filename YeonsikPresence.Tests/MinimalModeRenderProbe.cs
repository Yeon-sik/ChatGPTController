using System.Drawing.Imaging;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Views;
using ControlTowerTaskStatus = YeonsikPresence.ControlTower.Models.TaskStatus;

internal static class MinimalModeRenderProbe
{
    public static Task<int> RunAsync(string outputPath)
    {
        return StaTest.RunAsync(() =>
        {
            var fullOutputPath = Path.GetFullPath(outputPath);
            Directory.CreateDirectory(
                Path.GetDirectoryName(fullOutputPath)
                ?? throw new InvalidOperationException(
                    "출력 폴더를 확인할 수 없습니다."));

            var now = DateTimeOffset.Now;
            using var form = new MinimalModeForm
            {
                Location = new Point(-32000, -32000)
            };
            form.Render(new ControlTowerSnapshot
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
                        Status = ControlTowerTaskStatus.RecentlyActive,
                        Confidence = DataConfidence.Observed
                    }
                ],
                RateLimits = new RateLimitCollection
                {
                    RateLimitsByLimitId = new Dictionary<string, RateLimitSnapshot>
                    {
                        ["codex"] = new()
                        {
                            LimitId = "codex",
                            Primary = new RateLimitWindow
                            {
                                UsedPercent = 32,
                                ResetsAtUnixSeconds = now
                                    .AddHours(2)
                                    .AddMinutes(14)
                                    .ToUnixTimeSeconds()
                            }
                        }
                    }
                }
            }, now);

            form.Show();
            Application.DoEvents();
            form.PerformLayout();

            using var bitmap = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            bitmap.Save(fullOutputPath, ImageFormat.Png);
            form.CloseForApplication();

            Console.WriteLine(fullOutputPath);
            return 0;
        });
    }
}
