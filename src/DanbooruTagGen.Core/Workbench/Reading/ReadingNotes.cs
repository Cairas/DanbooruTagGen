namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>사실을 물을 때 쓰는 쪽 하나: 작업대 이미지 Id, 쪽 이름(파일 이름), 그 쪽을 읽은 결과.</summary>
public sealed record PageNote(string ImageId, string Name, ImageReading Reading);

/// <summary>작품 전체에 대해 물을 글을 만든다. 쪽마다 <c>[이름] 대사 / 대사</c> 한 줄.
/// 글이 있는 쪽이 3분의 1 미만이면(대사 없는 CG 묶음) 대사 대신 그림 설명을 준다.
/// 길면(어림 토큰 = 글자 수 / 2, 9,000 넘음) 덩어리로 나눈다 — 덩어리마다 요약을 받아 그 요약들로 묻는다.</summary>
public static class ReadingNotes
{
    public const int MaxChunkTokens = 9000;

    public static int EstimateTokens(string text) => text.Length / 2;

    public static IReadOnlyList<string> ForFacts(IReadOnlyList<PageNote> pages, out bool pictureMode)
    {
        var ordered = pages.OrderBy(p => p.Name, Comparer<string>.Create(PageOrder.Compare)).ToList();
        int withText = ordered.Count(p => p.Reading.Text.Any(t => !string.IsNullOrWhiteSpace(t)));
        pictureMode = withText * 3 < ordered.Count;
        bool picture = pictureMode;
        var lines = ordered
            .Select(p => picture ? p.Reading.Scene.Trim() : string.Join(" / ", p.Reading.Text.Select(t => t.Trim()).Where(t => t.Length > 0)))
            .Zip(ordered, (body, p) => (body, p.Name))
            .Where(x => x.body.Length > 0)
            .Select(x => $"[{x.Name}] {x.body}")
            .ToList();
        return Chunk(lines);
    }

    /// <summary>줄을 순서대로 비슷한 크기의 덩어리로 묶는다. 한 줄은 한 덩어리에만 들어간다.</summary>
    private static List<string> Chunk(IReadOnlyList<string> lines)
    {
        int total = EstimateTokens(string.Join('\n', lines));
        if (total <= MaxChunkTokens) return new List<string> { string.Join('\n', lines) };
        int count = (total + MaxChunkTokens - 1) / MaxChunkTokens;
        int target = (total + count - 1) / count;
        var chunks = new List<string>();
        var current = new List<string>();
        int size = 0;
        foreach (var line in lines)
        {
            int t = EstimateTokens(line + "\n");
            if (current.Count > 0 && (size + t > MaxChunkTokens || size >= target))
            {
                chunks.Add(string.Join('\n', current));
                current.Clear();
                size = 0;
            }
            current.Add(line);
            size += t;
        }
        if (current.Count > 0) chunks.Add(string.Join('\n', current));
        return chunks;
    }
}
