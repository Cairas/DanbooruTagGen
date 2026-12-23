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
}
