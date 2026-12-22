using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DanbooruTagGen.App.ViewModels.Fixing;

namespace DanbooruTagGen.App.Views.Fixing;

/// <summary>고치기 줄 하나의 화면(<see cref="FixRowViewModel"/>이 DataContext): 한국어 뜻(+[뜻 받기]), 영어 칸,
/// [다시 받기] · 지시 칸과 ▾(저장한 말 ☆/✕ · 최근 10) · [고치기] · ↶ · 그 자리만의 버튼, 알림 한 줄. 목록에 수백 개가 들어가도 되게 가볍게 만든다.</summary>
public sealed class FixRowView : UserControl
{
    public const string InstructionExample = FixRowViewModel.DefaultInstructionHint;

    private static readonly IValueConverter BoolToVis = new BooleanToVisibilityConverter();
    private static readonly IValueConverter EmptyToVis = new Converter(v => string.IsNullOrEmpty(v as string) ? Visibility.Visible : Visibility.Collapsed);
    private static readonly IValueConverter NonEmptyToVis = new Converter(v => string.IsNullOrWhiteSpace(v as string) ? Visibility.Collapsed : Visibility.Visible);
    private static readonly Brush HintBrush = Frozen(Color.FromRgb(0xA0, 0xA0, 0xA0));
    private static readonly Brush MessageBrush = Frozen(Color.FromRgb(0x8A, 0x5A, 0x00));

    private readonly Button _drop;

    public FixRowView()
    {
        var ko = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };
        ko.SetBinding(TextBlock.TextProperty, nameof(FixRowViewModel.Ko));
        var meaning = Small("뜻 받기", "지금 문장의 한국어 뜻을 받습니다.");
        meaning.SetBinding(ButtonBase.CommandProperty, nameof(FixRowViewModel.KoreanCommand));
        meaning.SetBinding(VisibilityProperty, new Binding(nameof(FixRowViewModel.KoStale)) { Converter = BoolToVis });
        var koLine = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        DockPanel.SetDock(meaning, Dock.Right);
        koLine.Children.Add(meaning);
        koLine.Children.Add(ko);
        koLine.SetBinding(VisibilityProperty, new Binding(nameof(FixRowViewModel.ShowKo)) { Converter = BoolToVis });

        var en = new TextBox { TextWrapping = TextWrapping.Wrap, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Top, ToolTip = "손으로 바로 고칠 수 있습니다." };
        en.SetBinding(TextBox.TextProperty, new Binding(nameof(FixRowViewModel.En)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        en.SetBinding(TextBoxBase.IsReadOnlyProperty, nameof(FixRowViewModel.IsBusy));   // 받는 중에 친 글자가 답에 덮이지 않게

        var retry = Small("", "");
        retry.SetBinding(ContentProperty, nameof(FixRowViewModel.RetryText));
        retry.SetBinding(ToolTipProperty, nameof(FixRowViewModel.RetryTip));
        retry.SetBinding(ButtonBase.CommandProperty, nameof(FixRowViewModel.RetryCommand));
        retry.SetBinding(VisibilityProperty, new Binding(nameof(FixRowViewModel.CanRetry)) { Converter = BoolToVis });

        var instruction = new TextBox { MinWidth = 160, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "어떻게 고칠지 말로(한국어로) 쓰고 Enter 또는 [고치기]." };
        instruction.SetBinding(TextBox.TextProperty, new Binding(nameof(FixRowViewModel.Instruction)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        instruction.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || DataContext is not FixRowViewModel row) return;
            e.Handled = true;
            if (row.RefineCommand.CanExecute(null)) row.RefineCommand.Execute(null);
        };
        var example = new TextBlock { Foreground = HintBrush, IsHitTestVisible = false, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        example.SetBinding(TextBlock.TextProperty, nameof(FixRowViewModel.InstructionHint));
        example.SetBinding(VisibilityProperty, new Binding(nameof(FixRowViewModel.Instruction)) { Converter = EmptyToVis });
        var box = new Grid();
        box.Children.Add(instruction);
        box.Children.Add(example);

        _drop = Small("▾", "자주 쓰는 말: 저장한 말(☆)과 최근에 쓴 말");
        _drop.Click += (_, _) => OpenInstructions();
        _drop.SetBinding(VisibilityProperty, new Binding(nameof(FixRowViewModel.RemembersInstructions)) { Converter = BoolToVis });
        var refine = Small("", "지시대로 고칩니다(앞 문장은 ↶로).");
        refine.SetBinding(ContentProperty, nameof(FixRowViewModel.RefineText));
        refine.SetBinding(ButtonBase.CommandProperty, nameof(FixRowViewModel.RefineCommand));
        var refineArea = new DockPanel { Margin = new Thickness(0, 0, 4, 0) };
        DockPanel.SetDock(refine, Dock.Right);
        DockPanel.SetDock(_drop, Dock.Right);
        refineArea.Children.Add(refine);
        refineArea.Children.Add(_drop);
        refineArea.Children.Add(box);
        refineArea.SetBinding(VisibilityProperty, new Binding(nameof(FixRowViewModel.CanRefine)) { Converter = BoolToVis });

        var undo = Small("↶", "한 판 되돌리기");
        undo.SetBinding(ButtonBase.CommandProperty, nameof(FixRowViewModel.UndoCommand));
        var extra = Small("", "");
        extra.SetBinding(ContentProperty, nameof(FixRowViewModel.ExtraText));
        extra.SetBinding(ButtonBase.CommandProperty, nameof(FixRowViewModel.ExtraCommand));
        extra.SetBinding(VisibilityProperty, new Binding(nameof(FixRowViewModel.HasExtra)) { Converter = BoolToVis });
        extra.ToolTip = null;

        var bar = new DockPanel { Margin = new Thickness(0, 4, 0, 0), LastChildFill = true };
        DockPanel.SetDock(retry, Dock.Left);
        DockPanel.SetDock(extra, Dock.Right);
        DockPanel.SetDock(undo, Dock.Right);
        bar.Children.Add(retry);
        bar.Children.Add(extra);
        bar.Children.Add(undo);
        bar.Children.Add(refineArea);

        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = MessageBrush, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        message.SetBinding(TextBlock.TextProperty, nameof(FixRowViewModel.Message));
        message.SetBinding(VisibilityProperty, new Binding(nameof(FixRowViewModel.Message)) { Converter = NonEmptyToVis });

        var root = new StackPanel();
        root.Children.Add(koLine);
        root.Children.Add(en);
        root.Children.Add(bar);
        root.Children.Add(message);
        Content = root;
    }

    /// <summary>▾를 눌러 연 자주 쓰는 말 목록(화면 점검용). 닫혀 있으면 null.</summary>
    internal Popup? Instructions { get; private set; }

    /// <summary>자주 쓰는 말 목록을 연다(<see cref="FixInstructionsMenu"/>). 누르면 지시 칸에 넣는다.</summary>
    internal void OpenInstructions()
    {
        if (DataContext is not FixRowViewModel row) return;
        var popup = FixInstructionsMenu.Open(_drop, row.Instructions, () => row.Instruction, text => row.Instruction = text);
        popup.Closed += (_, _) => Instructions = null;
        Instructions = popup;
    }

    private static Button Small(string text, string tip) =>
        new() { Content = text, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 4, 0), MinWidth = 28, ToolTip = tip.Length > 0 ? tip : null, VerticalAlignment = VerticalAlignment.Center };

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private sealed class Converter(Func<object?, object> convert) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => convert(value);
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
