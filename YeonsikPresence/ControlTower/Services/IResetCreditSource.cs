using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.ControlTower.Services;

public interface IResetCreditSource
{
    string Status { get; }

    Task<ResetCreditCollection?> GetResetCreditsAsync(
        CancellationToken cancellationToken = default);
}
