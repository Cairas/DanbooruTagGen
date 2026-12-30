namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>그림을 어떻게 읽을지: 글 모델(<paramref name="Model"/>, 예: "qwen3.5-9b")과, 장면 묘사를 그림 설명 모델(<see cref="CaptionModel"/>)에 맡길지.</summary>
public sealed record ReadMode(string Model, bool Caption)
{
    public const string CaptionId = "joycaption";

    /// <summary>또 하나의 그림 묘사 모델 ToriiGate(설계 2026-12-30 AO).</summary>
    public const string ToriiId = "toriigate-0.5";

    /// <summary>장면 묘사를 맡길 그림 설명 모델(<see cref="Caption"/>일 때만 쓴다) — JoyCaption(처음 값) · ToriiGate.</summary>
    public string CaptionModel { get; init; } = CaptionId;

    /// <summary>그림 설명 모델(JoyCaption · ToriiGate)의 이름인가 — 그 모델이 쓴 장면은 글 모델이 읽은 것과 따로 끝난다.</summary>
    public static bool IsCaptionModel(string id) => id is CaptionId or ToriiId;

    /// <summary>JoyCaption만: 읽기 단계 없이 JoyCaption이 그림을 보고 카드 문장을 바로 쓴다(사용자 요청 2026-12-22 — 모델 비교).</summary>
    public static ReadMode JoyCaptionOnly { get; } = new(CaptionId, Caption: true);

    /// <summary>JoyCaption만인가(<see cref="JoyCaptionOnly"/>).</summary>
    public bool Direct => Model == CaptionId;

    /// <summary>장면 묘사를 쓰는 모델.</summary>
    public string Describer => Caption ? CaptionModel : Model;

    /// <summary>방식 이름(기록 · 비교용).</summary>
    public string Id => Caption ? Model + "+" + CaptionModel : Model;
}

/// <summary>그림 하나에 모자란 단계. <see cref="Qwen"/> = 글 모델로 그림 읽기, <see cref="Caption"/> = 그림 설명 모델로 장면 묘사.</summary>
public readonly record struct ReadNeeds(bool Qwen, bool Caption)
{
    public bool Any => Qwen || Caption;

    /// <summary>글 모델 읽기에서 장면을 묻지 않는다 — 장면은 그림 설명 모델이 쓴다(이어지는 작품 + JoyCaption).</summary>
    public bool TextOnly => Qwen && Caption;
}

/// <summary>문장 분석이 읽을 이미지 나누기. <see cref="ToRead"/> = 이번에 모델이 볼 것, <see cref="AlreadyRead"/> = 읽은 결과가 기록에 있어
/// 다시 보지 않는 것, <see cref="Missing"/> = 아직 안 읽었는데 원본이 없는 것(이 기능 전에 분석했거나 파일을 옮김),
/// <see cref="Different"/> = 읽어 둔 것 가운데 지금 고른 방식과 다르게 읽은 것(예전 방식 포함 — 저절로 다시 읽지는 않는다). 모두 쪽 순서.</summary>
public sealed record ReadablePlan(IReadOnlyList<AnalyzedImage> ToRead, IReadOnlyList<AnalyzedImage> AlreadyRead, IReadOnlyList<AnalyzedImage> Missing)
{
    public IReadOnlyList<AnalyzedImage> Different { get; init; } = [];
}

public static class ReadablePages
{
    /// <summary>읽다 만 그림: 글 모델이 대사만 읽고 그림 묘사가 아직 안 됐다(묘사 전에 멈췄거나 그 한 장만 실패) — 장면이 비었거나 전에 다른 모델이 쓴 것이 남아 있다.
    /// 다 읽은 그림은 장면을 쓴 모델이 읽은 모델과 같거나 그림 설명 모델(<see cref="ReadMode.IsCaptionModel"/>)이다. 이 기능 전에 읽은 것은 둘 다 비어 있어 끝난 것으로 본다.</summary>
    public static bool Unfinished(ImageReading reading) =>
        reading.ReadBy.Length > 0 && reading.DescribedBy != reading.ReadBy && !ReadMode.IsCaptionModel(reading.DescribedBy);

    /// <summary>그 그림을 <paramref name="mode"/>로 읽으려면 모자란 단계. 서로 다른 그림은 그림 속 글 · 줄거리를 쓰지 않으므로 장면을 누가 썼는지만 본다.
    /// <paramref name="size"/>(설계 2026-12-27 N): 주면 묘사를 그와 다른 길이로 물었을 때도 묘사 단계가 모자란다(대사 · 줄거리는 그대로). null이면 길이는 보지 않는다.</summary>
    public static ReadNeeds Needs(ImageReading? reading, ReadMode mode, ImagesKind kind, SceneLength? size = null)
    {
        if (mode.Direct) return default;   // 문장 단계가 그림을 바로 본다
        bool resized = reading is not null && size is { } want && reading.DescribedLength != SceneLengths.Known(want);
        bool caption = mode.Caption && (reading?.DescribedBy != mode.CaptionModel || resized);   // 다른 묘사 모델이 쓴 장면도 다르게 읽은 것
        bool qwen = kind == ImagesKind.Separate
            ? !mode.Caption && (reading?.DescribedBy != mode.Model || resized)
            : reading is null || reading.ReadBy != mode.Model || (!mode.Caption && (reading.DescribedBy != mode.Model || resized));
        return new ReadNeeds(qwen, caption);
    }

    /// <summary><paramref name="rereadAll"/>이면 읽은 것도 원본이 있으면 다시 읽는다. <paramref name="rereadDifferent"/>면 다르게 읽은 것만 원본이 있으면 다시 읽는다.
    /// 읽다 만 그림(<see cref="Unfinished"/>)은 원본이 있으면 늘 이어 읽는다. 원본이 없어진 읽은 이미지는 기록을 그대로 쓴다. 카드에 연결됐는지는 보지 않는다(줄거리에는 모든 쪽이 필요하다).
    /// <paramref name="size"/>: 묘사 길이도 견준다(<see cref="Needs"/>).</summary>
    public static ReadablePlan Plan(WorkbenchMeta meta, Func<string, bool> fileExists, bool rereadAll, ReadMode mode, ImagesKind kind, bool rereadDifferent = false,
        SceneLength? size = null)
    {
        var ordered = meta.Images.OrderBy(i => i.DisplayName, Comparer<string>.Create(PageOrder.Compare)).ToList();
        List<AnalyzedImage> toRead = new(), read = new(), missing = new(), different = new();
        foreach (var image in ordered)
        {
            bool available = !string.IsNullOrEmpty(image.SourcePath) && fileExists(image.SourcePath);
            bool differs = image.Reading is not null && Needs(image.Reading, mode, kind, size).Any;
            if (image.Reading is not null && !(available && (rereadAll || Unfinished(image.Reading) || (rereadDifferent && differs))))
            {
                read.Add(image);
                if (differs) different.Add(image);
            }
            else if (available) toRead.Add(image);
            else missing.Add(image);
        }
        return new ReadablePlan(toRead, read, missing) { Different = different };
    }
}
