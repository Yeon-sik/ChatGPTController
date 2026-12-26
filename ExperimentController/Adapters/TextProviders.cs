using System.Net.Http.Headers;
using System.Text.Json;

namespace ExperimentController.Adapters;

/// <summary>Single-turn, text-only requests. Never execute response content as a tool call.</summary>
internal abstract class TextProvider(string key, string account)
{
    public string Account => account;
    protected string Key => key;
    public abstract HttpRequestMessage Request(string goal);
    public abstract RunResult Parse(JsonElement body);

    protected static HttpRequestMessage Post(string url, object body) =>
        new(HttpMethod.Post, url) { Content = JsonContent.Create(body) };

    protected RunResult Complete(bool finished, string? responseId, IEnumerable<string?> blocks)
    {
        if (!finished) throw new InvalidOperationException("모델이 응답을 완료하지 못했습니다. 제한 또는 중단 여부를 확인하세요.");
        var output = string.Join("\n", blocks.Where(t => !string.IsNullOrWhiteSpace(t))).Trim();
        if (output.Length == 0 || output.Contains(key, StringComparison.Ordinal))
            throw new InvalidOperationException("저장 가능한 텍스트 응답이 없습니다.");

        if (responseId is not { Length: > 0 and <= 160 } || responseId.Contains(key, StringComparison.Ordinal)
            || !responseId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            responseId = null;
        return new RunResult(output, responseId);
    }
}

internal sealed class OpenAiProvider(string key, string model) : TextProvider(key, "OpenAI API")
{
    public override HttpRequestMessage Request(string goal)
    {
        var request = Post("https://api.openai.com/v1/responses",
            new { model, input = goal, store = false, max_output_tokens = 4096 });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return request;
    }

    public override RunResult Parse(JsonElement body) => Complete(
        body.Text("status") == "completed", body.Text("id"),
        body.Items("output").Where(m => m.Text("type") == "message")
            .SelectMany(m => m.Items("content")).Where(p => p.Text("type") == "output_text")
            .Select(p => p.Text("text")));
}

internal sealed class AnthropicProvider(string key, string model) : TextProvider(key, "Anthropic API")
{
    public override HttpRequestMessage Request(string goal)
    {
        var request = Post("https://api.anthropic.com/v1/messages",
            new { model, max_tokens = 4096, messages = new[] { new { role = "user", content = goal } } });
        request.Headers.Add("x-api-key", Key);
        request.Headers.Add("anthropic-version", "2023-06-01");
        return request;
    }

    public override RunResult Parse(JsonElement body) => Complete(
        body.Text("stop_reason") == "end_turn", body.Text("id"),
        body.Items("content").Where(p => p.Text("type") == "text").Select(p => p.Text("text")));
}

internal sealed class GeminiProvider(string key, string model) : TextProvider(key, "Gemini API")
{
    public override HttpRequestMessage Request(string goal)
    {
        var request = Post($"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent",
            new
            {
                contents = new[] { new { role = "user", parts = new[] { new { text = goal } } } },
                generationConfig = new { maxOutputTokens = 4096 }
            });
        request.Headers.Add("x-goog-api-key", Key);
        return request;
    }

    public override RunResult Parse(JsonElement body)
    {
        var candidate = body.Items("candidates").FirstOrDefault();
        return Complete(candidate.Text("finishReason") == "STOP", body.Text("responseId"),
            candidate.Field("content").Items("parts")
                .Where(p => p.Field("thought").ValueKind is JsonValueKind.Undefined or JsonValueKind.False)
                .Select(p => p.Text("text")));
    }
}

internal static class ProviderJson
{
    public static JsonElement Field(this JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) ? value : default;

    public static string? Text(this JsonElement node, string name) =>
        node.Field(name) is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

    public static IEnumerable<JsonElement> Items(this JsonElement node, string name) =>
        node.Field(name) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];
}
