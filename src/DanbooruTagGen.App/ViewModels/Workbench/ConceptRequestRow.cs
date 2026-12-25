using CommunityToolkit.Mvvm.ComponentModel;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>[모두에 요청…]의 한 줄: 컨셉의 문장 하나(<see cref="Sentence"/>)와 그 고치기 줄. <see cref="Use"/>: 보낼 · 넣을 줄(처음에는 모두).</summary>
public sealed partial class ConceptRequestRow(ConceptSentence sentence, FixRowViewModel fix) : ObservableObject
{
    public ConceptSentence Sentence { get; } = sentence;
    public FixRowViewModel Fix { get; } = fix;
    public string Where => Sentence.Where;

    [ObservableProperty] private bool _use = true;

    /// <summary>창을 열 때의 본문과 지금 판이 다르다(넣을 것).</summary>
    public bool Changed => !string.Equals(SentenceGuard.Clean(Fix.Current.En), SentenceGuard.Clean(_first), StringComparison.Ordinal);

    private readonly string _first = fix.Current.En;
}
