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
using DanbooruTagGen.Tagging;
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
        // 엄한 것부터. 새 컨셉은 '전부'(설계 2026-12-27 P — SplitSettings.NewConcept)
        new RatioChoice("전부", 1.0), new RatioChoice("절반 이상", 0.5), new RatioChoice("3분의 1 이상", 1.0 / 3),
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
        RefreshSimilarNotice();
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

    /// <summary>분석하는 동안 문서를 떠나려 할 때([＋ 새 컨셉] · [열기…] · [◀ 이전] · [다음 ▶] · 앱 닫기): 멈추고 끝난 것까지 넣을지 묻는다. 예전엔 묻지 않고 떠나서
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

    /// <summary>분석해서 넣는다. 끝나길 기다리지 않고 끝난 그림부터 화면에 채운다(<see cref="ImagePlacer"/>).
    /// 이미 있는 것과 똑같은 그림은 건너뛰고, 다 넣은 뒤 거의 같은 그림이 있는지 뒤에서 찾는다. <paramref name="allowSame"/>이면 둘 다 하지 않는다.</summary>
    internal async Task AnalyzeFilesCoreAsync(IReadOnlyList<string> paths, int altOrdinal, bool allowSame = false)
    {
        var placer = new ImagePlacer(this, altOrdinal);
        var result = await RunAnalysisAsync(paths, placer, allowSame);
        if (result is not { } r) return;
        StatusText = Summary(r.Images.Count, r.Failures, r.Same.Count, r.Cancelled);
        ShowSkippedSame(r.Same, altOrdinal);
        if (r.Images.Count > 0 && !allowSame) SimilarSearch = NoticeSimilarAsync(r.Images.Select(i => i.Id).ToHashSet(StringComparer.Ordinal));
        ReportFailures(r.Failures);
    }

    /// <summary>끝난 그림을 몇 초마다 작업대에 채운다. 넣을 때마다 "넣기 전" 상태에서 지금까지 끝난 그림을 모두 다시 넣어 앞의 것을 갈아 끼우므로,
    /// 마지막 모습이 한꺼번에 넣은 것과 같고 되돌리기도 한 번이다. 그 사이 사용자가 고쳤으면 고친 것 위에 새로 끝난 그림만 더한다(되돌리기 단계가 나뉜다).
    /// 나누는 계산은 뒤에서 하고 화면은 결과만 받는다.</summary>
    private sealed class ImagePlacer(WorkbenchViewModel owner, int altOrdinal)
    {
        private static readonly TimeSpan Every = TimeSpan.FromSeconds(2);
        /// <summary>화면을 다시 만드는 데 걸린 시간의 이만큼은 쉰다 — 카드가 수백 장이어도 화면이 바쁜 때가 열에 하나를 넘지 않게.</summary>
        private const int RestTimes = 10;

        private readonly string _recipeId = owner.Document.Recipe.Id;
        private WorkbenchDocument _document = owner.Document;
        private readonly List<(int Step, HashSet<string> Ids)> _steps = new();
        private readonly System.Diagnostics.Stopwatch _sinceLast = System.Diagnostics.Stopwatch.StartNew();
        private TimeSpan _wait = Every;
        private Task _placing = Task.CompletedTask;

        private bool Usable => !owner._closed && owner.Document.Recipe.Id == _recipeId;

        /// <summary>때가 됐고 사용자가 무엇을 하는 중이 아니면 뒤에서 넣기 시작한다(기다리지 않는다).</summary>
        public void PlaceSoon(IReadOnlyList<AnalyzedImage> finished)
        {
            if (_sinceLast.Elapsed < _wait || !_placing.IsCompleted || IsUserBusy()) return;
            _placing = PlaceAsync(finished.ToList(), waitForUser: true);
        }

        /// <summary>끝난 것을 모두 넣는다. 만드는 사이 사용자가 고쳤으면 고친 것 위에 다시 만든다.</summary>
        public async Task PlaceAllAsync(IReadOnlyList<AnalyzedImage> finished)
        {
            await _placing;
            while (Usable && !await PlaceAsync(finished, waitForUser: false)) { }
        }

        /// <summary>넣었거나 넣을 것이 없으면 true, 그 사이 문서가 바뀌어 못 넣었으면 false.</summary>
        private async Task<bool> PlaceAsync(IReadOnlyList<AnalyzedImage> finished, bool waitForUser)
        {
            var document = owner.Document;
            if (!ReferenceEquals(document, _document)) _steps.Clear();   // 같은 레시피를 다시 열었다 — 단계 번호가 처음부터다
            _document = document;
            int top = _steps.Count > 0 ? _steps[^1].Step : 0;
            bool swap = document.CanReplace(top);
            var placed = _steps.Where(s => document.Has(s.Step) && !(swap && s.Step == top)).SelectMany(s => s.Ids).ToHashSet(StringComparer.Ordinal);
            if (!swap) placed.UnionWith(document.Meta.Images.Select(i => i.Id));
            var batch = finished.Where(i => !placed.Contains(i.Id)).ToList();
            if (batch.Count == 0 || (swap && batch.Count == _steps[^1].Ids.Count)) return true;

            var ctx = owner.Context with { PoolsById = owner._main.PoolSnapshot() };
            var make = document.Prepare($"이미지 {batch.Count}장 분석", (recipe, meta) => WorkbenchAssembler.AddAnalyzed(recipe, meta, batch, altOrdinal, ctx), top);
            var made = await Task.Run(make);
            if (!Usable) return true;
            if (waitForUser && IsUserBusy()) return false;   // 만드는 사이 글을 치기 시작했다 — 다음 차례에
            if (!ReferenceEquals(owner.Document, document) || document.Apply(made) is not { } step) return false;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            if (swap) _steps.RemoveAt(_steps.Count - 1);
            _steps.Add((step, batch.Select(i => i.Id).ToHashSet(StringComparer.Ordinal)));
            owner.AfterChange();
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);   // 화면 배치까지 잰다
            _wait = TimeSpan.FromTicks(Math.Max(Every.Ticks, watch.Elapsed.Ticks * RestTimes));
            _sinceLast.Restart();
            return true;
        }

        /// <summary>글을 치는 중 · 끌거나 누르고 있음 · 메뉴나 대화 상자가 열림. 이때 화면을 다시 만들면 치던 글이나 고르던 것이 사라진다.</summary>
        private static bool IsUserBusy() =>
            System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed
            || System.Windows.Input.Mouse.Captured is not null
            || System.Windows.Interop.ComponentDispatcher.IsThreadModal
            || System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox { IsReadOnly: false, Text.Length: > 0 };
    }

    /// <param name="Same">똑같은 그림이 이미 있어 건너뛴 파일.</param>
    private sealed record AnalysisResult(List<AnalyzedImage> Images, List<string> Failures, List<string> Same, bool Cancelled);

    /// <summary>모델 준비 → 이미지마다 차례로 분석 + 썸네일. 원본은 한 번만 읽고, 분석하는 동안 다음 그림을 미리 읽어 둔다. 화면은 막지 않는다.
    /// <paramref name="placer"/>를 주면 끝나는 대로 작업대에 넣고, <paramref name="allowSame"/>이 아니면 이미 있는 것과 똑같은 그림은 분석하지 않고 건너뛴다.
    /// 결과를 넣을 수 없게 됐으면(다른 레시피를 열었거나 창을 닫음) null.</summary>
    private async Task<AnalysisResult?> RunAnalysisAsync(IReadOnlyList<string> paths, ImagePlacer? placer = null, bool allowSame = false)
    {
        if (IsAnalyzing) { StatusText = AlreadyAnalyzing; return null; }
        if (!ModelSetupDialog.EnsureReady(OwnerWindow, _tagger)) { StatusText = "태그 분석 모델이 준비되지 않아 분석하지 않았습니다."; return null; }

        var recipeId = Document.Recipe.Id;
        var images = new List<AnalyzedImage>();
        var failures = new List<string>();
        var same = new List<string>();
        var known = placer is null || allowSame ? null : Document.Meta.Images.Select(i => i.PixelHash).OfType<string>().ToHashSet(StringComparer.Ordinal);
        bool cancelled = false;
        string? modelProblem = null;
        using var cts = new CancellationTokenSource();
        _analysisCts = cts;
        IsAnalyzing = true;
        using var job = _main.Progress.Begin(WorkKind.ImageImport, "이미지 분석", CancelAnalysisCommand);
        job.Phase("이미지 분석", paths.Count);
        Task<(PixelBuffer Pixels, string Hash)>? ahead = null;
        try
        {
            for (int i = 0; i < paths.Count; i++)
            {
                var path = paths[i];
                AnalysisText = $"분석 중 {i + 1}/{paths.Count} — {Path.GetFileName(path)}";
                try
                {
                    var reading = ahead ?? ReadPicture(path, cts.Token);
                    ahead = i + 1 < paths.Count ? ReadPicture(paths[i + 1], cts.Token) : null;
                    var (pixels, hash) = await reading;
                    if (known?.Contains(hash) == true) { same.Add(path); continue; }
                    var image = await _tagger.AnalyzeAsync(path, pixels, cts.Token);
                    image.PixelHash = hash;
                    image.SourcePath = Path.GetFullPath(path);   // 문장 분석이 원본 해상도로 다시 읽는다
                    var thumb = WorkbenchStore.ThumbPath(AppPaths.WorkbenchDir, recipeId, image.Id);
                    await Task.Run(() => ImageLoader.SaveThumbnail(pixels, path, thumb), cts.Token);
                    images.Add(image);
                    known?.Add(hash);
                    OnPropertyChanged(nameof(DeviceText));
                    placer?.PlaceSoon(images);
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
                finally { job.Report(i + 1); }
            }
        }
        catch (OperationCanceledException) { cancelled = true; }
        catch (ObjectDisposedException) when (_closed) { cancelled = true; }   // 분석 중에 창을 닫음
        finally
        {
            try { if (placer is not null) await placer.PlaceAllAsync(images); }
            finally
            {
                _analysisCts = null;
                IsAnalyzing = false;
                AnalysisText = "";
                job.Dispose();   // 뒤에 확인 창이 뜰 수 있다 — 끝난 일을 도는 것처럼 두지 않는다
                // 분석은 가끔 짧게 쓰므로 끝나면 바로 내려놓는다 — 세션이 VRAM(GPU 메모리) 1~2 GB를 계속 차지하지 않게.
                _tagger.ReleaseSession();
            }
        }
        if (_closed) { DiscardUnplaced(recipeId, images); return null; }
        if (modelProblem is not null)
        {
            StatusText = "태그 분석 모델을 쓰지 못해 분석을 멈췄습니다 — " + modelProblem;
            if (ModelSetupDialog.Repair(OwnerWindow, _tagger, modelProblem))
                StatusText = "태그 분석 모델을 다시 준비했습니다. 이미지를 다시 넣어 주세요.";
            if (images.Count == 0) return null;
        }
        if (Document.Recipe.Id != recipeId)
        {
            DiscardUnplaced(recipeId, images);
            StatusText = "분석하는 동안 다른 레시피를 열어서 결과를 넣지 않았습니다.";
            return null;
        }
        return new AnalysisResult(images, failures, same, cancelled);
    }

    /// <summary>그림을 뒤에서 읽고 지문을 낸다. 기다리지 않고 버려도(멈춤) 오류가 떠돌지 않게 한다.</summary>
    private static Task<(PixelBuffer Pixels, string Hash)> ReadPicture(string path, CancellationToken ct)
    {
        var reading = Task.Run(() =>
        {
            var pixels = ImageLoader.Decode(path);
            return (pixels, SimilarPictures.Fingerprint(pixels.Width, pixels.Height, pixels.Bgra));
        }, ct);
        reading.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return reading;
    }

    private static string Summary(int done, IReadOnlyList<string> failures, int same, bool cancelled)
    {
        var text = done > 0 ? $"이미지 {done}장을 분석해 넣었습니다." : "분석해 넣은 이미지가 없습니다.";
        if (same > 0) text += $" 똑같은 그림 {same}장은 건너뛰었습니다.";
        if (failures.Count > 0) text += $" {failures.Count}장 실패.";
        if (cancelled) text += " 도중에 멈췄습니다(끝난 것만 넣었습니다).";
        return text;
    }

    private void ReportFailures(IReadOnlyList<string> failures)
    {
        if (failures.Count == 0) return;
        ChoiceDialog.Ask(OwnerWindow, "분석하지 못한 것",
            $"{failures.Count}건:\n" + string.Join("\n", failures.Take(15)) + (failures.Count > 15 ? $"\n… 외 {failures.Count - 15}건" : ""),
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

    /// <summary>카드 ⋯ [이미지 떼기] · 고른 카드 [이미지 떼기](설계 2026-12-26 J — 수백 장도 되돌리기 한 번): 연결만 끊는다. 태그는 그대로,
    /// 이미지는 "연결 없는 이미지"로 남아 다른 카드에 붙이거나 지울 수 있다.</summary>
    internal void DetachCardImages(int slotIndex, IReadOnlyList<int> groupIndexes)
    {
        var groups = ((AlternativeSlot)Document.Recipe.Slots[slotIndex]).Groups;
        var cards = groupIndexes.Select(g => groups[g]).ToHashSet(ReferenceEqualityComparer.Instance);
        int removed = Document.Meta.SceneLinks.RemoveAll(l => SceneLinks.Resolve(Document.Recipe, l) is { } card && cards.Contains(card));
        if (removed == 0)
        {
            if (groupIndexes.Count > 1) StatusText = $"고른 카드 {groupIndexes.Count}장에 이어진 이미지가 없습니다.";
            return;
        }
        StatusText = groupIndexes.Count == 1 ? $"'{groups[groupIndexes[0]].Label}'에서 이미지를 뗐습니다(태그는 그대로입니다)."
            : $"카드에서 이미지 {removed}장을 뗐습니다(태그는 그대로 · 이미지는 '연결 없는 이미지'로 · Ctrl+Z로 한 번에 되돌리기).";
        Commit("이미지 떼기");
    }

    /// <summary>카드 ⋯ [이 카드 다시 분석] · 고른 카드 [저장한 점수로 다시 분석](설계 2026-12-26 J — 수백 장도 되돌리기 한 번): 저장해 둔 점수로 그 카드들 이미지의
    /// 태그를 다시 넣는다(모델은 다시 돌리지 않는다). 레시피 어디에도 없는 태그(손으로 지운 것)의 고정 표시를 풀어 되살리고, 다른 자리로 옮긴 태그는 그대로 둔다.</summary>
    internal void ReanalyzeCards(int slotIndex, IReadOnlyList<int> groupIndexes)
    {
        var recipe = Document.Recipe;
        var meta = Document.Meta;
        var groups = ((AlternativeSlot)recipe.Slots[slotIndex]).Groups;
        var imageOf = new Dictionary<AlternativeGroup, string>(ReferenceEqualityComparer.Instance);
        foreach (var link in meta.SceneLinks)
            if (SceneLinks.Resolve(recipe, link) is { } linked) imageOf.TryAdd(linked, link.ImageId);
        var images = meta.Images.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var cards = groupIndexes.Select(g => groups[g])
            .Select(card => (Card: card, Image: imageOf.TryGetValue(card, out var id) ? images.GetValueOrDefault(id) : null))
            .Where(p => p.Image is not null).ToList();
        if (cards.Count == 0)
        {
            StatusText = groupIndexes.Count == 1 ? "이 카드에는 분석한 이미지가 없습니다." : $"고른 카드 {groupIndexes.Count}장에 분석한 이미지가 없습니다.";
            return;
        }

        var present = CandidateKeys.Collect(AllRecipeRaws(Context));
        float threshold = meta.Settings.Threshold;
        foreach (var tag in cards.SelectMany(p => p.Image!.General.Where(kv => kv.Value > threshold).Select(kv => kv.Key)).Distinct())
        {
            var keys = CandidateKeys.Of(tag).ToList();
            if (keys.Any(present.Contains)) continue;
            meta.PinnedTags.ExceptWith(keys);
            meta.Excluded.RemoveAll(e => CandidateKeys.Of(e.Tag).Any(keys.Contains));
        }
        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings, Context);
        int none = groupIndexes.Count - cards.Count;
        StatusText = groupIndexes.Count == 1 ? $"'{cards[0].Card.Label}'을(를) 저장해 둔 점수로 다시 나눴습니다."
            : $"카드 {cards.Count}장을 저장해 둔 점수로 다시 나눴습니다" + (none > 0 ? $"(이미지 없는 {none}장은 그대로)" : "") + " — Ctrl+Z로 한 번에 되돌립니다.";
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

    /// <summary>[지우기]: 고른 이미지를 분석 기록에서 빼고 남은 그림으로 고정 태그를 다시 나눈다(설계 2026-12-26 J — 수백 장도 되돌리기 한 번,
    /// 2026-12-29 AF — 빼고도 다시 나누지 않아 뺀 그림의 몫이 고정에 남았다). 썸네일 파일은 그대로 — 되돌리기로 살릴 수 있게.
    /// 분석하는 동안에는 하지 않는다(들어오는 결과가 같은 문서를 다시 나눈다).</summary>
    internal void DeleteOrphans(IReadOnlyList<AnalyzedImage> images)
    {
        if (IsAnalyzing) { StatusText = "분석하는 동안에는 이미지를 지울 수 없습니다. 분석이 끝나거나 멈춘 뒤에 하세요."; return; }
        var ids = images.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var gone = Document.Meta.Images.Where(i => ids.Contains(i.Id)).ToList();
        if (gone.Count == 0) return;
        WorkbenchAssembler.ForgetImages(Document.Recipe, Document.Meta, gone.Select(i => i.Id).ToHashSet(StringComparer.Ordinal), Context);
        StatusText = (gone.Count == 1 ? $"이미지 '{gone[0].DisplayName}'을(를) 지웠습니다" : $"이미지 {gone.Count}장을 지웠습니다") +
                     " — 남은 그림으로 고정 태그를 다시 나눴습니다(Ctrl+Z로 한 번에 되돌리기).";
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

    /// <summary>뒤에서 쓰고 있는 임시 저장. 실패하면 그 까닭, 됐으면 null. 예외를 던지지 않는다.</summary>
    private Task<string?> _draftWrite = Task.FromResult<string?>(null);

    /// <summary>읽은 그림이 아직 되돌리기 단계로 남지 않았다(문장 분석이 도는 중) — 다른 변경이 없어도 임시 저장한다.</summary>
    private bool _hasLooseReadings;

    /// <summary>지금 내용을 찍어 뒤에서 쓴다 — 이미지 수백 장 컨셉은 쓰는 데 수백 ms라, 편집할 때마다 화면이 멈칫했다.
    /// 앞의 것을 아직 쓰고 있으면 조금 뒤에 다시 한다(차례가 뒤집혀 옛 내용이 남지 않게).</summary>
    private async void SaveDraft()
    {
        if (_closed || !_draftsEnabled || AppWriteGuard.Frozen || (Document.ChangeCount == 0 && !_hasLooseReadings)) return;
        if (!_draftWrite.IsCompleted) { Restart(ref _draftTimer, DraftDelay, SaveDraft); return; }
        var build = Document.CaptureDraft();
        var write = _draftWrite = Task.Run(() =>
        {
            try { WorkbenchStore.SaveDraft(AppPaths.WorkbenchDir, build()); return null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
            catch (Exception ex) { AppLog.Exception("작업대 임시 저장 실패", ex); return ex.Message; }
        });
        if (await write is { } problem && !_closed) StatusText = "⚠ 임시 저장 실패 — " + problem;
    }

    /// <summary>쓰고 있는 임시 저장이 끝나길 기다린다. 그 파일을 읽거나 지우기 전, 앱을 닫기 전에 부른다.</summary>
    internal void WaitForDraftWrite() => _draftWrite.Wait();

    private void DeleteDraft()
    {
        _draftTimer?.Stop();
        WaitForDraftWrite();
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
        WaitForDraftWrite();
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
        WaitForDraftWrite();
        try
        {
            if (WorkbenchStore.LoadDraftRecipeId(root) == recipeId) return;
            if (_main.SavedRecipes.All(r => r.Id != recipeId)) { WorkbenchStore.DeleteAll(root, recipeId); return; }
            var ids = WorkbenchStore.LoadImageIds(root, recipeId);
            if (ids is null && WorkbenchStore.MetaExists(root, recipeId)) return;
            WorkbenchStore.PruneThumbnails(root, recipeId, ids?.ToList() ?? new List<string>());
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
    /// (분석이 끝나기 전에 정리가 먼저 돌았을 수 있다). 작업대에 이미 넣은 그림은 임시 저장본이 가리키므로 남긴다.</summary>
    private void DiscardUnplaced(string recipeId, IEnumerable<AnalyzedImage> images)
    {
        var placed = Document.Recipe.Id == recipeId ? Document.Meta.Images.Select(i => i.Id).ToHashSet(StringComparer.Ordinal) : new HashSet<string>();
        DeleteThumbnails(recipeId, images.Where(i => !placed.Contains(i.Id)));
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
