using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.ViewModels;

namespace DanbooruTagGen.App.Views;

/// <summary>결과 크게 보기 창(줄 확인·📌 잠금·결과 검색·줄 출처). 생성 카드의 [결과 크게 보기]로 연다.</summary>
public partial class ResultsWindow : Window
{
    public ResultsWindow() => InitializeComponent();

    /// <summary>SelectionMode=Extended라 SelectedItem(단일 바인딩)만으로는 Shift · Ctrl로 고른 줄을 알 수 없다 — 고른 줄을 뷰모델에 옮긴다.</summary>
    private void Lines_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is GenerationViewModel vm)
            vm.SetPickedResultLines(Lines.SelectedItems.Cast<ResultLineItem>().ToList());
    }

    /// <summary>화면 점검용: 결과 목록.</summary>
    internal ListBox LineList => Lines;
}
