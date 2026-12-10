using System.Diagnostics;
using System.Text;
using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

/// <summary>실제 AppData·data/presets를 절대 건드리지 않도록, 임시 폴더에 저장소·앱 데이터·MCP home을 통째로 만든다.
/// 폴더 이름에 한글과 공백을 넣어 경로 처리 실수가 모든 테스트에서 드러나게 한다.</summary>
public sealed class TestRepo : IDisposable
{
    public const string PlacePool = "pool-place";
    public const string LightPool = "pool-light";

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "dtg 시험 " + Guid.NewGuid().ToString("N")[..8]);
    public string Repo => Path.Combine(Root, "저장소");
    public string AppData => Path.Combine(Root, "앱 데이터");
    public string Home => Path.Combine(AppData, "mcp");
    public string Data => Path.Combine(Repo, "data");
    public string Output => Path.Combine(Repo, "src", "DanbooruTagGen.App", "bin", "Release", "net10.0-windows", "data");
    public McpPaths Paths { get; }

    public TestRepo()
    {
        Directory.CreateDirectory(Path.Combine(Data, "presets", "recipes"));
        Directory.CreateDirectory(Home);
        Directory.CreateDirectory(Path.Combine(Repo, "src", "DanbooruTagGen.App", "bin", "Verify", "net10.0-windows", "data"));
        Write(Path.Combine(Data, "danbooru.csv"), Tags);
        Write(Path.Combine(Data, "ko-categories.csv"), KoTags);
        Write(Path.Combine(Data, "conflicts.csv"), Conflicts);
        Write(Path.Combine(Data, "requires.csv"), Requires);
        Write(Path.Combine(Data, "presets", "pools.json"), PoolsJson.Replace("\n", "\r\n"));
        Directory.CreateDirectory(Path.Combine(Output, "presets", "recipes"));
        foreach (var f in new[] { "conflicts.csv", "requires.csv", Path.Combine("presets", "pools.json") })
            File.Copy(Path.Combine(Data, f), Path.Combine(Output, f));
        AddRecipe("preset-r-n1", "공원 산책", RecipeJson("preset-r-n1", "공원 산책").Replace("\n", "\r\n"));
        AddRecipe("preset-r-n2", "바닷가", RecipeJson("preset-r-n2", "바닷가"));
        AddRecipe("preset-r-n3", "실내 독서", ReadingJson);
        Write(SettingsPath, Settings);
        Paths = new McpPaths(Home, AppData, Repo);
    }

    public string SettingsPath => Path.Combine(AppData, "settings.json");
    public string SourcePath(string id) => Path.Combine(Data, "presets", "recipes", id + ".json");
    public string OutputPath(string id) => Path.Combine(Output, "presets", "recipes", id + ".json");
    public string ReadSource(string id) => File.ReadAllText(SourcePath(id));
    public string ReadOutput(string id) => File.ReadAllText(OutputPath(id));

    public void AddRecipe(string id, string name, string? json = null)
    {
        json ??= RecipeJson(id, name);
        Write(SourcePath(id), json);
        Write(OutputPath(id), json);
    }

    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    /// <summary>저장소·앱 데이터·출력의 모든 파일(MCP home 제외)과 내용. 쓰기가 새지 않았는지 비교한다.</summary>
    public Dictionary<string, string> Snapshot() =>
        new[] { Repo, AppData }.SelectMany(r => Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories))
            .Where(f => !f.StartsWith(Home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .Distinct().ToDictionary(f => Path.GetRelativePath(Root, f), f => Convert.ToHexString(File.ReadAllBytes(f)));

    /// <summary>관리자 권한 없이 만들 수 있는 폴더 링크(정션).</summary>
    public static void Junction(string link, string target)
    {
        var p = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", link, target }, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        })!;
        p.WaitForExit();
        if (!Directory.Exists(link)) throw new InvalidOperationException("정션 생성 실패: " + p.StandardError.ReadToEnd());
    }

    public void Dispose()
    {
        try
        {
            // 정션을 먼저 떼어야 대상 폴더 내용까지 지우지 않는다.
            RemoveJunctions(Root);
            foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Root, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void RemoveJunctions(string dir)
    {
        foreach (var d in Directory.EnumerateDirectories(dir))
        {
            if (File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(d);
            else RemoveJunctions(d);
        }
    }

    public static string RecipeJson(string id, string name) => $$"""
        {
          "id": "{{id}}",
          "name": "{{name}}",
          "category": "야외",
          "labels": [
            "산책"
          ],
          "slots": [
            {
              "type": "fixed",
              "label": "기본",
              "isEnabled": true,
              "tags": [
                "1girl",
                "smile"
              ]
            },
            {
              "type": "randomPool",
              "label": "배경",
              "tags": [],
              "poolId": "pool-place",
              "minCount": 1,
              "maxCount": 1,
              "isEnabled": true
            },
            {
              "type": "alternative",
              "label": "자세",
              "isEnabled": true,
              "groups": [
                {
                  "label": "앉음",
                  "tags": [
                    "sitting",
                    "bench"
                  ],
                  "weight": 2
                },
                {
                  "label": "걷기",
                  "tags": [
                    "walking"
                  ],
                  "weight": 1
                }
              ]
            }
          ],
          "defaultLineCount": 100
        }
        """.Replace("\r\n", "\n");

    private static readonly string ReadingJson = """
        {
          "id": "preset-r-n3",
          "name": "실내 독서",
          "category": "실내",
          "labels": [
            "독서"
          ],
          "slots": [
            {
              "type": "fixed",
              "label": "기본",
              "isEnabled": true,
              "tags": [
                "1girl",
                "reading",
                "book"
              ]
            },
            {
              "type": "randomPool",
              "label": "조명",
              "tags": [
                "3::lamp",
                "implies:n3_mark"
              ],
              "poolId": "pool-light",
              "minCount": 0,
              "maxCount": 1,
              "isEnabled": true,
              "chancePercent": 70
            }
          ],
          "defaultLineCount": 50
        }
        """.Replace("\r\n", "\n");

    private static readonly string PoolsJson = """
        [
          {
            "id": "pool-place",
            "name": "[축] 장소",
            "candidates": [
              "park",
              "beach",
              "library",
              "garden"
            ]
          },
          {
            "id": "pool-light",
            "name": "[축] 조명",
            "candidates": [
              "sunlight",
              "candle"
            ]
          }
        ]
        """.Replace("\r\n", "\n");

    private const string Tags = """
        1girl,0,6000000,"1girls"
        1boy,0,1500000,"1boys"
        2girls,0,900000,""
        solo,0,5000000,""
        smile,0,3000000,"smiling"
        smirk,0,90000,""
        park,0,20000,""
        beach,0,120000,""
        library,0,15000,""
        garden,0,14000,""
        sitting,0,900000,""
        standing,0,800000,""
        walking,0,60000,""
        bench,0,30000,""
        reading,0,50000,""
        book,0,200000,""
        long_hair,0,4000000,""
        short_hair,0,2000000,""
        sunlight,0,70000,""
        candle,0,20000,""
        lamp,0,18000,""
        day,0,300000,""
        night,0,250000,""
        umbrella,0,90000,""
        handshake,0,2000,""
        rare_hat,0,40,""
        """;

    private const string KoTags = """
        smile,0,0,"웃음,미소,표정","웃는 얼굴"
        umbrella,0,0,"우산,소품","비를 막는 우산"
        """;

    private const string Conflicts = "# 시험용 규칙\n시간|day,night\n머리 길이|short_hair,long_hair|character\n자세|sitting,standing,walking\n";
    private const string Requires = "requires|handshake|any-of|1boy,2girls\n";

    private const string Settings = """
        {
          "lastOutputDir": "",
          "defaultLineCount": 60,
          "dedupeWithinLine": true,
          "avoidDuplicateLines": true,
          "avoidConflicts": true,
          "localConflictFiltering": true,
          "insertBlankLine": true,
          "underscoreToSpace": true,
          "weightedSampling": false,
          "autoOrderTags": false,
          "stopWhenExhausted": true,
          "devModeReadRepoData": false,
          "qualityTagsEnabled": false,
          "qualityTagsText": "masterpiece",
          "seededPresetIds": ["preset-r-n1", "preset-r-n2", "preset-r-n3", "pool-place", "pool-light"]
        }
        """;
}
