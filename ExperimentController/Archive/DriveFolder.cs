namespace ExperimentController.Archive;

// A local handoff to Drive for desktop. A successful copy does not prove cloud synchronization.
internal sealed class DriveFolder(string localRoot, string? directory)
{
    internal const long Quota = 1_000_000_000_000L;
    internal bool Configured => !string.IsNullOrWhiteSpace(directory);
    internal bool OverlapsStorage => Configured && Path.IsPathFullyQualified(directory!) &&
        Overlap(directory!, localRoot);

    internal record Inventory(long? Bytes, string? Error, Dictionary<string, long> Files);

    internal Inventory Inspect()
    {
        if (!Configured) return new(null, null, []);
        try
        {
            if (!Path.IsPathFullyQualified(directory!) || Path.GetPathRoot(directory) is not { Length: 3 } ||
                Directory.GetParent(directory!) == null || !Directory.Exists(directory) ||
                OverlapsStorage || IsLink(directory))
                return new(null, "실험 데이터와 분리된 Drive 전용 폴더를 확인하세요.", []);

            var files = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if (entry is not FileInfo file || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                    return new(null, "Drive 전용 폴더에 하위 폴더나 링크가 있습니다.", []);
                files[file.Name] = file.Length;
            }
            return new(files.Values.Sum(), null, files);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new(null, "Drive 폴더 사용량을 확인할 수 없습니다.", []);
        }
    }

    internal async Task StageAsync(FileStream approved, string filename, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var inventory = Inspect();
        if (inventory.Bytes is not long used)
            throw new InvalidOperationException(inventory.Error ?? "Google Drive 폴더를 설정하세요.");
        if (approved.Length > Quota - used)
            throw new InvalidOperationException("Drive 실험 할당량 1 TB를 초과합니다.");
        if (inventory.Files.ContainsKey(filename))
            throw new InvalidOperationException("Drive에 같은 이름의 파일이 있습니다. 동기화 상태를 확인하세요.");

        var target = Path.Combine(directory!, filename);
        var temporary = Path.Combine(directory!, $"{Guid.NewGuid():N}.partial");
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        try
        {
            await using (output)
            {
                await approved.CopyToAsync(output, token);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: false);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    internal static bool IsLink(string path)
        => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static bool Overlap(string a, string b)
    {
        static string Full(string path)
        {
            var full = Path.GetFullPath(path);
            return Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar;
        }
        return Full(a).StartsWith(Full(b), StringComparison.OrdinalIgnoreCase) ||
            Full(b).StartsWith(Full(a), StringComparison.OrdinalIgnoreCase);
    }
}
