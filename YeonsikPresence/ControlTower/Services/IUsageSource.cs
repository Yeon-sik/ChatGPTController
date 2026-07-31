using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.ControlTower.Services;

public interface IUsageSource
{
    Task<AccountSnapshot?> GetAccountAsync(
        CancellationToken cancellationToken = default);
    Task<RateLimitCollection?> GetRateLimitsAsync(
        CancellationToken cancellationToken = default);
    Task<UsageSnapshot?> GetUsageAsync(
        CancellationToken cancellationToken = default);
}
