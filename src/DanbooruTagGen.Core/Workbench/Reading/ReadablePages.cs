namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>문장 분석이 읽을 이미지 나누기. <see cref="ToRead"/> = 이번에 모델이 볼 것, <see cref="AlreadyRead"/> = 읽은 결과가 기록에 있어
/// 다시 보지 않는 것, <see cref="Missing"/> = 아직 안 읽었는데 원본이 없는 것(이 기능 전에 분석했거나 파일을 옮김). 모두 쪽 순서.</summary>
public sealed record ReadablePlan(IReadOnlyList<AnalyzedImage> ToRead, IReadOnlyList<AnalyzedImage> AlreadyRead, IReadOnlyList<AnalyzedImage> Missing);

public static class ReadablePages
{
    /// <summary><paramref name="rereadAll"/>이면 읽은 것도 원본이 있으면 다시 읽는다. 원본이 없어진 읽은 이미지는 기록을 그대로 쓴다.
    /// 카드에 연결됐는지는 보지 않는다(줄거리에는 모든 쪽이 필요하다).</summary>
    public static ReadablePlan Plan(WorkbenchMeta meta, Func<string, bool> fileExists, bool rereadAll)
    {
        var ordered = meta.Images.OrderBy(i => i.DisplayName, Comparer<string>.Create(PageOrder.Compare)).ToList();
        List<AnalyzedImage> toRead = new(), read = new(), missing = new();
        foreach (var image in ordered)
        {
            bool available = !string.IsNullOrEmpty(image.SourcePath) && fileExists(image.SourcePath);
            if (image.Reading is not null && !(rereadAll && available)) read.Add(image);
            else if (available) toRead.Add(image);
            else missing.Add(image);
        }
        return new ReadablePlan(toRead, read, missing);
    }
}
