using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.App.Converters;

/// <summary>검색 결과 한 줄의 "뜻" 표시. values[0]=그 태그, values[1]=ViewModel.MeaningHits(뜻으로 찾은 태그).</summary>
public sealed class MeaningHitToVisibilityConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length > 1 && values[0] is Tag tag && values[1] is IReadOnlySet<Tag> hits && hits.Contains(tag)
            ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
