using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.ViewModels;

namespace DanbooruTagGen.App.Views;

public partial class BatchRecipeListView : UserControl
{
    public BatchRecipeListView()
    {
        InitializeComponent();
    }

    /// <summary>항목 우클릭 [삭제…]. 메뉴는 따로 뜨는 창이라 메뉴를 연 항목(PlacementTarget)의 DataContext에서 레시피를 읽는다.</summary>
    private void DeleteRecipe_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { DataContext: SelectableRecipeItem item } } }) return;
        var window = Window.GetWindow(this);
        if (window?.DataContext is MainViewModel main) main.DeleteRecipe(item.Recipe, window);
    }
}
