using System.ComponentModel;
using System.Windows;
using DanbooruTagGen.App.ViewModels.Characters;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Views.Characters;

/// <summary>캐릭터 만들기 창. 화면만 — 하는 일은 <see cref="CharacterBuilderViewModel"/>에 있다.</summary>
public partial class CharacterBuilderWindow : Window
{
    /// <summary>칩의 Tag가 이것이면 갈리는 특징(Tag는 object라 글자 "True"와는 같지 않다).</summary>
    public static readonly object Unsure = true;

    private readonly CharacterBuilderViewModel _vm;

    public CharacterBuilderWindow(CharacterBuilderViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        Credit.Text = CharacterDataInstaller.Attribution;
        Normal.IsChecked = !vm.IsLonger;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_vm.HasUnsaved && ChoiceDialog.Ask(this, "캐릭터 만들기", "저장하거나 복사하지 않은 문장이 있습니다. 닫으면 사라집니다.", 1, "닫기", "돌아가기") == 1) e.Cancel = true;
        base.OnClosing(e);
        if (!e.Cancel && _vm.StopCommand.CanExecute(null)) _vm.StopCommand.Execute(null);   // 받던 것을 멈춘다
    }
}
