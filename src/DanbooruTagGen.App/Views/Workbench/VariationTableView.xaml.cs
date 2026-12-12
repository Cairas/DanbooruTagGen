using System.Windows.Controls;
using DanbooruTagGen.App.ViewModels.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>변주 축의 랜덤 · 다양성 표.</summary>
public partial class VariationTableView : UserControl
{
    private bool _restoring;

    public VariationTableView()
    {
        InitializeComponent();
        Strength.Attach(RowList, (picked, change, value) => (DataContext as VariationTableViewModel)?.ChangeStrength(picked, change, value));
        RowList.SelectionChanged += (_, _) =>
        {
            if (!_restoring && DataContext is VariationTableViewModel table) table.RememberPicked(StrengthBar.PickedIndices(RowList));
        };
        // 편집마다 표를 새로 만든다 — 고른 후보가 풀리면 [+0.1]을 이어 누를 수 없다
        Loaded += (_, _) =>
        {
            if (DataContext is not VariationTableViewModel table) return;
            _restoring = true;
            try { StrengthBar.Pick(RowList, table.PickedIndices); }
            finally { _restoring = false; }
        };
    }
}
