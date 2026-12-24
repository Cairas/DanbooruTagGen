namespace DanbooruTagGen.Core.Workbench;

/// <summary>가이드 창의 [해 보기]가 부르는 작업대 기능.</summary>
public enum GuideAction { AddImages, WritePremise, WriteNeighbors, SpreadFirstCard, WriteAxis, Reroll, CheckVariety }

public sealed record GuideButton(string Label, GuideAction Action);

public sealed record GuideStep(string Title, string Body, IReadOnlyList<GuideButton> Buttons);

/// <summary>작업대 가이드(설계 2026-12-08): 초안부터 다양성까지 일곱 단계. 기능이 바뀌면 여기만 고친다.
/// 글은 말로만 — 태그 이름·가중치 문법을 보이지 않는다(사용자 규칙, 테스트가 막는다).</summary>
public static class WorkbenchGuide
{
    public static IReadOnlyList<GuideStep> Steps { get; } = new GuideStep[]
    {
        new("씨앗과 전제",
            "컨셉의 핵심 장면 하나와, 모든 줄에 들어갈 설정 한 문장(누구 · 누구와 · 어떤 상황)부터 잡습니다.\n" +
            "전제는 모든 줄에 붙으니 자세와 장소는 장면과 변주 축에서 정합니다.\n" +
            "참고 이미지가 있으면 이미지로 시작해 [문장 분석]이 전제와 장면 문장을 잡게 하고(서로 다른 그림이면 전제 없이 그림마다 한 문장), 없으면 전제를 말로 씁니다.",
            new GuideButton[] { new("이미지로 시작", GuideAction.AddImages), new("전제 쓰기", GuideAction.WritePremise) }),
        new("이웃 장면으로 넓히기",
            "머릿속 장면 한 줄을 \"여러 방향으로\" 받습니다 — 그대로 · 직전 · 직후 · 다른 장소 · 다른 자세 · 다른 반응.\n" +
            "마음에 드는 후보를 눌러 골라 넣으면 장면 카드가 됩니다.",
            new GuideButton[] { new("이웃 장면 만들기", GuideAction.WriteNeighbors) }),
        new("장면 안을 두껍게",
            "카드 ⋯ 메뉴의 \"이 장면 넓히기\": 같은 순간을 표정 · 몸의 반응 · 자세 · 구도 · 주변으로 하나씩 바꾼 형제 카드를 만듭니다.\n" +
            "넓힌 장면은 카드 수만큼 자주 나오니, 장면끼리 비중(카드 −/+)으로 맞춥니다.",
            new GuideButton[] { new("장면 넓히기", GuideAction.SpreadFirstCard) }),
        new("어느 장면에든 붙는 변주",
            "장면과 상관없는 디테일(표정 · 숨 · 빛 같은 것)은 새 변주 축으로 만듭니다. 이때는 \"컨셉 내용 섞기\"를 끕니다.\n" +
            "줄마다 그중 하나가 어느 장면에든 붙습니다.\n" +
            "체위 축은 상대가 나와야 하니 \"컨셉 내용 섞기\"를 켜고, 장면 카드에는 자세를 적지 않습니다(둘이 부딪힙니다).\n" +
            "다른 컨셉에서도 쓸 만한 축은 축 줄의 [⋯ › 풀로 저장…]으로 공용 풀에 남깁니다. 이미 만든 풀에 더 넣으려면 문장 만들기 창의 [넣을 자리 › 공용 풀에 추가…](늘 뒤에 붙고 덮어쓰지 않습니다).",
            new GuideButton[] { new("변주 축 만들기", GuideAction.WriteAxis) }),
        new("세기 · 자주도 · 비중",
            "세기: 문장이 그림에 얼마나 세게 먹히나 — 문장 칩의 −/+, 넣을 때는 문장 만들기 창의 [세기]. 여러 개를 한 번에는 변주 축의 [표 펼치기]나 풀 라이브러리의 세기 줄.\n" +
            "자주도: 랜덤 풀에서 얼마나 자주 뽑히나 — 변주 축의 [표 펼치기]에 보이는 ×N.\n" +
            "비중: 장면 카드가 얼마나 자주 뽑히나 — 장면 카드의 비중 −/+.",
            Array.Empty<GuideButton>()),
        new("후보 고르는 요령",
            "상태 줄의 \"모델이 이해한 요청\"부터 봅니다. 엉뚱하게 읽었으면 표현을 바꿔 다시 만듭니다.\n" +
            "덜 맞는 후보는 [다듬기]에 한 줄로 고칩니다(한국어로 써도 됩니다).\n" +
            "요청을 넓게 쓰면(여러 가지 표정) 종류가 다른 후보가, 좁게 쓰면(황홀한 표정) 한 가지 안에서 결이 다른 후보가 나옵니다.\n" +
            "\"컨셉 내용 섞기\"는 상태 · 표정 요청이면 끄고, 체위나 \"이 컨셉에 맞는 장면\"처럼 상대 · 설정이 나와야 하면 켭니다.\n" +
            "대사 · 이름 · 나이는 넣지 않습니다.",
            Array.Empty<GuideButton>()),
        new("확인",
            "오른쪽 아래 미리보기를 몇 번 다시 뽑아 보고, [다양성 점검]으로 장면 비율 · 문장 조합 · 비슷한 문장을 잽니다. " +
            "그 창 아래 [어긋난 조합 찾기]는 장면 카드마다 고른 축(처음엔 체위 축)의 후보를 빠짐없이 확인해 한 그림에서 부딪히는 조합을 찾습니다. " +
            "카드가 둘 이상이면 자세 · 장소가 같고 글의 뜻이 거의 같은 카드 짝도 함께 보여 줍니다(뜻 비교 모델). " +
            "문제없는 짝은 [괜찮음]을 누르면 다음부터 묻지 않습니다. " +
            "부딪히는 문장을 그대로 두려면 [같이 안 나오게]로 그 짝만 생성에서 빼고, 자세가 달라 걸린 카드는 [카드 문장에서 자세 빼기…]로 " +
            "카드 문장의 자세를 덜어 냅니다(체위는 축이 정합니다). " +
            "모자란 곳은 2~4단계로 돌아가 넓히거나 두껍게 합니다.",
            new GuideButton[] { new("다시 뽑기", GuideAction.Reroll), new("다양성 점검", GuideAction.CheckVariety) }),
    };
}
