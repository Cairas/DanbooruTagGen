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
