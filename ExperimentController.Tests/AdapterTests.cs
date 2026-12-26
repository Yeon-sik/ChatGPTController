using System.Net;
using System.Text.Json;
using ExperimentController.Adapters;
using YeonsikPresence.AccountFleet.Models;
using YeonsikPresence.ControlTower.Models;

public static class AdapterTests
{
    public static async Task Run(bool testMode)
    {
        Check(testMode, "Adapter tests must run offline.");
        using var client = new HttpClient(new FixtureHandler());
        var local = new AgentHub(true, _ => throw new Exception("TEST read an environment setting."), client);
        Check(local.Agents.Select(a => a.Id).SequenceEqual(["ceo", "gpt", "claude", "gemini"]) &&
              local.Agents.All(a => a.Mode == "TEST" && a.CanRun && !a.CanReadUsage), "Test roles");
        Check(await local.ReadUsageAsync("ceo", default) is null, "No invented quota");
        var plan = await local.RunAsync("ceo", "Return ONLY a JSON array with one to four delegated tasks.", default);
        using (var json = JsonDocument.Parse(plan.Output))
            Check(json.RootElement[0].GetProperty("agent").GetString() == "gpt", "Test delegation");

        var manual = new AgentHub(false, key => key.EndsWith("_CODEX_HOME") ? @"C:\SharedHome" : null, client);
        Check(manual.Agents.All(a => a.Mode == "MANUAL" && !a.CanRun && !a.CanReadUsage), "Shared profile blocked");
        await Reject(manual.RunAsync("gpt", "noop", default), "수동");

        var live = new AgentHub(false, key => key.EndsWith("_MODEL") ? "fixture-model"
            : key.EndsWith("_API_KEY") ? key.Split('_')[1] + "-fixture-secret" : null, client);
        Check(!JsonSerializer.Serialize(live.Agents).Contains("fixture-secret"), "Exposed key");
        await Task.WhenAll(live.Agents.Select(async agent =>
        {
            Check(agent.Mode == "API" && agent.CanRun, "Configured provider");
            var result = await live.RunAsync(agent.Id, agent.Id, default);
            Check(result.Output == "answer" && result.SessionId == "response_1", "Only visible answer");
        }));
        await Reject(live.RunAsync("ceo", "rate", default), "429");
        await Reject(live.RunAsync("ceo", "partial", default), "완료");
        await Reject(live.RunAsync("ceo", "malformed", default), "형식");
        using var cancel = new CancellationTokenSource();
        var running = local.RunAsync("gpt", "cancel", cancel.Token);
        cancel.Cancel();
        try { await running; throw new Exception("TEST ignored cancellation."); }
        catch (OperationCanceledException) { }
        VerifyQuota();
    }

    private static void VerifyQuota()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        const string status = """
            {"captured_at":1800000000,"rate_limits":{
              "five_hour":{"used_percentage":11,"resets_at":1799999999},
              "seven_day":{"used_percentage":0,"resets_at":1800006000}}}
            """;
        using var data = JsonDocument.Parse(status);
        var usage = ClaudeQuota.Project(data.RootElement, now);
        Check(usage is { Window: "7d", UsedPercent: 0 } && usage.CapturedAt == now, "Claude weekly fallback");
        Check(ClaudeQuota.Project(data.RootElement, now.AddMinutes(31)) is null, "Stale Claude dump");

        var reader = new CodexQuota(@"C:\Example", "pro");
        var snapshot = new RateLimitSnapshot
        {
            LimitId = "codex",
            Primary = new RateLimitWindow { UsedPercent = 56, WindowDurationMins = 10080 },
            Secondary = new RateLimitWindow { UsedPercent = 0, WindowDurationMins = 300, ResetsAtUnixSeconds = 1800000600 }
        };
        AccountQuotaReadResult Result(RateLimitSnapshot limit, string plan = "pro") => new()
        {
            Account = new AccountSnapshot { Authenticated = true, AccountType = "chatgpt", PlanType = plan },
            RateLimits = new RateLimitCollection { Fallback = limit }
        };
        Check(reader.Project(Result(snapshot, "plus"), now) is null, "Refuse wrong plan");
        Check(reader.Project(Result(snapshot with { LimitId = "secondary" }), now) is null, "Refuse unrelated bucket");
        Check(reader.Project(Result(snapshot), now) is { Window: "5h", UsedPercent: 0, ResetAt: not null },
            "Duration-based quota mapping");
        var moved = snapshot with { Secondary = snapshot.Secondary with { ResetsAtUnixSeconds = 1800000800 } };
        Check(reader.Project(Result(moved), now) is { UsedPercent: 0, ResetAt: null }, "Moving unused reset");
        Check(reader.Project(Result(snapshot with { Secondary = null }), now) is { Window: "7d", UsedPercent: 56 },
            "Codex weekly fallback");
    }

    private static async Task Reject(Task<RunResult> operation, string expected)
    {
        try { await operation; throw new Exception("Expected a rejected response."); }
        catch (InvalidOperationException ex)
        {
            Check(ex.Message.Contains(expected) && !ex.Message.Contains("fixture-secret"), "Unsafe provider error");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private sealed class FixtureHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Check(request.Method == HttpMethod.Post && request.RequestUri!.Scheme == "https", "Transport");
            var raw = await request.Content!.ReadAsStringAsync(ct);
            Check(!raw.Contains("fixture-secret") && !request.RequestUri!.AbsoluteUri.Contains("fixture-secret"), "Request leaked key");
            using var document = JsonDocument.Parse(raw);
            var body = document.RootElement;
            switch (request.RequestUri!.AbsoluteUri)
            {
                case "https://api.openai.com/v1/responses":
                    var input = body.GetProperty("input").GetString();
                    Check(!body.GetProperty("store").GetBoolean() && request.Headers.Authorization?.Parameter ==
                        (input == "gpt" ? "GPT" : "CEO") + "-fixture-secret", "OpenAI credential isolation");
                    return input switch
                    {
                        "rate" => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("fixture-secret") },
                        "partial" => Response("""{"status":"incomplete","output":[]}"""),
                        "malformed" => Response("{"),
                        _ => Response("""
                            {"id":"response_1","status":"completed","output":[{"type":"reasoning"},
                             {"type":"message","content":[{"type":"output_text","text":"answer"}]}]}
                            """)
                    };
                case "https://api.anthropic.com/v1/messages":
                    Check(request.Headers.GetValues("x-api-key").Single() == "CLAUDE-fixture-secret" &&
                          body.GetProperty("messages")[0].GetProperty("content").GetString() == "claude", "Claude body");
                    return Response("""
                        {"id":"response_1","stop_reason":"end_turn",
                         "content":[{"type":"thinking","text":"omit"},{"type":"text","text":"answer"}]}
                        """);
                case "https://generativelanguage.googleapis.com/v1beta/models/fixture-model:generateContent":
                    Check(request.Headers.GetValues("x-goog-api-key").Single() == "GEMINI-fixture-secret" &&
                          body.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString() == "gemini",
                          "Gemini body");
                    return Response("""
                        {"responseId":"response_1","candidates":[{"finishReason":"STOP",
                         "content":{"parts":[{"thought":true,"text":"omit"},{"text":"answer"}]}}]}
                        """);
                default: throw new Exception("Unexpected provider endpoint");
            }
        }

        private static HttpResponseMessage Response(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json) };
    }
}
