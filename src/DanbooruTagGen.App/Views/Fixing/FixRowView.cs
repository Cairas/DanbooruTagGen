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
/// [다시 받기] · 지시 칸과 ▾(저장한 말 ☆/✕ · 최근 10) · [고치기] · ↶ · 그 자리만의 버튼, 알림 한 줄. 목록에 수백 개가 들어가도 되게 가볍게 만든다.
/// 둘 다 받기면 영어 칸 아래에 모델마다 고를 문장을 나란히([이걸로] · [닫기]).</summary>
public sealed class FixRowView : UserControl
{
    public const string InstructionExample = FixRowViewModel.DefaultInstructionHint;

    private static readonly IValueConverter BoolToVis = new BooleanToVisibilityConverter();
    private static readonly IValueConverter EmptyToVis = new Converter(v => string.IsNullOrEmpty(v as string) ? Visibility.Visible : Visibility.Collapsed);
    private static readonly IValueConverter NonEmptyToVis = new Converter(v => string.IsNullOrWhiteSpace(v as string) ? Visibility.Collapsed : Visibility.Visible);
    private static readonly Brush HintBrush = Frozen(Color.FromRgb(0xA0, 0xA0, 0xA0));
    private static readonly Brush MessageBrush = Frozen(Color.FromRgb(0x8A, 0x5A, 0x00));
    private static readonly Brush ChoiceBack = Frozen(Color.FromRgb(0xF4, 0xF7, 0xFB));
    private static readonly Brush ChoiceLine = Frozen(Color.FromRgb(0xD5, 0xDD, 0xE8));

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

        var choices = new ItemsControl { ItemTemplate = ChoiceTemplate(), ItemsPanel = OneRow(), Focusable = false };
        choices.SetBinding(ItemsControl.ItemsSourceProperty, nameof(FixRowViewModel.Choices));
        var drop = Small("닫기", "고를 문장을 버리고 지금 문장을 둡니다.");
        drop.VerticalAlignment = VerticalAlignment.Top;
        drop.SetBinding(ButtonBase.CommandProperty, nameof(FixRowViewModel.DropChoicesCommand));
        var choiceArea = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(drop, Dock.Right);
        choiceArea.Children.Add(drop);
        choiceArea.Children.Add(choices);
        choiceArea.SetBinding(VisibilityProperty, new Binding(nameof(FixRowViewModel.HasChoices)) { Converter = BoolToVis });

        var root = new StackPanel();
        root.Children.Add(koLine);
        root.Children.Add(en);
        root.Children.Add(choiceArea);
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

    /// <summary>고를 문장 하나: 모델 이름과 [이걸로](고를 수 있을 때만), 문장, 뜻, 받지 못한 까닭.</summary>
    private static DataTemplate ChoiceTemplate()
    {
        var card = new FrameworkElementFactory(typeof(Border));
        card.SetValue(Border.BackgroundProperty, ChoiceBack);
        card.SetValue(Border.BorderBrushProperty, ChoiceLine);
        card.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        card.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        card.SetValue(Border.PaddingProperty, new Thickness(6, 4, 6, 6));
        card.SetValue(MarginProperty, new Thickness(0, 0, 6, 0));
        var body = new FrameworkElementFactory(typeof(StackPanel));

        var head = new FrameworkElementFactory(typeof(DockPanel));
        head.SetValue(MarginProperty, new Thickness(0, 0, 0, 2));
        var pick = new FrameworkElementFactory(typeof(Button));
        pick.SetValue(ContentProperty, "이걸로");
        pick.SetValue(ToolTipProperty, "이 문장을 넣을 문장으로 합니다(앞 문장은 ↶로).");
        pick.SetValue(PaddingProperty, new Thickness(8, 1, 8, 1));
        pick.SetValue(DockPanel.DockProperty, Dock.Right);
        pick.SetBinding(ButtonBase.CommandProperty, new Binding("DataContext." + nameof(FixRowViewModel.PickCommand))
            { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(FixRowView), 1) });
        pick.SetBinding(ButtonBase.CommandParameterProperty, new Binding());
        pick.SetBinding(VisibilityProperty, new Binding(nameof(FixChoice.CanPick)) { Converter = BoolToVis });
        head.AppendChild(pick);
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        label.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(FixChoice.Label)) { Mode = BindingMode.OneTime });
        head.AppendChild(label);
        body.AppendChild(head);

        body.AppendChild(ChoiceText(nameof(FixChoice.En), null));
        body.AppendChild(ChoiceText(nameof(FixChoice.Ko), Brushes.Gray));
        body.AppendChild(ChoiceText(nameof(FixChoice.Failure), MessageBrush));
        card.AppendChild(body);
        return new DataTemplate { VisualTree = card };
    }

    private static FrameworkElementFactory ChoiceText(string path, Brush? brush)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        if (brush is not null) text.SetValue(TextBlock.ForegroundProperty, brush);
        text.SetBinding(TextBlock.TextProperty, new Binding(path) { Mode = BindingMode.OneTime });
        text.SetBinding(VisibilityProperty, new Binding(path) { Mode = BindingMode.OneTime, Converter = NonEmptyToVis });
        return text;
    }

    /// <summary>고를 문장을 한 줄에 같은 너비로 나란히.</summary>
    private static ItemsPanelTemplate OneRow()
    {
        var grid = new FrameworkElementFactory(typeof(UniformGrid));
        grid.SetValue(UniformGrid.RowsProperty, 1);
        return new ItemsPanelTemplate(grid);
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
