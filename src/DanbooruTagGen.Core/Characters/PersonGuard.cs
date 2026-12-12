using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Characters;

/// <summary>캐릭터 만들기의 낱말 규칙. 문장 만들기의 <see cref="SentenceGuard"/>에 더해 어려 보인다는 말과 모든 나이 숫자를 막는다 —
/// 사용자가 적은 글(주제 · 공통 말 · 줄에 적은 특징)과 모델이 쓴 문장 모두에 건다.</summary>
public static partial class PersonGuard
{
    [GeneratedRegex(@"\b(?:child(?:like|ish|hood)?|toddlers?|infants?|bab(?:y|ies)(?:[- ]faced?)?|pre-?teens?|tweens?|adolescen(?:t|ts|ce)|juveniles?|under-?aged?|youth(?:ful|s)?|young(?:-looking)?|little (?:girl|boy|lady|one|sister|brother)s?|loli(?:con)?|shota(?:con)?|aged down|(?:elementary|primary|middle|junior high|high)[- ]school(?:er|ers)?|kindergart\w*|(?:teen|twen|thir|for|fif)\w*[- ]year[- ]old|\d+\s*(?:-|\s)?(?:years?|yrs?|y/?o)\b\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex English();

    [GeneratedRegex(@"꼬마|꼬맹이|아이(?!라인|섀도|셰도|보리|돌|스|언|리스|템|콘|누|슬란드)|아기|애기|로리(?!타풍)|쇼타|초등|중학생|고등학생|고딩|중딩|여고|여중|남고생|여학생|남학생|유아|유치원|십대|10대|동안(?:의|인|이|$|\s)|앳된|어려 ?보|\d+\s*(?:살|세)(?![가-힣])")]
    private static partial Regex Korean();

    /// <summary>쓸 수 있게 고친 글. 고칠 수 없으면 null이고 <paramref name="word"/>에 걸린 낱말.</summary>
    public static string? Repair(string text, out string? word)
    {
        word = null;
        if (English().Match(text) is { Success: true } en) word = en.Value;
        else if (Korean().Match(text) is { Success: true } ko) word = ko.Value.Trim();
        if (word is not null) return null;
        var repaired = SentenceGuard.Repair(text);
        if (repaired is null) word = SentenceGuard.FindBanned(text).FirstOrDefault(w => SentenceGuard.Repair(w) is null);
        return repaired;
    }
}
