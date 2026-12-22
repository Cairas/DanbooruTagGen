using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DanbooruTagGen.App.Views.Fixing;

/// <summary>고치기 줄 목록: 보이는 줄만 그린다(수백 줄). <see cref="ItemTemplate"/>을 바꾸지 않으면 줄마다 <see cref="FixRowView"/> 하나.</summary>
public sealed class FixRowList : ItemsControl
{
    private static readonly Brush Line = Frozen(Color.FromRgb(0xE4, 0xE4, 0xE4));

    public FixRowList()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.PaddingProperty, new Thickness(6, 6, 6, 8));
        border.SetValue(Border.BorderBrushProperty, Line);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1));
        border.AppendChild(new FrameworkElementFactory(typeof(FixRowView)));
        ItemTemplate = new DataTemplate { VisualTree = border };
        ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        Template = Scrolling();
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
    }

    /// <summary>줄을 감싸는 틀(그림 · 체크칸을 곁들이는 창이 쓴다): 스크롤 + 보이는 줄만.</summary>
    public static ControlTemplate Scrolling()
    {
        var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
        scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
        scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, System.Windows.Controls.ScrollBarVisibility.Disabled);
        scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, System.Windows.Controls.ScrollBarVisibility.Auto);
        scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        return new ControlTemplate(typeof(ItemsControl)) { VisualTree = scroll };
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
