using System.IO;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.ViewModels;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;

namespace DanbooruTagGen.App.Views;

/// <summary>지운 것 되살리기: 보관함(<see cref="TrashStore"/> — 지운 레시피 · 풀, 30일)과 지운 제공 팩(번들에 아직 있는 것).
/// 한 번 시딩된 제공 팩은 장부가 기억해 저절로는 다시 들어오지 않으므로, 보관 기간이 지난 뒤에는 되살릴 길이 여기뿐이다.</summary>
public sealed class RestoreDeletedWindow : Window
{
    private readonly MainViewModel _main;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended, Margin = new Thickness(0, 6, 0, 6) };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11 };

    /// <summary>보관함 항목이거나 제공 팩 하나.</summary>
    private sealed record Row(TrashEntry? Trash, Recipe? Bundled)
    {
        public override string ToString() => Trash is { } t
            ? $"{t.Item.At:MM-dd HH:mm}   {(t.IsRecipe ? "레시피" : "풀")}   {t.Name}{(t.HasWorkbenchFiles ? "   (작업대 이미지 포함)" : "")}"
            : $"제공 팩   {Bundled!.Name}";
    }

    public RestoreDeletedWindow(MainViewModel main)
    {
        _main = main;
        Title = "지운 것 되살리기";
        Width = 640;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var restore = new Button { Content = "고른 것 되살리기", Padding = new Thickness(10, 2, 10, 2), FontWeight = FontWeights.Bold };
        var all = new Button { Content = "전체 선택", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
        restore.Click += (_, _) =>
        {
            var picked = _list.SelectedItems.Cast<Row>().ToList();
            if (picked.Count == 0) { _info.Text = "되살릴 것을 고르세요(Ctrl/Shift로 여러 개)."; return; }
            _main.RestoreDeleted(picked.Select(r => r.Trash).OfType<TrashEntry>().ToList(), picked.Select(r => r.Bundled).OfType<Recipe>().ToList());
            Reload();
        };
        all.Click += (_, _) => _list.SelectAll();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(restore);
        buttons.Children.Add(all);
        var dock = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(_info, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        dock.Children.Add(_info);
        dock.Children.Add(buttons);
        dock.Children.Add(_list);
        Content = dock;
        Reload();
    }

    private void Reload()
    {
        _list.Items.Clear();
        var notes = new List<string>();
        IReadOnlyList<TrashEntry> trash = Array.Empty<TrashEntry>();
        try { trash = TrashStore.List(Services.AppPaths.TrashDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { notes.Add("⚠ 보관함을 읽지 못했습니다: " + ex.Message); }
        foreach (var entry in trash) _list.Items.Add(new Row(entry, null));

        var kept = trash.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);   // 보관함에 있으면 그쪽이 낫다(고친 내용 · 이미지까지)
        if (_main.DeletedBundledRecipes(out var error) is { } bundled)
            foreach (var r in bundled.Where(r => !kept.Contains(r.Id))) _list.Items.Add(new Row(null, r));
        else notes.Add("⚠ 번들 프리셋을 읽지 못했습니다: " + error);

        notes.Insert(0, _list.Items.Count == 0
            ? "지운 것이 없습니다."
            : $"지운 레시피와 풀은 {TrashStore.KeepDays}일 동안 여기 남습니다. 제공 팩은 기간이 지나도 처음 내용으로 되살릴 수 있습니다. 되살린 레시피는 목록 맨 뒤에 🆕로 들어갑니다.");
        _info.Text = string.Join("\n", notes);
    }
}
