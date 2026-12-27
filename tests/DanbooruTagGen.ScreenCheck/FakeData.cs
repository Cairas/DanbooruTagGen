using System.Windows.Media.Imaging;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>점검용 가짜 자료. 앱이 읽는 파일 모양 그대로 임시 폴더에 쓴다. 태그 이름만 저장소의 태그 사전에서 가져온다.</summary>
internal sealed class FakeData
{
    public const int Recipes = 500, Pools = 200, Cards = 300, BigPool = 3000;
    public const string CardsId = "check-cards", BigId = "check-big", TyposId = "check-typos", TinyId = "check-tiny";

    private readonly Random _random = new(7);
    private readonly List<string> _names;

    public FakeData(string repo)
    {
        var csv = Path.Combine(repo, "data", "danbooru_tags.csv");
        TagFile = csv;
        _names = File.ReadLines(csv).Select(l => l.Split(',')).Where(c => c.Length > 2 && c[1] == "0" && c[0].Length > 2).Take(BigPool).Select(c => c[0]).ToList();
    }

    public string TagFile { get; }
    public IReadOnlyList<string> Names => _names;

    private static readonly string[] Ratings = ["general", "sensitive", "questionable", "explicit"];

    private string Tag() => _names[(int)(Math.Pow(_random.NextDouble(), 2) * _names.Count)];

    public AnalyzedImage Image(int i)
    {
        var image = new AnalyzedImage { DisplayName = $"그림 {i:000}", Model = "fake", AnalyzedAt = new DateTime(2026, 1, 1) };
        for (int k = 0; k < 25; k++) if (_random.NextDouble() < 0.6) image.General[_names[k]] = 0.9f;
        while (image.General.Count < 90) image.General[Tag()] = (float)(0.2 + 0.8 * _random.NextDouble());
        // 태거 등급: 난수를 쓰지 않는다(다른 가짜 자료가 예전과 같게). 네 등급을 차례로.
        foreach (var (rating, k) in Ratings.Select((r, k) => (r, k))) image.Rating[rating] = k == i % Ratings.Length ? 0.8f : 0.05f;
        return image;
    }

    public void Write()
    {
        AppPaths.EnsureAppDataDir();
        Directory.CreateDirectory(AppPaths.DataDir);
        JsonStore.SaveAtomic(new Settings { CustomCsvPath = TagFile }, AppPaths.SettingsFile);
        File.WriteAllLines(AppPaths.ConflictsFile, Enumerable.Range(0, 1500).Select(i => $"가짜 규칙 {i}|{string.Join(",", Enumerable.Range(0, 4).Select(_ => Tag()).Distinct())}"));

        var pools = Enumerable.Range(0, Pools).Select(i =>
        {
            var pool = new Pool { Id = "pool" + i, Name = "가짜 풀 " + i };
            foreach (var tag in i == 0 ? _names : Enumerable.Range(0, 60).Select(_ => Tag()).Distinct()) pool.Candidates.Add(tag);
            return pool;
        }).ToList();
        PoolStore.Save(pools, AppPaths.PoolsFile);
        HookStore.Save(Enumerable.Range(0, 100).Select(i => new GenerationHook { Name = "훅 " + i, Order = i, IsEnabled = false }), AppPaths.HooksFile);

        var recipes = Enumerable.Range(0, Recipes).Select(Small).ToList();
        recipes.Add(Big());
        recipes.Add(Typos());
        recipes.Add(CardsRecipe(pools));
        recipes.Add(Tiny());
        RecipeLibraryStore.Save(recipes, AppPaths.RecipesFile);
    }

    private Recipe Small(int i)
    {
        var recipe = new Recipe { Id = "small" + i, Name = $"가짜 레시피 {i}", Category = "분류 " + i % 12 };
        recipe.Slots.Add(Fill(new FixedSlot { Label = "고정" }, 10));
        var scenes = new AlternativeSlot { Label = "장면" };
        for (int g = 0; g < 6; g++) scenes.Groups.Add(Group("장면 " + g, 10));
        recipe.Slots.Add(scenes);
        for (int k = 0; k < 4; k++) recipe.Slots.Add(new RandomPoolSlot { Label = "축 " + k, MinCount = 1, MaxCount = 1, PoolId = "pool" + _random.Next(1, Pools) });
        return recipe;
    }

    /// <summary>나올 수 있는 줄이 셋뿐인 레시피(다시 뽑기가 목록에 있는 줄을 피하는지 보려고).</summary>
    private static Recipe Tiny()
    {
        var recipe = new Recipe { Id = TinyId, Name = "줄이 셋뿐인 가짜 레시피" };
        var scenes = new AlternativeSlot { Label = "장면" };
        foreach (var tag in new[] { "standing", "sitting", "lying" })
        {
            var group = new AlternativeGroup { Label = tag, Weight = 1 };
            group.Tags.Add(tag);
            scenes.Groups.Add(group);
        }
        recipe.Slots.Add(scenes);
        return recipe;
    }

    /// <summary>한 슬롯에 후보 3,000개.</summary>
    private Recipe Big()
    {
        var recipe = new Recipe { Id = BigId, Name = "후보가 많은 가짜 레시피" };
        var slot = new RandomPoolSlot { Label = "많은 후보", MinCount = 1, MaxCount = 1 };
        foreach (var tag in _names) slot.Tags.Add(tag);
        recipe.Slots.Add(slot);
        recipe.Slots.Add(new RandomPoolSlot { Label = "큰 풀", MinCount = 1, MaxCount = 1, PoolId = "pool0" });
        return recipe;
    }

    /// <summary>카드 300장, 사전에 없는 태그가 열에 하나.</summary>
    private Recipe Typos()
    {
        var recipe = new Recipe { Id = TyposId, Name = "오타가 많은 가짜 레시피" };
        var scenes = new AlternativeSlot { Label = "장면" };
        for (int g = 0; g < Cards; g++)
        {
            var group = Group("장면 " + g, 27);
            for (int k = 0; k < 3; k++) group.Tags.Add($"made_up_{_random.Next(1200)}_{Tag()}");
            scenes.Groups.Add(group);
        }
        recipe.Slots.Add(scenes);
        return recipe;
    }

    /// <summary>이미지 300장으로 만든 컨셉(작업대 기록 · 썸네일까지).</summary>
    private Recipe CardsRecipe(List<Pool> pools)
    {
        var document = WorkbenchDocument.CreateNew("이미지로 만든 가짜 컨셉");
        document.Recipe.Id = CardsId;
        document.Meta.Images.AddRange(Enumerable.Range(0, Cards).Select(Image));
        var lookup = TagDatabase.LoadFromFiles(new[] { TagFile });
        WorkbenchAssembler.Resplit(document.Recipe, document.Meta, document.Meta.Settings,
            new WorkbenchContext(lookup, TagJudge.AppearanceKeys(pools), pools.ToDictionary(p => p.Id)));
        var axis = new RandomPoolSlot { Label = "표정", MinCount = 1, MaxCount = 1 };
        foreach (var tag in _names.Skip(200).Take(300)) axis.Tags.Add(tag);
        document.Recipe.Slots.Add(axis);
        WorkbenchStore.SaveMeta(AppPaths.WorkbenchDir, CardsId, document.Meta);
        for (int i = 0; i < document.Meta.Images.Count; i++)
        {
            var path = WorkbenchStore.ThumbPath(AppPaths.WorkbenchDir, CardsId, document.Meta.Images[i].Id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Picture(i / 2, 256, 340));   // 두 장씩 같은 그림
        }
        return document.Recipe;
    }

    /// <summary>색 바둑판 JPEG 한 장. <paramref name="seed"/>가 같으면 크기가 달라도 같은 그림이다.</summary>
    public static byte[] Picture(int seed, int width, int height)
    {
        const int blocks = 12;
        var colors = new byte[blocks * blocks * 3];
        new Random(seed).NextBytes(colors);
        var pixels = new byte[width * height * 3];
        for (int y = 0, at = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                for (int c = 0; c < 3; c++) pixels[at++] = colors[(y * blocks / height * blocks + x * blocks / width) * 3 + c];
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private FixedSlot Fill(FixedSlot slot, int count)
    {
        for (int k = 0; k < count; k++) slot.Tags.Add(Tag());
        return slot;
    }

    private AlternativeGroup Group(string label, int count)
    {
        var group = new AlternativeGroup { Label = label, Weight = 1 };
        for (int k = 0; k < count; k++) group.Tags.Add(Tag());
        return group;
    }
}
