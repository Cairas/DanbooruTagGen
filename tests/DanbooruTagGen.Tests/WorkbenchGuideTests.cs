using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Tests;

public class WorkbenchGuideTests
{
    [Fact]
    public void Steps_AreTheSevenInOrder() =>
        Assert.Equal(new[] { "씨앗과 전제", "이웃 장면으로 넓히기", "장면 안을 두껍게", "어느 장면에든 붙는 변주", "세기 · 자주도 · 비중", "후보 고르는 요령", "확인" },
            WorkbenchGuide.Steps.Select(s => s.Title));

    [Fact]
    public void EveryActionHasOneButton()
    {
        var actions = WorkbenchGuide.Steps.SelectMany(s => s.Buttons).Select(b => b.Action).ToList();
        Assert.Equal(Enum.GetValues<GuideAction>().OrderBy(a => a), actions.OrderBy(a => a));
    }

    [Fact]
    public void ExplanationStepsHaveNoButtons()
    {
        Assert.Empty(WorkbenchGuide.Steps[4].Buttons);
        Assert.Empty(WorkbenchGuide.Steps[5].Buttons);
    }

    [Fact]
    public void Step7_HasVarietyCheck() =>
        Assert.Contains(WorkbenchGuide.Steps[6].Buttons, b => b.Action == GuideAction.CheckVariety && b.Label == "다양성 점검");

    // 사용자: 설명은 말로 — 태그 이름이나 가중치 문법을 보이지 않는다
    [Fact]
    public void Step1_PremiseLeavesPlaceToScenes()
    {
        Assert.DoesNotContain("어디", WorkbenchGuide.Steps[0].Body);
        Assert.Contains("자세와 장소는 장면과 변주 축에서", WorkbenchGuide.Steps[0].Body);
    }

    // 문장 만들기 창은 후보를 눌러 고른다(2026-12-09) — 체크칸 안내가 남으면 안 된다
    [Fact]
    public void Steps_SayPickNotCheck() =>
        Assert.All(WorkbenchGuide.Steps, s => Assert.DoesNotContain("체크", s.Body));

    // 체위 축은 상대가 나와야 하고, 장면 카드의 자세와 부딪힌다
    [Fact]
    public void Step4_PoseAxisKeepsConceptAndLeavesCardsWithoutPose()
    {
        Assert.Contains("체위", WorkbenchGuide.Steps[3].Body);
        Assert.Contains("장면 카드에는 자세를 적지 않습니다", WorkbenchGuide.Steps[3].Body);
    }

    // 요청의 폭이 후보의 폭이다(창이 요청 밖으로 나가지 않게 바뀜)
    [Fact]
    public void Step6_RequestWidthDecidesVariety() =>
        Assert.Contains("넓게 쓰면", WorkbenchGuide.Steps[5].Body);

    [Fact]
    public void Step4_PointsToSavingAxisAsPool() =>
        Assert.Contains("[⋯ › 풀로 저장…]", WorkbenchGuide.Steps[3].Body);

    [Fact]
    public void Step7_PointsToClashCheck() =>
        Assert.Contains("어긋난 조합 찾기", WorkbenchGuide.Steps[6].Body);

    // 찾은 짝을 다루는 두 길(설계 2026-12-24 · 12-25)도 안내한다
    [Fact]
    public void ConfirmStep_MentionsBlockingAndPoseFix()
    {
        Assert.Contains("[같이 안 나오게]", WorkbenchGuide.Steps[6].Body);
        Assert.Contains("[카드 문장에서 자세 빼기…]", WorkbenchGuide.Steps[6].Body);
    }

    [Fact]
    public void NoTagNamesOrWeights()
    {
        var texts = WorkbenchGuide.Steps.SelectMany(s => new[] { s.Title, s.Body }.Concat(s.Buttons.Select(b => b.Label)));
        Assert.All(texts, t =>
        {
            Assert.DoesNotContain("_", t);
            Assert.DoesNotContain("::", t);
            Assert.DoesNotContain(":1.", t);
        });
    }
}
