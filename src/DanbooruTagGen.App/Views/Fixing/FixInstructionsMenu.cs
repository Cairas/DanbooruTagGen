using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Fixing;

namespace DanbooruTagGen.App.Views.Fixing;

/// <summary>자주 쓰는 말(▾): 저장한 말(✕로 빼기)과 최근 말(☆로 저장 · ✕로 빼기). 누르면 지시 칸에 넣고 닫는다.
/// 고치기 줄 · 문장 만들기 창 · 캐릭터 줄이 같은 목록(<see cref="FixInstructionsStore"/>)을 쓴다.</summary>
internal static class FixInstructionsMenu
{
    private static readonly Brush MessageBrush = Frozen(Color.FromRgb(0x8A, 0x5A, 0x00));

    /// <param name="current">지금 지시 칸의 글(☆ 지금 쓴 말 저장).</param>
    /// <param name="pick">고른 말을 지시 칸에 넣는다.</param>
    /// <returns>연 목록(닫히면 <see cref="Popup.Closed"/>).</returns>
    public static Popup Open(UIElement anchor, FixInstructionsStore store, Func<string> current, Action<string> pick)
    {
        var list = new StackPanel { Margin = new Thickness(6), MinWidth = 280 };
        var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false };
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = MessageBrush, FontSize = 11, MaxWidth = 320 };

        void Build()
        {
            list.Children.Clear();
            var now = current().Trim();
            if (now.Length > 0 && !store.Saved.Contains(now, StringComparer.OrdinalIgnoreCase))
                list.Children.Add(Flat($"☆ 지금 쓴 말 저장: {now}", () => Save(now)));
            Section("저장한 말", store.Saved, saved: true);
            Section("최근에 쓴 말", store.Recent, saved: false);
            if (store.Saved.Count == 0 && store.Recent.Count == 0)
                list.Children.Add(new TextBlock { Text = "아직 쓴 말이 없습니다. 지시를 쓰고 고치면 여기에 남고, ☆로 저장합니다.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, MaxWidth = 320 });
            list.Children.Add(note);
        }

        void Section(string title, IReadOnlyList<string> items, bool saved)
        {
            if (items.Count == 0) return;
            list.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 2) });
            foreach (var text in items)
            {
                var line = new DockPanel();
                var remove = Small("✕", saved ? "저장한 말에서 빼기" : "최근 목록에서 빼기");
                remove.Click += (_, _) => { store.Remove(text); Build(); };
                DockPanel.SetDock(remove, Dock.Right);
                line.Children.Add(remove);
                if (!saved)
                {
                    var star = Small("☆", "저장한 말로");
                    star.Click += (_, _) => Save(text);
                    DockPanel.SetDock(star, Dock.Right);
                    line.Children.Add(star);
                }
                line.Children.Add(Flat(text, () =>
                {
                    pick(text);
                    popup.IsOpen = false;
                }));
                list.Children.Add(line);
            }
        }

        void Save(string text)
        {
            note.Text = store.Save(text) ? "" : $"저장한 말은 {FixInstructions.MaxSaved}개까지입니다 — 하나를 빼고 저장하세요.";
            Build();
        }

        Build();
        popup.Child = new Border
        {
            Background = SystemColors.WindowBrush, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
            Child = new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list },
        };
        popup.IsOpen = true;
        return popup;
    }

    private static Button Small(string text, string tip) =>
        new() { Content = text, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 4, 0), MinWidth = 28, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };

    private static Button Flat(string text, Action click)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 300 }, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(4, 2, 4, 2), Cursor = Cursors.Hand,
        };
        b.Click += (_, _) => click();
        return b;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
