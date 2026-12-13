namespace DanbooruTagGen.Core.Characters;

/// <summary>한국어로 옮길 문장 하나.</summary>
/// <param name="Notes">들어간 특징의 한국어 말("a low bun = 낮게 틀어 올린 머리").</param>
/// <param name="Head">앱이 이미 한국어를 아는 문장 머리("a Korean woman in her late twenties"). 모르면 빈 글.</param>
/// <param name="HeadKo">그 한국어("20대 후반의 한국인 여성").</param>
public sealed record PersonToKorean(string En, IReadOnlyList<string> Notes, string Head = "", string HeadKo = "")
{
    /// <summary>머리를 앱이 붙일 수 있나. 사용자가 문장의 앞을 고쳤으면 안 된다.</summary>
    internal bool KnowsHead => Head.Length > 0 && HeadKo.Length > 0 && En.StartsWith(Head + (Head.Contains(',') ? "," : " "), StringComparison.Ordinal);
}

/// <summary>한국어 뜻에서 앱이 직접 쓰는 부분. 나이 · 인종 · 역할을 모델에게 맡기면 뒤로 밀리거나 "20대의 후반의"처럼 흔들린다(실측 2026-12-14).</summary>
public static class PersonKorean
{
    /// <summary>문장 머리의 한국어. 고른 값만으로 만든 머리가 아니면(직접 적은 인종 등) 빈 글 — 그때는 모델이 옮긴다.</summary>
    /// <param name="role">역할의 영어와 사용자가 적은 말. 없으면 둘 다 빈 글.</param>
    public static string Head(string head, PersonSex sex, MixValue? age, MixValue? ethnicity, (string En, string Ko) role)
    {
        if (PersonSpec.MakeHead(sex, ethnicity?.En, role.En, age?.En) != head) return "";
        var known = new[] { age?.Ko, ethnicity?.Ko, role.Ko.Length > 0 || role.En.Length > 0 ? role.Ko : null }.OfType<string>().ToList();
        if (known.Count == 0 || known.Any(k => !k.Any(c => c is >= '가' and <= '힣'))) return "";
        var person = sex == PersonSex.Male ? "남성" : "여성";
        var front = (age is null ? "" : age.Ko + "의 ") + (ethnicity is null ? "" : ethnicity.Ko + " ");
        if (role.Ko.Length == 0) return front + person;
        if (head.Contains(',')) return $"{front}{person}, {role.Ko}";
        bool addsSex = head.Contains(" female ", StringComparison.Ordinal) || head.Contains(" male ", StringComparison.Ordinal);
        return front + (addsSex && !role.Ko.Any(c => c is '여' or '녀' or '남') ? person + " " : "") + role.Ko;
    }

    /// <summary>번역에 쓸 말들("very long silver hair = 아주 긴 은색 머리"). 머리 길이와 색은 영어처럼 하나로 합친다 — 따로 주면 "긴 머리로 은색 머리로"가 된다.</summary>
    /// <param name="traits">한국어는 무엇의 것인지 붙은 말("은색 머리").</param>
    public static IReadOnlyList<string> Notes(IReadOnlyList<(TraitKind Kind, string En, string Ko)> traits)
    {
        var known = traits.Where(t => t.Ko != t.En).ToList();
        var length = known.Where(t => t.Kind == TraitKind.HairLength && t.En.EndsWith(" hair", StringComparison.Ordinal) && t.Ko.EndsWith(" 머리", StringComparison.Ordinal)).ToList();
        var color = known.Where(t => t.Kind == TraitKind.HairColor).ToList();
        if (length.Count == 1 && color.Count == 1)
        {
            known.Remove(length[0]);
            known[known.IndexOf(color[0])] = (TraitKind.HairColor, length[0].En[..^"hair".Length] + color[0].En, length[0].Ko[..^"머리".Length] + color[0].Ko);
        }
        return known.Select(t => $"{t.En} = {Note(t.Kind, t.Ko)}").ToList();
    }

    /// <summary>특징의 한국어. "오만한"처럼 꾸미는 말로 끝나면 무엇이 그런지 붙인다 — 그대로 주면 모델이 낱말만 늘어놓는다.</summary>
    public static string Note(TraitKind kind, string ko)
    {
        var noun = kind switch { TraitKind.Look => "인상", TraitKind.Body => "체형", TraitKind.EyeShape => "눈", _ => "" };
        return noun.Length > 0 && ko.Length > 0 && ko[^1] is >= '가' and <= '힣' && (ko[^1] - '가') % 28 == 4 && !ko.EndsWith('눈') ? $"{ko} {noun}" : ko;
    }
}
