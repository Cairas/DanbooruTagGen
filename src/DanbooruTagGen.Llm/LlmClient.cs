using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Llm;

/// <summary>llama.cpp 서버의 OpenAI 호환 대화 API(<c>/v1/chat/completions</c>). 답은 늘 JSON 모드로 받는다.
/// 제한 시간은 넘겨받은 HttpClient의 것을 쓴다(쪽 하나에 수십 초가 걸릴 수 있다).</summary>
public sealed class LlmClient(HttpClient http, Uri baseUri) : ILlmChat
{
    // DRY 샘플러: 같은 구절을 되풀이하면 벌점을 준다. 없을 때 "이 이 이 …"처럼 끝없이 되풀이하다 잘린 쪽이 있었다.
    // dry_penalty_last_n은 보내지 않는다 — 이 판의 서버는 -1(전체)을 400으로 거절하고, 기본값으로 충분했다.
    private const double DryMultiplier = 0.8;
    private const double DryBase = 1.75;
    private const int DryAllowedLength = 3;

    public async Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct)
    {
        using var content = new StringContent(BuildBody(ask), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(new Uri(baseUri, "v1/chat/completions"), content, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"언어 모델 서버가 요청을 거절했습니다({(int)response.StatusCode}): {ErrorMessage(text)}");
        try
        {
            using var doc = JsonDocument.Parse(text);
            var choice = doc.RootElement.GetProperty("choices")[0];
            var message = choice.GetProperty("message").GetProperty("content").GetString() ?? "";
            var finish = choice.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
            return new ChatReply(message, finish);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException)
        {
            throw new HttpRequestException("언어 모델 서버의 답을 읽지 못했습니다: " + Shorten(text), ex);
        }
    }

    internal static string BuildBody(ChatAsk ask)
    {
        var messages = new JsonArray();
        if (ask.System is not null) messages.Add(new JsonObject { ["role"] = "system", ["content"] = ask.System });
        JsonNode userContent = ask.Jpeg is null
            ? JsonValue.Create(ask.User)
            : new JsonArray
            {
                new JsonObject { ["type"] = "text", ["text"] = ask.User },
                new JsonObject
                {
                    ["type"] = "image_url",
                    ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(ask.Jpeg) },
                },
            };
        messages.Add(new JsonObject { ["role"] = "user", ["content"] = userContent });
        var body = new JsonObject
        {
            ["messages"] = messages,
            ["temperature"] = ask.Temperature,
            ["max_tokens"] = ask.MaxTokens,
            ["response_format"] = new JsonObject { ["type"] = "json_object" },
            ["dry_multiplier"] = DryMultiplier,
            ["dry_base"] = DryBase,
            ["dry_allowed_length"] = DryAllowedLength,
        };
        return body.ToJsonString();
    }

    private static string ErrorMessage(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m)) return m.GetString() ?? "";
        }
        catch (JsonException) { }
        return Shorten(text);
    }

    private static string Shorten(string text) => text.Length <= 300 ? text : text[..300] + "…";
}
