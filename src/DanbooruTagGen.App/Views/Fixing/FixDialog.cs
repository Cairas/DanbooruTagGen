using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Fixing;

namespace DanbooruTagGen.App.Views.Fixing;

/// <summary>문장 하나를 고치는 작은 창(카드 문장 · 결과 줄 · 읽은 장면). [넣기]면 지금 판, 닫거나 [취소]면 null. 어느 쪽이든 하던 요청은 멈춘다.
/// Ctrl+Enter = 넣기.</summary>
public sealed class FixDialog : Window
{
    private readonly FixRowViewModel _row;

    /// <summary>"다시 받을 모델" 칸의 이름(확인 창과 같은 말).</summary>
    internal const string RetryModelText = "다시 받을 모델";

    private const string RetryModelTip =
        "[다시 받기]가 쓸 모델입니다. 글 모델은 읽은 내용으로(문장 쓸 때 그림도 보고 받았으면 그 그림도 함께), JoyCaption은 원본 그림을 다시 봅니다. 고른 값은 기억합니다.";

    internal FixDialog(string title, FixRowViewModel row, string okText, FixSession? session, string? note, bool startRetry = false, string? startRefine = null,
        RetryChoice? retry = null)
    {
        _row = row;
        Title = title;
        Width = 760;
        SizeToContent = SizeToContent.Height;
        MinWidth = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var panel = new StackPanel { Margin = new Thickness(12) };
        if (!string.IsNullOrWhiteSpace(note))
            panel.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 8) });
        if (retry is { Options.Count: > 1 }) panel.Children.Add(RetryPicker(retry, row));
        panel.Children.Add(new FixRowView { DataContext = row });
        if (session is not null)
        {
            var model = new TextBlock { Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
            model.SetBinding(TextBlock.TextProperty, new Binding(nameof(FixSession.StatusText)) { Source = session });
            panel.Children.Add(model);
        }
        var ok = new Button { Content = okText, Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0, 0, 6, 0), ToolTip = "지금 보이는 문장을 넣습니다(Ctrl+Enter). 받는 중이면 멈춥니다." };
        var cancel = new Button { Content = "취소", IsCancel = true, Padding = new Thickness(14, 2, 14, 2) };
        ok.Click += (_, _) => Accept();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            Accept();
        };
        Closing += (_, _) => _row.Stop();
        if (startRetry)
            Loaded += (_, _) => { if (_row.RetryCommand.CanExecute(null)) _row.RetryCommand.Execute(null); };
        // 정해 둔 지시로 열자마자 고친다(카드 문장에서 자세 빼기) — 지시 칸은 비워 둬 사람이 덧붙여 다시 고칠 수 있다
        if (!string.IsNullOrWhiteSpace(startRefine))
            Loaded += (_, _) => { if (!_row.IsBusy && _row.CanRefine) _ = _row.RefineWithAsync(startRefine); };
    }

    /// <summary>"다시 받을 모델" 칸: 고르면 맡은 쪽에 알리고 줄의 [다시 받기]를 다시 맞춘다.</summary>
    private static StackPanel RetryPicker(RetryChoice retry, FixRowViewModel row)
    {
        var pick = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        pick.Children.Add(new TextBlock { Text = RetryModelText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = RetryModelTip });
        var picker = new ComboBox { MinWidth = 210, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = RetryModelTip };
        foreach (var option in retry.Options) picker.Items.Add(option);
        picker.SelectedItem = retry.Options.FirstOrDefault(o => o.Model == retry.First) ?? retry.Options[0];
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is not RetryOption option) return;
            retry.Changed(option.Model);
            row.Refresh();
        };
        pick.Children.Add(picker);
        return pick;
    }

    /// <summary>[넣기]로 닫았으면 그때의 판.</summary>
    internal FixVersion? Result { get; private set; }

    /// <summary>[넣기]: 하던 요청을 멈추고 보이는 문장을 넣는다. 빈 문장이면 넣지 않는다.</summary>
    internal void Accept()
    {
        _row.Stop();
        if (_row.Current.En.Trim().Length == 0)
        {
            _row.Message = "빈 문장은 넣지 않습니다.";
            return;
        }
        Result = _row.Current with { En = _row.Current.En.Trim() };
        Close();
    }

    /// <param name="session">있으면 모델 상태를 한 줄로 보인다.</param>
    /// <param name="note">맨 위 안내(이 문장이 어디에 들어가는지 등).</param>
    /// <param name="startRetry">열자마자 [다시 받기]를 누른다(문장 다시 만들기).</param>
    /// <param name="startRefine">열자마자 이 지시로 말로 고친다(지시 칸과 최근 말에는 남기지 않는다).</param>
    public static FixVersion? Ask(Window? owner, string title, FixRowViewModel row, string okText = "넣기", FixSession? session = null, string? note = null,
        bool startRetry = false, string? startRefine = null, RetryChoice? retry = null)
    {
        var dialog = new FixDialog(title, row, okText, session, note, startRetry, startRefine, retry) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog.Result;
    }
}
