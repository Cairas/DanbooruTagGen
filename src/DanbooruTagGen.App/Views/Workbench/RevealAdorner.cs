using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>보드에서 찾아간 자리(어긋난 조합 → 그 카드로 가기)를 잠깐 테두리로 칠했다가 흐려 지운다.
/// 템플릿마다 강조 상태를 두지 않으려고 장식 층에 그린다. 색은 시스템 강조색이라 테마를 따른다.</summary>
internal sealed class RevealAdorner : Adorner
{
    private const double Thickness = 3;
    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(1200);
    private static readonly TimeSpan FadeOut = TimeSpan.FromMilliseconds(900);

    private RevealAdorner(UIElement element) : base(element) => IsHitTestVisible = false;

    protected override void OnRender(DrawingContext dc)
    {
        var size = AdornedElement.RenderSize;
        var rect = new Rect(Thickness / 2, Thickness / 2, Math.Max(0, size.Width - Thickness), Math.Max(0, size.Height - Thickness));
        dc.DrawRoundedRectangle(null, new Pen(SystemColors.HighlightBrush, Thickness), rect, 4, 4);
    }

    public static void Flash(UIElement element)
    {
        if (AdornerLayer.GetAdornerLayer(element) is not { } layer) return;
        var adorner = new RevealAdorner(element);
        layer.Add(adorner);
        var fade = new DoubleAnimation(1, 0, FadeOut) { BeginTime = Hold };
        fade.Completed += (_, _) => layer.Remove(adorner);
        adorner.BeginAnimation(OpacityProperty, fade);
    }
}
