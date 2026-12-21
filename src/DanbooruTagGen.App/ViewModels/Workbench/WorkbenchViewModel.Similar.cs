using System.IO;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>겹치는 참고 이미지: 똑같은 그림은 넣을 때 건너뛰고 알리고, 거의 같은 그림은 찾아서 보여 준다(뺄지는 사용자가 정한다).</summary>
public sealed partial class WorkbenchViewModel
{
    // ───────────── 똑같은 그림 ─────────────

    private const int NamesShown = 3;

    private IReadOnlyList<string> _skippedSame = Array.Empty<string>();
    private int _skippedAltOrdinal;

    public bool HasSkippedSame => _skippedSame.Count > 0;

    public string SkippedSameText =>
        $"이미 있는 것과 똑같은 그림 {_skippedSame.Count}장은 넣지 않았습니다: {string.Join(", ", _skippedSame.Take(NamesShown).Select(Path.GetFileName))}"
        + (_skippedSame.Count > NamesShown ? $" 외 {_skippedSame.Count - NamesShown}장" : "");

    private void ShowSkippedSame(IReadOnlyList<string> paths, int altOrdinal)
    {
        (_skippedSame, _skippedAltOrdinal) = (paths, altOrdinal);
        OnPropertyChanged(nameof(HasSkippedSame));
        OnPropertyChanged(nameof(SkippedSameText));
    }

    [RelayCommand]
    private void DismissSkippedSame() => ShowSkippedSame(Array.Empty<string>(), 0);

    /// <summary>[그래도 넣기]: 건너뛴 그림도 분석해서 넣는다.</summary>
    [RelayCommand]
    private async Task AddSkippedSame()
    {
        var (paths, altOrdinal) = (_skippedSame, _skippedAltOrdinal);
        if (paths.Count == 0 || IsAnalyzing) return;
        DismissSkippedSame();
        await StartAnalysisWork(() => AnalyzeFilesCoreAsync(paths, altOrdinal, allowSame: true));
    }

    // ───────────── 거의 같은 그림 ─────────────

    private static readonly IReadOnlyDictionary<string, int> NothingKept = new Dictionary<string, int>();

    /// <summary>찾아서 알리는 중인 묶음. 그 뒤 되돌리거나 지운 그림은 <see cref="_similarShown"/>에서 뺀다.</summary>
    private IReadOnlyList<SimilarGroup> _similar = Array.Empty<SimilarGroup>();
    private (int Groups, int Pictures) _similarShown;

    /// <summary>이미지를 넣은 뒤 뒤에서 찾는 일(화면 점검이 기다린다).</summary>
    internal Task SimilarSearch { get; private set; } = Task.CompletedTask;

    public bool HasSimilar => _similarShown.Groups > 0;
    public string SimilarText => $"거의 같은 그림이 {_similarShown.Groups}묶음({_similarShown.Pictures}장) 있습니다. 견줘 보고 필요 없는 것을 뺄 수 있습니다.";

    private void SetSimilar(IReadOnlyList<SimilarGroup> groups)
    {
        _similar = groups;
        RefreshSimilarNotice();
    }

    /// <summary>문서가 바뀔 때마다: 지금도 두 장 이상 남은 묶음만 센다.</summary>
    private void RefreshSimilarNotice()
    {
        var before = _similarShown;
        _similarShown = default;
        if (_similar.Count > 0)
        {
            var here = Document.Meta.Images.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
            var counts = _similar.Select(g => g.Pictures.Count(p => here.Contains(p.ImageId))).Where(n => n > 1).ToList();
            _similarShown = (counts.Count, counts.Sum());
        }
        if (_similarShown == before) return;
        OnPropertyChanged(nameof(HasSimilar));
        OnPropertyChanged(nameof(SimilarText));
    }

    [RelayCommand]
    private void DismissSimilar() => SetSimilar(Array.Empty<SimilarGroup>());

    /// <summary>방금 넣은 그림이 든 묶음만 알린다 — 전에 보고 닫은 것을 넣을 때마다 다시 내밀지 않게.</summary>
    private async Task NoticeSimilarAsync(IReadOnlySet<string> added)
    {
        try
        {
            if (await SearchSimilarAsync(Document.Meta.KeptTogether) is { } groups)
                SetSimilar(groups.Where(g => g.Pictures.Any(p => added.Contains(p.ImageId))).ToList());
        }
        catch (Exception ex) { AppLog.Exception("비슷한 그림 찾기 실패", ex); }   // 알림일 뿐이다 — 넣은 그림은 그대로 있다
    }

    /// <summary>뒤에서 썸네일로 견준다. 그 사이 다른 컨셉을 열었으면 null. 썸네일이 없는 그림은 빠진다.</summary>
    internal async Task<IReadOnlyList<SimilarGroup>?> SearchSimilarAsync(IReadOnlyDictionary<string, int> keptTogether)
    {
        var recipeId = Document.Recipe.Id;
        var ids = InKeepingOrder();
        var kept = new Dictionary<string, int>(keptTogether, StringComparer.Ordinal);
        var groups = await Task.Run(() =>
        {
            var looks = new PictureLook?[ids.Count];
            Parallel.For(0, ids.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => looks[i] = LookOf(recipeId, ids[i]));
            return SimilarPictures.Find(ids.Zip(looks).Where(x => x.Second is not null).Select(x => (x.First, x.Second!)).ToList(), kept);
        });
        return _closed || Document.Recipe.Id != recipeId ? null : groups;
    }

    /// <summary>묶음에서 먼저 나온 그림이 남길 후보가 된다: 켜 둔 카드의 그림 → 꺼 둔 카드의 그림 → 카드 없는 그림, 그 안에서는 넣은 차례.</summary>
    private List<string> InKeepingOrder()
    {
        var weights = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var link in Document.Meta.SceneLinks)
            if (SceneLinks.Resolve(Document.Recipe, link) is { } card) weights[link.ImageId] = Math.Max(card.Weight, weights.GetValueOrDefault(link.ImageId));
        return Document.Meta.Images.Select(i => i.Id).OrderBy(id => weights.TryGetValue(id, out int weight) ? (weight > 0 ? 0 : 1) : 2).ToList();
    }

    private static PictureLook? LookOf(string recipeId, string imageId)
    {
        try
        {
            var thumb = ImageLoader.Decode(WorkbenchStore.ThumbPath(AppPaths.WorkbenchDir, recipeId, imageId));
            return PictureLook.Of(thumb.Width, thumb.Height, thumb.Bgra);
        }
        catch (Exception ex) when (ex is ImageLoadException or ArgumentException) { return null; }
    }

    /// <summary>[비슷한 그림 찾기…] · 알림의 [비교해서 빼기…]: 모두 다시 견줘 창을 띄우고, 고른 것을 뺀다.</summary>
    [RelayCommand]
    private async Task FindSimilar()
    {
        if (IsAnalyzing || !HasImages) return;
        StatusText = "비슷한 그림을 찾는 중…";
        if (await SearchSimilarAsync(Document.Meta.KeptTogether) is not { } groups) return;
        SetSimilar(groups);
        if (groups.Count == 0)
        {
            StatusText = "비슷한 그림이 없습니다.";
            if (Document.Meta.KeptTogether.Count == 0 || await SearchSimilarAsync(NothingKept) is not { Count: > 0 } kept) return;
            StatusText = "새로 찾은 비슷한 그림이 없습니다.";
            if (ChoiceDialog.Ask(OwnerWindow, "비슷한 그림 찾기", $"새로 찾은 것은 없습니다.\n\n전에 함께 남기기로 한 {kept.Count}묶음을 다시 볼까요?", cancelIndex: 1, "다시 보기", "닫기") != 0) return;
            groups = kept;
        }
        if (IsAnalyzing) return;   // 찾는 사이 이미지를 더 넣기 시작했다 — 끝나면 다시 알린다

        var window = SimilarWindow(groups);
        window.Owner = OwnerWindow;
        window.ShowDialog();
        if (window.Choice is { } choice) await ApplySimilarAsync(choice);
        else StatusText = "비슷한 그림을 그대로 두었습니다.";
    }

    internal SimilarPicturesWindow SimilarWindow(IReadOnlyList<SimilarGroup> groups)
    {
        var names = Document.Meta.Images.ToDictionary(i => i.Id, i => i.DisplayName, StringComparer.Ordinal);
        return new SimilarPicturesWindow(groups.Select(g => new SimilarGroupRow(g, id => names.GetValueOrDefault(id, ""), ThumbnailOf)).ToList(), ImageFileOf);
    }

    /// <summary>고른 그림을 카드째 빼고, 함께 남긴 것은 다시 알리지 않게 적어 둔다(되돌리기 한 번). 다시 나누는 계산은 뒤에서 하고,
    /// 그 사이 문서가 바뀌었으면 바뀐 것 위에 다시 만든다.</summary>
    internal async Task ApplySimilarAsync(SimilarChoice choice)
    {
        var recipeId = Document.Recipe.Id;
        while (true)
        {
            var document = Document;
            var ctx = Context with { PoolsById = _main.PoolSnapshot() };
            var make = document.Prepare(choice.Remove.Count > 0 ? "비슷한 그림 빼기" : "비슷한 그림 남기기", (recipe, meta) =>
            {
                foreach (var together in choice.Kept) SimilarPictures.KeepTogether(meta, together);
                if (choice.Remove.Count > 0) WorkbenchAssembler.RemoveImages(recipe, meta, choice.Remove, ctx);
            });
            var made = await Task.Run(make);
            if (_closed || Document.Recipe.Id != recipeId) return;
            if (ReferenceEquals(Document, document) && document.Apply(made) is not null) break;
        }
        _expandedRows.Clear();   // 카드 번호가 밀렸다
        SetSimilar(Array.Empty<SimilarGroup>());
        AfterChange();
        StatusText = choice.Remove.Count > 0
            ? $"비슷한 그림 {choice.Remove.Count}장을 장면 카드와 함께 뺐습니다(Ctrl+Z로 되돌릴 수 있습니다)."
            : "비슷한 그림을 모두 남겼습니다. 다음부터는 비슷하다고 알리지 않습니다.";
    }
}
