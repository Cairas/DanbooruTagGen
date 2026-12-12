using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class PoolAppendTests
{
    private const string A = "Her eyes are half closed and unfocused", B = "Her lips tremble as she looks away";

    private static Pool PoolOf(params string[] raws)
    {
        var pool = new Pool { Name = "표정" };
        foreach (var r in raws) pool.Candidates.Add(r);
        return pool;
    }

    [Fact]
    public void Add_AppendsAfterWhatIsThere_AndSkipsTheSameSentence()
    {
        var pool = PoolOf("smile", $"({A}:1.5)");
        var placed = PoolAppend.Add(pool, [A, B, B + "."], 1.3);
        Assert.Equal([$"({B}:1.3)"], placed);
        Assert.Equal(["smile", $"({A}:1.5)", $"({B}:1.3)"], pool.Candidates);
    }

    [Fact]
    public void Remove_TakesBackOnlyWhatIsStillAsAdded()
    {
        var pool = PoolOf("smile");
        var placed = PoolAppend.Add(pool, [A, B], 1.3);
        pool.Candidates[1] = $"({A}:1.7)";   // 그사이 사용자가 고쳤다
        Assert.Equal(1, PoolAppend.Remove(pool, placed));
        Assert.Equal(["smile", $"({A}:1.7)"], pool.Candidates);
    }

    [Fact]
    public void CopyOf_IsANewPoolWithAFreeName()
    {
        var pool = PoolOf("smile");
        var copy = PoolAppend.CopyOf(pool, [pool]);
        Assert.Equal("표정 (내 것)", copy.Name);
        Assert.NotEqual(pool.Id, copy.Id);
        copy.Candidates.Add("blush");
        Assert.Single(pool.Candidates);
        Assert.Equal("표정 (내 것) 2", PoolAppend.CopyOf(pool, [pool, copy]).Name);
    }

    [Fact]
    public void Context_PoolSentencesCountAsExisting()
    {
        var recipe = new Recipe { Name = "시험" };
        var axis = new RandomPoolSlot { Label = "빛" };
        axis.Tags.Add($"({B}:1.3)");
        recipe.Slots.Add(axis);
        var target = new WriteToPool(PoolOf("smile", $"({A}:1.5)"));
        foreach (var show in new[] { true, false })
            Assert.Equal([B, A], WriterContexts.For(recipe, target, show).Existing);
        Assert.Equal(["smile", A], WriterContexts.For(recipe, target).TargetContent);
        Assert.Equal(1.3, SentenceStrength.DefaultFor(target));
        Assert.Same(WriterDirections.Moment, WriterDirections.For(target));
    }
}
