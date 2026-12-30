using System.Net.Http;
using System.Windows;
using DanbooruTagGen.App.Views;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Services;

/// <summary>창이 열려 있는 동안 켜 둔 글 모델(<see cref="WarmSession"/>)에 일을 시킨다(문장 만들기 · 캐릭터 만들기). 켜기 실패 · 메모리 부족 ·
/// 세션 잃음은 한국어 한 줄로 바꿔 돌려주고(창은 받아 둔 것을 그대로 둔다), 사용자가 멈춘 것은 그대로 올린다.</summary>
/// <param name="owner">대화 상자의 주인 — 부를 때의 창.</param>
/// <param name="phase">세션의 차림 — 켜지 못했을 때 어느 모델 이야기인지 알린다.</param>
/// <param name="spec">세션의 모델(없으면 그 차림의 모델 — <see cref="LlmService.SpecFor"/>).</param>
public sealed class ModelCalls(LlmService llm, WarmSession session, Func<Window?> owner, string purpose, LlmPhase phase = LlmPhase.Text, LlmModelSpec? spec = null)
{
    /// <summary>요청 하나의 제한 시간. 넘으면 그 요청을 끊고 서버를 내린다(다음 요청 때 다시 켠다).</summary>
    public static readonly TimeSpan RequestLimit = TimeSpan.FromSeconds(90);

    /// <param name="phase">글만(기본) 또는 그림까지 읽는 차림(<see cref="LlmPhase.Pages"/> — 글 요청도 받는다).</param>
    /// <param name="spec">켤 모델(없으면 그 차림의 모델 — 고른 그림 묘사 모델을 줄 때).</param>
    public static WarmSession NewSession(LlmService llm, IProgress<string> status, LlmPhase phase = LlmPhase.Text, LlmModelSpec? spec = null) =>
        new((work, ct) => llm.RunAsync(phase, work, status, ct, spec), RequestLimit);

    public async Task<WriterCall<T>> RunAsync<T>(Func<ILlmChat, CancellationToken, Task<T>> work, CancellationToken ct) where T : class
    {
        while (true)
        {
            try
            {
                return new WriterCall<T>(await session.UseAsync(work, ct), null);
            }
            catch (LlmMemoryException ex)
            {
                WriterLog.Append("start failed: " + ex.Message);
                if (!AskMemoryRetry(owner(), ex))
                    return new WriterCall<T>(null, "GPU 메모리가 부족해 모델을 켜지 못했습니다 — 다른 프로그램을 줄이고 다시 해 보세요.");
            }
            catch (LlamaServerException ex)
            {
                WriterLog.Append("start failed: " + ex.Message);
                AppLog.Exception($"{purpose} 언어 모델 서버를 켜지 못함", ex);
                bool repaired = LlmSetupDialog.Repair(owner(), llm, ex.Message, spec ?? LlmService.SpecFor(phase, llm.Writer));
                return new WriterCall<T>(null, repaired ? "모델 파일을 고쳤습니다 — 다시 해 보세요." : "언어 모델 서버를 켜지 못했습니다.");
            }
            catch (SessionLostException ex)
            {
                WriterLog.Append($"session lost: {ex.Message} ({ex.InnerException?.GetType().Name}: {ex.InnerException?.Message})");
                return new WriterCall<T>(null, ex.InnerException is OperationCanceledException
                    ? $"{ex.Message} — 모델을 내렸습니다. 다음 요청 때 다시 켭니다."
                    : "모델이 꺼졌습니다(VRAM 부족일 수 있음) — 다음 요청 때 다시 켭니다.");
            }
            catch (HttpRequestException ex)
            {
                WriterLog.Append("request failed: " + ex.Message);
                AppLog.Exception($"{purpose} 요청 실패", ex);
                return new WriterCall<T>(null, "언어 모델이 오류로 답했습니다 — " + ex.Message);
            }
        }
    }

    /// <summary>GPU 메모리 부족 창(문장 분석과 같은 문구). [다시 확인]이면 true.</summary>
    public static bool AskMemoryRetry(Window? owner, LlmMemoryException ex) =>
        ChoiceDialog.Ask(owner, "GPU 메모리 부족",
            $"GPU 메모리가 {ex.FreeMb / 1024.0:0.0} GB 비어 있어 부족합니다(필요 약 {ex.NeedMb / 1024.0:0.0} GB). 게임·다른 프로그램을 줄이고 다시 시도하세요.",
            cancelIndex: 1, "다시 확인", "취소") == 0;
}
