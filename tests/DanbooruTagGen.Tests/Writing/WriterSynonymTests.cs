using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Tests.Reading;

namespace DanbooruTagGen.Tests.Writing;

public class WriterSynonymTests
{
    private static readonly string[] Surrender = { "surrender" };

    [Fact]
    public void Parse_synonyms_caps_six_per_word_and_drops_the_word_itself()
    {
        var json = """{"items":[{"word":"surrender","same":["Yield","give in","surrender","surrendering","succumb","submit","relent","capitulate","cave in"]}]}""";
        Assert.Equal(new[] { "yield", "give in", "succumb", "submit", "relent", "capitulate" }, WriterParser.Synonyms(json, Surrender));
    }

    [Fact]
    public void Parse_synonyms_drops_long_phrases_digits_and_duplicates()
    {
        var json = """{"items":[{"word":"surrender","same":["let go of everything","yield!","2 give","yield"]},{"word":"melt","same":["dissolve","yield"]}]}""";
        Assert.Equal(new[] { "yield", "dissolve" }, WriterParser.Synonyms(json, new[] { "surrender", "melt" }));
    }

    [Fact]
    public void Parse_synonyms_ignores_words_that_were_not_asked()
    {
        var json = """{"items":[{"word":"bed","same":["mattress"]},{"word":"Surrender","same":["yield"]}]}""";
        Assert.Equal(new[] { "yield" }, WriterParser.Synonyms(json, Surrender));
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("""{"other":[]}""")]
    public void Parse_synonyms_null_on_bad_json(string json) => Assert.Null(WriterParser.Synonyms(json, Surrender));

    [Theory]
    [InlineData("she gives in to the feeling")]
    [InlineData("giving in at last")]
    [InlineData("She Gave in")]
    public void Uses_matches_phrase_with_inflected_first_word(string sentence)
    {
        // gave(불규칙)는 앞부분이 달라 못 잡는다 — 질문 쪽에서도 피하라고 하니 걸러내기는 흔한 모양만 본다
        bool expected = !sentence.Contains("Gave");
        Assert.Equal(expected, WriterRepeats.Uses(sentence, new[] { "give in" }));
    }

    [Fact]
    public void Uses_phrase_does_not_match_first_word_alone()
    {
        Assert.False(WriterRepeats.Uses("she gives him a slow kiss", new[] { "give in" }));
        Assert.False(WriterRepeats.Uses("in the morning she gives", new[] { "give in" }));
    }

    [Fact]
    public void Uses_still_matches_single_words_next_to_phrases()
    {
        Assert.True(WriterRepeats.Uses("she yields completely", new[] { "give in", "yield" }));
    }

    [Fact]
    public void FormsOf_phrase_is_the_phrase_itself()
    {
        Assert.Equal(new[] { "give in" }, WriterRepeats.FormsOf("Give in"));
    }

    [Fact]
    public void Prompt_lists_words_and_sentences()
    {
        var prompt = WriterPrompts.Synonyms(new[] { "surrender", "melting" }, new[] { "She surrenders to the warmth.", "Her body surrenders." });
        Assert.Contains("surrender, melting", prompt);
        Assert.Contains("- She surrenders to the warmth.", prompt);
        Assert.Contains("- Her body surrenders.", prompt);
    }

    [Fact]
    public async Task SynonymsAsync_reads_the_reply()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"items":[{"word":"surrender","same":["yield","give in"]}]}"""));
        var found = await new SentenceWriter(chat).SynonymsAsync(Surrender, new[] { "She surrenders." }, CancellationToken.None);
        Assert.Equal(new[] { "yield", "give in" }, found);
        Assert.Equal(WriterPrompts.SynonymsSchema, chat.Asks[0].JsonSchema);
    }

    [Fact]
    public async Task SynonymsAsync_returns_empty_when_unreadable()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("garbage"));
        Assert.Empty(await new SentenceWriter(chat).SynonymsAsync(Surrender, new[] { "She surrenders." }, CancellationToken.None));
    }
}
