using ExperimentController;
using ExperimentController.Tests;
using YeonsikPresence.ControlTower.Services;

var root = Directory.CreateTempSubdirectory("gpt-controller-tests-").FullName;
try
{
    InstalledStartupTests.Run(root);
    Console.WriteLine("PASS installed desktop configuration and mode guard");
    await AdapterTests.Run(true);
    Console.WriteLine("PASS provider adapters");
    using (var queue = new Store(Path.Combine(root, "queue"), true)) await ControllerTests.Run(queue);
    Console.WriteLine("PASS queue and recovery");
    using (var finance = new Store(Path.Combine(root, "finance"), true)) await FinanceTests.Run(finance);
    Console.WriteLine("PASS finance");
    using (var archive = new Store(Path.Combine(root, "archive"), true)) ArchiveTests.Run(archive);
    Console.WriteLine("PASS archive");
    var at = DateTimeOffset.UtcNow;
    var presence = new ExperimentPresence(at, false, 2, true, false, true, false);
    if (presence.Format(at)?.Details != "실험 진행 2 · 대기 2" ||
        presence.Format(at.AddSeconds(31)) != null || presence.Format(at.AddSeconds(-1)) != null ||
        (presence with { Stopped = true }).Format(at)?.Details != "실험 비상 정지")
        throw new Exception("presence freshness");
    var command = new CodexCliCommand("codex", "codex", []);
    Environment.SetEnvironmentVariable("EXP_FAKE", "private");
    if (command.CreateStartInfo([], root).Environment.ContainsKey("EXP_FAKE"))
        throw new Exception("controller environment leaked");
    Console.WriteLine("PASS Discord projection and child process environment");
}
finally
{
    Directory.Delete(root, true);
}
