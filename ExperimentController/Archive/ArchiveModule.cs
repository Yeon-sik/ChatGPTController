using System.Text.Json;

namespace ExperimentController.Archive;

public sealed record ArchiveItem(Guid Id, string Kind, DateTimeOffset StartedAt, DateTimeOffset? EndedAt,
    string Filename, string State, long? SizeBytes, string DriveState, long? EventId,
    bool? CloudSynced = null, DateTimeOffset? CloudCheckedAt = null);
public sealed record ArchiveBookmark(Guid Id, DateTimeOffset At, long EventId, string Note, Guid? RecordingId);
internal sealed record ArchiveCatalog(ArchiveItem[] Items, ArchiveBookmark[] Bookmarks);
internal sealed record ArchiveInput(long? EventId, string? Note, DateOnly? Date);
internal sealed record SyncInput(bool? Synced);

public sealed class ArchiveModule
{
    private const string Key = "archive-v1";
    private static readonly ArchiveCatalog Empty = new([], []);
    private readonly Store _store;
    private readonly CaptureSettings? _capture;
    private readonly DriveFolder _drive;
    private readonly string _review, _approved;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, (CaptureProcess Process, bool Still)> _active = [];
    private CancellationTokenSource? _staging;

    public ArchiveModule(Store store)
    {
        _store = store;
        _drive = new(store.Root, store.TestMode ? null : Environment.GetEnvironmentVariable("EXP_DRIVE_FOLDER"));
        _capture = _drive.OverlapsStorage ? null : CaptureSettings.Load(store.TestMode);
        _review = Directory.CreateDirectory(Path.Combine(store.Root, "archive", "review")).FullName;
        _approved = Directory.CreateDirectory(Path.Combine(store.Root, "archive", "approved")).FullName;
        if (Catalog.Items.Any(i => i.State == "CAPTURING" || i.DriveState == "COPYING"))
            store.Change(Key, Empty, c => c with
            {
                Items = c.Items.Select(i => i.State == "CAPTURING" ? i with { State = "INTERRUPTED" } :
                    i.DriveState == "COPYING" ? i with { DriveState = "FAILED" } : i).ToArray()
            }, "ERROR", null, "재시작 전 중단된 녹화 또는 Drive 복사를 확인하세요.");
    }

    private ArchiveCatalog Catalog => _store.Read(Key, Empty);

    public void Map(RouteGroupBuilder api)
    {
        api.MapPost("/archive/start", (ArchiveInput input) => new { id = Start(false, input.EventId).Id });
        api.MapPost("/archive/screenshot", async (ArchiveInput input) =>
        {
            var shot = Start(true, input.EventId);
            await shot.Done;
            return new { id = shot.Id };
        });
        api.MapPost("/archive/stop", () => { StopRecording(); return Results.Ok(new { ok = true }); });
        api.MapPost("/archive/bookmark", (ArchiveInput input) => Bookmark(input.EventId, input.Note));
        api.MapPost("/archive/report", (ArchiveInput input) => Report(input.Date));
        api.MapPost("/archive/{id:guid}/sync", (Guid id, SyncInput input) =>
        {
            RecordSync(id, input.Synced ?? throw new ArgumentException("동기화 결과를 선택하세요."));
            return Results.Ok(new { ok = true });
        });
        api.MapPost("/archive/{id:guid}/upload", async (Guid id, CancellationToken token) =>
        {
            await StageAsync(id, token);
            return Results.Ok(new { ok = true });
        });
        api.MapGet("/archive/{id:guid}/download", (Guid id) =>
        {
            var item = Find(id);
            var file = OpenApproved(item);
            return Results.File(file, "application/octet-stream", item.Filename, enableRangeProcessing: true);
        });
    }

    public object Summary()
    {
        var catalog = Catalog;
        var drive = _drive.Inspect();
        return new
        {
            _store.TestMode,
            localDate = DateOnly.FromDateTime(DateTime.Today),
            captureEnabled = _capture != null,
            recording = catalog.Items.Any(i => i.State == "CAPTURING" && i.Kind == "VIDEO"),
            driveConfigured = _drive.Configured,
            driveUsedBytes = drive.Bytes,
            driveQuotaBytes = DriveFolder.Quota,
            driveError = drive.Error,
            items = catalog.Items.Select(i => Project(i, drive)).ToArray(),
            catalog.Bookmarks
        };
    }

    private ArchiveItem Project(ArchiveItem item, DriveFolder.Inventory drive)
    {
        var state = item.State;
        if (state is "REVIEW" or "APPROVED")
        {
            var approvedSize = Size(_approved, item.Filename);
            var reviewSize = Size(_review, item.Filename);
            state = (approvedSize, reviewSize) switch
            {
                (null, null) => "MISSING",
                (null, long n) when n == item.SizeBytes && item.State == "REVIEW" => "REVIEW",
                (long n, null) when n == item.SizeBytes => "APPROVED",
                _ => "CHECK_FILE"
            };
        }
        var driveState = item.DriveState;
        if (driveState == "STAGED")
            driveState = drive.Bytes == null ? "UNKNOWN" :
                !drive.Files.TryGetValue(item.Filename, out var length) ? "MISSING" :
                length == item.SizeBytes ? "STAGED" : "CHECK_FILE";
        return item with { State = state, DriveState = driveState };
    }

    private static long? Size(string folder, string name)
    {
        try
        {
            var file = new FileInfo(Path.Combine(folder, name));
            if (!file.Exists) return null;
            CheckFolder(folder);
            return DriveFolder.IsLink(file.FullName) ? -1 : file.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return -1;
        }
    }

    private static void CheckFolder(string folder)
    {
        if (DriveFolder.IsLink(folder) || DriveFolder.IsLink(Path.GetDirectoryName(folder)!))
            throw new InvalidOperationException("보관 폴더에 연결 지점을 사용할 수 없습니다.");
    }

    private ArchiveItem Find(Guid id) =>
        Catalog.Items.FirstOrDefault(i => i.Id == id) ?? throw new ArgumentException("기록을 찾지 못했습니다.");

    internal FileStream OpenApproved(ArchiveItem item)
    {
        if (item.State is not ("REVIEW" or "APPROVED") || item.Filename != Path.GetFileName(item.Filename) ||
            Size(_review, item.Filename) != null || Size(_approved, item.Filename) != item.SizeBytes ||
            item.SizeBytes is not > 0)
            throw new InvalidOperationException("노트북에서 파일을 검토한 뒤 approved 폴더로 옮기세요.");
        return File.OpenRead(Path.Combine(_approved, item.Filename));
    }

    private Activity? Linked(long? eventId)
    {
        if (eventId == null) return null;
        if (eventId > 0 && eventId < long.MaxValue &&
            _store.Events(limit: 1, before: eventId + 1).FirstOrDefault() is { } match && match.Id == eventId)
            return match;
        throw new ArgumentException("활동 목록에서 다시 선택하세요.");
    }

    internal ArchiveBookmark Bookmark(long? eventId, string? note)
    {
        var activity = Linked(eventId) ?? throw new ArgumentException("기록할 활동을 선택하세요.");
        var recording = Catalog.Items.FirstOrDefault(i => i.Kind == "VIDEO" && i.StartedAt <= activity.At &&
            (activity.At <= i.EndedAt || i.State == "CAPTURING"));
        var mark = new ArchiveBookmark(Guid.NewGuid(), activity.At, activity.Id,
            string.IsNullOrWhiteSpace(note) ? "" : Store.Clean(note, 120), recording?.Id);
        _store.Change(Key, Empty, c => c with { Bookmarks = [mark, .. c.Bookmarks] },
            "BOOKMARK", null, $"활동 #{activity.Id} 북마크 추가");
        return mark;
    }

    internal ArchiveItem Report(DateOnly? selected)
    {
        EnsureRunning();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var day = selected ?? today;
        if (day.Year < 2000 || day > today) throw new ArgumentException("보고서 날짜를 확인하세요.");
        var from = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local));
        var to = new DateTimeOffset(day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local));
        var counts = new Dictionary<string, int>();
        long? before = null;
        while (true)
        {
            var logs = _store.Events(from: from, to: to.AddTicks(-1), limit: 1000, before: before);
            foreach (var activity in logs)
                counts[activity.Type] = counts.GetValueOrDefault(activity.Type) + 1;
            if (logs.Count < 1000) break;
            before = logs[^1].Id;
        }
        // Include only aggregate metadata. Never forward user-entered text or tool output.
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        var name = $"report-{day:yyyyMMdd}-{id:N}.json";
        var data = JsonSerializer.SerializeToUtf8Bytes(new
        {
            day, from, toExclusive = to, createdAt = now, count = counts.Values.Sum(), countsByType = counts
        }, new JsonSerializerOptions { WriteIndented = true });
        CheckFolder(_approved);
        using (var file = new FileStream(Path.Combine(_approved, name), FileMode.CreateNew, FileAccess.Write))
            file.Write(data);
        var item = new ArchiveItem(id, "REPORT", now, DateTimeOffset.UtcNow, name, "APPROVED", data.Length, "NONE", null);
        Add(item, "FILE_CREATED", $"일별 집계 {day:yyyy-MM-dd}");
        return item;
    }

    private void EnsureRunning()
    {
        if (_store.Stopped) throw new InvalidOperationException("비상 정지 중입니다.");
    }

    private void Add(ArchiveItem item, string type, string detail) =>
        _store.Change(Key, Empty, c => c with { Items = [item, .. c.Items] }, type, null, detail);

    private void Update(Guid id, Func<ArchiveItem, ArchiveItem> change, string type, string detail) =>
        _store.Change(Key, Empty, c => c with
        {
            Items = c.Items.Select(i => i.Id == id ? change(i) : i).ToArray()
        }, type, null, detail);

    internal (Guid Id, Task Done) Start(bool still, long? eventId)
    {
        lock (_gate)
        {
            EnsureRunning();
            if (_capture == null) throw new InvalidOperationException("노트북의 캡처 설정을 확인하세요.");
            if (_active.Values.Any(a => a.Still == still)) throw new InvalidOperationException("이미 캡처 중입니다.");
            Linked(eventId);
            CheckFolder(_review);
            var id = Guid.NewGuid();
            // Activity timestamps have millisecond resolution, including CAPTURE_STARTED.
            var now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            var name = $"{now:yyyyMMdd-HHmmss}-{id:N}." + (still ? "png" : "mp4");
            var item = new ArchiveItem(id, still ? "SCREENSHOT" : "VIDEO", now, null, name, "CAPTURING", null, "NONE", eventId);
            Add(item, "CAPTURE_STARTED", $"캡처 시작 {id:N}");
            try
            {
                var process = new CaptureProcess(_capture, Path.Combine(_review, name), still);
                _active[id] = (process, still);
                return (id, ObserveAsync(id, process, still));
            }
            catch
            {
                FinalizeCapture(id, false);
                throw;
            }
        }
    }

    private async Task ObserveAsync(Guid id, CaptureProcess process, bool still)
    {
        try
        {
            var success = await process.WaitAsync(still);
            lock (_gate)
                if (_active.Remove(id)) FinalizeCapture(id, success);
        }
        finally { lock (_gate) process.Dispose(); }
    }

    private void FinalizeCapture(Guid id, bool success)
    {
        var size = Size(_review, Find(id).Filename);
        success &= size is > 0;
        Update(id, i => i with
        {
            EndedAt = DateTimeOffset.UtcNow, SizeBytes = size is > 0 ? size : null,
            State = success ? "REVIEW" : "FAILED"
        }, success ? "FILE_CREATED" : "ERROR", success ? $"캡처 검토 대기 {id:N}" : $"캡처 중지 또는 실패 {id:N}");
    }

    internal void StopRecording()
    {
        lock (_gate)
        {
            var entry = _active.FirstOrDefault(a => !a.Value.Still);
            if (!_active.Remove(entry.Key)) throw new InvalidOperationException("진행 중인 녹화가 없습니다.");
            FinalizeCapture(entry.Key, entry.Value.Process.Finish(false));
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _staging?.Cancel();
            var interrupted = _active.Keys.ToArray();
            foreach (var capture in _active.Values) capture.Process.Finish(true);
            _active.Clear();
            foreach (var id in interrupted) FinalizeCapture(id, false);
        }
    }

    internal async Task StageAsync(Guid id, CancellationToken token)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        lock (_gate)
        {
            EnsureRunning();
            if (!_drive.Configured) throw new InvalidOperationException("Drive 전용 폴더가 설정되지 않았습니다.");
            if (_staging != null) throw new InvalidOperationException("이전 Drive 복사가 진행 중입니다.");
            _staging = cancellation;
        }
        try
        {
            var item = Find(id);
            if (item.DriveState == "STAGED" && Project(item, _drive.Inspect()).DriveState != "MISSING")
                throw new InvalidOperationException("Drive 폴더에 복사한 파일을 확인하세요.");
            await using var source = OpenApproved(item);
            Update(id, i => i with { DriveState = "COPYING", CloudSynced = null, CloudCheckedAt = null },
                "DRIVE_COPY", $"Drive 폴더 복사 시작 {id:N}");
            try
            {
                await _drive.StageAsync(source, item.Filename, cancellation.Token);
                Update(id, i => i with { DriveState = "STAGED" }, "DRIVE_STAGED", $"Drive 폴더 복사 완료 {id:N}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException)
            {
                Update(id, i => i with { DriveState = "FAILED" }, "ERROR", $"Drive 복사 중지 또는 실패 {id:N}");
                if (e is InvalidOperationException) throw;
                throw new InvalidOperationException("Drive 복사가 중단되었습니다. 저장공간과 폴더 접근 권한을 확인하세요.");
            }
        }
        finally { lock (_gate) _staging = null; }
    }

    private void RecordSync(Guid id, bool synced)
    {
        lock (_gate)
        {
            if (!_drive.Configured || _staging != null || Find(id).DriveState != "STAGED")
                throw new InvalidOperationException("Drive 폴더에 복사가 완료된 파일을 선택하세요.");
            Update(id, i => i with { CloudSynced = synced, CloudCheckedAt = DateTimeOffset.UtcNow },
                synced ? "DRIVE_CONFIRMED" : "ERROR", $"관리자 확인 · Drive 동기화 {(synced ? "완료" : "실패")} {id:N}");
        }
    }
}
