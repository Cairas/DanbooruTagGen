using System.Xml.Linq;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests;

/// <summary>앱의 JIT 설정(2026-12-28 AD). 생김새 · 옷 거르기의 생성 정규식은 메서드 하나가 1MB에 가깝다 — 반복이 든 메서드를 빠른 JIT로 돌리면
/// 쓰는 도중 그 자리에서 다시 컴파일(OSR)하며 부른 스레드(화면 스레드)가 0.2초쯤 멈추고, 같은 글 20번이 11초 걸렸다(끄면 2.5초).
/// 화면 점검은 앱을 대신 띄우는 exe라 그 설정이 앱과 같아야 멈춤을 바르게 잰다.</summary>
public class RuntimeSettingsTests
{
    private static readonly string[] JitSettings = ["TieredPGO", "TieredCompilationQuickJitForLoops"];

    [Fact]
    public void App_CompilesLoopsOptimizedAndWithoutPgo()
    {
        var app = Settings(Path.Combine("src", "DanbooruTagGen.App", "DanbooruTagGen.App.csproj"));
        Assert.Equal("false", app.GetValueOrDefault("TieredCompilationQuickJitForLoops"));
        Assert.Equal("false", app.GetValueOrDefault("TieredPGO"));
    }

    [Fact]
    public void ScreenCheck_RunsWithTheAppsJitSettings()
    {
        var app = Settings(Path.Combine("src", "DanbooruTagGen.App", "DanbooruTagGen.App.csproj"));
        var check = Settings(Path.Combine("tests", "DanbooruTagGen.ScreenCheck", "DanbooruTagGen.ScreenCheck.csproj"));
        foreach (var name in JitSettings) Assert.Equal(app.GetValueOrDefault(name), check.GetValueOrDefault(name));
    }

    // 앱을 켤 때 뒤에서 미리 컴파일한다 — 생김새 · 옷 거르기의 정규식까지 든다.
    [Fact]
    public void CompileRegexes_CoversTheReadingRegexes()
    {
        var (compiled, types) = LineFinish.CompileRegexes();
        Assert.True(compiled > 100, $"{compiled}");
        Assert.Contains(types, t => t.Contains("WithLooks", StringComparison.Ordinal));
        Assert.Contains(types, t => t.Contains("GarmentSentence", StringComparison.Ordinal));
    }

    private static Dictionary<string, string> Settings(string relative) =>
        XDocument.Load(Path.Combine(RepoRoot(), relative)).Descendants()
            .Where(e => JitSettings.Contains(e.Name.LocalName))
            .ToDictionary(e => e.Name.LocalName, e => e.Value.Trim().ToLowerInvariant());

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "DanbooruTagGen.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("DanbooruTagGen.slnx를 찾지 못했습니다.");
    }
}
