using YeonsikPresence.AccountFleet.Models;

namespace YeonsikPresence.AccountFleet.Services;

public interface IAccountQuotaReader
{
    Task<AccountQuotaReadResult> ReadAsync(
        CodexAccountProfile profile,
        CancellationToken cancellationToken = default);
}
