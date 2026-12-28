using System.Reflection;
using System.Runtime.CompilerServices;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>넣을 문장 다듬기 — 분석이 넣는 문장과 고치기 도구가 넣는 문장이 같은 거름을 지난다.
/// 가중치 문법을 깨는 글자를 빼고(<see cref="SentenceGuard.Clean"/>), 금지어를 고치고(<see cref="SentenceGuard.Repair"/>), 여자의 생김새를 덜어 낸다.
/// 캐릭터 몫(<see cref="CharacterOwned"/> — 옷 · 가슴 크기)이 있으면 그것도 덜어 낸다.</summary>
public static class LineFinish
{
    /// <summary>못 고치는 금지어가 있으면 null.</summary>
    public static string? En(string en, CharacterOwned owned = default) =>
        Guard(en, owned).En is { } s ? Strip(s, owned).En : null;

    /// <summary>영어와 뜻을 함께 다듬는다. 영어에서 캐릭터 몫을 지웠으면 뜻은 빈 글 — 지운 옷 · 크기가 든 뜻을 보이지 않고 다시 받는다(뜻 단계 · [뜻 받기]).
    /// 못 고치는 금지어면 (null, "").</summary>
    public static (string? En, string Ko) Line(string en, string ko, CharacterOwned owned)
    {
        var (s, tookClothes) = Guard(en, owned);
        if (s is null) return (null, "");
        var (stripped, took) = Strip(s, owned);
        return (stripped, took || tookClothes ? "" : Ko(ko));
    }

    /// <summary>금지어 거르기. 못 고치는 낱말이 덜어 낼 옷 이름 안에만 있으면("A woman in a school uniform sits") 옷을 먼저 덜고 본다 —
    /// 그 낱말은 어차피 빠지는데 줄째 버리고 다시 묻던 것(2026-12-28 T). 옷을 남기는 컨셉이거나 옷이 남으면(벗은 정도) 전처럼 null.
    /// <c>TookClothes</c>: 그렇게 옷을 덜었는가(뜻은 비운다).</summary>
    private static (string? En, bool TookClothes) Guard(string en, CharacterOwned owned)
    {
        var clean = SentenceGuard.Clean(en);
        if (SentenceGuard.Repair(clean) is { } s) return (s, false);
        return owned.Clothing && SentenceGuard.Repair(ClothingWords.Strip(clean, owned.Keep)) is { } dressed ? (dressed, true) : (null, false);
    }

    /// <summary>받은 줄에 못 쓰는 낱말이 있는가(다시 물을까) — 덜어 낼 옷 이름 안의 낱말은 치지 않는다(<see cref="Guard"/>).
    /// 옷을 덜었으면 뜻은 비우므로 뜻의 낱말도 치지 않는다. 고칠 수 있는 낱말(girl)도 친다 — 그대로 받아 고치기보다 한 번 더 묻는 쪽이다(전과 같다).</summary>
    public static bool HasBanned(string en, string ko, CharacterOwned owned)
    {
        var kept = owned.Clothing ? ClothingWords.Strip(en, owned.Keep) : en;
        return SentenceGuard.FindBanned(kept).Count > 0 || kept == en && SentenceGuard.FindBanned(ko).Count > 0;
    }

    private static (string En, bool TookOwned) Strip(string s, CharacterOwned owned)
    {
        var looks = LookWords.Strip(s);
        var sized = owned.BreastSize ? LookWords.Strip(s, breastSize: true) : looks;
        var dressed = owned.Clothing ? ClothingWords.Strip(sized, owned.Keep) : sized;
        return (dressed, dressed != looks);
    }

    /// <summary>못 고치면 빈 글.</summary>
    public static string Ko(string ko) => SentenceGuard.Repair(SentenceGuard.Clean(ko)) is { } s ? LookWords.StripKo(s) : "";

    /// <summary>Core의 생성 정규식(GeneratedRegex)을 모두 미리 컴파일한다 — 앱을 켤 때 뒤에서 <see cref="Warm"/> 앞에 부른다(2026-12-28 AD).
    /// 생김새 · 옷 거르기의 정규식은 메서드 하나가 1MB에 가깝다. 반복이 든 메서드를 빠른 JIT로 돌리면 쓰는 도중 그 자리에서 다시 컴파일(OSR)하며
    /// 부른 스레드(화면 스레드)가 0.2초쯤 멈췄다 — 앱은 반복이 든 메서드를 처음부터 최적화해 컴파일하고(TieredCompilationQuickJitForLoops=false),
    /// 그 컴파일을 여기서 한 번에 한다(앱 설정으로 약 2.3초, 예문이 지나지 않는 정규식까지). 그 뒤 처음 거르는 줄도 6ms 안쪽이었다(전에는 50ms 넘는 줄이 있었다).
    /// 컴파일하지 못한 메서드는 건너뛴다 — 처음 쓸 때 컴파일될 뿐이다.</summary>
    public static (int Compiled, IReadOnlyList<string> Types) CompileRegexes()
    {
        int compiled = 0;
        var types = new List<string>();
        foreach (var type in typeof(LineFinish).Assembly.GetTypes())
        {
            if (type.Namespace != "System.Text.RegularExpressions.Generated") continue;
            types.Add(type.FullName ?? type.Name);
            foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (method.IsAbstract || method.ContainsGenericParameters) continue;
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle); compiled++; }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or TypeLoadException) { }
            }
        }
        return (compiled, types);
    }

    /// <summary>글 거르기를 미리 한 번 돌린다. 정규식은 <see cref="CompileRegexes"/>가 미리 컴파일한다 — 이것은 그 밖의 거르는 코드를 한 번 지나게 한다(약 50ms).
    /// 화면 스레드에서 처음 부르면 그만큼 멈춘다(JoyCaption만 [다시 받기] 등). 앱을 켤 때 뒤에서 부른다. 캐릭터 몫까지 다듬은 예문을 돌려준다(점검용).</summary>
    public static (string? En, string Ko) Warm()
    {
        const string sample = "She has long blonde hair, and her large breasts bounce as she kneels on the bed in a red dress without her shoes " +
                              "while the man in a suit seems to watch through an x-ray.";
        var owned = new CharacterOwned(Clothing: true, BreastSize: true);
        En(sample);
        Ko("긴 금발의 여자가 무릎을 꿇는다");
        LineIssues.Of(sample);
        LineIssues.Of(sample, owned);
        return Line(sample, "긴 금발의 여자가 무릎을 꿇는다", owned);
    }
}
