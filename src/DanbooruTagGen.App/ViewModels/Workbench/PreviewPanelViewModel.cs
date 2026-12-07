using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>미리보기 한 줄과 그 토큰 수.</summary>
public sealed record PreviewLineViewModel(string Text, int Tokens, bool Over)
{
    public string TokenText => $"{Tokens} 토큰";
}

/// <summary>배경 풀 추천 하나(참고 이미지가 1장일 때). 누르면 "배경" 축을 만들어 붙인다.</summary>
public sealed partial class BackgroundSuggestionViewModel(WorkbenchViewModel owner, PoolSuggestion suggestion)
{
    public string Text => $"{suggestion.Pool.Name} · 겹침 {suggestion.Overlap}";
    public string Tooltip => $"후보 {suggestion.Pool.Candidates.Count}개: {string.Join(", ", suggestion.Pool.Candidates.Take(8))} …\n눌러서 '배경' 축으로 붙이기";

    [RelayCommand]
    private void Attach() => owner.AddAxisWithPool("배경", suggestion.Pool.Id);
}

/// <summary>⑧ 오른쪽 아래: 지금 레시피로 뽑은 샘플 몇 줄과 조합 수 · 모순 · 토큰 · 검증.</summary>
public sealed partial class PreviewPanelViewModel : ObservableObject
{
    private readonly WorkbenchViewModel _owner;

    public PreviewPanelViewModel(WorkbenchViewModel owner) => _owner = owner;

    [ObservableProperty] private IReadOnlyList<PreviewLineViewModel> _lines = Array.Empty<PreviewLineViewModel>();
    [ObservableProperty] private string _errorText = "";
    [ObservableProperty] private string _combinationText = "";
    [ObservableProperty] private string _conflictText = "";
    [ObservableProperty] private string _tokenText = "";
    [ObservableProperty] private string _validationText = "";
    [ObservableProperty] private string _validationDetail = "";
    [ObservableProperty] private bool _isStale = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackgroundSuggestions))]
    private IReadOnlyList<BackgroundSuggestionViewModel> _backgroundSuggestions = Array.Empty<BackgroundSuggestionViewModel>();

    public bool HasBackgroundSuggestions => BackgroundSuggestions.Count > 0;

    /// <summary>[다시 뽑기]: 같은 레시피로 새 시드.</summary>
    [RelayCommand]
    private void Reroll() => _owner.RefreshPreview();

    /// <summary>[다양성 점검]: 천 줄을 뽑아 장면 비율 · 문장 조합 · 비슷한 문장을 재는 보고서 창.</summary>
    [RelayCommand]
    private void CheckVariety() => _owner.OpenVarietyCheck();
}
