using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class WriterReportTests
{
    private static readonly WriterCandidate A = new("A woman smiles at the camera on a bed", "여자가 침대에서 카메라를 보며 웃는다");

    private static WriterBatch Batch(int kept, WriterFailure failure, params (DropReason Reason, int Count)[] drops) =>
        new(Enumerable.Repeat(A, kept).ToList(), drops.ToDictionary(d => d.Reason, d => d.Count), failure);

    [Fact]
    public void Batch_LooksTrimmed_SaysSo() =>
        Assert.Equal("후보 3개를 받았습니다. 2개는 여자의 생김새를 덜어 냈습니다(캐릭터 쪽에서 정함).",
            WriterReport.Batch(new WriterBatch([A, A with { LooksTrimmed = true }, A with { LooksTrimmed = true }], new Dictionary<DropReason, int>(), WriterFailure.None)));

    // 후보 줄 표시(설계 2026-12-25): 거르지 않고 보여 준다 — 덜어 낸 생김새, 살펴볼 말
    [Fact]
    public void Note_TrimmedAndWordsToCheck() =>
        Assert.Equal("여자의 생김새를 덜어 냈습니다(캐릭터 쪽에서 정함). 살펴볼 말: 애매한 말 'making love' · 몸속 보기 'x-ray' — 그대로 넣어도 되고, 다듬기로 고칠 수 있습니다.",
            WriterReport.Note(true, "They are making love while an x-ray inset shows it"));

    [Fact]
    public void Note_NothingToSay_Empty() => Assert.Equal("", WriterReport.Note(false, "A woman kneels on the bed"));

    [Fact]
    public void Note_AbsentAndLooks() =>
        Assert.Equal("살펴볼 말: 없는 것 'without' · 생김새 'blonde' — 그대로 넣어도 되고, 다듬기로 고칠 수 있습니다.",
            WriterReport.Note(false, "A blonde stands without shoes"));

    // 캐릭터 몫(설계 2026-12-28 R): 옷이 빼기면 옷 이름, 가슴 컨셉이 아니면 가슴 크기도 살펴볼 말 — 기본값이면 지금과 같다
    [Fact]
    public void Note_Owned_ClothingAndBreastSize()
    {
        const string en = "Her red dress clings to her large breasts";
        Assert.Equal("살펴볼 말: 생김새 'large breasts' · 옷 'red dress' — 그대로 넣어도 되고, 다듬기로 고칠 수 있습니다.",
            WriterReport.Note(false, en, new CharacterOwned(Clothing: true, BreastSize: true)));
        Assert.Equal("", WriterReport.Note(false, en));
    }

    [Fact]
    public void Batch_AvoidedWords_SaysSo() =>
        Assert.Contains("2개는 피할 낱말을 써서", WriterReport.Batch(Batch(3, WriterFailure.None, (DropReason.Avoided, 2))));

    [Fact]
    public void Batch_WithDrops_SaysHowManyAndWhy() =>
        Assert.Equal("후보 2개를 받았습니다. 5개 중 2개는 거절이라, 1개는 비슷해서 뺐습니다.",
            WriterReport.Batch(Batch(2, WriterFailure.None, (DropReason.Similar, 1), (DropReason.Refusal, 2))));

    [Fact]
    public void Report_NamesDroppedDirections() =>
        Assert.Equal("후보 3개를 받았습니다. 직전 · 다른 장소는 비슷해서, 직후는 거절이라 뺐습니다.",
            WriterReport.Batch(Batch(3, WriterFailure.None, (DropReason.Similar, 2), (DropReason.Refusal, 1)) with
            {
                DroppedDirections = new[]
                {
                    new DroppedDirection("직전", DropReason.Similar), new DroppedDirection("직후", DropReason.Refusal),
                    new DroppedDirection("다른 장소", DropReason.Similar),
                },
            }));

    [Fact]
    public void Batch_NoDrops_JustCount() =>
        Assert.Equal("후보 5개를 받았습니다.", WriterReport.Batch(Batch(5, WriterFailure.None)));

    [Fact]
    public void Batch_Refused() =>
        Assert.Equal("모델이 이 요청을 거절했습니다 — 표현을 바꿔 보세요.",
            WriterReport.Batch(Batch(0, WriterFailure.Refused, (DropReason.Refusal, 10))));

    [Fact]
    public void Batch_Unreadable() =>
        Assert.Equal("답을 읽지 못했습니다(형식) — 다시 해 보세요.", WriterReport.Batch(Batch(0, WriterFailure.Unreadable)));

    [Fact]
    public void Batch_AllFiltered_SaysNothingUsable() =>
        Assert.Equal("쓸 만한 후보가 없습니다 — 5개 중 4개는 비슷해서, 1개는 너무 길어서 뺐습니다.",
            WriterReport.Batch(Batch(0, WriterFailure.None, (DropReason.Similar, 4), (DropReason.TooLong, 1))));

    [Fact]
    public void Refine_Unchanged() =>
        Assert.Equal("바뀐 것이 없습니다 — 지시를 바꿔 보세요.", WriterReport.Refine(new RefineResult(A, RefineOutcome.Unchanged)));

    [Fact]
    public void Refine_Refused_KeepsOriginal() =>
        Assert.Equal("모델이 이 지시를 거절했습니다 — 원문을 그대로 둡니다. 표현을 바꿔 보세요.",
            WriterReport.Refine(new RefineResult(null, RefineOutcome.Refused)));

    [Fact]
    public void Refine_Dropped_SaysWhy() =>
        Assert.Equal("다듬은 문장을 뺐습니다(이미 있는 문장과 거의 같음) — 원문을 그대로 둡니다.",
            WriterReport.Refine(new RefineResult(null, RefineOutcome.Dropped, DropReason.Similar)));

    [Theory]
    [InlineData(400, "걸린 시간 1초 미만.")]
    [InlineData(12_400, "걸린 시간 12초.")]
    [InlineData(59_600, "걸린 시간 1분.")]
    [InlineData(75_000, "걸린 시간 1분 15초.")]
    public void Took_SaysHowLong(int ms, string text) =>
        Assert.Equal(text, WriterReport.Took(TimeSpan.FromMilliseconds(ms)));

    // 모델이 꺼져 있었으면 켜는 시간이 섞였다고 밝힌다 — 사용자가 알려 주는 속도를 둘로 나눠 볼 수 있게.
    [Theory]
    [InlineData(42400, "걸린 시간 42초(모델 켜기 포함).")]
    [InlineData(75000, "걸린 시간 1분 15초(모델 켜기 포함).")]
    public void Took_SaysWhenTheModelWasStarted(int ms, string text) =>
        Assert.Equal(text, WriterReport.Took(TimeSpan.FromMilliseconds(ms), started: true));

    // 설계 E: 켜는 데 걸린 때를 알면 둘로 나눠 보인다. 모르거나 맞지 않으면(0 · 전체보다 김) 지금처럼 "포함".
    [Theory]
    [InlineData(40_000, 25_000, "걸린 시간 40초(모델 켜기 25초 · 쓰기 15초).")]
    [InlineData(95_000, 70_000, "걸린 시간 1분 35초(모델 켜기 1분 10초 · 쓰기 25초).")]
    [InlineData(10_000, 9_700, "걸린 시간 10초(모델 켜기 10초 · 쓰기 1초 미만).")]
    [InlineData(40_000, 0, "걸린 시간 40초(모델 켜기 포함).")]
    [InlineData(40_000, 41_000, "걸린 시간 40초(모델 켜기 포함).")]
    public void Took_SplitsTheStart(int ms, int warmMs, string text) =>
        Assert.Equal(text, WriterReport.Took(TimeSpan.FromMilliseconds(ms), started: true, TimeSpan.FromMilliseconds(warmMs)));

    /// <summary>켜는 데 걸린 시간: 요청한 때 뒤에 켜졌으면 그 사이, 앞서 켜져 있었거나 모르면 null.</summary>
    [Fact]
    public void Warm_IsFromTheAskToTheStart()
    {
        var asked = new DateTime(2026, 12, 26, 1, 0, 0, DateTimeKind.Utc);
        Assert.Equal(TimeSpan.FromSeconds(25), WriterReport.Warm(asked, asked.AddSeconds(25)));
        Assert.Null(WriterReport.Warm(asked, asked.AddSeconds(-3)));
        Assert.Null(WriterReport.Warm(asked, null));
    }

    [Fact]
    public void Took_ModelWasOn_IgnoresTheStart() =>
        Assert.Equal("걸린 시간 12초.", WriterReport.Took(TimeSpan.FromSeconds(12), started: false, TimeSpan.FromSeconds(5)));
}
