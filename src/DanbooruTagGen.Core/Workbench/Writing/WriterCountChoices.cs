namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>문장 만들기 창의 후보 개수 칸(설계 2026-12-09): 5 · 10 · 20 · 50 · 100과 직접 입력(1~<see cref="WriterBulk.MaxCount"/>).
/// 지금 값이 목록 밖이면 그 글자도 넣어 칸이 비지 않게 한다.</summary>
public static class WriterCountChoices
{
    public const string Custom = "직접…";
    private static readonly int[] Presets = [5, 10, 20, 50, 100];

    public static string Text(int count) => $"{count}개";

    public static IReadOnlyList<string> Choices(int current)
    {
        var list = Presets.Select(Text).ToList();
        if (!Presets.Contains(current)) list.Add(Text(current));
        list.Add(Custom);
        return list;
    }

    /// <summary>"8개" 같은 칸 글자를 수로. <see cref="Custom"/>이면 null.</summary>
    public static int? Of(string choice) => choice == Custom ? null : Parse(choice);

    /// <summary>직접 입력: 1~100 정수("개"가 붙어도 된다). 그 밖은 null.</summary>
    public static int? Parse(string text)
    {
        var t = (text ?? "").Trim();
        if (t.EndsWith('개')) t = t[..^1].TrimEnd();
        return int.TryParse(t, out var n) && n is >= 1 and <= WriterBulk.MaxCount ? n : null;
    }
}
