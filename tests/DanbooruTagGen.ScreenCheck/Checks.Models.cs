using DanbooruTagGen.App.Services;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>언어 모델 고르기: 단계마다 어느 모델을 어떤 차림으로 켜는가, 고른 것이 설정에 남는가, 고치기 세션이 언제 다시 켜는가.
/// 모델은 받지도 켜지도 않는다(사용자 결정 2026-12-22) — 켤 차림만 본다. 설정은 점검용 폴더(<see cref="AppPaths.MoveTo"/>)에만 쓴다.</summary>
internal static partial class Checks
{
    private static Task ModelChoiceAsync()
    {
        Section("언어 모델 고르기");
        var llm = _main.Workbench!.Llm;
        var settings = _main.Settings;

        Expect("그림 묘사 단계는 JoyCaption", LlmService.SpecFor(LlmPhase.Caption, LlmModels.Qwen35_9B) == LlmModels.JoyCaption);
        Expect("글 단계는 고른 모델", LlmService.SpecFor(LlmPhase.Text, LlmModels.Qwen35_9B) == LlmModels.Qwen35_9B
            && LlmService.SpecFor(LlmPhase.Pages, LlmModels.Qwen35_9B) == LlmModels.Qwen35_9B);

        var text = LlmService.OptionsFor(LlmPhase.Text, LlmModels.Qwen35_9B, "s.exe", "m.gguf", "p.gguf", "l.log");
        Expect("Qwen3.5 글 단계: 글만 · 생각 끔", text.TextOnly && text.ProjectorPath is null && text.Extra?.Contains("--reasoning") == true
            && text.ContextSize == LlmModel.TextContextSize);
        var caption = LlmService.OptionsFor(LlmPhase.Caption, LlmModels.JoyCaption, "s.exe", "m.gguf", "p.gguf", "l.log");
        Expect("JoyCaption: 그림 투영을 싣고 덧붙일 옵션 없음", !caption.TextOnly && caption.ProjectorPath == "p.gguf" && caption.Extra is not { Count: > 0 }
            && caption.ContextSize == LlmModel.PageContextSize);
        var pages = LlmService.OptionsFor(LlmPhase.Pages, LlmModels.Qwen3Vl8B, "s.exe", "m.gguf", "p.gguf", "l.log");
        Expect("Qwen3-VL 그림 단계: 지금과 같은 차림", !pages.TextOnly && pages.ProjectorPath == "p.gguf" && pages.Extra is not { Count: > 0 });
        Expect("필요한 메모리는 모델과 단계마다", LlmService.NeedMb(LlmPhase.Caption, LlmModels.JoyCaption) == 6800
            && LlmService.NeedMb(LlmPhase.Pages, LlmModels.Qwen35_9B) == 7300 && LlmService.NeedMb(LlmPhase.Text, LlmModels.Qwen35_9B) == 6700
            && LlmService.NeedMb(LlmPhase.Pages, LlmModels.Qwen3Vl8B) == 7200 && LlmService.NeedMb(LlmPhase.Text, LlmModels.Qwen3Vl8B) == 6600);

        var (id, withCaption) = (settings.LlmModelId, settings.CaptionInReading);
        try
        {
            settings.LlmModelId = "nope";
            Expect("모르는 모델 이름이면 Qwen3-VL 8B", llm.Writer == LlmModels.Qwen3Vl8B);
            llm.UseWriter(LlmModels.Qwen35_9B.Id);
            Expect("고른 모델이 설정에 남음", settings.LlmModelId == "qwen3.5-9b" && llm.Writer == LlmModels.Qwen35_9B);
            llm.Caption = true;
            Expect("JoyCaption 켜기가 설정에 남음", settings.CaptionInReading && llm.Caption);
        }
        finally
        {
            llm.UseWriter(id);
            llm.Caption = withCaption;
        }

        Expect("글 요청은 글 · 그림 세션이 받음", FixSession.Serves(LlmPhase.Text, LlmPhase.Text) && FixSession.Serves(LlmPhase.Pages, LlmPhase.Text));
        Expect("그림 읽기는 그림 세션만", FixSession.Serves(LlmPhase.Pages, LlmPhase.Pages) && !FixSession.Serves(LlmPhase.Text, LlmPhase.Pages)
            && !FixSession.Serves(LlmPhase.Caption, LlmPhase.Pages));
        Expect("그림 묘사는 묘사 세션만", FixSession.Serves(LlmPhase.Caption, LlmPhase.Caption) && !FixSession.Serves(LlmPhase.Pages, LlmPhase.Caption)
            && !FixSession.Serves(LlmPhase.Caption, LlmPhase.Text));
        Expect("다른 모델을 못 켰을 때 알릴 말", LlmSetupDialog.RepairText(LlmModels.Qwen35_9B).StartsWith("Qwen3.5 9B을(를) 켜지 못했습니다 — 이 서버 판이", StringComparison.Ordinal));
        return Task.CompletedTask;
    }
}
