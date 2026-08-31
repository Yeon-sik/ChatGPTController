using System.Security.Cryptography;
using System.Text;
using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.AccountFleet.Services;

/// <summary>
/// Creates a non-secret fingerprint from an exact server identity field. A
/// display name is never used because it is not a stable account identity.
/// </summary>
public static class AccountIdentity
{
    public static bool TryCreateFingerprint(
        AccountSnapshot account,
        out string? fingerprint)
    {
        ArgumentNullException.ThrowIfNull(account);

        var identity = !string.IsNullOrWhiteSpace(account.AccountId)
            ? $"id:{account.AccountId.Trim().ToUpperInvariant()}"
            : !string.IsNullOrWhiteSpace(account.Email)
                ? $"email:{account.Email.Trim().ToUpperInvariant()}"
                : null;
        if (identity is null)
        {
            fingerprint = null;
            return false;
        }

        fingerprint = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return true;
    }
}
