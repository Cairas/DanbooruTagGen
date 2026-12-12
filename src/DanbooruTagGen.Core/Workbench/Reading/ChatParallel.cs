namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>서로 기대지 않는 요청 여러 개를 언어 모델에 동시에 보낸다(2026-12-11 실측: 요청 8개를 차례로 16.5초 → 동시에 5.2초).
/// 글만 다루는 서버는 처리 칸 <see cref="ServerSlots"/>개가 문맥 하나(16,384칸)를 함께 쓴다 — 동시에 든 요청의 질문과 답이
/// 문맥을 넘으면 서버가 오류를 내므로, 가장 큰 요청의 어림 크기로 동시 개수를 정한다(<see cref="Degree(int)"/>).
/// 그림 읽기는 문맥이 4,096칸이라 쓰지 않는다.</summary>
public static class ChatParallel
{
    /// <summary>서버가 여는 처리 칸 수(LlamaServer가 글만 단계에 <c>-np</c>로 넘긴다). 칸들이 문맥 하나를 함께 써서 4개일 때와 VRAM이 같다(실측 2026-12-13).</summary>
    public const int ServerSlots = 8;

    /// <summary>보통 동시에 보내는 수. 아주 작은 요청이 많은 일(캐릭터 문장)만 <see cref="ServerSlots"/>까지 쓴다.</summary>
    public const int MaxParallel = 4;

    /// <summary>동시에 든 요청들이 함께 쓸 수 있는 토큰. 글만 단계의 문맥 16,384에서 여유를 뺐다.</summary>
    public const int ContextBudget = 14_000;

    /// <summary>요청 하나가 문맥에서 차지할 어림 토큰: 질문(시스템 포함) + 답의 최대 길이 + 대화 틀.
    /// 어림은 넉넉하게 — 영어는 3글자, 그 밖의 글자(한국어 · 일본어)는 한 글자를 1.5토큰으로 센다.</summary>
    public static int Cost(ChatAsk ask) => EstimateTokens(ask.System) + EstimateTokens(ask.User) + ask.MaxTokens + TemplateTokens;

    /// <summary>가장 큰 요청이 <paramref name="largestCost"/>토큰일 때 동시에 보낼 수(1~<paramref name="most"/>).</summary>
    public static int Degree(int largestCost, int most = MaxParallel) => Math.Clamp(ContextBudget / Math.Max(1, largestCost), 1, most);

    public static int Degree(IEnumerable<ChatAsk> asks, int most = MaxParallel) => Degree(asks.Select(Cost).DefaultIfEmpty(0).Max(), most);

    public static int EstimateTokens(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int ascii = 0, other = 0;
        foreach (char c in text)
        {
            if (c < 128) ascii++;
            else other++;
        }
        return (ascii + 2) / 3 + (other * 3 + 1) / 2;
    }

    /// <summary><paramref name="items"/>마다 <paramref name="work"/>를 많아야 <paramref name="degree"/>개씩 동시에 돌린다.
    /// 결과는 넣은 순서 그대로다(끝난 순서와 무관). 하나가 실패하면 나머지를 멈추고 그 예외를 올린다.</summary>
    public static async Task<TOut[]> MapAsync<TIn, TOut>(IReadOnlyList<TIn> items, int degree,
        Func<TIn, int, CancellationToken, Task<TOut>> work, CancellationToken ct)
    {
        var results = new TOut[items.Count];
        if (items.Count == 0) return results;
        using var gate = new SemaphoreSlim(Math.Clamp(degree, 1, ServerSlots));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        async Task RunAsync(int i)
        {
            await gate.WaitAsync(stop.Token).ConfigureAwait(false);
            try
            {
                // 취소와 자리 내주기가 겹치면 SemaphoreSlim은 취소된 대기자에게도 자리를 준다 — 실패 뒤에는 보내지 않는다
                stop.Token.ThrowIfCancellationRequested();
                results[i] = await work(items[i], i, stop.Token).ConfigureAwait(false);
            }
            catch
            {
                stop.Cancel();   // 하나가 실패하면(멈춤 포함) 기다리는 것을 보내지 않는다
                throw;
            }
            finally { gate.Release(); }
        }

        await Task.WhenAll(Enumerable.Range(0, items.Count).Select(RunAsync).ToList()).ConfigureAwait(false);
        return results;
    }

    private const int TemplateTokens = 64;
}
