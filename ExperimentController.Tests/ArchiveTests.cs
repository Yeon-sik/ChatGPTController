using ExperimentController.Archive;
using System.Text.Json;

namespace ExperimentController.Tests;

public static class ArchiveTests
{
    public static void Run(Store store)
    {
        Check(store.TestMode && !store.Stopped, "use a running, isolated test store");
        var module = new ArchiveModule(store);
        var input = "private example payload";
        store.Log("ARCHIVE_TEST", null, input);
        var activity = store.Events().First();
        var bookmark = module.Bookmark(activity.Id, "검토");
        Check(bookmark.EventId == activity.Id, "bookmark links an existing event");
        Reject<ArgumentException>(() => module.Bookmark(-1, null));
        Reject<ArgumentException>(() => module.Bookmark(activity.Id, "password=example"));
        Reject<ArgumentException>(() => module.Report(DateOnly.MaxValue));
        var report = module.Report(null);
        using (var file = module.OpenApproved(report))
        using (var reader = new StreamReader(file))
        {
            var text = reader.ReadToEnd();
            Check(text.Contains("ARCHIVE_TEST") && !text.Contains(input), "report excludes free-form detail");
        }
        Reject<InvalidOperationException>(() => module.StageAsync(report.Id, default).GetAwaiter().GetResult());
        Reject<InvalidOperationException>(() => module.OpenApproved(report with { Filename = "../experiment.sqlite" }));

        var folder = Directory.CreateDirectory(Path.Combine(store.Root, "archive-test-drive")).FullName;
        var drive = new DriveFolder(Path.Combine(store.Root, "archive"), folder);
        Check(new DriveFolder(store.Root, folder).Inspect().Bytes == null, "reject private storage overlap");
        using (var file = module.OpenApproved(report))
            drive.StageAsync(file, report.Filename, default).GetAwaiter().GetResult();
        Check(drive.Inspect().Bytes == report.SizeBytes, "local handoff and usage");
        using (var file = module.OpenApproved(report))
            Reject<InvalidOperationException>(() => drive.StageAsync(file, report.Filename, default).GetAwaiter().GetResult());

        var saved = Path.Combine(store.Root, "archive", "approved", report.Filename);
        File.Move(saved, saved + ".unavailable");
        Check(Project(module, report.Id).State == "MISSING", "missing files are detectable");
        Reject<InvalidOperationException>(() => module.OpenApproved(report));
        File.Move(saved + ".unavailable", saved);

        var capture = CaptureSettings.Load(testMode: true);
        if (capture == null)
        {
            Reject<InvalidOperationException>(() => module.Start(true, activity.Id));
            return;
        }
        Check(capture.Input.Contains("lavfi") && !capture.Input.Contains("desktop"), "synthetic input only");
        try
        {
            var shot = module.Start(true, activity.Id);
            shot.Done.WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
            var png = Project(module, shot.Id);
            Check(png.State == "REVIEW" && png.SizeBytes > 0, "synthetic screenshot saved for review");
            Reject<InvalidOperationException>(() => module.OpenApproved(png));
            File.Move(Path.Combine(store.Root, "archive", "review", png.Filename),
                Path.Combine(store.Root, "archive", "approved", png.Filename));
            using (var file = module.OpenApproved(png))
                Check(file.ReadByte() == 0x89 && Project(module, shot.Id).State == "APPROVED", "reviewed PNG");

            var video = module.Start(false, activity.Id);
            Check(module.Bookmark(store.Events(type: "CAPTURE_STARTED").First().Id, null).RecordingId == video.Id,
                "capture start aligns with the millisecond event clock");
            Reject<InvalidOperationException>(() => module.Start(false, null));
            Thread.Sleep(1200);
            store.Log("VIDEO_TEST", null, "synthetic");
            Check(module.Bookmark(store.Events().First().Id, null).RecordingId == video.Id, "video timeline link");
            module.StopRecording();
            video.Done.WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
            Check(Project(module, video.Id).State == "REVIEW", "synthetic recording closed");
            var interrupted = module.Start(false, null);
            module.Stop();
            interrupted.Done.WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
            Check(Project(module, interrupted.Id).State == "FAILED", "emergency stops synthetic capture");
        }
        finally { module.Stop(); }
    }

    private static ArchiveItem Project(ArchiveModule module, Guid id) =>
        JsonSerializer.SerializeToElement(module.Summary()).GetProperty("items")
            .Deserialize<ArchiveItem[]>()!.Single(i => i.Id == id);

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception($"Archive test failed: {name}");
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Archive test expected {typeof(T).Name}");
    }
}
