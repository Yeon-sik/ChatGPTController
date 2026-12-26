using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ExperimentController.Finance;

namespace ExperimentController.Tests;

public static class FinanceTests
{
    private static void Check(bool passed, string label)
    {
        if (!passed) throw new Exception("Finance assertion failed: " + label);
    }

    public static async Task Run(Store store)
    {
        var empty = FinanceModule.Summary(store);
        Check(empty.TestMode && !empty.Ready && empty.Address == null && empty.InitialUsd == 100m &&
              empty.AssetsUsd == null && empty.NetUsd == null && empty.Daily.Length == 0, "empty data");
        var precise = JsonSerializer.Deserialize<FinanceModule.QuoteInput>(
            """{"BalanceEth":"0.123456789123456789","PriceUsd":"2000","BasisUsd":null,"Source":"TEST"}""");
        Check(precise?.BalanceEth == .123456789123456789m, "manual ETH precision");
        var first = FinanceModule.Observe(store, new(.05m, 2000m, null, "TEST"));
        Check(first.AssetsUsd == 100m && first.UnrealizedUsd == null && first.RealizedUsd == null,
            "unrecorded basis must stay unknown");
        FinanceModule.Record(store, new("SUBSCRIPTION", 20m));
        FinanceModule.Record(store, new("INFRA", 7m));
        FinanceModule.Record(store, new("INCOME", 11m));
        FinanceModule.Record(store, new("EXPENSE", 2.5m));
        FinanceModule.Record(store, new("CAPITAL_IN", 6m));
        FinanceModule.Record(store, new("CAPITAL_OUT", 1m));
        var summary = FinanceModule.Observe(store, new(.05m, 2300m, 105m, "TEST"));
        Check(summary.AssetsUsd == 123.5m && summary.NetUsd == 18.5m && summary.RoiPercent == 18.5m &&
              summary.OverheadUsd == 27m && summary.UnrealizedUsd == 10m && summary.RealizedUsd == 8.5m &&
              summary.Daily[^1].AssetsUsd == summary.AssetsUsd, "PnL, basis and separated overhead");
        var id = summary.Entries.Single(e => e.Kind == "EXPENSE").Id;
        Check(FinanceModule.Void(store, id).NetUsd == 21m, "void expense");
        try { FinanceModule.Void(store, id); throw new Exception("duplicate reversal"); }
        catch (InvalidOperationException) { }
        try { FinanceModule.Observe(store, new(1, 1, null, "MetaMask")); throw new Exception("live source in test"); }
        catch (ArgumentException) { }
        try { FinanceModule.Record(store, new("INCOME", -1)); throw new Exception("negative income"); }
        catch (ArgumentException) { }

        var start = DateTimeOffset.UnixEpoch;
        var history = new Ledger
        {
            Observations = [new(start, 1, 10, "TEST", null), new(start.AddDays(1), 1, null, "TEST", null),
                new(start.AddDays(2), 1, 15, "TEST", null)],
            Entries = [new(Guid.NewGuid(), start, "INCOME", 5, start.AddDays(1))]
        }.Project(true, new(null, null, null));
        Check(history.Daily.Length == 2 && history.Daily[0].AssetsUsd == 15 &&
              history.Daily[1].AssetsUsd == 15, "gaps and reversal effective date");

        var fake = new FakeApi();
        using var client = new HttpClient(fake);
        var reader = new EthereumReader(client);
        try { await FinanceModule.SyncAsync(store, new(null), reader, default); throw new Exception("test network"); }
        catch (InvalidOperationException) { }
        Check(fake.Calls == 0, "no outbound requests in test mode");
        var rpc = new Uri("https://rpc.invalid/");
        Check(await reader.BalanceAsync(rpc, Address, default) == 1m, "wei conversion");
        Check(await reader.SpotAsync(default) == 2134.56m, "Coinbase spot");
        var tx = await reader.HistoryAsync(Address, "fixture", default);
        Check(tx.Length == 2 && tx[0].Failed && tx[0].AmountEth == 0m &&
              tx[0].GasEth == .000042m && tx[1].Direction == "IN" && tx[1].AmountEth == 1m &&
              tx[1].GasEth == 0m, "failed transfer, gas and incoming amount");
        fake.Chain = "0x89";
        try { await reader.BalanceAsync(rpc, Address, default); throw new Exception("wrong network"); }
        catch (InvalidDataException) { }
    }

    private const string Address = "0x1111111111111111111111111111111111111111";

    private sealed class FakeApi : HttpMessageHandler
    {
        public string Chain = "0x1";
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            object Transfer(bool failed) => new
            {
                hash = "0x" + new string(failed ? 'a' : 'b', 64), timeStamp = "1700000000",
                from = failed ? Address : "0x" + new string('2', 40), to = failed ? "" : Address,
                isError = failed ? "1" : "0", value = "1000000000000000000",
                gasUsed = "21000", gasPrice = "2000000000"
            };
            object payload;
            switch (request.RequestUri!.Host)
            {
                case "rpc.invalid":
                    var json = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
                    payload = new
                    {
                        id = 1, result = json.GetProperty("method").GetString() switch
                        {
                            "eth_chainId" => Chain, "eth_getBalance" => "0xde0b6b3a7640000",
                            _ => throw new Exception("unsupported RPC method")
                        }
                    };
                    break;
                case "api.coinbase.com":
                    payload = new { data = new { amount = "2134.56", currency = "USD" } };
                    break;
                case "api.etherscan.io":
                    payload = new { status = "1", result = new[] { Transfer(true), Transfer(false) } };
                    break;
                default: throw new Exception("unexpected provider");
            }
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(payload) };
        }
    }
}
