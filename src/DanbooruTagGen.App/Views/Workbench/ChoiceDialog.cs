using System.Windows;
using System.Windows.Controls;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>글자 버튼 여러 개 중 하나를 고르는 작은 창. MessageBox의 예/아니요로는 "덮어쓰기 / 다른 이름으로 저장"처럼
/// 뜻이 다른 선택지를 분명히 보일 수 없어서 따로 둔다. 닫으면(Esc 포함) -1.</summary>
public sealed class ChoiceDialog : Window
{
    private int _choice = -1;

    private ChoiceDialog(string title, string message, IReadOnlyList<string> buttons, int cancelIndex)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        for (int i = 0; i < buttons.Count; i++)
        {
            int index = i;
            var b = new Button
            {
                Content = buttons[i],
                Padding = new Thickness(12, 3, 12, 3),
                Margin = new Thickness(6, 0, 0, 0),
                IsDefault = i == 0,
                IsCancel = i == cancelIndex,
            };
            b.Click += (_, _) => { _choice = index; Close(); };
            row.Children.Add(b);
        }
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(row);
        Content = panel;
    }

    /// <summary>고른 버튼의 순번. <paramref name="cancelIndex"/> 버튼과 창 닫기는 같은 뜻으로 본다.</summary>
    public static int Ask(Window? owner, string title, string message, int cancelIndex, params string[] buttons)
    {
        var dialog = new ChoiceDialog(title, message, buttons, cancelIndex) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog._choice < 0 ? cancelIndex : dialog._choice;
    }
}
