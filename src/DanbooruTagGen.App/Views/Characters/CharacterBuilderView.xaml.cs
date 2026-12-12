using System.Windows.Controls;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Views.Characters;

/// <summary>캐릭터 만들기 탭. 화면만 — 하는 일은 <see cref="ViewModels.Characters.CharacterBuilderViewModel"/>에 있다.</summary>
public partial class CharacterBuilderView : UserControl
{
    /// <summary>칩의 Tag가 이것이면 갈리는 특징(Tag는 object라 글자 "True"와는 같지 않다).</summary>
    public static readonly object Unsure = true;

    public CharacterBuilderView()
    {
        InitializeComponent();
        Credit.Text = CharacterDataInstaller.Attribution;
    }
}
