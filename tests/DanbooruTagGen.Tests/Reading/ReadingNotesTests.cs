using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class ReadingNotesTests
{
    private static PageNote Note(string name, string scene, params string[] text) =>
        new("id-" + name, name, new ImageReading { Scene = scene, Text = text.ToList() });

    [Fact]
    public void ForFacts_DialogueMode_OneChunk()
    {
        var chunks = ReadingNotes.ForFacts(new[] { Note("000002", "s2", "b"), Note("000001", "s1", "a", "a2"), Note("000010", "s10", "c") }, out bool picture);
        Assert.False(picture);
        var chunk = Assert.Single(chunks);
        Assert.Contains("[000001] a / a2", chunk);
        Assert.True(chunk.IndexOf("[000001]", StringComparison.Ordinal) < chunk.IndexOf("[000002]", StringComparison.Ordinal));
        Assert.True(chunk.IndexOf("[000002]", StringComparison.Ordinal) < chunk.IndexOf("[000010]", StringComparison.Ordinal));
        Assert.DoesNotContain("s1", chunk);
    }

    [Fact]
    public void ForFacts_FewTexts_PictureMode()
    {
        var chunks = ReadingNotes.ForFacts(new[] { Note("1", "scene one", "hi"), Note("2", "scene two"), Note("3", "scene three"), Note("4", "scene four") }, out bool picture);
        Assert.True(picture);
        var chunk = Assert.Single(chunks);
        Assert.Contains("[2] scene two", chunk);
        Assert.Contains("[1] scene one", chunk);
    }

    [Fact]
    public void ForFacts_Long_SplitsChunks()
    {
        var pages = Enumerable.Range(1, 40).Select(i => Note(i.ToString("000"), "s", new string('가', 600))).ToList();
        var chunks = ReadingNotes.ForFacts(pages, out _);
        Assert.True(chunks.Count >= 2);
        foreach (var p in pages)
            Assert.Equal(1, chunks.Count(c => c.Contains($"[{p.Name}]", StringComparison.Ordinal)));
        Assert.All(chunks, c => Assert.True(c.Length / 2 <= 9000));
    }
}
