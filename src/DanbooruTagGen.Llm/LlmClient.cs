using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Llm;

/// <summary>llama.cpp 서버의 OpenAI 호환 대화 API(<c>/v1/chat/completions</c>). 답은 JSON 모드로 받는다(<see cref="ChatAsk.Plain"/>이면 그냥 글).
/// 스키마가 있으면 그 모양으로 묶어 달라고 하고, 서버가 400으로 거절하면 이 클라이언트가 사는 동안은 스키마 없이 묻는다.
/// 제한 시간은 넘겨받은 HttpClient의 것을 쓴다(쪽 하나에 수십 초가 걸릴 수 있다).</summary>
public sealed class LlmClient(HttpClient http, Uri baseUri) : ILlmChat
{
    // DRY 샘플러: 같은 구절을 되풀이하면 벌점을 준다. 없을 때 "이 이 이 …"처럼 끝없이 되풀이하다 잘린 쪽이 있었다.
    // dry_penalty_last_n은 보내지 않는다 — 이 판의 서버는 -1(전체)을 400으로 거절하고, 기본값으로 충분했다.
    private const double DryMultiplier = 0.8;
    private const double DryBase = 1.75;
    private const int DryAllowedLength = 3;

    /// <summary>서버가 스키마 요청을 한 번 거절했다(그 뒤로는 JSON 모드만).</summary>
    public bool SchemaRejected { get; private set; }

    public async Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct)
    {
        bool withSchema = ask.JsonSchema is not null && !SchemaRejected;
        var (status, text) = await PostAsync(BuildBody(ask, withSchema), ct).ConfigureAwait(false);
        if (status == HttpStatusCode.BadRequest && withSchema)
        {
            // 이 판의 서버가 스키마(또는 그 문법 변환)를 못 받는다 — 형식은 파서와 앱 검사가 받친다.
            SchemaRejected = true;
            (status, text) = await PostAsync(BuildBody(ask, useSchema: false), ct).ConfigureAwait(false);
        }
        if ((int)status is < 200 or > 299)
            throw new HttpRequestException($"언어 모델 서버가 요청을 거절했습니다({(int)status}): {ErrorMessage(text)}");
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

    private async Task<(HttpStatusCode Status, string Text)> PostAsync(string body, CancellationToken ct)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(new Uri(baseUri, "v1/chat/completions"), content, ct).ConfigureAwait(false);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    internal static string BuildBody(ChatAsk ask, bool useSchema = true)
    {
        var messages = new JsonArray();
        if (ask.System is not null) messages.Add(new JsonObject { ["role"] = "system", ["content"] = ask.System });
        JsonNode userContent;
        if (ask.Jpeg is null) userContent = JsonValue.Create(ask.User);
        else
        {
            var text = new JsonObject { ["type"] = "text", ["text"] = ask.User };
            var image = new JsonObject
            {
                ["type"] = "image_url",
                ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(ask.Jpeg) },
            };
            // 그림 설명 모델은 그림 다음에 묻는 글로 배웠다. 글 모델도 그림대로 보강이면 그림 먼저(Qwen 기본 예시의 순서)
            userContent = ask.Plain || ask.ImageFirst ? new JsonArray { image, text } : new JsonArray { text, image };
        }
        messages.Add(new JsonObject { ["role"] = "user", ["content"] = userContent });
        var body = new JsonObject
        {
            ["messages"] = messages,
            ["temperature"] = ask.Temperature,
            ["max_tokens"] = ask.MaxTokens,
            ["dry_multiplier"] = DryMultiplier,
            ["dry_base"] = DryBase,
            ["dry_allowed_length"] = DryAllowedLength,
        };
        // 후보 폭은 실렸을 때만 — 비면 지금처럼 서버 기본값
        if (ask.TopP is { } topP) body["top_p"] = topP;
        if (ask.TopK is { } topK) body["top_k"] = topK;
        if (!ask.Plain)
            body["response_format"] = useSchema && ask.JsonSchema is { } schema
                ? new JsonObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JsonObject { ["name"] = "answer", ["schema"] = JsonNode.Parse(schema) },
                }
                : new JsonObject { ["type"] = "json_object" };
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
