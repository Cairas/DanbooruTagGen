using System.Globalization;
using System.Windows.Data;

namespace DanbooruTagGen.App.Converters;

/// <summary>참/거짓 뒤집기(양방향). 라디오 버튼 둘이 bool 하나를 나눠 가질 때 쓴다.</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}
