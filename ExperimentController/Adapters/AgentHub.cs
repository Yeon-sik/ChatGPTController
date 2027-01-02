using System.Text.Json;
using System.Text.RegularExpressions;

namespace ExperimentController.Adapters;

public sealed record AgentInfo(string Id, string Name, string Account, string? Model,
    string Mode, bool CanRun, bool CanReadUsage);

public sealed record RunResult(string Output, string? SessionId);

public sealed record Usage(double? UsedPercent, DateTimeOffset? ResetAt, string Source, string Window)
{
    public DateTimeOffset? CapturedAt { get; init; }
}

/// <summary>Execution credentials and subscription quota sources are separate capabilities.</summary>
public sealed class AgentHub
{
    private static readonly HttpClient ProviderClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = TimeSpan.FromSeconds(90),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    private readonly Dictionary<string, Agent> agents = new();
    private readonly HttpClient client;
    private readonly bool testMode;

    private sealed class Agent(AgentInfo info, TextProvider? provider, IQuotaSource? quota)
    {
        public AgentInfo Info { get; } = info;
        public TextProvider? Provider { get; } = provider;
        public IQuotaSource? Quota { get; } = quota;
    }

    public IReadOnlyList<AgentInfo> Agents { get; }

    public AgentHub(bool testMode) : this(testMode, Environment.GetEnvironmentVariable, ProviderClient) { }

    internal AgentHub(bool testMode, Func<string, string?> setting, HttpClient client)
    {
        this.testMode = testMode;
        this.client = client;
        string? Read(string name) => testMode ? null : setting("EXP_" + name)?.Trim();

        var ceoHome = QuotaPath.Local(Read("CEO_CODEX_HOME"));
        var gptHome = QuotaPath.Local(Read("GPT_CODEX_HOME"));
        if (string.Equals(ceoHome, gptHome, StringComparison.OrdinalIgnoreCase))
            ceoHome = gptHome = null;

        Add("ceo", "ChatGPT CEO", "Pro", (key, model) => new OpenAiProvider(key, model),
            ceoHome is null ? null : new CodexQuota(ceoHome, "pro"));
        Add("gpt", "ChatGPT", "Plus", (key, model) => new OpenAiProvider(key, model),
            gptHome is null ? null : new CodexQuota(gptHome, "plus"));
        var statusLine = QuotaPath.Local(Read("CLAUDE_STATUSLINE"));
        Add("claude", "Claude", "Pro", (key, model) => new AnthropicProvider(key, model),
            statusLine is not null && Path.GetFileName(statusLine).Equals("claude-usage.json", StringComparison.OrdinalIgnoreCase)
                ? new ClaudeQuota(statusLine) : null);
        Add("gemini", "Gemini", "Antigravity · 요금제 미확인", (key, model) => new GeminiProvider(key, model), null);
        Agents = agents.Values.Select(a => a.Info).ToArray();

        void Add(string id, string name, string account, Func<string, string, TextProvider> create, IQuotaSource? quota)
        {
            var prefix = id.ToUpperInvariant();
            var key = Read(prefix + "_API_KEY");
            var model = Read(prefix + "_MODEL");
            TextProvider? provider = null;
            if (!string.IsNullOrEmpty(key) && key.All(c => c is >= '!' and <= '~') &&
                model is not null && Regex.IsMatch(model, @"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,95}\z") &&
                !model.StartsWith("sk-", StringComparison.OrdinalIgnoreCase) &&
                !model.StartsWith("AIza", StringComparison.Ordinal) && model != key)
                provider = create(key, model);

            var info = new AgentInfo(id, name, provider?.Account ?? account,
                provider is null ? null : model, testMode ? "TEST" : provider is null ? "MANUAL" : "API",
                testMode || provider is not null, quota is not null);
            agents.Add(id, new Agent(info, provider, quota));
        }
    }

    private Agent Find(string id) => agents.TryGetValue(id, out var agent)
        ? agent : throw new ArgumentException("등록되지 않은 에이전트입니다.");

    public async Task<RunResult> RunAsync(string id, string goal, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var agent = Find(id);
        if (string.IsNullOrWhiteSpace(goal)) throw new ArgumentException("작업 목표가 비어 있습니다.");
        if (testMode)
        {
            await Task.Delay(800, ct);
            if (id == "ceo" && goal.Contains("Return ONLY a JSON array with one to four delegated tasks.", StringComparison.Ordinal))
                return new RunResult("""[{"agent":"gpt","goal":"TEST · 위임 전달 확인","priority":3}]""", null);
            return new RunResult($"TEST · {agent.Info.Name} 로컬 실행 경로 확인. 외부 요청 없음.", null);
        }

        var provider = agent.Provider ?? throw new InvalidOperationException("수동 에이전트입니다. 공식 앱에서 처리 후 결과를 기록하세요.");
        try
        {
            using var request = provider.Request(goal);
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"모델 API 요청 실패 (HTTP {(int)response.StatusCode}).");

            using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            var result = provider.Parse(body.RootElement);
            ct.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("모델 API 응답 시간이 초과되었습니다. 재시도 전 처리 여부를 확인하세요.");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException("모델 API 통신에 실패했습니다. 재시도 전 처리 여부를 확인하세요.");
        }
        catch (Exception ex) when (ex is JsonException or FormatException or IOException)
        {
            throw new InvalidOperationException("모델 API 응답 형식을 확인할 수 없습니다.");
        }
    }

    public async Task<Usage?> ReadUsageAsync(string id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var source = Find(id).Quota;
        if (source is null) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            return await source.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException
            or JsonException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            // No raw CLI diagnostics or local profile paths leave the adapter.
            return null;
        }
    }
}
