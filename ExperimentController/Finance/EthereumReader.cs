using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ExperimentController.Finance;

public sealed record WalletTransfer(string Hash, DateTimeOffset At, string Direction,
    decimal AmountEth, decimal GasEth, bool Failed);

internal sealed record WalletSettings(string? Address, Uri? Rpc, string? ExplorerKey)
{
    public bool Ready => Address != null && Rpc != null;

    public static WalletSettings FromEnvironment(bool test)
    {
        if (test) return new(null, null, null);
        var address = Environment.GetEnvironmentVariable("EXP_ETH_ADDRESS")?.Trim();
        var rpc = Environment.GetEnvironmentVariable("EXP_ETH_RPC_URL");
        var key = Environment.GetEnvironmentVariable("EXP_ETHERSCAN_KEY")?.Trim();
        return new(address != null && Regex.IsMatch(address, @"\A0x[0-9a-fA-F]{40}\z")
                ? address.ToLowerInvariant() : null,
            Uri.TryCreate(rpc, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps &&
                url.UserInfo == "" && url.Fragment == "" ? url : null,
            string.IsNullOrWhiteSpace(key) ? null : key);
    }
}

// The RPC URL and explorer query may contain provider credentials. Never persist
// either URL or propagate an exception containing a request or response body.
internal sealed class EthereumReader(HttpClient client)
{
    private const decimal Wei = 1_000_000_000_000_000_000m;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public async Task<decimal> BalanceAsync(Uri rpc, string address, CancellationToken ct)
    {
        async Task<BigInteger> ReadQuantity(string method, string[] parameters)
        {
            using var response = await client.PostAsJsonAsync(rpc,
                new { jsonrpc = "2.0", id = 1, method, @params = parameters }, ct);
            var json = await ParseAsync(response, ct);
            if (json.GetProperty("id").GetInt32() != 1 || json.TryGetProperty("error", out _))
                throw new InvalidDataException();
            var hex = Required(json, "result");
            if (!Regex.IsMatch(hex, @"\A0x[0-9a-fA-F]{1,64}\z")) throw new InvalidDataException();
            // A leading zero preserves the sign for quantities with the high bit set.
            return BigInteger.Parse("0" + hex[2..], NumberStyles.AllowHexSpecifier, Invariant);
        }

        if (await ReadQuantity("eth_chainId", []) != 1) throw new InvalidDataException();
        return (decimal)await ReadQuantity("eth_getBalance", [address, "latest"]) / Wei;
    }

    public async Task<decimal> SpotAsync(CancellationToken ct)
    {
        using var response = await client.GetAsync("https://api.coinbase.com/v2/prices/ETH-USD/spot", ct);
        var data = (await ParseAsync(response, ct)).GetProperty("data");
        var price = decimal.Parse(Required(data, "amount"), NumberStyles.AllowDecimalPoint, Invariant);
        if (Required(data, "currency") != "USD" || price is <= 0 or > 1_000_000_000m)
            throw new InvalidDataException();
        return price;
    }

    public async Task<WalletTransfer[]> HistoryAsync(string address, string apiKey, CancellationToken ct)
    {
        var url = "https://api.etherscan.io/v2/api?chainid=1&module=account&action=txlist" +
                  $"&address={address}&page=1&offset=100&sort=desc&apikey={Uri.EscapeDataString(apiKey)}";
        using var response = await client.GetAsync(url, ct);
        var json = await ParseAsync(response, ct);
        var rows = json.GetProperty("result");
        if (Required(json, "status") != "1")
        {
            if (rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() == 0 &&
                Required(json, "message") == "No transactions found") return [];
            throw new InvalidDataException();
        }
        return rows.EnumerateArray().Take(100).Select(row => Transfer(row, address)).ToArray();
    }

    private static WalletTransfer Transfer(JsonElement row, string address)
    {
        var hash = Required(row, "hash");
        var from = Required(row, "from").Equals(address, StringComparison.OrdinalIgnoreCase);
        var to = Required(row, "to").Equals(address, StringComparison.OrdinalIgnoreCase);
        if ((!to && !from) || !Regex.IsMatch(hash, @"\A0x[0-9a-fA-F]{64}\z"))
            throw new InvalidDataException();
        var failed = Required(row, "isError") switch
        {
            "0" => false, "1" => true, _ => throw new InvalidDataException()
        };
        decimal Quantity(string key) => decimal.Parse(Required(row, key), NumberStyles.None, Invariant);
        var at = DateTimeOffset.FromUnixTimeSeconds(long.Parse(Required(row, "timeStamp"), Invariant));
        return new(hash.ToLowerInvariant(), at, from ? to ? "SELF" : "OUT" : "IN",
            failed ? 0 : Quantity("value") / Wei,
            from ? Quantity("gasUsed") * Quantity("gasPrice") / Wei : 0, failed);
    }

    private static string Required(JsonElement element, string key) =>
        element.GetProperty(key).GetString() ?? throw new InvalidDataException();

    private static async Task<JsonElement> ParseAsync(HttpResponseMessage response, CancellationToken ct)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }
}
