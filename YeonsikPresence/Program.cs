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
            MessageBox.Show("Yeonsik Presence is already running.", "Yeonsik Presence", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => MessageBox.Show("An unexpected error occurred. See the local app log for details.", "Yeonsik Presence", MessageBoxButtons.OK, MessageBoxIcon.Error);
        var startInMinimalMode = args.Contains(
            "--startup",
            StringComparer.OrdinalIgnoreCase);
        Application.Run(new MainForm(startInMinimalMode));
    }
}
