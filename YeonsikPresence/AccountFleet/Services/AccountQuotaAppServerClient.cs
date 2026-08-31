using System.Text.Json;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;
using YeonsikPresence.ControlTower.Services;

namespace YeonsikPresence.AccountFleet.Services;

/// <summary>
/// One bounded account read. A fresh App Server process is started for the
/// profile, only account/quota methods are called, and the process is closed
/// before the read completes.
/// </summary>
public sealed class AccountQuotaAppServerClient : IAccountQuotaReader
{
    private readonly Func<CodexAccountProfile, CancellationToken, Task<IJsonRpcTransport>>
        _transportFactory;

    public AccountQuotaAppServerClient(
        Func<CodexAccountProfile, CancellationToken, Task<IJsonRpcTransport>>
            transportFactory)
    {
        _transportFactory = transportFactory ??
                            throw new ArgumentNullException(nameof(transportFactory));
    }

    public static AccountQuotaAppServerClient CreateDefault(CodexCliCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new AccountQuotaAppServerClient(
            async (profile, cancellationToken) =>
                await JsonRpcTransport.StartProcessAsync(
                        command,
                        ["app-server", "--listen", "stdio://"],
                        profile.CodexHomePath,
                        cancellationToken)
                    .ConfigureAwait(false));
    }

    public async Task<AccountQuotaReadResult> ReadAsync(
        CodexAccountProfile profile,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);

        IJsonRpcTransport? transport = null;
        try
        {
            Directory.CreateDirectory(profile.CodexHomePath);
            transport = await _transportFactory(profile, cancellationToken)
                .ConfigureAwait(false);
            await transport.StartAsync(cancellationToken).ConfigureAwait(false);
            await transport.SendRequestAsync(
                    "initialize",
                    new
                    {
                        clientInfo = new
                        {
                            name = "yeonsik_presence_account_fleet",
                            title = "Yeonsik Presence Account Fleet",
                            version = "1.0.0"
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            await transport.SendNotificationAsync(
                    "initialized",
                    new { },
                    cancellationToken)
                .ConfigureAwait(false);

            AccountSnapshot? account = null;
            RateLimitCollection? rateLimits = null;
            string? accountError = null;
            string? rateLimitError = null;
            var authenticationFailure = false;

            try
            {
                var accountResult = await transport.SendRequestAsync(
                        "account/read",
                        new { refreshToken = false },
                        cancellationToken)
                    .ConfigureAwait(false);
                if (!CodexDataParser.TryParseAccount(
                        accountResult,
                        out account,
                        out var parseError))
                {
                    throw new JsonException(
                        parseError ?? "account/read 응답을 해석하지 못했습니다.");
                }

                authenticationFailure = account?.Authenticated == false ||
                                         account?.RequiresOpenAiAuth == true &&
                                         account.Authenticated != true;
            }
            catch (Exception ex) when (ex is JsonRpcException or JsonException or IOException)
            {
                accountError = DiagnosticSanitizer.Summarize(ex.Message);
                authenticationFailure = IsAuthenticationFailure(ex);
            }

            if (!authenticationFailure)
            {
                try
                {
                    var rateLimitResult = await transport.SendRequestAsync(
                            "account/rateLimits/read",
                            new { },
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (!CodexDataParser.TryParseRateLimits(
                            rateLimitResult,
                            out rateLimits,
                            out var parseError))
                    {
                        throw new JsonException(
                            parseError ??
                            "account/rateLimits/read 응답을 해석하지 못했습니다.");
                    }
                }
                catch (Exception ex) when (
                    ex is JsonRpcException or JsonException or IOException)
                {
                    rateLimitError = DiagnosticSanitizer.Summarize(ex.Message);
                    authenticationFailure |= IsAuthenticationFailure(ex);
                }
            }

            return new AccountQuotaReadResult
            {
                Account = account,
                RateLimits = rateLimits,
                AccountError = accountError,
                RateLimitError = rateLimitError,
                AuthenticationFailure = authenticationFailure
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (
            ex is JsonRpcException or JsonException or IOException or
                UnauthorizedAccessException or InvalidOperationException or
                System.ComponentModel.Win32Exception)
        {
            var message = DiagnosticSanitizer.Summarize(ex.Message);
            return new AccountQuotaReadResult
            {
                TransportError = message,
                AuthenticationFailure = IsAuthenticationFailure(ex)
            };
        }
        finally
        {
            if (transport is not null)
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static bool IsAuthenticationFailure(Exception exception)
    {
        if (exception is UnauthorizedAccessException)
        {
            return true;
        }

        var message = exception.Message;
        return message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("authentication", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("login", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("401", StringComparison.OrdinalIgnoreCase);
    }
}
