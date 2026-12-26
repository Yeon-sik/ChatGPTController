using System.Net;
using System.Text.Json.Serialization;

namespace ExperimentController.Finance;

public sealed record LedgerEntry(Guid Id, DateTimeOffset At, string Kind, decimal Usd,
    DateTimeOffset? VoidedAt = null);
public sealed record WalletObservation(DateTimeOffset AsOf, decimal? BalanceEth, decimal? PriceUsd,
    string Source, decimal? BasisUsd)
{
    public decimal? WalletUsd => BalanceEth * PriceUsd;
}
public sealed record DailyAssets(DateOnly Day, decimal AssetsUsd, DateTimeOffset AsOf, string Source,
    decimal? PriceUsd, decimal? BalanceEth);
public sealed record FinanceSummary(
    bool TestMode, bool Ready, bool HistoryEnabled, string? Address,
    decimal InitialUsd, decimal? AssetsUsd, decimal IncomeUsd, decimal ExpensesUsd,
    decimal? NetUsd, decimal? RoiPercent, decimal? RealizedUsd, decimal? UnrealizedUsd,
    decimal OverheadUsd, decimal SubscriptionUsd, decimal InfrastructureUsd, decimal CapitalFlowUsd,
    decimal? BalanceEth, decimal? PriceUsd, string? Source, DateTimeOffset? AsOf, decimal? BasisUsd,
    DateTimeOffset? HistoryAsOf, string? Warning, DailyAssets[] Daily, LedgerEntry[] Entries,
    WalletTransfer[] Transactions);

internal sealed class Ledger
{
    public string? Address { get; set; }
    public List<WalletObservation> Observations { get; init; } = [];
    public List<LedgerEntry> Entries { get; init; } = [];
    public List<WalletTransfer> Transactions { get; init; } = [];
    public DateTimeOffset? HistoryAsOf { get; set; }
    public string? Warning { get; set; }

    public FinanceSummary Project(bool test, WalletSettings config)
    {
        const decimal initial = 100m;
        var current = Observations.LastOrDefault();
        decimal Total(string kind) => Entries.Where(e => e.Kind == kind && e.VoidedAt == null).Sum(e => e.Usd);
        var external = Total("INCOME") - Total("EXPENSE");
        var capital = Total("CAPITAL_IN") - Total("CAPITAL_OUT");
        var assets = current?.WalletUsd + external;
        var net = assets - initial - capital;
        var unrealized = current?.WalletUsd - current?.BasisUsd;
        var mismatch = Address != null && Address != config.Address;
        return new(test, config.Ready && !mismatch, config.ExplorerKey != null, Address ?? config.Address,
            initial, assets, Total("INCOME"), Total("EXPENSE"), net, net / initial * 100m, net - unrealized,
            unrealized, Total("SUBSCRIPTION") + Total("INFRA") + Total("OTHER"), Total("SUBSCRIPTION"),
            Total("INFRA"), capital, current?.BalanceEth, current?.PriceUsd, current?.Source, current?.AsOf,
            current?.BasisUsd, HistoryAsOf, mismatch ? "저장된 주소와 설정이 달라 기존 장부를 표시합니다." : Warning,
            History(), Entries.AsEnumerable().Reverse().ToArray(), Transactions.OrderByDescending(t => t.At).ToArray());
    }

    private DailyAssets[] History()
    {
        // A missing quote never creates a fictitious closing balance. Each dot
        // uses the last successful wallet reading of that UTC day plus cash flows.
        var cashByDay = new SortedDictionary<DateOnly, decimal>();
        void AddCash(DateTimeOffset at, decimal amount)
        {
            var day = DateOnly.FromDateTime(at.UtcDateTime);
            cashByDay[day] = cashByDay.GetValueOrDefault(day) + amount;
        }
        foreach (var entry in Entries.Where(e => e.Kind is "INCOME" or "EXPENSE"))
        {
            var usd = entry.Kind == "INCOME" ? entry.Usd : -entry.Usd;
            AddCash(entry.At, usd);
            if (entry.VoidedAt is { } voided) AddCash(voided, -usd);
        }
        var cash = new Queue<KeyValuePair<DateOnly, decimal>>(cashByDay);
        decimal usdBalance = 0;
        var days = new List<DailyAssets>();
        foreach (var group in Observations.Where(q => q.WalletUsd.HasValue)
                     .GroupBy(q => DateOnly.FromDateTime(q.AsOf.UtcDateTime)).OrderBy(g => g.Key))
        {
            while (cash.TryPeek(out var delta) && delta.Key <= group.Key) usdBalance += cash.Dequeue().Value;
            var q = group.Last();
            days.Add(new(group.Key, q.WalletUsd!.Value + usdBalance, q.AsOf, q.Source, q.PriceUsd, q.BalanceEth));
        }
        return days.ToArray();
    }
}

public static class FinanceModule
{
    private const string Key = "finance.v1";
    private static readonly EthereumReader Reader = new(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.GZip,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 4 * 1024 * 1024 });
    private static readonly SemaphoreSlim Reading = new(1, 1);
    // Browser decimal inputs stay strings on the wire, preserving up to 18 ETH
    // decimal places without passing manual measurements through a JS double.
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public sealed record EntryInput(string Kind, decimal Usd);
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public sealed record QuoteInput(decimal BalanceEth, decimal PriceUsd, decimal? BasisUsd, string Source);
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public sealed record SyncInput(decimal? BasisUsd);

    public static void Map(RouteGroupBuilder api, Store store)
    {
        api.MapPost("/finance/entry", (EntryInput input) => Record(store, input));
        api.MapPost("/finance/entry/{id:guid}/void", (Guid id) => Void(store, id));
        api.MapPost("/finance/quote", (QuoteInput input) => Observe(store, input));
        api.MapPost("/finance/sync", (SyncInput input, CancellationToken ct) =>
            SyncAsync(store, input, Reader, ct));
    }

    public static FinanceSummary Summary(Store store) => store.Read(Key, new Ledger())
        .Project(store.TestMode, WalletSettings.FromEnvironment(store.TestMode));

    internal static FinanceSummary Record(Store store, EntryInput input)
    {
        if (input.Kind is not ("INCOME" or "EXPENSE" or "SUBSCRIPTION" or "INFRA" or "OTHER"
            or "CAPITAL_IN" or "CAPITAL_OUT") || input.Usd is <= 0 or > 1_000_000_000m ||
            decimal.Round(input.Usd, 2) != input.Usd)
            throw new ArgumentException("항목과 양수 금액을 확인하세요. USD는 소수 둘째 자리까지 입력합니다.");
        var id = Guid.NewGuid();
        store.Change(Key, new Ledger(), ledger =>
        {
            ledger.Entries.Add(new(id, DateTimeOffset.UtcNow, input.Kind, input.Usd));
            return ledger;
        }, "FINANCE_ENTRY", null, $"{input.Kind} · {id:N}");
        return Summary(store);
    }

    internal static FinanceSummary Void(Store store, Guid id)
    {
        store.Change(Key, new Ledger(), ledger =>
        {
            var index = ledger.Entries.FindIndex(e => e.Id == id && e.VoidedAt == null);
            if (index < 0) throw new InvalidOperationException("이미 취소되었거나 존재하지 않는 기록입니다.");
            ledger.Entries[index] = ledger.Entries[index] with { VoidedAt = DateTimeOffset.UtcNow };
            return ledger;
        }, "FINANCE_VOID", null, $"장부 기록 취소 · {id:N}");
        return Summary(store);
    }

    internal static FinanceSummary Observe(Store store, QuoteInput input)
    {
        if (input.BalanceEth is < 0 or > 1_000_000_000m || input.PriceUsd is <= 0 or > 1_000_000_000m ||
            decimal.Round(input.BalanceEth, 18) != input.BalanceEth ||
            input.Source is not ("MetaMask" or "Coinbase" or "Etherscan" or "TEST") ||
            (input.Source == "TEST") != store.TestMode)
            throw new ArgumentException("ETH 잔액, USD 단가, 출처를 확인하세요.");
        ValidateBasis(input.BasisUsd, input.BalanceEth);
        var config = WalletSettings.FromEnvironment(store.TestMode);
        store.Change(Key, new Ledger(), ledger =>
        {
            CheckAddress(ledger, config);
            ledger.Observations.Add(new(DateTimeOffset.UtcNow, input.BalanceEth, input.PriceUsd,
                $"수동 · {input.Source}", input.BasisUsd));
            ledger.Warning = null;
            return ledger;
        }, "WALLET_QUOTE", null, $"ETH 수동 평가 · {input.Source}");
        return Summary(store);
    }

    private static void ValidateBasis(decimal? basis, decimal? balance)
    {
        if (basis is < 0 or > 1_000_000_000m || (balance == 0 && basis > 0))
            throw new ArgumentException("보유 ETH 취득 원가를 확인하세요. 잔액이 없으면 원가는 0입니다.");
    }

    private static void CheckAddress(Ledger ledger, WalletSettings config)
    {
        if (ledger.Address != null && ledger.Address != config.Address)
            throw new InvalidOperationException("기존 장부의 지갑 주소가 다릅니다. 처음 설정한 주소를 복원하세요.");
        ledger.Address ??= config.Address;
    }

    internal static async Task<FinanceSummary> SyncAsync(Store store, SyncInput input,
        EthereumReader reader, CancellationToken ct)
    {
        var config = WalletSettings.FromEnvironment(store.TestMode);
        if (!config.Ready) throw new InvalidOperationException("실제 모드에서 공개 주소와 HTTPS RPC 주소를 설정하세요.");
        CheckAddress(store.Read(Key, new Ledger()), config);
        ValidateBasis(input.BasisUsd, null);
        if (!await Reading.WaitAsync(0, ct)) throw new InvalidOperationException("이미 지갑을 조회 중입니다.");
        try
        {
            var started = DateTimeOffset.UtcNow;
            var balanceTask = TryRead(async () => (decimal?)await reader.BalanceAsync(config.Rpc!, config.Address!, ct), ct);
            var priceTask = TryRead(async () => (decimal?)await reader.SpotAsync(ct), ct);
            var historyTask = config.ExplorerKey == null ? null :
                TryRead(() => reader.HistoryAsync(config.Address!, config.ExplorerKey, ct), ct);
            var price = await priceTask;
            var priceAt = DateTimeOffset.UtcNow;
            var balance = await balanceTask;
            var history = historyTask == null ? null : await historyTask;
            ct.ThrowIfCancellationRequested();
            ValidateBasis(input.BasisUsd, balance);
            var problems = new List<string>();
            if (balance == null) problems.Add("Ethereum 잔액 조회 실패");
            if (price == null) problems.Add("Coinbase 시세 조회 실패");
            if (historyTask != null && history == null) problems.Add("Etherscan 거래 갱신 실패");
            var warning = problems.Count == 0 ? null : string.Join(" · ", problems);
            store.Edit(Key, new Ledger(), (ledger, log) =>
            {
                CheckAddress(ledger, config);
                if (ledger.Observations.LastOrDefault()?.AsOf > started)
                    throw new InvalidOperationException("새 평가가 먼저 저장되었습니다. 다시 조회하세요.");
                ledger.Warning = warning;
                ledger.Observations.Add(new(priceAt, balance, price, "Coinbase ETH-USD · RPC",
                    balance == null ? null : input.BasisUsd));
                if (history != null)
                {
                    ledger.HistoryAsOf = DateTimeOffset.UtcNow;
                    var known = ledger.Transactions.Select(t => t.Hash).ToHashSet();
                    foreach (var transfer in history.Where(t => known.Add(t.Hash)))
                    {
                        ledger.Transactions.Add(transfer);
                        log("WALLET_TRANSACTION", null,
                            $"ETH {transfer.Direction} · {transfer.Hash[..12]}… · {(transfer.Failed ? "실패" : "확인")}");
                    }
                }
                log(warning == null ? "WALLET_SYNC" : "WALLET_ERROR", null, warning ?? "Ethereum 조회 완료");
                return ledger;
            });
            return Summary(store);
        }
        finally { Reading.Release(); }
    }

    private static async Task<T?> TryRead<T>(Func<Task<T>> read, CancellationToken ct)
    {
        try { return await read(); }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException
            or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException
            or InvalidOperationException or FormatException or OverflowException or ArgumentException
            or InvalidDataException or NotSupportedException) { return default; }
    }
}
