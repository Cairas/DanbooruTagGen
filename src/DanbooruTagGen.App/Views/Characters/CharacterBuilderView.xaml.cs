using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DanbooruTagGen.App.ViewModels.Characters;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Views.Characters;

/// <summary>캐릭터 만들기 탭. 화면만 — 하는 일은 <see cref="CharacterBuilderViewModel"/>에 있다.</summary>
public partial class CharacterBuilderView : UserControl
{
    /// <summary>칩의 Tag가 이것이면 갈리는 특징(Tag는 object라 글자 "True"와는 같지 않다).</summary>
    public static readonly object Unsure = true;

    public CharacterBuilderView()
    {
        InitializeComponent();
        Credit.Text = CharacterDataInstaller.Attribution;
    }

    /// <summary>▾를 눌러 연 자주 쓰는 말 목록(화면 점검용). 닫혀 있으면 null.</summary>
    internal Popup? Instructions { get; private set; }

    /// <summary>줄의 ▾: 고른 말을 그 줄의 지시 칸에 넣는다.</summary>
    private void OnInstructions(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: PersonRow row } button || DataContext is not CharacterBuilderViewModel vm) return;
        var popup = FixInstructionsMenu.Open(button, vm.Instructions, () => row.Instruction, text => row.Instruction = text);
        popup.Closed += (_, _) => Instructions = null;
        Instructions = popup;
    }

    /// <summary>지시 칸의 Enter = [고치기].</summary>
    private void OnInstructionKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || sender is not FrameworkElement { DataContext: PersonRow row } || DataContext is not CharacterBuilderViewModel vm) return;
        e.Handled = true;
        if (vm.RefinePersonCommand.CanExecute(row)) vm.RefinePersonCommand.Execute(row);
    }
}
