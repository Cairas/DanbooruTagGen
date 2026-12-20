using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using DanbooruTagGen.App.ViewModels.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>작업대 화면의 붙임 동작: 칩 끌어 옮기기, 놓을 자리, 메뉴 버튼, 태그 입력칸 → 칸에 넣기.
/// 템플릿 안의 요소마다 이벤트 처리기를 달 수 없어서(리소스 사전에는 코드비하인드가 없다) 붙임 속성으로 둔다.</summary>
public static class WorkbenchBehaviors
{
    /// <summary>끌어 옮기기 데이터 형식 이름. 다른 앱에서 끌어온 것과 섞이지 않게 앱 고유 이름을 쓴다.</summary>
    public const string ChipFormat = "DanbooruTagGen.WorkbenchChip";

    private static Point? _dragStart;
    private static FrameworkElement? _dragSource;

    // ───── 스크롤 위치 기억 ─────

    /// <summary>편집마다 보드를 다시 만들어서 묶음 안 스크롤(목록 보기 · 태그 모아 보기)이 맨 위로 튀었다.
    /// 값은 기억할 칸 이름. 스크롤할 때마다 DataContext(<see cref="IScrollMemory"/>)에 적고, 새로 만들어지면 되돌린다.</summary>
    public static readonly DependencyProperty KeepsScrollProperty =
        DependencyProperty.RegisterAttached("KeepsScroll", typeof(string), typeof(WorkbenchBehaviors), new PropertyMetadata(null, OnKeepsScrollChanged));

    public static string? GetKeepsScroll(DependencyObject d) => (string?)d.GetValue(KeepsScrollProperty);
    public static void SetKeepsScroll(DependencyObject d, string? value) => d.SetValue(KeepsScrollProperty, value);

    private static void OnKeepsScrollChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer || e.NewValue is not string part || e.OldValue is not null) return;
        bool restored = false;   // 되돌리기 전의 맨 위(0) 알림이 기억을 덮어쓰지 않게
        viewer.Loaded += (_, _) =>
        {
            double offset = viewer.DataContext is IScrollMemory memory ? memory.GetScroll(part) : 0;
            if (offset <= 0) { restored = true; return; }
            // 항목이 다 놓인 뒤에 옮긴다(가상화 목록은 그 전엔 높이를 모른다).
            viewer.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                viewer.ScrollToVerticalOffset(offset);
                viewer.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => restored = true);
            });
        };
        viewer.ScrollChanged += (_, _) =>
        {
            if (restored && viewer.DataContext is IScrollMemory memory) memory.SetScroll(part, viewer.VerticalOffset);
        };
    }

    // ───── 묶음 안 스크롤이 끝에 닿으면 휠을 보드로 넘긴다 ─────

    /// <summary>묶음 안에서 따로 스크롤하는 칸(카드 보기 · 목록 보기)은 휠을 다 먹어서, 그 위에서는 끝에 닿아도 보드가 내려가지 않았다.
    /// 더 갈 수 없는 쪽으로 굴리면 바깥 스크롤로 넘긴다.</summary>
    public static readonly DependencyProperty PassesWheelAtEndsProperty =
        DependencyProperty.RegisterAttached("PassesWheelAtEnds", typeof(bool), typeof(WorkbenchBehaviors), new PropertyMetadata(false, OnPassesWheelAtEndsChanged));

    public static bool GetPassesWheelAtEnds(DependencyObject d) => (bool)d.GetValue(PassesWheelAtEndsProperty);
    public static void SetPassesWheelAtEnds(DependencyObject d, bool value) => d.SetValue(PassesWheelAtEndsProperty, value);

    private static void OnPassesWheelAtEndsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer || e.NewValue is not true) return;
        viewer.PreviewMouseWheel += (_, args) =>
        {
            bool atEnd = args.Delta > 0 ? viewer.VerticalOffset <= 0.5 : viewer.VerticalOffset >= viewer.ScrollableHeight - 0.5;
            if (!atEnd || OuterScrollOf(viewer) is not { } outer) return;
            args.Handled = true;
            outer.RaiseEvent(new MouseWheelEventArgs(args.MouseDevice, args.Timestamp, args.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = viewer });
        };
    }

    private static ScrollViewer? OuterScrollOf(DependencyObject d)
    {
        for (var node = System.Windows.Media.VisualTreeHelper.GetParent(d); node is not null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer outer) return outer;
        return null;
    }

    // ───── 칩(끌기 시작점 + 누르면 선택) ─────

    public static readonly DependencyProperty IsChipSourceProperty =
        DependencyProperty.RegisterAttached("IsChipSource", typeof(bool), typeof(WorkbenchBehaviors), new PropertyMetadata(false, OnIsChipSourceChanged));

    public static bool GetIsChipSource(DependencyObject d) => (bool)d.GetValue(IsChipSourceProperty);
    public static void SetIsChipSource(DependencyObject d, bool value) => d.SetValue(IsChipSourceProperty, value);

    private static void OnIsChipSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || e.NewValue is not true) return;
        el.PreviewMouseLeftButtonDown += (_, args) =>
        {
            if (IsInsideButton(args.OriginalSource as DependencyObject, el)) return;   // ✕ 버튼은 끌기·선택이 아니다
            _dragStart = args.GetPosition(null);
            _dragSource = el;
        };
        el.MouseMove += (_, args) =>
        {
            if (_dragSource != el || _dragStart is not { } start || args.LeftButton != MouseButtonState.Pressed) return;
            var now = args.GetPosition(null);
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragStart = null;
            _dragSource = null;
            if (el.DataContext is ChipViewModel chip)
                DragDrop.DoDragDrop(el, new DataObject(ChipFormat, chip), DragDropEffects.Move);
        };
        el.MouseLeftButtonUp += (_, args) =>
        {
            if (_dragSource == el && el.DataContext is ChipViewModel chip) chip.SelectCommand.Execute(null);
            _dragStart = null;
            _dragSource = null;
        };
    }

    private static bool IsInsideButton(DependencyObject? from, DependencyObject stop)
    {
        for (var d = from; d != null && d != stop; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is ButtonBase) return true;
        return false;
    }

    // ───── 놓을 자리 ─────

    public static readonly DependencyProperty IsDropTargetProperty =
        DependencyProperty.RegisterAttached("IsDropTarget", typeof(bool), typeof(WorkbenchBehaviors), new PropertyMetadata(false, OnIsDropTargetChanged));

    public static bool GetIsDropTarget(DependencyObject d) => (bool)d.GetValue(IsDropTargetProperty);
    public static void SetIsDropTarget(DependencyObject d, bool value) => d.SetValue(IsDropTargetProperty, value);

    /// <summary>칩을 끌고 이 위에 있을 때 true — 템플릿이 배경을 바꾸는 데 쓴다.</summary>
    public static readonly DependencyProperty IsDragOverProperty =
        DependencyProperty.RegisterAttached("IsDragOver", typeof(bool), typeof(WorkbenchBehaviors), new PropertyMetadata(false));

    public static bool GetIsDragOver(DependencyObject d) => (bool)d.GetValue(IsDragOverProperty);
    public static void SetIsDragOver(DependencyObject d, bool value) => d.SetValue(IsDragOverProperty, value);

    private static void OnIsDropTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || e.NewValue is not true) return;
        el.AllowDrop = true;
        el.DragEnter += (_, args) => { if (Accepts(el, args)) SetIsDragOver(el, true); };
        el.DragLeave += (_, _) => SetIsDragOver(el, false);
        el.DragOver += (_, args) =>
        {
            if (!args.Data.GetDataPresent(ChipFormat)) return;   // 파일 끌어 놓기는 창이 받는다
            args.Effects = Accepts(el, args) ? DragDropEffects.Move : DragDropEffects.None;
            args.Handled = true;
        };
        el.Drop += (_, args) =>
        {
            SetIsDragOver(el, false);
            if (!Accepts(el, args)) return;
            args.Handled = true;
            var chip = (ChipViewModel)args.Data.GetData(ChipFormat)!;
            var target = (ITagTarget)el.DataContext;
            // 끌기 도중에 보드를 다시 만들면 끌던 요소가 사라져 WPF가 혼란스러워한다 — 끌기가 끝난 뒤에 옮긴다.
            el.Dispatcher.BeginInvoke(() => WorkbenchOf(el)?.MoveChip(chip, target));
        };
    }

    private static bool Accepts(FrameworkElement el, DragEventArgs args) =>
        args.Data.GetDataPresent(ChipFormat) && el.DataContext is ITagTarget;

    /// <summary>요소가 속한 작업대. 작업대는 메인 창의 탭이라 창의 DataContext는 메인 VM이다 — 위로 올라가며 작업대 VM을 든 요소를 찾는다.
    /// (창으로 찾던 때는 탭으로 옮긴 뒤 늘 null이라 태그 입력칸·칩 끌어 옮기기가 아무 일도 안 했다.)</summary>
    private static WorkbenchViewModel? WorkbenchOf(DependencyObject d)
    {
        for (DependencyObject? node = d; node is not null; node = ParentOf(node))
            if (node is FrameworkElement { DataContext: WorkbenchViewModel vm }) return vm;
        return null;
    }

    private static DependencyObject? ParentOf(DependencyObject node) =>
        (node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(node) : null)
        ?? LogicalTreeHelper.GetParent(node);

    // ───── 메뉴 버튼(누르면 붙은 ContextMenu를 연다) ─────

    public static readonly DependencyProperty OpensContextMenuProperty =
        DependencyProperty.RegisterAttached("OpensContextMenu", typeof(bool), typeof(WorkbenchBehaviors), new PropertyMetadata(false, OnOpensContextMenuChanged));

    public static bool GetOpensContextMenu(DependencyObject d) => (bool)d.GetValue(OpensContextMenuProperty);
    public static void SetOpensContextMenu(DependencyObject d, bool value) => d.SetValue(OpensContextMenuProperty, value);

    private static void OnOpensContextMenuChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button button || e.NewValue is not true) return;
        button.Click += (_, _) =>
        {
            if (button.ContextMenu is not { } menu) return;
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
    }

    // ───── 태그 입력칸 → 그 칸에 넣기 ─────

    public static readonly DependencyProperty AddsToTargetProperty =
        DependencyProperty.RegisterAttached("AddsToTarget", typeof(bool), typeof(WorkbenchBehaviors), new PropertyMetadata(false, OnAddsToTargetChanged));

    public static bool GetAddsToTarget(DependencyObject d) => (bool)d.GetValue(AddsToTargetProperty);
    public static void SetAddsToTarget(DependencyObject d, bool value) => d.SetValue(AddsToTargetProperty, value);

    private static void OnAddsToTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TagAutocompleteBox box || e.NewValue is not true) return;
        box.Committed += (_, raws) =>
        {
            if (box.DataContext is ITagTarget target) WorkbenchOf(box)?.AddTags(target, raws);
        };
    }

    // ───── 입력칸에서 Enter를 누르면 바로 적용 ─────

    public static readonly DependencyProperty CommitsOnEnterProperty =
        DependencyProperty.RegisterAttached("CommitsOnEnter", typeof(bool), typeof(WorkbenchBehaviors), new PropertyMetadata(false, OnCommitsOnEnterChanged));

    public static bool GetCommitsOnEnter(DependencyObject d) => (bool)d.GetValue(CommitsOnEnterProperty);
    public static void SetCommitsOnEnter(DependencyObject d, bool value) => d.SetValue(CommitsOnEnterProperty, value);

    private static void OnCommitsOnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box || e.NewValue is not true) return;
        box.GotKeyboardFocus += (_, _) => box.Dispatcher.BeginInvoke(box.SelectAll);   // 누르자마자 새 숫자를 칠 수 있게(누른 자리에 커서가 놓인 뒤에)
        box.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Enter) return;
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            box.SelectAll();
            args.Handled = true;
        };
    }

    // ───── 카드의 [+ 태그] 버튼 → 그 자리에 입력칸을 만들고 커서를 넣는다 ─────

    public static readonly DependencyProperty OpensTagInputProperty =
        DependencyProperty.RegisterAttached("OpensTagInput", typeof(bool), typeof(WorkbenchBehaviors), new PropertyMetadata(false, OnOpensTagInputChanged));

    public static bool GetOpensTagInput(DependencyObject d) => (bool)d.GetValue(OpensTagInputProperty);
    public static void SetOpensTagInput(DependencyObject d, bool value) => d.SetValue(OpensTagInputProperty, value);

    private static void OnOpensTagInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase button || e.NewValue is not true) return;
        button.Click += (_, _) =>
        {
            if (button.DataContext is not SceneCardViewModel card) return;
            TagAutocompleteBox.PendingFocusKey = card.FocusKey;   // 새로 생긴 입력칸이 뜨자마자 커서를 가져간다
            card.IsTagInputOpen = true;
        };
    }
}
