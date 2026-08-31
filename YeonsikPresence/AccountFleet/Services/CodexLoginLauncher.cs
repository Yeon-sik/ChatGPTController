using System.Diagnostics;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Services;

namespace YeonsikPresence.AccountFleet.Services;

/// <summary>
/// Opens Codex's own login flow with a profile-specific CODEX_HOME. The
/// launcher never reads or stores credentials.
/// </summary>
public sealed class CodexLoginLauncher
{
    private readonly CodexCliCommand _command;

    public CodexLoginLauncher(CodexCliCommand command)
    {
        _command = command ?? throw new ArgumentNullException(nameof(command));
    }

    public Process StartLogin(CodexAccountProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Directory.CreateDirectory(profile.CodexHomePath);
        var process = new Process
        {
            StartInfo = _command.CreateInteractiveStartInfo(
                ["login"],
                profile.CodexHomePath),
            EnableRaisingEvents = true
        };
        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException("Codex 로그인 절차를 시작하지 못했습니다.");
        }

        return process;
    }
}
