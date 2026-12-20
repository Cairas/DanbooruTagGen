using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;
using Microsoft.Win32;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>분석 기준(고정 비율) 고르기 항목.</summary>
public sealed record RatioChoice(string Text, double Value);

/// <summary>분석 기준(확신도) 고르기 항목.</summary>
public sealed record ThresholdChoice(string Text, float Value);

/// <summary>참고 이미지 분석 · 카드 이미지 · 연결 없는 이미지 · 임시 저장(Task 13).</summary>
public sealed partial class WorkbenchViewModel
{
    internal static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
    private const string ImageFilter = "이미지 (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp";
    private static readonly TimeSpan DraftDelay = TimeSpan.FromSeconds(1);

    private CancellationTokenSource? _analysisCts;
    private DispatcherTimer? _draftTimer;
    /// <summary>지난 임시 저장본을 복원할지 물은 뒤에만 임시 저장을 시작한다(묻기 전에 덮어쓰면 복원할 것이 사라진다).</summary>
    private bool _draftsEnabled;
    private bool _draftOffered;
    private bool _closed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyPropertyChangedFor(nameof(CanReadSentences))]
    private bool _isAnalyzing;

    public bool IsIdle => !IsAnalyzing;

    /// <summary>[문장 분석]을 누를 수 있을 때: 분석 중이 아니고 이미지가 있다.</summary>
    public bool CanReadSentences => IsIdle && HasImages;

    [ObservableProperty] private double _analysisProgress;
    [ObservableProperty] private string _analysisText = "";

    /// <summary>상태 줄 오른쪽: 분석이 실제로 도는 장치(첫 분석 뒤에 알 수 있다).</summary>
    public string DeviceText => _tagger.ExecutionProvider switch
    {
        "DirectML" => "분석 장치: GPU(DirectML)",
        "CPU" => "분석 장치: CPU",
        _ => "",
    };

    public bool HasImages => Document.Meta.Images.Count > 0;
    public int OrphanCount => SceneLinks.Orphans(Document.Recipe, Document.Meta).Count;
    public bool HasOrphans => OrphanCount > 0;
    public string OrphanText => $"연결 없는 이미지 {OrphanCount}장 — 어느 장면 카드에도 붙어 있지 않습니다.";

    public IReadOnlyList<RatioChoice> RatioChoices { get; } = new[]
    {
        new RatioChoice("절반 이상", 0.5), new RatioChoice("전부", 1.0), new RatioChoice("3분의 1 이상", 1.0 / 3),
    };

    public IReadOnlyList<ThresholdChoice> ThresholdChoices { get; } =
        Enumerable.Range(5, 6).Select(i => new ThresholdChoice($"{i * 0.05:0.00}", i * 0.05f)).ToList();

    /// <summary>몇 장에 나와야 고정인가. 바꾸면 저장해 둔 점수로 다시 나눈다(모델을 다시 돌리지 않는다).</summary>
    public RatioChoice SelectedRatio
    {
        get => RatioChoices.MinBy(c => Math.Abs(c.Value - Document.Meta.Settings.FixedRatio))!;
        set { if (value is not null) ApplySplitSettings(Document.Meta.Settings with { FixedRatio = value.Value }); }
    }

    /// <summary>태그로 칠 확신도 하한.</summary>
    public ThresholdChoice SelectedThreshold
    {
        get => ThresholdChoices.MinBy(c => Math.Abs(c.Value - Document.Meta.Settings.Threshold))!;
        set { if (value is not null) ApplySplitSettings(Document.Meta.Settings with { Threshold = value.Value }); }
    }

    /// <summary>문서가 바뀔 때마다(편집 · 되돌리기 · 열기) 분석 관련 표시를 맞추고 임시 저장을 예약한다.</summary>
    private void RefreshAnalysisState()
    {
        OnPropertyChanged(nameof(HasImages));
        OnPropertyChanged(nameof(CanReadSentences));
        OnPropertyChanged(nameof(OrphanCount));
        OnPropertyChanged(nameof(HasOrphans));
        OnPropertyChanged(nameof(OrphanText));
        OnPropertyChanged(nameof(SelectedRatio));
        OnPropertyChanged(nameof(SelectedThreshold));
        if (_draftsEnabled && !_closed && Document.ChangeCount > 0) Restart(ref _draftTimer, DraftDelay, SaveDraft);
    }

    private void ApplySplitSettings(SplitSettings settings)
    {
        if (settings == Document.Meta.Settings || IsAnalyzing) return;
        WorkbenchAssembler.Resplit(Document.Recipe, Document.Meta, settings, Context);
        StatusText = "기준을 바꿔 저장해 둔 분석 점수로 다시 나눴습니다(손으로 옮기거나 넣은 태그는 그대로).";
        Commit("분석 기준 바꾸기");
    }

    // ───────────── 분석 ─────────────

    /// <summary>[+ 이미지로 장면 추가]: 파일을 골라 분석한다. 고른 칩이 장면 카드에 있으면 그 묶음에, 아니면 첫 묶음에 카드를 더한다.</summary>
    [RelayCommand]
    private async Task AddImages()
    {
        var dialog = new OpenFileDialog { Title = "참고 이미지 고르기(여러 장 가능)", Filter = ImageFilter, Multiselect = true };
        if (dialog.ShowDialog(OwnerWindow) != true) return;
        await AnalyzeFilesAsync(dialog.FileNames, SelectedAltOrdinal());
    }

    /// <summary>창에 파일을 끌어 놓았을 때. 이미지가 아닌 파일은 건너뛴다.</summary>
    internal static bool IsImageFile(string path) => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    internal async Task AnalyzeDroppedFilesAsync(IEnumerable<string> paths, int altOrdinal)
    {
        var images = paths.Where(IsImageFile).ToList();
        if (images.Count == 0) { StatusText = "이미지 파일(png · jpg · webp · bmp)만 넣을 수 있습니다."; return; }
        await AnalyzeFilesAsync(images, altOrdinal >= 0 ? altOrdinal : SelectedAltOrdinal());
    }

    private int SelectedAltOrdinal() =>
        _selected is { Column: WorkbenchColumn.Scene, Location: { } at }
            ? SceneBundles.FirstOrDefault(b => b.SlotIndex == at.SlotIndex)?.AltOrdinal ?? 0
            : 0;

    [RelayCommand]
    private void CancelAnalysis()
    {
        if (_analysisCts is not { } cts) return;
        AnalysisText = "멈추는 중…";
        cts.Cancel();
    }

    /// <summary>지금 도는 분석(분석 → 결과 넣기까지). 없으면 끝난 일.</summary>
    private Task _analysisWork = Task.CompletedTask;

    /// <summary>멈추라고 한 뒤 끝나기를 기다리는 중인가.</summary>
    internal bool IsStoppingAnalysis { get; private set; }

    private const string AlreadyAnalyzing = "이미 분석 중입니다. 끝난 뒤에 다시 하세요.";

    /// <summary>분석 하나를 시작한다. 이미 도는 것이 있으면 시작하지 않고 알린다.</summary>
    private Task StartAnalysisWork(Func<Task> work)
    {
        if (!IsAnalyzing) return _analysisWork = work();
        StatusText = AlreadyAnalyzing;
        return Task.CompletedTask;
    }

    /// <summary>분석하는 동안 문서를 떠나려 할 때([새로] · [열기] · 앱 닫기): 멈추고 끝난 것까지 넣을지 묻는다. 예전엔 묻지 않고 떠나서
    /// 그때까지 분석한 것이 모두 사라졌다. 떠나도 되면 true — 그때는 분석이 끝나 있고 결과도 문서에 들어가 있다.</summary>
    internal async Task<bool> FinishAnalysisAsync()
    {
        if (!IsAnalyzing) return true;
        int choice = ChoiceDialog.Ask(OwnerWindow, "컨셉 작업대",
            $"지금 분석하는 중입니다({AnalysisText}).\n\n멈추면 지금까지 끝난 것만 작업대에 넣고 계속합니다.", cancelIndex: 1, "멈추고 계속", "돌아가기");
        if (choice != 0) return false;
        IsStoppingAnalysis = true;
        try
        {
            CancelAnalysis();
            await Task.WhenAny(_analysisWork);   // 실패해도 여기서는 던지지 않는다 — 분석을 시작한 쪽이 알린다
        }
        finally { IsStoppingAnalysis = false; }
        return true;
    }

    private Task AnalyzeFilesAsync(IReadOnlyList<string> paths, int altOrdinal) => StartAnalysisWork(() => AnalyzeFilesCoreAsync(paths, altOrdinal));

    private async Task AnalyzeFilesCoreAsync(IReadOnlyList<string> paths, int altOrdinal)
    {
        var result = await RunAnalysisAsync(paths);
        if (result is not { } r) return;
        if (r.Images.Count > 0)
        {
            var meta = Document.Meta;
            meta.Images.AddRange(r.Images);
            if (meta.AnalysisBorn) WorkbenchAssembler.Resplit(Document.Recipe, meta, meta.Settings, Context);
            else WorkbenchAssembler.AppendImages(Document.Recipe, meta, r.Images, altOrdinal, Context);
            Commit($"이미지 {r.Images.Count}장 분석");
        }
        StatusText = Summary(r.Images.Count, r.Failures, r.Cancelled);
        ReportFailures(r.Failures);
    }

    private sealed record AnalysisResult(List<AnalyzedImage> Images, List<string> Failures, bool Cancelled);

    /// <summary>모델 준비 → 이미지마다 차례로 분석 + 썸네일. 화면은 막지 않는다. 결과를 넣을 수 없게 됐으면(다른 레시피를 열었거나 창을 닫음) null.</summary>
    private async Task<AnalysisResult?> RunAnalysisAsync(IReadOnlyList<string> paths)
    {
        if (IsAnalyzing) { StatusText = AlreadyAnalyzing; return null; }
        if (!ModelSetupDialog.EnsureReady(OwnerWindow, _tagger)) { StatusText = "태그 분석 모델이 준비되지 않아 분석하지 않았습니다."; return null; }

        var recipeId = Document.Recipe.Id;
        var images = new List<AnalyzedImage>();
        var failures = new List<string>();
        bool cancelled = false;
        string? modelProblem = null;
        using var cts = new CancellationTokenSource();
        _analysisCts = cts;
        IsAnalyzing = true;
        try
        {
            for (int i = 0; i < paths.Count; i++)
            {
                var path = paths[i];
                AnalysisText = $"분석 중 {i + 1}/{paths.Count} — {Path.GetFileName(path)}";
                AnalysisProgress = (double)i / paths.Count;
                try
                {
                    var image = await _tagger.AnalyzeAsync(path, cts.Token);
                    image.SourcePath = Path.GetFullPath(path);   // 문장 분석이 원본 해상도로 다시 읽는다
                    var thumb = WorkbenchStore.ThumbPath(AppPaths.WorkbenchDir, recipeId, image.Id);
                    await Task.Run(() => ImageLoader.SaveThumbnail(path, thumb), cts.Token);
                    images.Add(image);
                    OnPropertyChanged(nameof(DeviceText));
                }
                catch (ImageLoadException ex) { failures.Add($"{ex.FileName} — {ex.Reason}"); }
                catch (TaggerModelException ex)
                {
                    // 모델 문제는 남은 이미지도 다 실패한다 — 멈추고 모델을 고치게 한다.
                    AppLog.Exception("작업대 태그 분석 모델을 쓰지 못함", ex);
                    modelProblem = ex.Message;
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
                {
                    AppLog.Exception($"작업대 이미지 분석 실패: {Path.GetFileName(path)}", ex);
                    failures.Add($"{Path.GetFileName(path)} — {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) { cancelled = true; }
        catch (ObjectDisposedException) when (_closed) { cancelled = true; }   // 분석 중에 창을 닫음
        finally
        {
            _analysisCts = null;
            IsAnalyzing = false;
            AnalysisText = "";
            AnalysisProgress = 0;
            // 분석은 가끔 짧게 쓰므로 끝나면 바로 내려놓는다 — 세션이 VRAM(GPU 메모리) 1~2 GB를 계속 차지하지 않게.
            _tagger.ReleaseSession();
        }
        if (_closed) { DiscardResults(recipeId, images); return null; }
        if (modelProblem is not null)
        {
            StatusText = "태그 분석 모델을 쓰지 못해 분석을 멈췄습니다 — " + modelProblem;
            if (ModelSetupDialog.Repair(OwnerWindow, _tagger, modelProblem))
                StatusText = "태그 분석 모델을 다시 준비했습니다. 이미지를 다시 넣어 주세요.";
            if (images.Count == 0) return null;
        }
        if (Document.Recipe.Id != recipeId)
        {
            DiscardResults(recipeId, images);
            StatusText = "분석하는 동안 다른 레시피를 열어서 결과를 넣지 않았습니다.";
            return null;
        }
        return new AnalysisResult(images, failures, cancelled);
    }

    private static string Summary(int done, IReadOnlyList<string> failures, bool cancelled)
    {
        var text = done > 0 ? $"이미지 {done}장을 분석해 넣었습니다." : "분석해 넣은 이미지가 없습니다.";
        if (failures.Count > 0) text += $" {failures.Count}장 실패.";
        if (cancelled) text += " 도중에 멈췄습니다(끝난 것만 넣었습니다).";
        return text;
    }

    private void ReportFailures(IReadOnlyList<string> failures)
    {
        if (failures.Count == 0) return;
        ChoiceDialog.Ask(OwnerWindow, "분석하지 못한 이미지",
            $"{failures.Count}장 실패:\n" + string.Join("\n", failures.Take(15)) + (failures.Count > 15 ? $"\n… 외 {failures.Count - 15}장" : ""),
            cancelIndex: 0, "확인");
    }

    // ───────────── 카드 이미지 ─────────────

    /// <summary>카드 ⋯ [이미지 바꾸기…]: 새 이미지를 분석해 이 카드에 잇고, 예전 이미지가 넣은 태그를 걷어 다시 나눈다.
    /// 연결이 없던 카드면 그냥 붙인다.</summary>
    internal Task ReplaceCardImageAsync(int slotIndex, int groupIndex) => StartAnalysisWork(() => ReplaceCardImageCoreAsync(slotIndex, groupIndex));

    private async Task ReplaceCardImageCoreAsync(int slotIndex, int groupIndex)
    {
        var dialog = new OpenFileDialog { Title = "이 장면의 참고 이미지 고르기", Filter = ImageFilter };
        if (dialog.ShowDialog(OwnerWindow) != true) return;
        if (Document.Recipe.Slots[slotIndex] is not AlternativeSlot slot || groupIndex >= slot.Groups.Count) return;
        var card = slot.Groups[groupIndex];

        var result = await RunAnalysisAsync(new[] { dialog.FileName });
        if (result is not { } r) return;
        if (r.Images.Count == 0) { StatusText = "이미지를 바꾸지 않았습니다."; ReportFailures(r.Failures); return; }
        // 분석하는 동안 고쳤을 수 있으니 카드를 다시 찾는다(되돌리기로 객체가 바뀌었으면 못 찾는다).
        if (FindCard(card) is not { } at)
        {
            DeleteThumbnails(Document.Recipe.Id, r.Images);
            StatusText = "분석하는 동안 그 장면 카드가 바뀌어 이미지를 바꾸지 않았습니다.";
            return;
        }

        var meta = Document.Meta;
        foreach (var link in meta.SceneLinks.Where(l => ReferenceEquals(SceneLinks.Resolve(Document.Recipe, l), card)).ToList())
        {
            meta.SceneLinks.Remove(link);
            meta.Images.RemoveAll(i => i.Id == link.ImageId);
        }
        var image = r.Images[0];
        meta.Images.Add(image);
        meta.SceneLinks.Add(new SceneLink(at.AltOrdinal, at.GroupIndex, card.Label, image.Id));
        WorkbenchAssembler.Resplit(Document.Recipe, meta, meta.Settings, Context);
        StatusText = $"'{card.Label}'의 참고 이미지를 '{image.DisplayName}'(으)로 바꿨습니다.";
        Commit("이미지 바꾸기");
    }

    private (int SlotIndex, int AltOrdinal, int GroupIndex)? FindCard(AlternativeGroup card)
    {
        int altOrdinal = 0;
        for (int s = 0; s < Document.Recipe.Slots.Count; s++)
        {
            if (Document.Recipe.Slots[s] is not AlternativeSlot alt) continue;
            int g = alt.Groups.IndexOf(card);
            if (g >= 0) return (s, altOrdinal, g);
            altOrdinal++;
        }
        return null;
    }

    /// <summary>카드 ⋯ [이미지 떼기]: 연결만 끊는다. 태그는 그대로, 이미지는 "연결 없는 이미지"로 남아 다른 카드에 붙이거나 지울 수 있다.</summary>
    internal void DetachCardImage(int slotIndex, int altOrdinal, int groupIndex)
    {
        var card = ((AlternativeSlot)Document.Recipe.Slots[slotIndex]).Groups[groupIndex];
        int removed = Document.Meta.SceneLinks.RemoveAll(l => ReferenceEquals(SceneLinks.Resolve(Document.Recipe, l), card));
        if (removed == 0) return;
        StatusText = $"'{card.Label}'에서 이미지를 뗐습니다(태그는 그대로입니다).";
        Commit("이미지 떼기");
    }

    /// <summary>카드 ⋯ [이 카드 다시 분석]: 저장해 둔 점수로 이 카드 이미지의 태그를 다시 넣는다(모델은 다시 돌리지 않는다).
    /// 레시피 어디에도 없는 태그(손으로 지운 것)의 고정 표시를 풀어 되살리고, 다른 자리로 옮긴 태그는 그대로 둔다.</summary>
    internal void ReanalyzeCard(int slotIndex, int altOrdinal, int groupIndex)
    {
        var recipe = Document.Recipe;
        var meta = Document.Meta;
        var card = ((AlternativeSlot)recipe.Slots[slotIndex]).Groups[groupIndex];
        var link = meta.SceneLinks.FirstOrDefault(l => ReferenceEquals(SceneLinks.Resolve(recipe, l), card));
        var image = link is null ? null : meta.Images.FirstOrDefault(i => i.Id == link.ImageId);
        if (image is null) { StatusText = "이 카드에는 분석한 이미지가 없습니다."; return; }

        var present = CandidateKeys.Collect(AllRecipeRaws(Context));
        float threshold = meta.Settings.Threshold;
        foreach (var tag in image.General.Where(kv => kv.Value > threshold).Select(kv => kv.Key))
        {
            var keys = CandidateKeys.Of(tag).ToList();
            if (keys.Any(present.Contains)) continue;
            meta.PinnedTags.ExceptWith(keys);
            meta.Excluded.RemoveAll(e => CandidateKeys.Of(e.Tag).Any(keys.Contains));
        }
        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings, Context);
        StatusText = $"'{card.Label}'을(를) 저장해 둔 점수로 다시 나눴습니다.";
        Commit("카드 다시 분석");
    }

    // ───────────── 연결 없는 이미지 ─────────────

    [RelayCommand]
    private void ShowOrphans() => OrphanImagesWindow.Show(OwnerWindow, this);

    internal IReadOnlyList<AnalyzedImage> OrphanImages() => SceneLinks.Orphans(Document.Recipe, Document.Meta);

    /// <summary>[카드에 붙이기…]: 카드를 골라 이미지를 잇는다. 붙였으면 true.</summary>
    internal bool AttachOrphan(AnalyzedImage image)
    {
        var cards = SceneBundles.SelectMany(b => b.Cards).ToList();
        if (cards.Count == 0) { StatusText = "붙일 장면 카드가 없습니다. 먼저 [+ 빈 장면]으로 카드를 만드세요."; return false; }
        var card = ListPickerWindow.Pick(OwnerWindow, cards, c => c.TargetName, $"'{image.DisplayName}'을(를) 붙일 장면", "붙이기");
        if (card is null) return false;
        Document.Meta.SceneLinks.RemoveAll(l => l.AltOrdinal == card.AltOrdinal && l.GroupIndex == card.GroupIndex);
        Document.Meta.SceneLinks.Add(new SceneLink(card.AltOrdinal, card.GroupIndex, card.Label, image.Id));
        StatusText = $"'{image.DisplayName}'을(를) '{card.TargetName}'에 붙였습니다.";
        Commit("이미지 붙이기");
        return true;
    }

    /// <summary>[지우기]: 분석 기록에서 뺀다(태그와 썸네일 파일은 그대로 — 되돌리기로 살릴 수 있게).</summary>
    internal void DeleteOrphan(AnalyzedImage image)
    {
        if (Document.Meta.Images.RemoveAll(i => i.Id == image.Id) == 0) return;
        StatusText = $"이미지 '{image.DisplayName}'을(를) 지웠습니다(Ctrl+Z로 되돌리기).";
        Commit("이미지 지우기");
    }

    // ───────────── 임시 저장 ─────────────

    /// <summary>화면이 붙을 때마다(탭을 오갈 때마다) 불린다. 처음 한 번만 임시 저장본 복원을 묻는다.</summary>
    internal void OnViewShown()
    {
        if (_draftOffered) return;
        _draftOffered = true;
        OfferDraftRestore();
    }

    /// <summary>처음 한 번: 지난번에 저장하지 않은 작업대 내용이 있으면 복원할지 묻는다.</summary>
    private void OfferDraftRestore()
    {
        WorkbenchDraft? draft = null;
        try { draft = WorkbenchStore.LoadDraft(AppPaths.WorkbenchDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            AppLog.Exception("작업대 임시 저장 읽기 실패", ex);
        }
        if (draft is not null)
        {
            int choice = ChoiceDialog.Ask(OwnerWindow, "컨셉 작업대",
                $"지난번 작업대 내용('{draft.Recipe.Name}')이 저장되지 않았습니다. 복원할까요?", cancelIndex: 1, "복원", "버리기");
            if (choice == 0)
            {
                Load(WorkbenchDocument.FromDraft(draft));
                StatusText = "지난번 작업대 내용을 복원했습니다. 저장해야 라이브러리에 들어갑니다.";
            }
            else
            {
                DeleteDraft();
                ReleaseLeftovers(draft.Recipe.Id);
            }
        }
        _draftsEnabled = true;
    }

    private void SaveDraft()
    {
        if (_closed || Document.ChangeCount == 0) return;
        try
        {
            WorkbenchStore.SaveDraft(AppPaths.WorkbenchDir,
                new WorkbenchDraft(WorkbenchDocument.Clone(Document.Recipe), Document.Meta, Document.OriginalJson));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = "⚠ 임시 저장 실패 — " + ex.Message;
        }
    }

    private void DeleteDraft()
    {
        _draftTimer?.Stop();
        try { WorkbenchStore.DeleteDraft(AppPaths.WorkbenchDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Exception("작업대 임시 저장 지우기 실패", ex);
        }
    }

    /// <summary>[버리기]를 골랐을 때: 그 변경의 임시 저장도 지운다(다음에 복원하자고 묻지 않게).</summary>
    private bool DiscardChanges()
    {
        DeleteDraft();
        return true;
    }

    /// <summary>앱을 닫을 때(메인 창이 닫힌 뒤): 분석을 멈추고, 남길 변경이 없으면 임시 저장도 지운다(버리기를 골랐으면 이미 지웠다).
    /// 백업 복원으로 다시 시작하는 중이면 파일은 건드리지 않는다(방금 되돌린 것을 지우지 않게).</summary>
    internal void Shutdown()
    {
        _closed = true;
        _analysisCts?.Cancel();
        StopBackgroundWork();
        _draftTimer?.Stop();
        if (AppWriteGuard.Frozen) return;
        if (Document.ChangeCount == 0) DeleteDraft();
        ReleaseLeftovers(Document.Recipe.Id);
    }

    // ───────────── 남은 썸네일 정리 ─────────────

    /// <summary>문서를 내려놓을 때(다른 레시피 열기 · 새로 · 창 닫기 · 다른 이름으로 저장한 뒤 예전 Id):
    /// 저장된 기록이 가리키는 썸네일만 남긴다. 라이브러리에 없는 레시피(저장 안 한 새 컨셉 · 지운 레시피 — 사본이 보관함에 있다)면 폴더째 지운다.
    /// 임시 저장본이 그 레시피를 가리키거나(복원에 필요) 기록이 손상돼 읽을 수 없으면 건드리지 않는다.</summary>
    private void ReleaseLeftovers(string recipeId)
    {
        var root = AppPaths.WorkbenchDir;
        try
        {
            if (WorkbenchStore.LoadDraft(root)?.Recipe.Id == recipeId) return;
            if (_main.SavedRecipes.All(r => r.Id != recipeId)) { WorkbenchStore.DeleteAll(root, recipeId); return; }
            var meta = WorkbenchStore.LoadMeta(root, recipeId);
            if (meta is null && WorkbenchStore.MetaExists(root, recipeId)) return;
            WorkbenchStore.PruneThumbnails(root, recipeId, meta?.Images.Select(i => i.Id).ToList() ?? new List<string>());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Exception("작업대 남은 썸네일 정리 실패", ex);
        }
    }

    /// <summary>라이브러리에서 지운 레시피의 부가 파일을 지운다(사본이 보관함에 있다). 지금 열려 있는 레시피는 건드리지 않는다 — 내려놓을 때 정리된다.</summary>
    internal void DropFilesOf(string recipeId)
    {
        if (Document.Recipe.Id != recipeId) ReleaseLeftovers(recipeId);
    }

    /// <summary>창을 닫았거나 다른 레시피를 열어 넣지 못한 분석 결과: 그 썸네일을 지우고, 이미 내려놓은 레시피의 폴더도 다시 정리한다
    /// (분석이 끝나기 전에 정리가 먼저 돌았을 수 있다).</summary>
    private void DiscardResults(string recipeId, IEnumerable<AnalyzedImage> images)
    {
        DeleteThumbnails(recipeId, images);
        ReleaseLeftovers(recipeId);
    }

    /// <summary>넣지 않고 버린 분석 결과의 썸네일.</summary>
    private static void DeleteThumbnails(string recipeId, IEnumerable<AnalyzedImage> images)
    {
        foreach (var image in images)
        {
            try
            {
                var path = WorkbenchStore.ThumbPath(AppPaths.WorkbenchDir, recipeId, image.Id);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                AppLog.Exception("버린 분석의 썸네일 지우기 실패", ex);
            }
        }
    }
}
