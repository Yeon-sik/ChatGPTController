using YeonsikPresence.AccountFleet.Models;

namespace YeonsikPresence.AccountFleet.Services;

public interface IAccountQuotaReader
{
    Task<AccountQuotaReadResult> ReadAsync(
        CodexAccountProfile profile,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Optional lifecycle control for the production App Server reader. Generic
/// quota readers remain cancellation-only; the real reader can additionally
/// prove that its transport/process cleanup completed before a slot is reused.
/// </summary>
public interface IAccountQuotaReaderHardStop
{
    Task<bool> StopAsync(
        Guid profileId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
