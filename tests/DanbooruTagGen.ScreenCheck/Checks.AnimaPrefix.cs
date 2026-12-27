using DanbooruTagGen.Core.Tokenization;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

internal static partial class Checks
{
    /// <summary>품질 태그 안내(2026-12-27 P): Anima로 낼 때 공식 카드와 다른 곳을 고급 설정 칸 밑에 알리고, [Anima 권장으로]는 글만 바꾼다. IL이면 보이지 않는다.</summary>
    private static async Task AnimaPrefixAsync(GenerationViewModel gen)
    {
        Section("품질 태그 · Anima 안내");
        var (model, on, text) = (gen.ProfileModel, gen.QualityTagsEnabled, gen.QualityTagsText);
        const string old = "masterpiece, score_9, score_8, score_7, best quality, amazing quality, very aesthetic, uncensored, safe";
        var advanced = Find<Expander>(_window).First(e => e.Header as string == gen.AdvancedSummaryText);
        bool wasOpen = advanced.IsExpanded;
        await Do("고급 설정 펼치고 Anima · 품질 태그 켜고 예전 기본 글", () =>
        {
            advanced.IsExpanded = true;
            gen.ProfileModel = ModelKind.Anima;
            gen.QualityTagsEnabled = true;
            gen.QualityTagsText = old;
        }, _window);
        TextBlock? Hint() => Find<TextBlock>(advanced).FirstOrDefault(t => t.Text.Contains("Anima 공식 카드에 없는"));
        Button? Use() => Find<Button>(advanced).FirstOrDefault(b => b.Content as string == "Anima 권장으로");
        Expect("안내가 보임", Hint() is { IsVisible: true } h && h.Text.Contains("amazing quality") && h.Text.Contains("점수 태그가 3개")
            && h.Text.Contains("uncensored") && h.Text.Contains("한 줄에 등급이 둘"), Hint()?.Text ?? "(안내 없음)");
        Expect("[Anima 권장으로] 보임", Use() is { IsVisible: true });
        await Do("[Anima 권장으로]", () => Use()!.Command.Execute(null), _window);
        Expect("권장 글로 · 안내 · 버튼 사라짐", gen.QualityTagsText == AnimaPrefix.Recommended && Hint() is not { IsVisible: true } && Use() is not { IsVisible: true },
            gen.QualityTagsText);
        await Do("IL로 바꾸고 예전 글", () => { gen.ProfileModel = ModelKind.IL; gen.QualityTagsText = old; }, _window);
        Expect("IL이면 안내 · 버튼 없음", Hint() is not { IsVisible: true } && Use() is not { IsVisible: true });
        await Do("처음대로", () =>
        {
            gen.ProfileModel = model;
            gen.QualityTagsEnabled = on;
            gen.QualityTagsText = text;
            advanced.IsExpanded = wasOpen;
        }, _window);
    }
}
