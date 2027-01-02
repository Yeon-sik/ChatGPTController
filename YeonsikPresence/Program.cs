using YeonsikPresence.Services;

namespace YeonsikPresence;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var instance = new SingleInstanceService();
        if (!instance.IsFirstInstance)
        {
            MessageBox.Show("이미 실행 중입니다. 트레이 아이콘을 오른쪽 클릭하고 ‘실행 모드 변경’을 선택하세요.\n" +
                "해당 메뉴가 없는 구버전은 Exit로 닫은 후 새 GPT Controller 바로가기를 여세요.",
                "GPT Controller", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => MessageBox.Show("An unexpected error occurred. See the local app log for details.", "Yeonsik Presence", MessageBoxButtons.OK, MessageBoxIcon.Error);
        var startInMinimalMode = args.Contains(
            "--startup",
            StringComparer.OrdinalIgnoreCase);
        // A saved Windows login shortcut must never silently opt into the experiment server.
        var mode = LaunchMode.Transmission;
        if (!startInMinimalMode)
        {
            if (new SettingsService(new AppLogger()).TryLoad(out var settings))
                UiTheme.Apply(settings!.ThemeMode);
            using var dialog = new LaunchModeDialog();
            if (dialog.ShowDialog() != DialogResult.OK) return;
            mode = dialog.SelectedMode;
        }
        Application.Run(new MainForm(mode, startInMinimalMode));
    }
}
