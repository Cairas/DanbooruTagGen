using DanbooruTagGen.Core.Fixing;

namespace DanbooruTagGen.Tests.Fixing;

public class FixHistoryTests
{
    private static FixVersion First => new("first", "처음", FixSource.First);

    // 앱이 고친 판(설계 2026-12-24): 고친 문장으로 시작하고, 그것은 사람이 바꾼 것이 아니다. ↶로 처음 문장을 고르면 사람이 고른 것
    [Fact]
    public void Auto_StartsThere_UndoToFirstIsAChange()
    {
        var history = new FixHistory(First, new FixVersion("fixed", "", FixSource.Auto));
        Assert.Equal(FixSource.Auto, history.Current.Source);
        Assert.False(history.IsChanged);
        Assert.True(history.CanUndo);

        Assert.Equal("first", history.Undo().En);
        Assert.True(history.IsChanged);
        Assert.False(history.CanUndo);

        Assert.True(history.Push(new FixVersion("FIXED", "", FixSource.Retry)));
        Assert.False(history.IsChanged);   // 앱이 고친 문장과 같으면 바뀐 것이 아니다
    }

    [Fact]
    public void Auto_SameAsFirst_IsNotAVersion()
    {
        var history = new FixHistory(First, new FixVersion(" FIRST ", "", FixSource.Auto));
        Assert.Equal(FixSource.First, history.Current.Source);
        Assert.False(history.CanUndo);
        Assert.False(history.IsChanged);
    }

    /// <summary>손으로 친 글자마다 판이 쌓이지 않는다 — 손 고침은 한 판을 덮어 쓴다.</summary>
    [Fact]
    public void HandThenRetryThenUndoTwice_IsFirst()
    {
        var history = new FixHistory(First);
        history.SetHand("a");
        history.SetHand("ab");
        Assert.True(history.Push(new FixVersion("c", "다", FixSource.Retry)));
        Assert.Equal(3, history.Versions.Count);
        Assert.Equal("ab", history.Versions[1].En);
        Assert.Equal("", history.Versions[1].Ko);
        Assert.Equal(FixSource.Hand, history.Versions[1].Source);
        Assert.True(history.IsChanged);

        Assert.Equal("ab", history.Undo().En);
        Assert.Equal("first", history.Undo().En);
        Assert.Equal("first", history.Current.En);
        Assert.False(history.IsChanged);
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void PushSameEn_IsIgnored()
    {
        var history = new FixHistory(First);
        Assert.False(history.Push(new FixVersion("FIRST", "", FixSource.Retry)));
        Assert.Single(history.Versions);
        history.SetHand("first");
        Assert.Single(history.Versions);
        Assert.Equal(FixSource.First, history.Current.Source);
    }

    [Fact]
    public void Undo_AtFirst_StaysFirst()
    {
        var history = new FixHistory(First);
        Assert.False(history.CanUndo);
        Assert.Equal("first", history.Undo().En);
        Assert.Single(history.Versions);
    }

    /// <summary>다시 받기 뒤에 손으로 고치면 새 판 — 되돌리면 받은 문장으로 간다.</summary>
    [Fact]
    public void HandAfterRetry_IsNewVersion()
    {
        var history = new FixHistory(First);
        history.Push(new FixVersion("got", "받음", FixSource.Retry));
        history.SetHand("got!");
        Assert.Equal(3, history.Versions.Count);
        Assert.Equal("got", history.Undo().En);
    }

    /// <summary>손으로 고친 판에 [뜻 받기]로 받은 뜻을 채운다 — 되돌렸다 와도 뜻이 남는다.</summary>
    [Fact]
    public void SetKo_FillsCurrentMeaning()
    {
        var history = new FixHistory(First);
        history.SetHand("mine");
        history.SetKo("내 것");
        Assert.Equal(new FixVersion("mine", "내 것", FixSource.Hand), history.Current);
        history.SetHand("mine!");   // 다시 손대면 뜻은 다시 비어야 한다
        Assert.Equal("", history.Current.Ko);
        history.Undo();
        Assert.Equal("처음", history.Current.Ko);
    }

    // 여러 줄 되돌리기(설계 2026-12-26 I): 그 일이 쌓은 판만 한 번에 걷는다 — 뜻만 채운 것은 그대로로 친다
    [Fact]
    public void UndoTo_TakesOffWhatTheJobAdded_EvenAfterTheMeaningCame()
    {
        var history = new FixHistory(First);
        history.SetHand("by hand");
        var before = history.Mark();
        history.Push(new FixVersion("answer", "", FixSource.Retry));
        history.Push(new FixVersion("answer, mended", "", FixSource.Auto));
        var after = history.Mark();
        history.SetKo("뜻");   // [뜻 받기]는 판을 바꾸지 않는다

        Assert.True(history.CanUndoTo(before, after));
        Assert.True(history.UndoTo(before, after));
        Assert.Equal("by hand", history.Current.En);
        Assert.Equal(2, history.Versions.Count);
        Assert.False(history.UndoTo(before, after));   // 두 번은 없다
    }

    // 그 뒤로 줄을 다시 고쳤으면(손 · 다른 받기 · ↶) 걷지 않는다
    [Fact]
    public void UndoTo_KeepsALineChangedSince()
    {
        static (FixHistory, FixMark, FixMark) Job()
        {
            var history = new FixHistory(First);
            var before = history.Mark();
            history.Push(new FixVersion("answer", "답", FixSource.Retry));
            return (history, before, history.Mark());
        }

        var (hand, b1, a1) = Job();
        hand.SetHand("answer by hand");
        Assert.False(hand.CanUndoTo(b1, a1));

        var (again, b2, a2) = Job();
        again.Push(new FixVersion("another", "", FixSource.Refine));
        Assert.False(again.CanUndoTo(b2, a2));

        var (undone, b3, a3) = Job();
        undone.Undo();
        Assert.False(undone.CanUndoTo(b3, a3));

        var (backHand, b5, a5) = Job();   // ↶ 뒤에 다시 고쳐 판 수가 같아져도
        backHand.Undo();
        backHand.SetHand("answer by hand");
        Assert.False(backHand.CanUndoTo(b5, a5));

        var (backRetry, b6, a6) = Job();
        backRetry.Undo();
        backRetry.Push(new FixVersion("another answer", "", FixSource.Retry));
        Assert.False(backRetry.CanUndoTo(b6, a6));

        var (same, b4, _) = Job();
        Assert.False(same.CanUndoTo(b4, b4));   // 쌓은 판이 없으면 걷을 것도 없다
        Assert.False(same.UndoTo(b4, b4));
        Assert.Equal("answer", same.Current.En);
    }
}
