using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Characters;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.App.ViewModels.Characters;

/// <summary>저장한 결과. <paramref name="TakeBack"/>은 방금 한 것을 되돌리고 상태 글을 돌려준다(없으면 null).
/// <paramref name="Kept"/>: 줄들이 어딘가에 남았다(닫을 때 묻지 않아도 된다).</summary>
public sealed record CharacterSaved(string Status, Func<string>? TakeBack, bool Kept = true);

/// <summary>캐릭터 만들기 탭이 바깥에 맡기는 일(자료 · 모델 · 풀 · 대화 상자). 화면 시험에서는 가짜로 바꾼다.</summary>
public interface ICharacterHost
{
    /// <summary>받아 둔 자료. 없으면 받을지 묻고, 받지 않으면 null.</summary>
    Task<CharacterData?> DataAsync();

    /// <summary>언어 모델이 준비됐나. 없으면 받을지 묻는다.</summary>
    bool EnsureModel();

    Task<WriterCall<IReadOnlyList<string?>>> ToEnglishAsync(IReadOnlyList<string> texts, CancellationToken ct);

    /// <param name="got">다 쓴 묶음이 나올 때마다(첫 사람의 차례, 문장들). 부르는 스레드는 정해져 있지 않다.</param>
    Task<WriterCall<IReadOnlyList<PersonText>>> WriteAsync(IReadOnlyList<PersonSpec> people, bool longer, Action<int, IReadOnlyList<PersonText>> got, CancellationToken ct);

    /// <summary>쓴 문장의 한국어 뜻. 못 옮긴 것은 빈 글.</summary>
    Task<WriterCall<IReadOnlyList<string>>> ToKoreanAsync(IReadOnlyList<PersonToKorean> sentences, Action<int, IReadOnlyList<string>> got, CancellationToken ct);

    /// <summary>고치기 도구의 말로 고치기: 쓴 문장 하나를 지시대로(<paramref name="person"/>은 그 문장을 쓴 특징). 모델이 인물 규칙을 지키지 못하면 Value가 null이고 Error에 까닭.</summary>
    Task<WriterCall<PersonText>> RefineAsync(PersonSpec person, string en, string instruction, CancellationToken ct);

    /// <summary>자주 쓰는 말(앱에 하나, 고치기 도구와 같은 목록).</summary>
    FixInstructionsStore Instructions { get; }

    /// <summary>지난번에 켜고 끈 값. 없거나 읽지 못하면 처음 상태.</summary>
    MixChoices LoadChoices();
    void SaveChoices(MixChoices choices);

    /// <summary>태그의 한국어 설명(도움말). 없으면 빈 글.</summary>
    string KoreanOf(string tag);

    Pool? PickPool(string title, string okText);

    /// <summary>이름을 묻는다. 취소하면 null.</summary>
    CharacterSaved? SaveNewPool(IReadOnlyList<string> lines, string suggestedName);

    /// <summary>프로그램이 준 풀이면 복사할지 묻는다. 취소하면 null.</summary>
    CharacterSaved? AddTo(Pool pool, IReadOnlyList<string> lines);
    CharacterSaved? Replace(Pool pool, IReadOnlyList<(string Old, string New)> lines);

    /// <summary>작업대에 열린 컨셉의 변주 축에 넣는다(되돌리기는 작업대의 Ctrl+Z). 취소하면 null.</summary>
    /// <param name="preferred">먼저 권할 축 이름.</param>
    CharacterSaved? AddToWorkbench(IReadOnlyList<string> lines, string? preferred, string newAxisLabel);

    /// <summary>하던 요청이 끝났다 — 모델은 조금 더 켜 두었다가 내린다.</summary>
    void Rest();

    void Copy(string text);

    /// <summary>고른 버튼 번호. 닫으면 <paramref name="cancelIndex"/>.</summary>
    int Ask(string title, string message, int cancelIndex, params string[] buttons);
}
