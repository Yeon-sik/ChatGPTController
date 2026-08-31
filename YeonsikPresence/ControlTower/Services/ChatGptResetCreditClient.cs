using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.ControlTower.Services;

/// <summary>
/// Best-effort reader for the ChatGPT reset-credit detail endpoint.
/// Credentials are loaded for each request and are never retained in snapshots
/// or diagnostic messages.
/// </summary>
public sealed class ChatGptResetCreditClient :
    IResetCreditSource,
    IAsyncDisposable
{
    private static readonly Uri ResetCreditsEndpoint = new(
        "https://chatgpt.com/backend-api/wham/rate-limit-reset-credits");

    private readonly HttpClient _httpClient;
    private readonly string _authFilePath;
    private readonly bool _ownsHttpClient;
    private int _disposed;

    public ChatGptResetCreditClient(
        HttpClient httpClient,
        string authFilePath,
        bool ownsHttpClient = false)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _authFilePath = string.IsNullOrWhiteSpace(authFilePath)
            ? throw new ArgumentException(
                "Codex auth.json 경로가 필요합니다.",
                nameof(authFilePath))
            : authFilePath;
        _ownsHttpClient = ownsHttpClient;
    }

    public string Status { get; private set; } = "조회 전";
    public int? LastHttpStatusCode { get; private set; }
    public string? LastError { get; private set; }

    public static ChatGptResetCreditClient CreateDefault()
    {
        var configuredHome = Environment.GetEnvironmentVariable("CODEX_HOME");
        var codexHome = string.IsNullOrWhiteSpace(configuredHome)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".codex")
            : Environment.ExpandEnvironmentVariables(configuredHome);
        return CreateForCodexHome(codexHome);
    }

    public static ChatGptResetCreditClient CreateForCodexHome(
        string codexHome)
    {
        if (string.IsNullOrWhiteSpace(codexHome))
        {
            throw new ArgumentException(
                "Codex CODEX_HOME 경로가 필요합니다.",
                nameof(codexHome));
        }

        var handler = new HttpClientHandler
        {
            UseCookies = false,
            AutomaticDecompression =
                DecompressionMethods.GZip |
                DecompressionMethods.Deflate |
                DecompressionMethods.Brotli
        };
        var httpClient = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        return new ChatGptResetCreditClient(
            httpClient,
            Path.Combine(codexHome, "auth.json"),
            ownsHttpClient: true);
    }

    public async Task<ResetCreditCollection?> GetResetCreditsAsync(
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(
            Volatile.Read(ref _disposed) != 0,
            this);
        LastHttpStatusCode = null;
        LastError = null;

        try
        {
            var credentials = await LoadCredentialsAsync(cancellationToken)
                .ConfigureAwait(false);
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                ResetCreditsEndpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                credentials.AccessToken);
            request.Headers.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.UserAgent.ParseAdd("YeonsikPresence/1.0");
            if (!string.IsNullOrWhiteSpace(credentials.AccountId))
            {
                request.Headers.TryAddWithoutValidation(
                    "ChatGPT-Account-Id",
                    credentials.AccountId);
            }

            using var response = await _httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);
            LastHttpStatusCode = (int)response.StatusCode;

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                Status = "HTTP 401 · Codex 로그인 갱신 필요";
                LastError =
                    "자격 증명이 만료되었거나 올바른 Authorization 헤더가 누락되었습니다.";
                throw new UnauthorizedAccessException(LastError);
            }

            if (!response.IsSuccessStatusCode)
            {
                Status = $"HTTP {(int)response.StatusCode} · 조회 실패";
                LastError =
                    $"초기화권 상세 조회가 HTTP {(int)response.StatusCode}로 실패했습니다.";
                throw new HttpRequestException(LastError);
            }

            await using var responseStream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(
                    responseStream,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            var parsed = ParseResetCredits(document.RootElement);

            var exactExpiryCount = parsed.Credits?.Count(
                credit => credit.ExpiresAtUnixSeconds is not null) ?? 0;
            Status = exactExpiryCount > 0
                ? $"정확한 만료 {exactExpiryCount}건"
                : parsed.AvailableCount is long availableCount
                    ? $"사용 가능 {availableCount}개 · 상세 미제공"
                    : "상세 미제공";
            LastError = null;
            return parsed;
        }
        catch (OperationCanceledException ex)
            when (!cancellationToken.IsCancellationRequested)
        {
            Status = "조회 시간 초과";
            LastError = "초기화권 상세 서버 응답 시간이 초과되었습니다.";
            throw new HttpRequestException(LastError, ex);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (
            ex is FileNotFoundException or DirectoryNotFoundException or
                UnauthorizedAccessException or IOException or JsonException or
                HttpRequestException)
        {
            if (string.IsNullOrWhiteSpace(LastError))
            {
                LastError = ex switch
                {
                    FileNotFoundException or DirectoryNotFoundException =>
                        "Codex auth.json을 찾을 수 없습니다.",
                    UnauthorizedAccessException =>
                        "Codex 인증 정보에 접근할 수 없습니다.",
                    JsonException =>
                        "초기화권 상세 응답을 해석하지 못했습니다.",
                    HttpRequestException =>
                        "초기화권 상세 서버에 연결하지 못했습니다.",
                    _ => "초기화권 상세 조회에 실패했습니다."
                };
            }

            if (LastHttpStatusCode is null)
            {
                Status = LastError;
            }

            throw;
        }
    }

    private async Task<ChatGptCredentials> LoadCredentialsAsync(
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            _authFilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 4096,
            useAsync: true);
        using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!TryGetProperty(document.RootElement, "tokens", out var tokens) ||
            tokens.ValueKind != JsonValueKind.Object ||
            !TryReadString(tokens, "access_token", out var accessToken) ||
            string.IsNullOrWhiteSpace(accessToken))
        {
            throw new UnauthorizedAccessException(
                "Codex auth.json에 ChatGPT access token이 없습니다.");
        }

        TryReadString(tokens, "account_id", out var accountId);
        return new ChatGptCredentials(accessToken, accountId);
    }

    private static ResetCreditCollection ParseResetCredits(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException(
                "Reset-credit response must be a JSON object.");
        }

        IReadOnlyList<ResetCreditSnapshot>? credits = null;
        if ((TryGetProperty(root, "credits", out var creditsElement) ||
             TryGetProperty(root, "reset_credits", out creditsElement)) &&
            creditsElement.ValueKind == JsonValueKind.Array)
        {
            var parsed = new List<ResetCreditSnapshot>();
            foreach (var item in creditsElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                parsed.Add(new ResetCreditSnapshot
                {
                    // Opaque credit IDs are intentionally not retained.
                    Status = ReadString(item, "status"),
                    Title = ReadString(item, "title"),
                    GrantedAtUnixSeconds = ReadTimestampAsUnixSeconds(
                        item,
                        "granted_at",
                        "grantedAt"),
                    ExpiresAtUnixSeconds = ReadTimestampAsUnixSeconds(
                        item,
                        "expires_at",
                        "expiresAt")
                });
            }

            credits = parsed;
        }

        return new ResetCreditCollection
        {
            AvailableCount = ReadInt64(
                root,
                "available_count",
                "availableCount"),
            Credits = credits
        };
    }

    private static bool TryGetProperty(
        JsonElement element,
        string name,
        out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static string? ReadString(JsonElement element, string name) =>
        TryReadString(element, name, out var value) ? value : null;

    private static bool TryReadString(
        JsonElement element,
        string name,
        out string? value)
    {
        value = null;
        if (!TryGetProperty(element, name, out var property) ||
            property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString();
        return true;
    }

    private static long? ReadInt64(
        JsonElement element,
        params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetProperty(element, name, out var property))
            {
                continue;
            }

            if (property.ValueKind == JsonValueKind.Number &&
                property.TryGetInt64(out var number))
            {
                return number;
            }

            if (property.ValueKind == JsonValueKind.String &&
                long.TryParse(
                    property.GetString(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out number))
            {
                return number;
            }
        }

        return null;
    }

    private static long? ReadTimestampAsUnixSeconds(
        JsonElement element,
        params string[] names)
    {
        var numeric = ReadInt64(element, names);
        if (numeric is not null)
        {
            return numeric;
        }

        foreach (var name in names)
        {
            if (!TryGetProperty(element, name, out var property) ||
                property.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            if (DateTimeOffset.TryParse(
                    property.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal |
                    DateTimeStyles.AdjustToUniversal,
                    out var timestamp))
            {
                return timestamp.ToUnixTimeSeconds();
            }
        }

        return null;
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 &&
            _ownsHttpClient)
        {
            _httpClient.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private sealed record ChatGptCredentials(
        string AccessToken,
        string? AccountId);
}
