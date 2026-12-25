using CommunityToolkit.Mvvm.ComponentModel;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>[모두에 요청…]의 한 줄: 컨셉의 문장 하나(<see cref="Sentence"/>)와 그 고치기 줄. <see cref="Use"/>: 보낼 · 넣을 줄(처음에는 모두).</summary>
public sealed partial class ConceptRequestRow : ObservableObject
{
    public ConceptRequestRow(ConceptSentence sentence, FixRowViewModel fix)
    {
        (Sentence, Fix, _first) = (sentence, fix, fix.Current.En);
        fix.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FixRowViewModel.En)) return;
            OnPropertyChanged(nameof(Note));
            OnPropertyChanged(nameof(HasNote));
        };
    }

    public ConceptSentence Sentence { get; }
    public FixRowViewModel Fix { get; }
    public string Where => Sentence.Where;

    /// <summary>지금 문장의 살펴볼 말(생김새 · 애매한 말 · 없는 것 · 몸속 보기 — 후보 줄과 같은 표시). 없으면 빈 문자열.</summary>
    public string Note => WriterReport.Note(false, Fix.En);

    public bool HasNote => Note.Length > 0;

    [ObservableProperty] private bool _use = true;

    /// <summary>창을 열 때의 본문과 지금 판이 다르다(넣을 것).</summary>
    public bool Changed => !string.Equals(SentenceGuard.Clean(Fix.Current.En), SentenceGuard.Clean(_first), StringComparison.Ordinal);

    private readonly string _first;
}
