using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Characters;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.App.ViewModels.Characters;

/// <summary>저장한 결과. <paramref name="TakeBack"/>은 방금 한 것을 되돌리고 상태 글을 돌려준다(한 것이 없으면 null).</summary>
public sealed record CharacterSaved(string Status, Func<string>? TakeBack);

/// <summary>캐릭터 만들기 창이 바깥에 맡기는 일(자료 · 모델 · 풀 · 대화 상자). 화면 시험에서는 가짜로 바꾼다.</summary>
public interface ICharacterHost
{
    /// <summary>받아 둔 자료. 없으면 받을지 묻고, 받지 않으면 null.</summary>
    Task<CharacterData?> DataAsync();

    /// <summary>언어 모델이 준비됐나. 없으면 받을지 묻는다.</summary>
    bool EnsureModel();

    Task<WriterCall<IReadOnlyList<string?>>> ToEnglishAsync(IReadOnlyList<string> texts, CancellationToken ct);
    Task<WriterCall<IReadOnlyList<PersonText>>> WriteAsync(IReadOnlyList<PersonSpec> people, bool longer, CancellationToken ct);

    /// <summary>태그의 한국어 설명(도움말). 없으면 빈 글.</summary>
    string KoreanOf(string tag);

    Pool? PickPool(string title, string okText);

    /// <summary>이름을 묻는다. 취소하면 null.</summary>
    CharacterSaved? SaveNewPool(IReadOnlyList<string> lines, string suggestedName);

    /// <summary>프로그램이 준 풀이면 복사할지 묻는다. 취소하면 null.</summary>
    CharacterSaved? AddTo(Pool pool, IReadOnlyList<string> lines);
    CharacterSaved? Replace(Pool pool, IReadOnlyList<(string Old, string New)> lines);

    void Copy(string text);

    /// <summary>고른 버튼 번호. 닫으면 <paramref name="cancelIndex"/>.</summary>
    int Ask(string title, string message, int cancelIndex, params string[] buttons);
}
