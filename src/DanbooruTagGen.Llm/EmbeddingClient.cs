using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace DanbooruTagGen.Llm;

/// <summary>llama.cpp 서버의 OpenAI 호환 뜻 벡터 API(<c>/v1/embeddings</c>). 벡터는 서버가 준 그대로 돌려준다(정규화는 부르는 쪽).</summary>
public sealed class EmbeddingClient(HttpClient http, Uri baseUri)
{
    /// <summary>입력 순서대로 벡터. 서버가 오류로 답하거나 답을 읽지 못하면 <see cref="HttpRequestException"/>.</summary>
    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { input = inputs });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(new Uri(baseUri, "v1/embeddings"), content, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"뜻 비교 서버 오류 {(int)response.StatusCode}: {(text.Length > 200 ? text[..200] : text)}", null, response.StatusCode);
        var vectors = Parse(text);
        if (vectors is null || vectors.Length != inputs.Count) throw new HttpRequestException("뜻 비교 서버의 답을 읽지 못했습니다.");
        return vectors;
    }

    /// <summary><c>data[].index</c> 순서로 <c>data[].embedding</c>. 형식이 틀리거나 번호가 0부터 빠짐없이 이어지지 않으면 null.</summary>
    internal static float[][]? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
            var result = new float[data.GetArrayLength()][];
            foreach (var item in data.EnumerateArray())
            {
                if (!item.TryGetProperty("index", out var index) || !index.TryGetInt32(out int i) || i < 0 || i >= result.Length || result[i] is not null)
                    return null;
                if (!item.TryGetProperty("embedding", out var embedding) || embedding.ValueKind != JsonValueKind.Array) return null;
                result[i] = embedding.EnumerateArray().Select(x => x.GetSingle()).ToArray();
            }
            return result;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
