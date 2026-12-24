using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>[다양성 점검] 보고서: 천 줄을 뽑아 잰 장면 비율 · 문장 조합 · 거의 같은 문장과, 지금 걸리는 안내(고치기 버튼).
/// 열어 둔 채 고치고 [다시 재기]하는 보조 창(모달 아님, 하나만). 재는 것은 레시피 복사본으로 — 재는 동안 편집해도 된다.</summary>
public sealed class VarietyWindow : Window
{
    private readonly WorkbenchViewModel _vm;
    private readonly StackPanel _body = new() { Margin = new Thickness(14, 4, 14, 4) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(14, 12, 14, 6) };
    private readonly Button _again = new() { Content = "다시 재기", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
    private CancellationTokenSource? _cts;

    // 어긋난 조합 찾기(언어 모델) — 다시 재기와 따로 돈다. 결과는 직전 확인 그대로 남는다.
    private readonly Button _findClashes = new() { Content = FindText, Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBlock _clashStatus = Line("", muted: true);
    private readonly StackPanel _clashBox = new();
    private CancellationTokenSource? _clashCts;
    private const string FindText = "어긋난 조합 찾기";

    // 볼 축 고르기 — 창이 열려 있는 동안 고른 것을 축 이름으로 기억한다(처음 보는 축은 체위 축 먼저).
    private readonly WrapPanel _axisBox = new() { Margin = new Thickness(0, 2, 0, 2) };
    private readonly Dictionary<string, bool> _axisPicks = new(StringComparer.Ordinal);
    private readonly TextBlock _clashScope = Line("", muted: true);
    private readonly TextBlock _okText = Line("", muted: true);
    private readonly Button _clearOk = new() { Content = "모두 다시 묻기", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _clearBlocks = new() { Content = "막은 짝 모두 풀기", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly WrapPanel _okRow = new() { Margin = new Thickness(0, 2, 0, 2) };
    private const string PoseFixText = "카드 문장에서 자세 빼기…";

    /// <summary>점검용: [카드 문장에서 자세 빼기…]의 고치기 창 대신 부른다(고른 판, 취소면 null).</summary>
    internal Func<FixRowViewModel, FixSession, Task<FixVersion?>>? AskPoseFixOverride { get; set; }

    public VarietyWindow(WorkbenchViewModel vm, Window? owner)
    {
        _vm = vm;
        Title = "다양성 점검";
        Width = 520;
        Height = 640;
        MinWidth = 360;
        MinHeight = 300;
        ShowInTaskbar = false;
        Owner = owner;
        GuideWindow.PlaceBeside(this, owner, shift: 36);

        _again.ToolTip = "지금 레시피로 다시 뽑아 잽니다.";
        _again.Click += async (_, _) => await MeasureAsync();
        var close = new Button { Content = "닫기", Padding = new Thickness(12, 3, 12, 3), IsCancel = true };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 14, 12) };
        buttons.Children.Add(_again);
        buttons.Children.Add(close);

        var root = new DockPanel();
        DockPanel.SetDock(_status, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(_status);
        root.Children.Add(buttons);
        _findClashes.ToolTip = "장면 카드와 고른 축의 후보가 한 그림에서 부딪히는 조합(누운 장면 + 뒤에서 받는 체위 같은 것)을 로컬 언어 모델로 빠짐없이 찾습니다. 여러 질문을 한꺼번에 묻고, 모델을 처음 켤 때는 조금 더 걸립니다. 카드가 둘 이상이면 거의 같은 장면 카드도 함께 봅니다(뜻 비교 모델).";
        _findClashes.Click += async (_, _) => await FindClashesAsync();
        _clearOk.ToolTip = "괜찮다고 해 둔 짝을 모두 지워 다음 점검에서 다시 묻습니다. 작업대에서 되돌릴 수 있습니다.";
        _clearOk.Click += (_, _) => { _vm.ClearClashOk(); RefreshClashScope(); };
        _clearBlocks.ToolTip = "같이 안 나오게 한 짝을 모두 풀어, 생성에서 다시 같이 나올 수 있게 하고 다음 점검에서 다시 묻습니다. 작업대에서 되돌릴 수 있습니다.";
        _clearBlocks.Click += (_, _) => { _vm.ClearPairBlocks(); RefreshClashScope(); };
        _okRow.Children.Add(_okText);
        _okRow.Children.Add(_clearOk);
        _okRow.Children.Add(_clearBlocks);
        var clashPanel = new StackPanel { Margin = new Thickness(14, 0, 14, 8) };
        clashPanel.Children.Add(Header("어긋난 조합"));
        clashPanel.Children.Add(Line("모순 규칙은 태그 이름만 봐서 문장끼리 부딪히는 것은 못 잡습니다. 장면 카드마다 고른 축의 후보를 빠짐없이 언어 모델에게 묻습니다. 모델의 판단이라 틀릴 수 있으니 볼 곳을 좁히는 데 쓰세요.", muted: true));
        clashPanel.Children.Add(Line("볼 축", bold: true));
        clashPanel.Children.Add(_axisBox);
        clashPanel.Children.Add(_clashScope);
        clashPanel.Children.Add(_okRow);
        clashPanel.Children.Add(_findClashes);
        clashPanel.Children.Add(_clashStatus);
        clashPanel.Children.Add(_clashBox);
        var scroll = new StackPanel();
        scroll.Children.Add(_body);
        scroll.Children.Add(clashPanel);
        root.Children.Add(new ScrollViewer { Content = scroll, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        Loaded += async (_, _) => { RefreshClashAxes(); await MeasureAsync(); };   // 창이 포커스를 받지 않고 떠도 축 · 범위를 보인다
        Activated += (_, _) => RefreshClashAxes();   // 작업대에서 고치고 돌아오면 축 · 짝 수를 다시 센다
        Closed += (_, _) => { _cts?.Cancel(); _clashCts?.Cancel(); };
    }

    /// <summary>지금 레시피로 다시 잰다(하던 것은 멈춘다). 재는 동안 [다시 재기]는 꺼진다.</summary>
    internal async Task MeasureAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _again.IsEnabled = false;
        _status.Text = $"{VarietyCheck.SampleLines:N0}줄을 뽑아 재는 중…";
        try
        {
            var report = await _vm.MeasureVarietyAsync(cts.Token);
            if (cts.IsCancellationRequested) return;
            ShowReport(report);
            _status.Text = $"{report.Lines:N0}줄을 뽑아 잰 결과 — 고친 뒤 [다시 재기]를 누르세요.";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is GenerationValidationException or InvalidOperationException)
        {
            if (cts.IsCancellationRequested) return;
            _body.Children.Clear();
            _body.Children.Add(Line($"잴 수 없습니다 — {ex.Message}"));
            _status.Text = "레시피를 고친 뒤 [다시 재기]를 누르세요.";
        }
        finally
        {
            if (_cts == cts) _again.IsEnabled = true;
        }
    }

    /// <summary>볼 축 고르기 칸을 지금 레시피로 다시 만든다. 고른 것은 축 이름으로 이어 간다.</summary>
    private void RefreshClashAxes()
    {
        _axisBox.Children.Clear();
        foreach (var axis in _vm.CoherenceAxes())
        {
            var check = new CheckBox
            {
                Content = $"{axis.Where} ({axis.Options})",
                Tag = axis.Slot,
                IsChecked = _axisPicks.GetValueOrDefault(axis.Where, axis.Suggested),
                Margin = new Thickness(0, 2, 12, 2),
            };
            var where = axis.Where;
            check.Click += (_, _) => { _axisPicks[where] = check.IsChecked == true; RefreshClashScope(); };
            _axisBox.Children.Add(check);
        }
        if (_axisBox.Children.Count == 0) _axisBox.Children.Add(Line("후보가 있는 축이 없습니다.", muted: true));
        RefreshClashScope();
    }

    private IReadOnlyList<int> ChosenAxes() =>
        _axisBox.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (int)c.Tag).ToList();

    /// <summary>누르기 전에 볼 범위: 카드 수 × 후보 수 = 짝 수 · 질문 수, 괜찮다고 해 둔 짝, 같이 안 나오게 한 짝.</summary>
    private void RefreshClashScope()
    {
        var plan = _vm.CoherencePlanFor(ChosenAxes());
        int options = plan.Axes.Sum(a => a.Options.Count);
        var blocked = _vm.PairBlockKeys;
        var known = new HashSet<string>(_vm.ClashOk, StringComparer.Ordinal);
        known.UnionWith(blocked);
        var questions = CoherenceCheck.Questions(plan, known);
        int skipped = 0, skippedBlocks = 0;
        if (known.Count > 0)   // 짝이 수만 개인 컨셉도 있어, 정해 둔 짝이 없으면 세지 않는다
            foreach (var key in from scene in plan.Scenes from axis in plan.Axes from option in axis.Options select CoherenceCheck.OkKey(scene, option))
            {
                if (_vm.ClashOk.Contains(key)) skipped++;
                else if (blocked.Contains(key)) skippedBlocks++;
            }
        _clashScope.Text = plan.Scenes.Count == 0 ? "켜진 장면 카드가 없습니다."
            : options == 0 ? "볼 축을 하나 이상 고르세요."
            : $"카드 {plan.Scenes.Count}장 × 후보 {options}개 = 짝 {plan.Pairs}개 · 질문 {questions.Count}개";
        var notes = new List<string>();
        if (skipped > 0) notes.Add($"괜찮다고 해 둔 짝 {skipped}개는 묻지 않습니다.");
        else if (_vm.ClashOk.Count > 0) notes.Add("괜찮다고 해 둔 짝이 있습니다(지금 고른 범위 밖).");
        if (_vm.SameSceneOk.Count > 0) notes.Add($"거의 같은 장면에서 괜찮다고 한 카드 짝 {_vm.SameSceneOk.Count}쌍은 띄우지 않습니다.");
        if (skippedBlocks > 0) notes.Add($"같이 안 나오게 한 짝 {skippedBlocks}개는 묻지 않습니다(생성에서 같이 나오지 않습니다).");
        else if (blocked.Count > 0) notes.Add("같이 안 나오게 한 짝이 있습니다(지금 고른 범위 밖).");
        _okText.Text = string.Join(" ", notes);
        bool anyOk = _vm.ClashOk.Count > 0 || _vm.SameSceneOk.Count > 0;
        _clearOk.Visibility = anyOk ? Visibility.Visible : Visibility.Collapsed;
        _clearBlocks.Visibility = blocked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _okRow.Visibility = anyOk || blocked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>[어긋난 조합 찾기] — 도는 중에 다시 누르면 멈춘다.</summary>
    private async Task FindClashesAsync()
    {
        if (_clashCts is { } running) { running.Cancel(); return; }
        var cts = _clashCts = new CancellationTokenSource();
        _findClashes.Content = "멈추기";
        _clashBox.Children.Clear();
        var status = new Progress<string>(s => _clashStatus.Text = s);
        try
        {
            ShowClashes(await _vm.CheckCoherenceAsync(ChosenAxes(), status, cts.Token));
        }
        catch (OperationCanceledException) { _clashStatus.Text = "멈췄습니다."; }
        catch (Exception ex) when (ex is GenerationValidationException or InvalidOperationException)
        {
            _clashStatus.Text = $"확인할 수 없습니다 — {ex.Message}";
        }
        catch (Exception ex)
        {
            // 클릭 처리기(async void) 밖으로 새면 앱이 죽는다 — 까닭만 보이고 기록한다
            AppLog.Exception("어긋난 조합 찾기 오류", ex);
            _clashStatus.Text = "알 수 없는 오류로 멈췄습니다 — " + ex.Message;
        }
        finally
        {
            _clashCts = null;
            _findClashes.Content = FindText;
            cts.Dispose();
        }
    }

    internal void ShowClashes(CoherenceRun run)
    {
        _clashBox.Children.Clear();
        if (run.Result is not { } result) { _clashStatus.Text = $"확인하지 못했습니다 — {run.Stopped ?? "결과 없음"}"; return; }
        ShowSameScenes(run);
        var unread = result.Unread > 0 ? $" 답을 읽지 못한 것 {result.Unread}개는 빠졌습니다." : "";
        bool anyBlocks = _vm.PairBlockKeys.Count > 0;
        var skipped = result.Skipped <= 0 ? ""
            : anyBlocks ? $" 괜찮음이나 같이 안 나오게로 정해 둔 짝 {result.Skipped}개는 묻지 않았습니다."
            : $" 괜찮다고 해 둔 짝 {result.Skipped}개는 묻지 않았습니다.";
        var same = run.Same is null ? "" : run.Same.Count == 0 ? " 거의 같은 장면 카드는 없습니다." : $" 거의 같은 장면일 수 있는 카드 {run.Same.Count}쌍.";
        if (result.Checked == 0 && result.Unread == 0)
        {
            _clashStatus.Text = (anyBlocks ? "물어볼 짝이 없습니다 — 모두 괜찮음이나 같이 안 나오게로 정해 둔 짝입니다." : "물어볼 짝이 없습니다 — 모두 괜찮다고 해 둔 짝입니다.") + same;
            return;
        }
        if (result.Clashes.Count == 0)
        {
            _clashStatus.Text = $"짝 {result.Checked}개를 확인했고 어긋난 조합을 찾지 못했습니다.{unread}{skipped}{same}";
            return;
        }
        _clashStatus.Text = $"짝 {result.Checked}개를 확인해 {result.Clashes.Count}가지를 찾았습니다.{unread}{skipped}{same} 언어 모델의 판단이라 틀릴 수 있습니다.";
        foreach (var scene in result.Clashes.GroupBy(c => c.Scene))
        {
            _clashBox.Children.Add(Line($"⚠ {scene.Key.Where} — {scene.Count()}가지", bold: true));
            _clashBox.Children.Add(Line("   " + scene.Key.Text, muted: true));
            int poses = scene.Count(c => c.Kind == ClashKind.Posture);
            if (poses >= 2)
                _clashBox.Children.Add(Line($"   자세가 달라 걸린 것이 {poses}가지입니다 — 카드 문장에서 자세를 빼면 함께 풀릴 수 있습니다(모델 판단).", muted: true));
            var goScene = new WrapPanel { Margin = new Thickness(12, 2, 0, 4) };
            goScene.Children.Add(GoButton(scene.Key));
            _clashBox.Children.Add(goScene);
            var rows = scene.Select(clash => (Clash: clash, Row: ClashRow(clash))).ToList();
            var blockAll = rows.Count >= 2 ? BlockAllButton(rows) : null;
            if (poses > 0) goScene.Children.Add(PoseFixButton(scene.Key, result.PoseWords.GetValueOrDefault(scene.Key), rows, goScene, blockAll));
            if (blockAll is not null) goScene.Children.Add(blockAll);
            foreach (var (_, row) in rows) _clashBox.Children.Add(row);
        }
        _clashBox.Children.Add(Line("고칠 때: 한쪽 문장을 바꾸거나, 체위처럼 겹치는 내용은 장면 카드와 변주 축 중 한곳에만 둡니다. " +
                                    "문장을 그대로 두려면 [같이 안 나오게]로 그 짝만 생성에서 뺍니다. 문제없는 짝은 [괜찮음]을 누르면 다음부터 묻지 않습니다.", muted: true));
    }

    /// <summary>어긋난 조합 위: 거의 같은 장면일 수 있는 카드 짝, 또는 못 본 까닭(모델이 없으면 [받기]).</summary>
    private void ShowSameScenes(CoherenceRun run)
    {
        if (run.SameNote is { } note)
        {
            _clashBox.Children.Add(Line(note, muted: true));
            if (run.MeaningMissing && _vm.Main.Meaning is { } meaning)
            {
                var get = new Button { Content = "뜻 비교 모델 받기…", Padding = new Thickness(8, 1, 8, 1), HorizontalAlignment = HorizontalAlignment.Left,
                                       Margin = new Thickness(0, 2, 0, 8) };
                get.Click += (_, _) =>
                {
                    if (MeaningSetupDialog.EnsureReady(this, meaning, "거의 같은 장면 카드 찾기"))
                        _clashStatus.Text = $"받았습니다 — [{FindText}]를 다시 누르면 거의 같은 장면 카드도 봅니다.";
                };
                _clashBox.Children.Add(get);
            }
            return;
        }
        if (run.Same is not { Count: > 0 } same) return;
        _clashBox.Children.Add(Line($"≈ 거의 같은 장면일 수 있는 카드 — {same.Count}쌍", bold: true));
        _clashBox.Children.Add(Line("자세와 장소가 같고 글의 뜻이 아주 가깝습니다. 둘 중 무엇이 뽑혀도 비슷한 그림이 나올 수 있어요. " +
                                    "다른 장면이면 [괜찮음]을 누르면 다음부터 띄우지 않습니다.", muted: true));
        foreach (var pair in same) _clashBox.Children.Add(SameRow(pair));
        _clashBox.Children.Add(new Separator { Margin = new Thickness(0, 4, 0, 8) });
    }

    /// <summary>거의 같은 장면 짝 하나: 두 카드 이름 · 글과 [→ 카드] 둘, [괜찮음]. 괜찮음을 누르면 기억하고 이 줄을 접는다.</summary>
    private StackPanel SameRow(SameScene pair)
    {
        var row = new StackPanel { Margin = new Thickness(12, 2, 0, 8) };
        row.Children.Add(Line($"{pair.A.Where}  ↔  {pair.B.Where}  (뜻 {pair.Score:0.00})"));
        row.Children.Add(Line("   " + Short(pair.A.Text), muted: true));
        row.Children.Add(Line("   " + Short(pair.B.Text), muted: true));
        var buttons = new WrapPanel { Margin = new Thickness(8, 2, 0, 0) };
        buttons.Children.Add(GoButton(pair.A));
        buttons.Children.Add(GoButton(pair.B));
        var ok = new Button
        {
            Content = "괜찮음",
            Padding = new Thickness(8, 1, 8, 1),
            ToolTip = "다른 장면이라고 기억해 다음 점검에서 띄우지 않습니다. 작업대에서 되돌릴 수 있습니다.",
        };
        ok.Click += (_, _) =>
        {
            _vm.MarkSameSceneOk(pair);
            row.Visibility = Visibility.Collapsed;
            RefreshClashScope();
        };
        buttons.Children.Add(ok);
        row.Children.Add(buttons);
        return row;
    }

    private static string Short(string text) => text.Length <= 220 ? text : text[..220] + "…";

    /// <summary>장면 머리의 [이 카드의 N가지 모두 같이 안 나오게]: 아직 접지 않은 줄을 한 번에 막고 접는다(편집 하나).</summary>
    private Button BlockAllButton(IReadOnlyList<(Clash Clash, StackPanel Row)> rows)
    {
        var button = new Button
        {
            Content = $"이 카드의 {rows.Count}가지 모두 같이 안 나오게",
            Padding = new Thickness(8, 1, 8, 1),
            ToolTip = "이 장면 카드가 뽑힌 줄에는 아래 후보들이 나오지 않게 합니다. 이미 접은 줄(괜찮음 · 같이 안 나오게)은 그대로 둡니다. 작업대에서 되돌릴 수 있습니다.",
        };
        button.Click += (_, _) =>
        {
            var open = rows.Where(r => r.Row.Visibility == Visibility.Visible).ToList();
            _vm.BlockClashes(open.Select(r => r.Clash));
            foreach (var (_, row) in open) row.Visibility = Visibility.Collapsed;
            button.IsEnabled = false;
            RefreshClashScope();
        };
        return button;
    }

    /// <summary>장면 머리의 [카드 문장에서 자세 빼기…](자세가 달라 걸린 짝이 있을 때): 고치기 창에서 카드 문장의 몸 자세를 빼고,
    /// [넣기]면 그 카드의 줄을 모두 접는다(고친 문장으로는 다시 찾아야 안다). 머리의 막기 버튼도 끈다 — 고친 뒤의 카드 글에는 맞지 않는다.</summary>
    private Button PoseFixButton(LinePart scene, string? words, IReadOnlyList<(Clash Clash, StackPanel Row)> rows, WrapPanel header, Button? blockAll)
    {
        var button = new Button
        {
            Content = PoseFixText,
            Padding = new Thickness(8, 1, 8, 1),
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "체위 같은 자세는 축이 정합니다. 이 카드 문장에서 몸 자세를 빼도록 고치기 창을 엽니다 — 결과를 보고 [넣기]를 누릅니다. 작업대에서 되돌릴 수 있습니다.",
        };
        button.Click += async (_, _) =>
        {
            try
            {
                if (!await FixPoseAsync(scene, words)) return;
                foreach (var (_, row) in rows) row.Visibility = Visibility.Collapsed;
                button.IsEnabled = false;
                if (blockAll is not null) blockAll.IsEnabled = false;
                RefreshClashScope();
            }
            catch (Exception ex)
            {
                // 클릭 처리기(async void) 밖으로 새면 앱이 죽는다 — 까닭만 보이고 기록한다
                AppLog.Exception("카드 문장에서 자세 빼기 오류", ex);
                _clashStatus.Text = "알 수 없는 오류로 멈췄습니다 — " + ex.Message;
            }
        };
        return button;

        async Task<bool> FixPoseAsync(LinePart part, string? said)
        {
            var target = _vm.PoseFixOf(part, said);
            if (target.Raw is not { } raw) { _clashStatus.Text = target.Note ?? ""; return false; }
            int blocks = _vm.BlocksOn(part);   // 고치면 카드 글이 바뀌어 풀린다 — 넣기 전에 센다
            await using var session = _vm.ChipSession();
            if (_vm.FixRowAt(raw, target.At, session) is not { } fix)
            {
                _clashStatus.Text = "이 문장은 고치기 도구로 고칠 수 없습니다 — [→ 카드]로 가서 고치세요.";
                return false;
            }
            var picked = AskPoseFixOverride is { } ask ? await ask(fix, session)
                : FixDialog.Ask(this, "카드 문장에서 자세 빼기", fix, "넣기", session, _vm.PoseFixNote(raw, target.At), startRefine: CoherenceCheck.DropPoseInstruction);
            if (picked is null) { _clashStatus.Text = "카드 문장을 그대로 두었습니다."; return false; }
            if (!_vm.ApplyFixAt(raw, target.At, picked, null, "카드 문장에서 자세 빼기")) { _clashStatus.Text = _vm.StatusText; return false; }
            var done = "   고쳤습니다 — [어긋난 조합 찾기]를 다시 누르면 고친 문장으로 다시 봅니다."
                       + (blocks > 0 ? $" 이 카드에 같이 안 나오게 해 둔 짝 {blocks}개는 문장이 바뀌어 풀렸습니다(다시 찾으면 다시 묻습니다)." : "");
            _clashBox.Children.Insert(_clashBox.Children.IndexOf(header) + 1, Line(done, muted: true));
            return true;
        }
    }

    /// <summary>걸린 후보 하나: 축 · 글 · 이유와 [→ 축] [같이 안 나오게] [괜찮음]. 둘 다 누르면 기억하고 이 줄을 접는다.</summary>
    private StackPanel ClashRow(Clash clash)
    {
        var row = new StackPanel { Margin = new Thickness(12, 0, 0, 6) };
        row.Children.Add(Line($"· {clash.Option.Where}: {clash.Option.Text}"));
        row.Children.Add(Line("  " + clash.Why, muted: true));
        var buttons = new WrapPanel { Margin = new Thickness(8, 2, 0, 0) };
        buttons.Children.Add(GoButton(clash.Option));
        var block = new Button
        {
            Content = "같이 안 나오게",
            Padding = new Thickness(8, 1, 8, 1),
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "생성할 때 이 장면 카드와 이 후보가 한 줄에 같이 나오지 않게 합니다(문장은 그대로). 다음 점검에서도 묻지 않습니다. 작업대에서 되돌릴 수 있습니다.",
        };
        block.Click += (_, _) =>
        {
            _vm.BlockClashes([clash]);
            row.Visibility = Visibility.Collapsed;
            RefreshClashScope();
        };
        buttons.Children.Add(block);
        var ok = new Button
        {
            Content = "괜찮음",
            Padding = new Thickness(8, 1, 8, 1),
            ToolTip = "이 짝은 문제없다고 기억해 다음 점검에서 묻지 않습니다. 작업대에서 되돌릴 수 있습니다.",
        };
        ok.Click += (_, _) =>
        {
            _vm.MarkClashOk(clash);
            row.Visibility = Visibility.Collapsed;
            RefreshClashScope();
        };
        buttons.Children.Add(ok);
        row.Children.Add(buttons);
        return row;
    }

    private void ShowReport(VarietyReport report)
    {
        _body.Children.Clear();

        if (report.Hints.Count > 0)
        {
            Section("지금 걸리는 것");
            foreach (var hint in report.Hints) AddHint(hint);
        }

        Section("장면별 비율");
        if (report.Scenes.Count == 0) _body.Children.Add(Line("켜진 장면 카드가 없습니다."));
        foreach (var bundle in report.Scenes.GroupBy(s => s.Bundle))
        {
            _body.Children.Add(Line(bundle.Key, bold: true));
            foreach (var scene in bundle) _body.Children.Add(Line($"   {scene.Scene} — {scene.Percent:0.#}%"));
        }

        if (!report.HasSentences)
        {
            Section("문장");
            _body.Children.Add(Line("문장이 없는 레시피입니다."));
            return;
        }

        Section("문장 조합");
        bool allDifferent = report.TopComboPercent * report.Lines / 100 <= 1.0001;
        _body.Children.Add(Line(allDifferent
            ? $"뽑은 {report.Lines:N0}줄의 문장 조합이 모두 다릅니다."
            : $"문장만 보면 사실상 {report.SentenceCombos:N0}가지 · 가장 흔한 조합이 {report.TopComboPercent:0.#}%"));
        if (report.ComboHint is { } combo) AddHint(combo);

        Section("거의 같은 문장");
        if (report.Similar.Count == 0) _body.Children.Add(Line("없음"));
        foreach (var pair in report.Similar)
        {
            _body.Children.Add(Line($"{pair.WhereA}  ↔  {pair.WhereB}  (낱말 겹침 {pair.Overlap:P0})", bold: true));
            _body.Children.Add(Line("   " + pair.TextA, muted: true));
            _body.Children.Add(Line("   " + pair.TextB, muted: true));
        }
    }

    private void AddHint(VarietyHint hint)
    {
        _body.Children.Add(Line("⚠ " + hint.Text));
        var fixes = _vm.FixButtons(hint);
        if (fixes.Count == 0) return;
        var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 6) };
        foreach (var fix in fixes)
            row.Children.Add(new Button { Content = fix.Label, Command = fix.Command, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) });
        _body.Children.Add(row);
    }

    private void Section(string title) => _body.Children.Add(Header(title));

    /// <summary>[→ 그 자리]: 작업대에서 그 카드 · 축 줄 · 고정 줄로 가서 잠깐 표시한다. 확인한 뒤 고쳐져 못 찾으면 그렇다고 알린다.</summary>
    private Button GoButton(LinePart part)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = "→ " + part.Where, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 },
            Padding = new Thickness(8, 1, 8, 1),
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "작업대에서 이 자리로 가서 잠깐 테두리를 칠합니다.",
        };
        button.Click += (_, _) =>
        {
            if (_vm.Reveal(part)) { Owner?.Activate(); return; }
            _clashStatus.Text = $"'{part.Where}' 자리를 찾지 못했습니다 — 확인한 뒤 이름이 바뀌었거나 지워졌습니다. [{FindText}]를 다시 눌러 주세요.";
        };
        return button;
    }

    private static TextBlock Header(string title) => new() { Text = title, FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 12, 0, 4) };

    private static TextBlock Line(string text, bool bold = false, bool muted = false) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = muted ? Brushes.Gray : SystemColors.ControlTextBrush,
        Margin = new Thickness(0, 1, 0, 1),
    };
}
