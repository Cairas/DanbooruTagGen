using System.Windows;
using DanbooruTagGen.App.ViewModels;
using DanbooruTagGen.App.Views.Workbench;

namespace DanbooruTagGen.App.Views;

public partial class PoolLibraryWindow : Window
{
    public PoolLibraryWindow()
    {
        InitializeComponent();
        Strength.Attach(CandidateList, (picked, change, value) => KeepPicked(vm => vm.ChangeStrength(picked, change, value, this)));
    }

    private async void OnBuildCharacters(object sender, RoutedEventArgs e)
    {
        if (DataContext is PoolLibraryViewModel vm) await vm.BuildCharactersAsync(this);
    }

    private void OnUndoStrength(object sender, RoutedEventArgs e) => KeepPicked(vm => vm.UndoStrength());

    private void OnRemoveCandidates(object sender, RoutedEventArgs e) =>
        (DataContext as PoolLibraryViewModel)?.RemoveCandidates(StrengthBar.PickedIndices(CandidateList), this);

    /// <summary>세기를 바꾸면 목록을 다시 채워 고른 것이 풀린다. 순서는 그대로라 같은 번호를 다시 고른다.</summary>
    private void KeepPicked(Action<PoolLibraryViewModel> change)
    {
        if (DataContext is not PoolLibraryViewModel vm) return;
        var picked = StrengthBar.PickedIndices(CandidateList);
        change(vm);
        StrengthBar.Pick(CandidateList, picked);
    }
}
