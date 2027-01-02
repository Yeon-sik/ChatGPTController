namespace ExperimentController.Tests;

internal static class InstalledStartupTests
{
    internal static void Run(string root)
    {
        string config = Path.Combine(root, "controller.env");
        File.WriteAllText(config, "# blank mode defaults to TEST\nEXP_MODE=\nEXP_PORT= 5172 \nEXP_ADMIN_PASSWORD=ignored\n");
        var defaults = InstalledStartup.ReadConfiguration(config, "TEST");
        if (defaults["EXP_PORT"] != "5172" || defaults.ContainsKey("EXP_ADMIN_PASSWORD"))
            throw new Exception("Installed settings must use DPAPI and trim nonempty settings.");

        File.WriteAllText(config, "EXP_MODE=TEST\nEXP_MODE=LIVE\n");
        if (InstalledStartup.ReadConfiguration(config, "LIVE")["EXP_MODE"] != "LIVE")
            throw new Exception("Installed settings must match the launcher's final nonempty value.");
        RequireRejected(config, "TEST");
        File.WriteAllText(config, "EXP_MODE=LIVE\nEXP_MODE=TEST\n");
        RequireRejected(config, "LIVE");
        File.WriteAllText(config, "EXP_MODE=TEST\nwrong setting\n");
        RequireRejected(config, "TEST");
    }

    private static void RequireRejected(string config, string mode)
    {
        try { InstalledStartup.ReadConfiguration(config, mode); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Invalid or changed installed settings must fail before any server work.");
    }
}
