using System.Diagnostics;

namespace YeonsikPresence.ControlTower.Services;

public sealed record CodexCommandResult(
    int ExitCode,
    string StandardOutput,
    string StandardError);

public interface ICodexCommandRunner
{
    Task<CodexCommandResult> RunAsync(
        CodexCliCommand command,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}

public sealed class CodexCommandRunner : ICodexCommandRunner
{
    public async Task<CodexCommandResult> RunAsync(
        CodexCliCommand command,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(arguments);
        if (timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));

        using var timeoutSource = new CancellationTokenSource(timeout);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);
        using var process = new Process
        {
            StartInfo = command.CreateStartInfo(arguments)
        };

        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Codex CLI 프로세스를 시작하지 못했습니다.");
            process.StandardInput.Close();

            var stdoutTask = process.StandardOutput.ReadToEndAsync(linkedSource.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(linkedSource.Token);
            await process.WaitForExitAsync(linkedSource.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return new CodexCommandResult(process.ExitCode, stdout, stderr);
        }
        catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested &&
                                                  !cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw new TimeoutException($"Codex CLI 명령이 {timeout.TotalSeconds:0.#}초 안에 끝나지 않았습니다.");
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }
        catch
        {
            TryKill(process);
            throw;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (process.Id != 0 && !process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
        }
    }
}
