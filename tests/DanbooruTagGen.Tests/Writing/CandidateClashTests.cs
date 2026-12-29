using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Tests.Reading;

namespace DanbooruTagGen.Tests.Writing;

/// <summary>후보 옆에 바로 짚기(설계 2026-12-29 AH B): 후보의 큰 자세 · 장소를 한 번 읽어 카드마다 기억한 것과 앱이 견준다.</summary>
public class CandidateClashTests
{
    private static readonly SceneLabel Kneeling = new("kneeling", "bedroom");
    private static readonly SceneLabel NoPose = new(CoherenceCheck.NoPosture, CoherenceCheck.NoPosture);

    private static IReadOnlyList<(string Where, SceneLabel Label)> Cards(params (string Where, SceneLabel Label)[] cards) => cards;

    // 축 후보 "등을 대고 누움" × 무릎 꿇은 카드 2장 · 자세 없는 카드 1장: 자세 없는 카드는 세지 않는다(어떤 자세든 붙는다)
    [Fact]
    public void Axis_DifferentPosture_CountsOnlyCardsThatStateOne()
    {
        var note = CandidateClash.Note(new SceneLabel("lying on back", CoherenceCheck.NoPosture),
            Cards(("장면 › 침대", Kneeling), ("장면 › 창가", Kneeling), ("장면 › 달빛", NoPose)), forAxis: true, poseOwned: false);

        Assert.Equal("장면 3개 중 2개와 자세가 다름(후보: 등을 대고 누움 · 예: 장면 › 침대 — 무릎 꿇음)", note);
    }

    [Fact]
    public void Axis_DifferentPlace_IsMarked_SamePlaceWordsAreNot()
    {
        var beach = CandidateClash.Note(new SceneLabel(CoherenceCheck.NoPosture, "beach"), Cards(("장면 › 침대", Kneeling)), forAxis: true, poseOwned: false);
        var room = CandidateClash.Note(new SceneLabel(CoherenceCheck.NoPosture, "her bedroom"), Cards(("장면 › 침대", Kneeling)), forAxis: true, poseOwned: false);

        Assert.Equal("장면 1개 중 1개와 장소가 다름(후보: beach · 예: 장면 › 침대 — bedroom)", beach);
        Assert.Null(room);   // [어긋난 조합 찾기]와 같이 한쪽이 다른 쪽을 품으면 같은 장소
    }

    // 모델이 적는 장소는 "on the bed" · "in a dark forest"처럼 앞말이 붙는다 — 떼고 견준다(같은 곳을 다르다고 하지 않게)
    [Theory]
    [InlineData("on the bed", "bedroom", false)]
    [InlineData("in her bedroom", "the bed", false)]
    [InlineData("in a dark forest", "bedroom", true)]
    [InlineData("at the beach", "on a sandy beach", false)]
    public void Axis_PlaceWords_AreComparedWithoutLeadingWords(string candidate, string card, bool marked)
    {
        var note = CandidateClash.Note(new SceneLabel(CoherenceCheck.NoPosture, candidate), Cards(("장면 › 침대", new SceneLabel("kneeling", card))), forAxis: true, poseOwned: false);
        Assert.Equal(marked, note is not null);
    }

    [Fact]
    public void Axis_SamePosture_OrNoPosture_IsNotMarked()
    {
        Assert.Null(CandidateClash.Note(new SceneLabel("kneeling", CoherenceCheck.NoPosture), Cards(("장면 › 침대", Kneeling)), forAxis: true, poseOwned: false));
        Assert.Null(CandidateClash.Note(NoPose, Cards(("장면 › 침대", Kneeling)), forAxis: true, poseOwned: true));
    }

    // 카드끼리는 서로 갈마드는 것이라 견주지 않는다 — 켜진 자세 · 체위 축과만 부딪힌다
    [Fact]
    public void Card_StatedPosture_IsMarkedOnlyWhenAPoseAxisIsOn()
    {
        var lying = new SceneLabel("lying on back", "beach");
        Assert.Equal(CandidateClash.PoseOwnedNote, CandidateClash.Note(lying, Cards(("장면 › 침대", Kneeling)), forAxis: false, poseOwned: true));
        Assert.Null(CandidateClash.Note(lying, Cards(("장면 › 침대", Kneeling)), forAxis: false, poseOwned: false));
        Assert.Equal("자세가 적혀 있음 — 켜진 자세 · 체위 축과 부딪힐 수 있음", CandidateClash.PoseOwnedNote);
    }

    // 축 후보도 다른 자세 · 체위 축이 켜져 있으면 같은 표시 — 카드와 다른 자세면 둘 다
    [Fact]
    public void Axis_WithAnotherPoseAxis_GetsBothMarks()
    {
        var note = CandidateClash.Note(new SceneLabel("standing", CoherenceCheck.NoPosture), Cards(("장면 › 침대", Kneeling)), forAxis: true, poseOwned: true);

        Assert.Equal("장면 1개 중 1개와 자세가 다름(후보: 서 있음 · 예: 장면 › 침대 — 무릎 꿇음) / " + CandidateClash.PoseOwnedNote, note);
    }

    [Fact]
    public void Summary_SaysHowManyWereMarked_AndWhatWasNotRead()
    {
        Assert.Equal("후보 5개 중 2개에 장면 · 자세 축과 부딪힐 수 있는 곳을 표시했습니다(후보 아래 갈색 줄 — 넣기는 막지 않습니다).",
            CandidateClash.Summary(5, 2, 0, 0));
        Assert.Equal("후보 5개를 장면 · 자세 축과 견주었습니다 — 부딪히는 자세 · 장소는 없습니다. 카드 3장 · 후보 1개는 읽지 못해 견주지 않았습니다.",
            CandidateClash.Summary(5, 0, 3, 1));
        Assert.EndsWith("카드 3장은 읽지 못해 견주지 않았습니다.", CandidateClash.Summary(5, 0, 3, 0));
        Assert.EndsWith("후보 1개는 읽지 못해 견주지 않았습니다.", CandidateClash.Summary(5, 0, 0, 1));
    }

    [Fact]
    public void Axis_NoCards_NothingToCompare()
    {
        Assert.Null(CandidateClash.Note(new SceneLabel("standing", "beach"), Cards(), forAxis: true, poseOwned: false));
    }

    /// <summary>장면 읽기 답: 글에 "lies on her back"이 있으면 누움, "kneels"면 무릎, "JUNK"면 못 읽는 답, 나머지는 지어낸 근거.</summary>
    private static ScriptedChat SceneChat() => new((ask, _) => ScriptedChat.Ok(
        ask.User.Contains("lies on her back") ? """{"words":"lies on her back","pose":"lying on back","place":"Beach."}"""
        : ask.User.Contains("kneels") ? """{"words":"kneels","pose":"kneeling","place":"none"}"""
        : ask.User.Contains("JUNK") ? "모르겠습니다"
        : """{"words":"she stands up","pose":"standing","place":"none"}"""));

    // [어긋난 조합 찾기]와 같은 장면 읽기: 지어낸 근거 → 자세 none, 못 읽은 답 → Unread, 같은 조각은 한 번만 묻는다
    [Fact]
    public async Task ReadScenes_ReadsEachPartOnce_InventedPostureIsNone_JunkIsUnread()
    {
        var back = new LinePart("후보", "She lies on her back in the sand");
        var knees = new LinePart("장면 › 침대", "The woman kneels on the bed", 1, 0);
        var moon = new LinePart("장면 › 달빛", "Moonlight falls through the window", 1, 1);
        var junk = new LinePart("후보", "JUNK");
        var chat = SceneChat();
        var statuses = new List<string>();

        var read = await CoherenceCheck.ReadScenesAsync(chat, [back, knees, moon, junk, back], new SyncProgress(statuses), CancellationToken.None, doing: "장면 자세 읽는 중");

        Assert.Equal(4, chat.Asks.Count);
        Assert.All(chat.Asks, a => Assert.Equal(CoherenceCheck.SceneSchema, a.JsonSchema));
        Assert.Equal(new SceneLabel("lying on back", "beach"), read.Labels[back]);
        Assert.Equal(new SceneLabel("kneeling", CoherenceCheck.NoPosture), read.Labels[knees]);
        Assert.Equal(new SceneLabel(CoherenceCheck.NoPosture, CoherenceCheck.NoPosture), read.Labels[moon]);
        Assert.False(read.Labels.ContainsKey(junk));
        Assert.Equal(1, read.Unread);
        Assert.Equal("kneels", read.PoseWords[knees]);
        Assert.False(read.PoseWords.ContainsKey(moon));
        Assert.Equal("장면 자세 읽는 중 0/4", statuses[0]);
        Assert.Equal("장면 자세 읽는 중 4/4", statuses[^1]);
    }

    // 수백 장을 묶음으로 나눠 읽어도 상태 줄 숫자는 전체로 이어진다
    [Fact]
    public async Task ReadScenes_InParts_CountsOnFromWhereTheLastPartStopped()
    {
        var statuses = new List<string>();
        await CoherenceCheck.ReadScenesAsync(SceneChat(), [new LinePart("가", "The woman kneels"), new LinePart("나", "JUNK")], new SyncProgress(statuses),
            CancellationToken.None, doing: "장면 자세 읽는 중", offset: 40, total: 90);

        Assert.Equal("장면 자세 읽는 중 40/90", statuses[0]);
        Assert.Equal("장면 자세 읽는 중 42/90", statuses[^1]);
    }

    [Fact]
    public async Task ReadScenes_NothingToRead_AsksNothing()
    {
        var chat = SceneChat();
        var read = await CoherenceCheck.ReadScenesAsync(chat, [], null, CancellationToken.None);

        Assert.Empty(chat.Asks);
        Assert.Empty(read.Labels);
        Assert.Equal(0, read.Unread);
    }

    /// <summary>보고를 바로 적는 진행 표시(<see cref="Progress{T}"/>는 나중에 적어 순서를 볼 수 없다).</summary>
    private sealed class SyncProgress(List<string> into) : IProgress<string>
    {
        public void Report(string value)
        {
            lock (into) into.Add(value);
        }
    }
}
