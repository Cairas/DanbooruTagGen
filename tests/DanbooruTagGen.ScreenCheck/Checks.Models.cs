using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Workbench.Reading;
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

        var (id, withCaption, describer) = (settings.LlmModelId, settings.CaptionInReading, settings.CaptionModelId);
        try
        {
            settings.LlmModelId = "nope";
            Expect("모르는 모델 이름이면 Qwen3-VL 8B", llm.Writer == LlmModels.Qwen3Vl8B);
            llm.UseWriter(LlmModels.Qwen35_9B.Id);
            Expect("고른 모델이 설정에 남음", settings.LlmModelId == "qwen3.5-9b" && llm.Writer == LlmModels.Qwen35_9B);
            llm.Caption = true;
            Expect("JoyCaption 켜기가 설정에 남음", settings.CaptionInReading && llm.Caption);
            // 그림 묘사 모델 고르기(설계 2026-12-30 AO): 처음 값 · 예전 설정 파일은 JoyCaption, 모르는 이름도 JoyCaption, 고른 것이 남는다
            Expect("그림 묘사 모델 처음 값은 JoyCaption", new Settings().CaptionModelId == LlmModels.JoyCaption.Id
                && LlmSetupDialog.Purpose(LlmModels.ToriiGate) == LlmSetupDialog.Purpose(LlmModels.JoyCaption));
            var file = Path.Combine(AppPaths.AppDataDir, "describer-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(file, "{}");
                Expect("예전 설정 파일(값 없음)도 JoyCaption", JsonStore.LoadOrDefault(file, new Settings()).CaptionModelId == LlmModels.JoyCaption.Id);
            }
            finally { File.Delete(file); }
            settings.CaptionModelId = "nope";
            Expect("모르는 묘사 모델 이름이면 JoyCaption", llm.CaptionModel == LlmModels.JoyCaption);
            llm.CaptionModel = LlmModels.ToriiGate;
            Expect("고른 묘사 모델이 설정에 남음", settings.CaptionModelId == "toriigate-0.5" && llm.CaptionModel == LlmModels.ToriiGate
                && _main.Workbench!.CurrentMode() is { CaptionModel: ReadMode.ToriiId } && _main.Workbench!.NewReader(new RecordingChat(_ => "{}")).Describer == ReadMode.ToriiId);
            var torii = LlmService.OptionsFor(LlmPhase.Caption, LlmModels.ToriiGate, "s.exe", "m.gguf", "p.gguf", "l.log");
            Expect("ToriiGate: 그림 투영 · 짧은 문맥 · 덧붙일 옵션 없음", !torii.TextOnly && torii.ProjectorPath == "p.gguf" && torii.Extra is not { Count: > 0 }
                && torii.ContextSize == LlmModel.PageContextSize && LlmService.NeedMb(LlmPhase.Caption, LlmModels.ToriiGate) == 4800);
        }
        finally
        {
            llm.UseWriter(id);
            llm.Caption = withCaption;
            settings.CaptionModelId = describer;
            SettingsStore.Save(settings);
        }

        Expect("글 요청은 글 · 그림 세션이 받음", FixSession.Serves(LlmPhase.Text, LlmPhase.Text) && FixSession.Serves(LlmPhase.Pages, LlmPhase.Text));
        Expect("그림 읽기는 그림 세션만", FixSession.Serves(LlmPhase.Pages, LlmPhase.Pages) && !FixSession.Serves(LlmPhase.Text, LlmPhase.Pages)
            && !FixSession.Serves(LlmPhase.Caption, LlmPhase.Pages));
        Expect("그림 묘사는 묘사 세션만", FixSession.Serves(LlmPhase.Caption, LlmPhase.Caption) && !FixSession.Serves(LlmPhase.Pages, LlmPhase.Caption)
            && !FixSession.Serves(LlmPhase.Caption, LlmPhase.Text));
        Expect("다른 모델을 못 켰을 때 알릴 말", LlmSetupDialog.RepairText(LlmModels.Qwen35_9B).StartsWith("Qwen3.5 9B을(를) 켜지 못했습니다 — 이 서버 판이", StringComparison.Ordinal));
        return RemoveModelsAsync();
    }

    /// <summary>받은 모델 지우기: 점검용 임시 모델 폴더에 가짜 파일을 두고 지운다(진짜 모델 폴더는 건드리지 않는다).</summary>
    private static async Task RemoveModelsAsync()
    {
        Section("받은 모델 지우기");
        var settings = _main.Settings;
        var dir = Path.Combine(Path.GetTempPath(), "dtg-models-" + Guid.NewGuid().ToString("N"));
        var (id, withCaption, direct, describer) = (settings.LlmModelId, settings.CaptionInReading, settings.ReadingDirect, settings.CaptionModelId);
        void Put(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[16]);
        }
        try
        {
            Put(LlmInstaller.ServerPath(dir));
            Put(Path.Combine(Path.GetDirectoryName(LlmInstaller.ServerPath(dir))!, "cudart64_13.dll"));
            foreach (var spec in LlmModels.All)
            {
                Put(LlmInstaller.ModelPath(dir, spec));
                Put(LlmInstaller.ProjectorPath(dir, spec));
            }
            var llm = new LlmService(dir, settings);
            llm.UseWriter(LlmModels.Qwen35_9B.Id);
            var said = llm.Remove(LlmModels.Qwen35_9B);
            Expect("지금 쓰는 글 모델을 지우면 받아 둔 다른 것으로", llm.Writer == LlmModels.Qwen3Vl8B && said.Contains("Qwen3-VL 8B", StringComparison.Ordinal)
                && !llm.IsReady(LlmModels.Qwen35_9B) && File.Exists(LlmInstaller.ServerPath(dir)), said);
            llm.Caption = true;
            llm.Direct = true;
            said = llm.Remove(LlmModels.JoyCaption);
            Expect("JoyCaption을 지우면 문장 분석에서 끔", !llm.Caption && !llm.Direct && said.Contains("JoyCaption 쓰기를 껐습니다", StringComparison.Ordinal), said);
            // 고른 묘사 모델이 ToriiGate면: JoyCaption을 지워도 그림 묘사는 그대로(JoyCaption만만 끈다), ToriiGate를 지우면 그림 묘사를 끈다
            Put(LlmInstaller.ModelPath(dir, LlmModels.JoyCaption));
            Put(LlmInstaller.ProjectorPath(dir, LlmModels.JoyCaption));
            (llm.Caption, llm.Direct, llm.CaptionModel) = (true, true, LlmModels.ToriiGate);
            said = llm.Remove(LlmModels.JoyCaption);
            Expect("ToriiGate로 묘사하면 JoyCaption을 지워도 묘사는 켜 둠", llm.Caption && !llm.Direct && said.Contains("JoyCaption 쓰기를 껐습니다", StringComparison.Ordinal), said);
            said = llm.Remove(LlmModels.ToriiGate);
            Expect("고른 묘사 모델을 지우면 그림 묘사를 끔", !llm.Caption && said.Contains("ToriiGate 0.5 쓰기를 껐습니다", StringComparison.Ordinal), said);
            Expect("받지 않은 것은 지울 수 없다고", llm.CannotRemove(LlmModels.Qwen35_9B) is { } why && why.Contains("받지 않은", StringComparison.Ordinal));

            var window = OffScreen(new LlmModelsWindow(llm), 600, 520);
            await Do("언어 모델 창", window.Show, window);
            string Texts() => string.Join(" | ", Find<TextBlock>(window).Select(t => t.Text));
            Expect("모델 일곱(무검열판 둘 · 묘사 모델 둘) · 상태 · 버튼", LlmModels.All.Count == 7 && LlmModels.All.All(s => Texts().Contains(s.Name, StringComparison.Ordinal))
                && Find<Button>(window).Count(b => b.Content as string == "받기…") == 3 && Find<Button>(window).Count(b => b.Content as string == "지우기") == LlmModels.All.Count - 3
                && Texts().Contains("애니 · 성인 그림을 거절 없이", StringComparison.Ordinal)
                && Texts().Contains("거절 없앤 개인 판", StringComparison.Ordinal) && Texts().Contains("기본 8B의 거절 없앤 개인 판", StringComparison.Ordinal)
                && Texts().Contains("지금 고른 글 모델(문장 분석 · 문장 만들기 · 고치기)", StringComparison.Ordinal) && Texts().Contains("가볍고 빠름", StringComparison.Ordinal)
                && Texts().Contains("그림 묘사만", StringComparison.Ordinal) && Texts().Contains("서버 파일(약 0.6 GB)", StringComparison.Ordinal), Texts());
            window.Close();
        }
        finally
        {
            settings.LlmModelId = id;
            settings.CaptionInReading = withCaption;
            settings.ReadingDirect = direct;
            settings.CaptionModelId = describer;
            SettingsStore.Save(settings);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
