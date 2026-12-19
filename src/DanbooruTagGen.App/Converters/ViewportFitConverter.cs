using System;
using System.Globalization;
using System.Windows.Data;

namespace DanbooruTagGen.App.Converters;

/// <summary>바깥 스크롤 칸의 보이는 높이에서 매개변수(머리줄 자리)를 뺀 높이. 묶음 안에서 따로 스크롤하는 칸이 창 높이에 맞춰
/// 커지게 한다 — 고정 높이면 큰 창에서도 카드가 한두 줄만 보였다. 너무 작아지면 <see cref="Floor"/>.</summary>
public sealed class ViewportFitConverter : IValueConverter
{
    private const double Floor = 300;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double reserve = parameter is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0;
        return value is double height ? Math.Max(Floor, height - reserve) : Floor;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
