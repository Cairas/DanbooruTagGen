using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Tags;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>컨셉 작업대(메인 창의 한 탭). 레시피의 깊은 복사본(<see cref="WorkbenchDocument"/>)을 고치고, 편집마다 문서에 기록한 뒤 화면을 다시 만든다.
/// 화면(보드·표·미리보기)의 자식 VM은 편집마다 문서에 다시 맞춘다 — 값은 늘 문서에서 새로 읽고, 보드에서 안 바뀐 줄 · 카드 · 칩은 만들어 둔 VM을 다시 쓴다.</summary>
public sealed partial class WorkbenchViewModel : ObservableObject
{
    private const string NewConceptName = "새 컨셉";

    private readonly MainViewModel _main;
    private TaggerService _tagger;
    private readonly LlmService _llm;

    public WorkbenchViewModel(MainViewModel main, TaggerService tagger, LlmService llm)
    {
        _main = main;
        _tagger = tagger;
        _llm = llm;
        Document = WorkbenchDocument.CreateNew(NewConceptName);
        Rebuild();
    }

    private Window? _ownerWindow;

    /// <summary>대화 상자의 주인 창(화면이 붙을 때 넣는다). 화면이 아직 없으면 메인 창.</summary>
    public Window? OwnerWindow
    {
        get => _ownerWindow ?? Application.Current?.MainWindow;
        set => _ownerWindow = value;
    }

    public WorkbenchDocument Document { get; private set; }

    public TagDatabase? TagDb => _main.TagDb;

    internal MainViewModel Main => _main;
    /// <summary>태그 분석. 화면 점검만 바꿔 끼운다(모델 없이 돌리려고).</summary>
    internal TaggerService Tagger { get => _tagger; set => _tagger = value; }
    internal LlmService Llm => _llm;

    [ObservableProperty] private string _changeText = "";
    [ObservableProperty] private string _statusText = "";

    /// <summary>작업 결과 문장은 메인 창 상태 표시줄에 낸다(작업대는 탭이라 따로 상태 줄이 없다).</summary>
    partial void OnStatusTextChanged(string value)
    {
        if (value.Length > 0) _main.Status = value;
    }

    public string RecipeName
    {
        get => Document.Recipe.Name;
        set
        {
            var name = (value ?? "").Trim();
            if (name.Length == 0 || name == Document.Recipe.Name) { OnPropertyChanged(); return; }
            Document.Recipe.Name = name;
            Commit("이름 바꾸기");
        }
    }

    /// <summary>[🔞] 버튼: 이름 앞의 🔞 표시(라이브러리 · 일괄 생성의 성인 보기가 이것과 태그 내용으로 가린다).
    /// 떼면 이름이 비는 경우(이름이 🔞뿐)는 바꾸지 않고 버튼만 원래대로 돌린다.</summary>
    public bool HasAdultMark
    {
        get => AdultMark.HasMark(Document.Recipe.Name);
        set
        {
            var current = Document.Recipe.Name;
            var name = value ? AdultMark.Add(current) : AdultMark.Remove(current);
            if (name.Length == 0 || name == current) { OnPropertyChanged(); return; }
            Document.Recipe.Name = name;
            Commit(value ? "🔞 표시 붙이기" : "🔞 표시 떼기");
        }
    }

    internal const string AdultMarkTipText = "성인 레시피 표시 — 이름 앞에 🔞를 붙이거나 뗍니다. 레시피 라이브러리와 일괄 생성의 성인 보기가 이 표시와 태그 내용으로 가립니다.";

    /// <summary>태그(고정 · 장면 · 축 · 풀, 안전 태그 nsfw · explicit 포함)로는 성인 내용인데 이름에 🔞가 없다 — [🔞]를 눈에 띄게 한다(사용자 지적 2026-12-28 Q).</summary>
    public bool AdultUnmarked => !AdultMark.HasMark(Document.Recipe.Name)
        && AdultMark.IsAdult(Document.Recipe, LookupOverride ?? _main.TagInfo, _main.Pools);

    public string AdultMarkTip => AdultUnmarked
        ? "태그에 성인 내용이 있는데 이름에 🔞 표시가 없습니다 — 눌러서 붙이세요(라이브러리 · 일괄 생성의 성인 보기는 표시가 없어도 태그로 가립니다).\n" + AdultMarkTipText
        : AdultMarkTipText;

    /// <summary>메인 창 탭 머리글. 저장 안 된 변경이 있으면 •를 붙인다(다른 탭에 있어도 보이게).</summary>
    public string TabHeader => Document.ChangeCount > 0 ? "  컨셉 작업대 •  " : "  컨셉 작업대  ";

    /// <summary>화면 점검이 끼우는 태그 사전(점검 환경의 사전에는 한국어 분류가 없어 축 종류를 못 읽는다). 평소에는 null.</summary>
    internal Core.Generation.ITagLookup? LookupOverride { get; set; }

    /// <summary>판단·조립에 쓰는 바깥 정보. 풀 목록은 작업 중에도 바뀔 수 있어 쓸 때마다 만든다(머리 모양 풀 하나라 싸다).</summary>
    internal WorkbenchContext Context => new(
        LookupOverride ?? _main.TagInfo ?? EmptyLookup.Instance,
        TagJudge.AppearanceKeys(_main.Pools),
        _main.Pools.ToDictionary(p => p.Id));

    private sealed class EmptyLookup : Core.Generation.ITagLookup
    {
        public static readonly EmptyLookup Instance = new();
        public Tag? Lookup(string tagName) => null;
    }

    /// <summary>편집 하나가 끝났을 때. 기록 → 화면 다시 만들기.</summary>
    internal void Commit(string description)
    {
        Document.Commit(description);
        AfterChange();
    }

    /// <summary>문서가 바뀐 뒤(편집·되돌리기·열기) 화면 전체를 다시 맞춘다.</summary>
    private void AfterChange()
    {
        Rebuild();
        RefreshChangeState();
    }

    /// <summary>저장 여부에 걸린 표시만 맞춘다(변경 수 · 탭 이름 · 명령 상태). 저장은 문서 내용을 바꾸지 않으므로 보드는 다시 만들지 않는다 —
    /// 카드가 수백 장인 컨셉에서 저장할 때마다 보드 전체를 다시 그려 화면이 십수 초 멎었다.</summary>
    private void RefreshChangeState()
    {
        ChangeText = Document.ChangeCount > 0 ? $"· 저장 안 된 변경 {Document.ChangeCount}" : "";
        OnPropertyChanged(nameof(RecipeName));
        OnPropertyChanged(nameof(HasAdultMark));
        OnPropertyChanged(nameof(AdultUnmarked));
        OnPropertyChanged(nameof(AdultMarkTip));
        OnPropertyChanged(nameof(TabHeader));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        EmptyCommand.NotifyCanExecuteChanged();
        RefreshPlace();
    }

    /// <summary>라이브러리 차례 표시와 [◀ 이전] · [다음 ▶]을 지금 라이브러리에 맞춘다 — 저장 · 열기 뒤, 탭에 돌아올 때(라이브러리는 다른 곳에서도 바뀐다).</summary>
    internal void RefreshPlace()
    {
        OnPropertyChanged(nameof(PlaceText));
        OpenPreviousCommand.NotifyCanExecuteChanged();
        OpenNextCommand.NotifyCanExecuteChanged();
    }

    private void Load(WorkbenchDocument document)
    {
        var leaving = Document.Recipe.Id;
        Document = document;
        ResetViewState();
        if (leaving != document.Recipe.Id) _thumbCache.Clear();
        AfterChange();
        if (leaving != document.Recipe.Id) ReleaseLeftovers(leaving);
    }

    /// <summary>지금 문서를 떠나도 되는가: 도는 분석을 마무리하고, 저장 안 된 변경을 묻는다.</summary>
    private async Task<bool> ReadyToLeaveAsync()
    {
        if (!IsOpening) return await FinishAnalysisAsync() && ConfirmDiscard();
        StatusText = "앞에 고른 레시피를 여는 중입니다. 열린 뒤에 다시 하세요.";
        return false;
    }

    [RelayCommand]
    private async Task New()
    {
        if (!await ReadyToLeaveAsync()) return;
        Load(WorkbenchDocument.CreateNew(NewConceptName));
        StatusText = "새 컨셉을 시작했습니다. 참고 이미지를 더하거나 태그를 직접 넣으세요.";
    }

    [RelayCommand]
    private async Task Open()
    {
        if (!await ReadyToLeaveAsync()) return;
        if (ListPickerWindow.Pick(OwnerWindow, _main.SavedRecipes,
                r => string.IsNullOrWhiteSpace(r.Category) ? r.Name : $"{r.Name}  ·  {r.Category}", "레시피 열기", "열기") is { } recipe)
            await OpenStoredAsync(recipe);
    }

    /// <summary>지금 컨셉이 라이브러리(<see cref="MainViewModel.SavedRecipes"/> — [열기…] 목록과 같은 차례)에서 몇 번째인가. 없으면(새 컨셉 · 지워진 것) -1.</summary>
    private int Place() => _main.SavedRecipes.FindIndex(r => r.Id == Document.Recipe.Id);

    /// <summary>제목줄의 차례("12 / 240"). 라이브러리에 없는 컨셉은 빈 글.</summary>
    public string PlaceText => Place() is var at and >= 0 ? $"{at + 1} / {_main.SavedRecipes.Count}" : "";

    /// <summary>[◀ 이전](사용자 요청 2026-12-27): 라이브러리 차례로 앞 레시피를 연다.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenPrevious))]
    private Task OpenPrevious() => OpenNeighborAsync(-1);

    /// <summary>[다음 ▶]: 라이브러리 차례로 뒤 레시피를 연다.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenNext))]
    private Task OpenNext() => OpenNeighborAsync(+1);

    private bool CanOpenPrevious() => Place() > 0;

    private bool CanOpenNext() => Place() is var at and >= 0 && at < _main.SavedRecipes.Count - 1;

    /// <summary>앞 · 뒤 레시피를 연다. 저장 안 된 변경은 [열기…]처럼 먼저 묻는다. 그 사이 라이브러리가 바뀌어 갈 곳이 없으면 열지 않고 알린다.</summary>
    private async Task OpenNeighborAsync(int step)
    {
        int at = Place(), to = at + step;
        if (at < 0 || to < 0 || to >= _main.SavedRecipes.Count)
        {
            StatusText = at < 0 ? "이 컨셉은 레시피 라이브러리에 없습니다 — 저장하거나 [열기…]로 고르세요." : step < 0 ? "첫 레시피입니다." : "마지막 레시피입니다.";
            RefreshPlace();
            return;
        }
        var target = _main.SavedRecipes[to];
        if (!await ReadyToLeaveAsync()) return;
        await OpenStoredAsync(target);
    }

    /// <summary>바깥(라이브러리 [작업대에서 열기])에서 연다. 저장 안 된 변경이 있으면 먼저 묻는다.</summary>
    public void RequestOpen(Recipe recipe) => OpenRecipeCommand.Execute(recipe);

    [RelayCommand]
    private async Task OpenRecipe(Recipe recipe)
    {
        if (recipe.Id == Document.Recipe.Id && Document.OriginalJson != null && Document.ChangeCount == 0) return;
        if (!await ReadyToLeaveAsync()) return;
        await OpenStoredAsync(recipe);
    }

    /// <summary>레시피를 여는 중인가. 이때 화면은 누를 수 없다 — 곧 바뀔 문서를 고치면 그 편집이 사라진다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private bool _isOpening;

    public bool CanEdit => !IsOpening;

    /// <summary>기록(이미지마다 점수 수백 개)을 읽고 문서를 만드는 것은 뒤에서 하고, 다 되면 화면을 바꾼다.</summary>
    private async Task OpenStoredAsync(Recipe stored)
    {
        var copy = WorkbenchDocument.Clone(stored);   // 뒤에서 읽는 동안 저장본이 바뀌어도 섞이지 않게
        string? problem;
        WorkbenchDocument document;
        IsOpening = true;
        try
        {
            using var job = _main.Progress.Begin(WorkKind.RecipeOpening, $"'{stored.Name}' 여는 중");
            (document, problem) = await Task.Run(() =>
            {
                WorkbenchMeta? meta = null;
                string? trouble = null;
                try
                {
                    meta = WorkbenchStore.LoadMeta(AppPaths.WorkbenchDir, copy.Id);
                    if (meta is null && WorkbenchStore.MetaExists(AppPaths.WorkbenchDir, copy.Id)) trouble = "기록 파일이 손상됐습니다(사본은 meta.json.bak). [도구 ▾ → 백업·복원]에서 되돌릴 수 있습니다.";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { trouble = ex.Message; }
                var opened = WorkbenchDocument.Open(copy, meta);
                try
                {
                    // 지난 문장 분석은 레시피를 저장하지 않아도 폴더에 남는다 — 기록 것보다 새로우면 그것을, 지운 뒤면 그보다 오래된 것은 버린다
                    opened.Meta.LastAnalysis = WorkbenchStore.PickAnalysis(AppPaths.WorkbenchDir, copy.Id, opened.Meta.LastAnalysis);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Exception("지난 문장 분석 읽기 실패", ex); }
                return (opened, trouble);
            });
        }
        finally { IsOpening = false; }
        if (_closed) return;
        Load(document);
        StatusText = problem is null
            ? $"'{stored.Name}'을(를) 열었습니다."
            : $"⚠ '{stored.Name}'의 작업대 기록(이미지 연결)을 읽지 못해 레시피만 열었습니다. 이대로 저장하면 이미지 연결이 사라집니다 — {problem}";
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (Document.Undo()) AfterChange();
    }

    private bool CanUndo() => Document.CanUndo;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        if (Document.Redo()) AfterChange();
    }

    private bool CanRedo() => Document.CanRedo;

    [RelayCommand]
    private void Save()
    {
        if (!IsOpening) TrySave();   // 여는 중에는 곧 사라질 앞 문서다
    }

    /// <summary>저장. 연 뒤에 저장본이 다른 곳에서 바뀌었으면(라이브러리 편집·프리셋 갱신·MCP 반영) 말없이 덮지 않고 묻는다.</summary>
    internal bool TrySave()
    {
        var stored = _main.SavedRecipes.FirstOrDefault(r => r.Id == Document.Recipe.Id);
        if (Document.StoredChanged(stored))
        {
            var what = stored is null ? "지워졌습니다" : "바뀌었습니다";
            int choice = ChoiceDialog.Ask(OwnerWindow, "저장",
                $"'{Document.Recipe.Name}'이(가) 작업대에서 연 뒤 다른 곳에서 {what}. 어떻게 할까요?",
                cancelIndex: 2, "덮어쓰기", "다른 이름으로 저장", "취소");
            if (choice == 2) return false;
            if (choice == 1) return TrySaveAs();
        }
        return WriteDocument(Document.Recipe);
    }

    [RelayCommand]
    private void SaveAs() => TrySaveAs();

    /// <summary>새 Id의 레시피로 저장하고, 작업대는 그 새 레시피를 이어서 연다(원래 레시피는 그대로 남는다).</summary>
    private bool TrySaveAs()
    {
        if (IsAnalyzing)
        {
            // 새 Id로 바뀌면 도는 분석의 결과가 들어갈 문서를 잃는다.
            StatusText = "분석하는 동안에는 다른 이름으로 저장할 수 없습니다. 분석이 끝나거나 멈춘 뒤에 하세요.";
            return false;
        }
        if (Views.NamePromptWindow.Ask("다른 이름으로 저장", "새 레시피 이름:", Document.Recipe.Name + " 사본", OwnerWindow) is not { } name) return false;
        var oldId = Document.Recipe.Id;
        var copy = WorkbenchDocument.Clone(Document.Recipe);
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = name;
        try { WorkbenchStore.CopyAll(AppPaths.WorkbenchDir, oldId, copy.Id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StatusText = "⚠ 썸네일을 새 이름으로 옮기지 못했습니다 — " + ex.Message;
        }
        var previous = Document;
        Document = WorkbenchDocument.Open(copy, previous.Meta);
        if (!WriteDocument(Document.Recipe))
        {
            // 저장하지 못했으면 원래 문서로 돌아간다 — 새 사본이 저장된 것처럼 보여 닫을 때 묻지 않는 일이 없게.
            Document = previous;
            AfterChange();
            ReleaseLeftovers(copy.Id);
            return false;
        }
        _thumbCache.Clear();   // 썸네일 폴더가 새 Id로 바뀌었다 — 옛 경로로 읽은 것은 다시 쓰지 않는다
        AfterChange();
        ReleaseLeftovers(oldId);
        return true;
    }

    /// <summary>라이브러리에 넣기 → 버전 기록·번들 되쓰기 → 부가 파일 → 기준 갱신.</summary>
    private bool WriteDocument(Recipe recipe)
    {
        try
        {
            var copy = WorkbenchDocument.Clone(recipe);
            _main.UpsertRecipe(copy);
            var bundleStatus = new RecipeSaveService(_main).WriteThrough(copy);
            WorkbenchStore.SaveMeta(AppPaths.WorkbenchDir, copy.Id, Document.Meta);
            Document.MarkSaved();
            AfterSaved();
            StatusText = bundleStatus ?? $"'{copy.Name}'을(를) 저장했습니다.";
            _main.Status = StatusText;
            RefreshChangeState();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StatusText = "⚠ 저장하지 못했습니다 — " + ex.Message;
            MessageBox.Show(OwnerWindow!, StatusText, "컨셉 작업대", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    /// <summary>열린 컨셉을 라이브러리에서 지운다(확인은 <see cref="MainViewModel.DeleteRecipe"/>가 묻는다). 지우면 저장 안 된 변경은 묻지 않고 버리고
    /// 새 컨셉으로 넘어간다 — 지운 컨셉을 띄워 두면 다음 저장이 되살린다. 순서: 임시 저장 → 새 컨셉 → 부가 파일.
    /// 임시 저장이 그 레시피를 가리키는 동안은 정리(ReleaseLeftovers)가 폴더를 건드리지 않으므로 먼저 지운다.</summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        var target = _main.SavedRecipes.FirstOrDefault(r => r.Id == Document.Recipe.Id) ?? Document.Recipe;
        if (!_main.DeleteRecipe(target, OwnerWindow)) return;
        CancelAnalysis();
        DeleteDraft();
        Load(WorkbenchDocument.CreateNew(NewConceptName));
        try { WorkbenchStore.DeleteAll(AppPaths.WorkbenchDir, target.Id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Exception("작업대 부가 파일 지우기 실패", ex);
        }
        StatusText = $"'{target.Name}'을(를) 삭제했습니다. 새 컨셉을 시작합니다.";
    }

    /// <summary>저장한 적 없는 새 컨셉은 지울 것이 없다([＋ 새 컨셉]으로 버린다).</summary>
    private bool CanDelete() => _main.SavedRecipes.Any(r => r.Id == Document.Recipe.Id);

    /// <summary>화면 점검이 [비우기…] 확인 창 대신 답한다(물은 글을 받는다). 평소에는 null.</summary>
    internal Func<string, bool>? EmptyConfirmOverride { get; set; }

    /// <summary>[비우기…](사용자 요청 2026-12-27 O "초기 상태로 가는 것"): 지금 컨셉의 장면 카드 · 축 · 고정 태그 · 이미지를 비워 새 컨셉처럼 만든다 —
    /// 이름 · 분류 · 라벨은 그대로, Ctrl+Z 한 번으로 모두 돌아온다(<see cref="WorkbenchDocument.Empty"/>). [＋ 새 컨셉]은 지금 것을 두고 따로 새로 연다.
    /// 분석하는 동안에는 하지 않는다 — 결과가 빈 컨셉에 들어간다.</summary>
    [RelayCommand(CanExecute = nameof(CanEmpty))]
    private void Empty()
    {
        if (IsOpening) return;
        if (IsAnalyzing) { StatusText = "분석하는 동안에는 비울 수 없습니다. 분석이 끝나거나 멈춘 뒤에 하세요."; return; }
        if (!CanEmpty()) return;
        var question = EmptyQuestion();
        bool yes = EmptyConfirmOverride is { } answer ? answer(question)
            : ChoiceDialog.Ask(OwnerWindow, "비우기", question, cancelIndex: 1, "비우기", "취소") == 0;
        if (!yes) return;
        var name = Document.Recipe.Name;
        Document.Empty("비우기");
        ResetViewState();   // 고른 카드 · 펼친 칸은 지운 카드의 것이다
        AfterChange();
        StatusText = $"'{name}'을(를) 비웠습니다 — Ctrl+Z로 한 번에 되돌립니다." + (Place() >= 0 ? " 저장하기 전에는 라이브러리의 레시피가 그대로입니다." : "");
    }

    /// <summary>비울 것이 있는가(카드 · 축 · 고정 태그 · 막은 짝이 든 칸, 또는 이미지).</summary>
    private bool CanEmpty() => Document.Recipe.Slots.Count > 0 || Document.Meta.Images.Count > 0 || Document.Recipe.PairBlocks is { Count: > 0 };

    /// <summary>[비우기…]에서 묻는 글: 무엇이 몇 개 비는지, 무엇이 남는지, 되돌리는 법.</summary>
    internal string EmptyQuestion()
    {
        var recipe = Document.Recipe;
        int cards = recipe.Slots.OfType<AlternativeSlot>().Sum(s => s.Groups.Count), axes = recipe.Slots.OfType<RandomPoolSlot>().Count();
        int fixedTags = recipe.Slots.OfType<FixedSlot>().Sum(s => s.Tags.Count), images = Document.Meta.Images.Count;
        var parts = new List<string>();
        if (cards > 0) parts.Add($"장면 카드 {cards}장");
        if (axes > 0) parts.Add($"축 {axes}개");
        if (fixedTags > 0) parts.Add($"고정 태그 {fixedTags}개");
        if (images > 0) parts.Add($"이미지 {images}장(읽은 내용 · 카드 연결 포함)");
        if (parts.Count == 0) parts.Add("빈 칸");
        return $"'{recipe.Name}'의 내용을 비워 새 컨셉처럼 만듭니다 — {string.Join(" · ", parts)}.\n" +
               "이름 · 분류 · 라벨은 그대로입니다. Ctrl+Z 한 번으로 모두 돌아옵니다.\n" +
               (Place() >= 0 ? "이대로 저장하면 라이브러리의 이 레시피도 빈 채로 저장됩니다. " : "") +
               "지금 것을 두고 따로 새로 시작하려면 [＋ 새 컨셉]을 쓰세요.";
    }

    /// <summary>저장 직후: 임시 저장은 이제 필요 없다.</summary>
    private void AfterSaved() => DeleteDraft();

    [RelayCommand]
    private void OpenInEditor()
    {
        _main.RecipeBuilder.LoadRecipe(WorkbenchDocument.Clone(Document.Recipe));
        _main.ShowEditTab();
        Application.Current.MainWindow?.Activate();
        _main.Status = $"작업대의 '{Document.Recipe.Name}'을(를) 편집 탭에 불러왔습니다(저장본이 아니라 지금 작업대 내용).";
    }

    /// <summary>저장 안 된 변경이 있으면 [저장 / 버리기 / 취소]를 묻는다. 계속해도 되면 true.</summary>
    public bool ConfirmDiscard()
    {
        if (Document.ChangeCount == 0) return true;
        int choice = ChoiceDialog.Ask(OwnerWindow, "컨셉 작업대",
            $"'{Document.Recipe.Name}'에 저장 안 된 변경이 {Document.ChangeCount}개 있습니다.",
            cancelIndex: 2, "저장", "버리기", "취소");
        return choice switch
        {
            0 => TrySave(),
            1 => DiscardChanges(),
            _ => false,
        };
    }
}
