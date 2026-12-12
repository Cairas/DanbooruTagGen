using DanbooruTagGen.Core.Characters;
using DanbooruTagGen.Tagging;

namespace DanbooruTagGen.Llm;

/// <summary>받을 자료 파일 하나. 판(커밋)을 고정한 주소라 나중에 원본이 바뀌어도 같은 파일을 받는다.</summary>
public sealed record CharacterFile(string Name, Uri Url, long Bytes, string Sha256);

/// <summary>캐릭터 만들기의 자료(설계 2026-12-12)를 받는다. 받은 뒤 SHA-256을 확인하고 다르면 지운다. 이름을 찾는 일은 이 PC에서만 한다.</summary>
public static class CharacterDataInstaller
{
    private const string Main = "https://huggingface.co/datasets/Mexes/booru-tags-to-natural-language/resolve/ca2b45d05553e8b3c3572df78b1f076a5b4f1631/";
    private const string Wiki = "https://huggingface.co/datasets/Laxhar/noob-wiki/resolve/929c972dcc8aeecde42b7cd8931afe82cd864424/";

    /// <summary>CC BY 4.0은 출처 표시를 요구한다 — 창과 README에 적는다.</summary>
    public const string Attribution = "캐릭터 자료: Mexes/booru-tags-to-natural-language (CC BY 4.0) · Laxhar/noob-wiki (Apache-2.0)";

    public static IReadOnlyList<CharacterFile> Files { get; } =
    [
        new(CharacterData.CharactersFile, new Uri(Main + "characters.csv"), 166607, "b75bd05fab4a757cf8fec669999555de4925b56115d1990b2b8bc7f981c68e50"),
        new(CharacterData.TraitsFile, new Uri(Main + "character_traits.csv"), 10872539, "696055785feb357e2b7fe595d7eca24f2c096081a16848a11dae76a4ee88bb40"),
        new(CharacterData.MapFile, new Uri(Main + "character_map.csv"), 92571, "8535de70844869f99b40a3c25a90d6a167ae278979ecf49ec84734ffe06c2c00"),
        new(CharacterData.PhrasesFile, new Uri(Main + "phrases.csv"), 2074228, "6bfe1ce8bc38cf230ccaa77656e4f162b1dab706a01960bbf65990bb3a2ff889"),
        new(CharacterData.WikiFile, new Uri(Wiki + "danbooru_character.csv"), 38747817, "ba36d636bf7c63468c41a7423e93e6de70a1fde9979510154e877bde621f848f"),
    ];

    /// <summary>진행률은 0~1. 이미 받은 파일은 건너뛴다.</summary>
    public static async Task InstallAsync(string folder, IProgress<double>? progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        await InstallAsync(folder, http, Files, progress, ct).ConfigureAwait(false);
    }

    internal static async Task InstallAsync(string folder, HttpClient http, IReadOnlyList<CharacterFile> files, IProgress<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        double total = files.Sum(f => f.Bytes), done = 0;
        foreach (var file in files)
        {
            var path = Path.Combine(folder, file.Name);
            if (!File.Exists(path))
            {
                double before = done;
                var part = progress is null ? null : new Part(p => progress.Report((before + p * file.Bytes) / total));
                // 해시를 확인하기 전에는 제 이름을 갖지 않는다 — 도중에 앱이 꺼져도 틀린 파일을 받은 것으로 보지 않게
                var pending = path + ".unchecked";
                await new ModelDownloader(http).DownloadAsync(file.Url, pending, part, ct).ConfigureAwait(false);
                if (!await MeaningInstaller.MatchesAsync(pending, file.Sha256, ct).ConfigureAwait(false))
                {
                    File.Delete(pending);
                    throw new InvalidDataException($"받은 캐릭터 자료({file.Name})가 원본과 다릅니다(해시 불일치). 다시 받아 주세요.");
                }
                File.Move(pending, path, overwrite: true);
            }
            done += file.Bytes;
            progress?.Report(done / total);
        }
    }

    /// <summary>Progress&lt;T&gt;는 UI 스레드로 한 번 더 넘겨 순서가 뒤바뀐다 — 바로 부른다.</summary>
    private sealed class Part(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
