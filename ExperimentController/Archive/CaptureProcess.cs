using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ExperimentController.Archive;

// Coordinates and executable come exclusively from the laptop configuration.
internal sealed record CaptureSettings(string Exe, string[] Input)
{
    internal static CaptureSettings? Load(bool testMode)
    {
        var path = Environment.GetEnvironmentVariable("EXP_FFMPEG_PATH");
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            !string.Equals(Path.GetFileName(path), "ffmpeg.exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(path)) return null;

        if (testMode)
            return new(path, ["-re", "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=15"]);

        var values = Environment.GetEnvironmentVariable("EXP_CAPTURE_REGION")?.Split(',');
        if (values is not [var x, var y, var w, var h] ||
            !Valid(x, 0, 32768) || !Valid(y, 0, 32768) || !Valid(w, 64, 3840) || !Valid(h, 64, 2160) ||
            int.Parse(w) % 2 != 0 || int.Parse(h) % 2 != 0) return null;
        return new(path, ["-f", "gdigrab", "-framerate", "15", "-show_region", "1",
            "-offset_x", x, "-offset_y", y, "-video_size", $"{w}x{h}", "-i", "desktop"]);
    }

    private static bool Valid(string s, int min, int max) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= min && n <= max;
}

internal sealed class CaptureProcess : IDisposable
{
    private readonly Process _process;
    private readonly SafeFileHandle _job;

    internal CaptureProcess(CaptureSettings settings, string output, bool still)
    {
        var info = new ProcessStartInfo(settings.Exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(settings.Exe)!,
            RedirectStandardInput = true,
            RedirectStandardError = true
        };
        // Do not pass controller credentials, FFREPORT paths, or provider keys to FFmpeg.
        info.Environment.Clear();
        info.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var arg in new[] { "-hide_banner", "-loglevel", "quiet", "-n" }.Concat(settings.Input))
            info.ArgumentList.Add(arg);
        string[] codec = still
            ? ["-frames:v", "1", "-update", "1", "-c:v", "png"]
            : ["-t", "1800", "-fs", "2147483648", "-c:v", "libx264", "-preset", "veryfast",
                "-pix_fmt", "yuv420p", "-movflags", "+frag_keyframe+empty_moov"];
        foreach (var arg in new[] { "-an", "-sn", "-dn", "-map_metadata", "-1" }.Concat(codec).Append(output))
            info.ArgumentList.Add(arg);

        _job = CreateJobObject(IntPtr.Zero, null);
        _process = new Process { StartInfo = info };
        try
        {
            // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE prevents orphan recordings after a controller crash.
            var limits = new JobLimits { Flags = 0x2000 };
            if (_job.IsInvalid || !SetInformationJobObject(_job, 9, ref limits, Marshal.SizeOf<JobLimits>()) ||
                !_process.Start()) throw new InvalidOperationException();
            if (!AssignProcessToJobObject(_job, _process.SafeHandle) && !_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                throw new InvalidOperationException();
            }
        }
        catch
        {
            Dispose();
            throw new InvalidOperationException("FFmpeg 실행 권한과 경로를 확인하세요.");
        }
    }

    internal async Task<bool> WaitAsync(bool still)
    {
        using var limit = new CancellationTokenSource(still ? TimeSpan.FromSeconds(15) : TimeSpan.FromMinutes(31));
        try
        {
            await _process.WaitForExitAsync(limit.Token);
            return _process.ExitCode == 0;
        }
        catch (OperationCanceledException) { return false; }
    }

    internal bool Finish(bool immediate)
    {
        if (!immediate)
        {
            try
            {
                _process.StandardInput.WriteLine("q");
                _process.StandardInput.Flush();
                if (_process.WaitForExit(2500)) return _process.ExitCode == 0;
            }
            catch (Exception e) when (e is IOException or InvalidOperationException) { }
        }
        _job.Dispose();
        _process.WaitForExit(1500);
        return false;
    }

    public void Dispose()
    {
        _job.Dispose();
        _process.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinWorkingSet, MaxWorkingSet;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong ReadOperations, WriteOperations, OtherOperations, BytesRead, BytesWritten, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateJobObject(IntPtr security, string? name);
    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref JobLimits data, int length);
    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
}
