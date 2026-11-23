using System.IO;

namespace NetPulse.UiTests;

/// <summary>
/// M13 설계 F 도움말 단추: 실행 파일 옆 도움말.html이 있으면 연다(시험은 --help-dry-run으로 브라우저를 띄우지 않고 결과만 본다),
/// 없으면(exe만 옮김) 앱 안 짧은 안내와 설명서 주소를 보인다. 게이트의 app 폴더에는 exe만 있어 그대로 "없음" 경우가 된다.
/// </summary>
public sealed class M13HelpTests
{
    [Fact]
    public void WithoutTheHelpFileTheAppShowsAShortGuide()
    {
        using var app = AppDriver.Launch("--demo", "steady", "--screen", "home", "--help-dry-run");
        app.WaitDiag(d => M5Fixtures.Str(d, "screen"), s => s == "home", "홈");
        app.Invoke("nav.help");
        app.WaitDiag(d => M5Fixtures.Str(d, "help"), s => s == "fallback-missing", "도움말 없음 안내");
        Assert.Contains("찾지 못했습니다", app.Text("help.fallback.why"));
        Assert.Contains("github.com", app.Text("help.fallback.url"));
        Assert.Contains("게임 서버는 재지 않음", app.Text("help.fallback.limit"));
        var problems = M5MatrixTests.LayoutProblems(app.LayoutNow());
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        app.Invoke("dialog.cancel");
        Assert.Contains(app.ReadLog(), e => e.GetProperty("kind").GetString() == "help");
        Assert.Equal(0, app.Close());
    }

    [Fact]
    public void WithTheHelpFileNextToTheExeTheButtonOpensIt()
    {
        var folder = Path.Combine(Path.GetTempPath(), "clutchlink-help-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, "ClutchLink.exe");
        File.Copy(AppDriver.Executable, exe);
        File.WriteAllText(Path.Combine(folder, "도움말.html"), "<!doctype html><title>시험</title>");
        string? oldExe = Environment.GetEnvironmentVariable("NETPULSE_EXE");
        string? oldExtract = Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR");
        try
        {
            Environment.SetEnvironmentVariable("NETPULSE_EXE", exe);
            // 추출 위치를 따로 둔다: 앱이 AppContext.BaseDirectory(추출 위치)가 아니라 실제 exe 옆을 보는지 가린다
            Environment.SetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR", Path.Combine(folder, "extract"));
            using var app = AppDriver.Launch("--demo", "steady", "--screen", "home", "--help-dry-run");
            app.WaitDiag(d => M5Fixtures.Str(d, "screen"), s => s == "home", "홈");
            app.Invoke("nav.help");
            app.WaitDiag(d => M5Fixtures.Str(d, "help"), s => s == "dry-run", "도움말 파일 열기");
            Assert.False(app.Exists("help.fallback.why"));
            Assert.Equal(0, app.Close());
        }
        finally
        {
            Environment.SetEnvironmentVariable("NETPULSE_EXE", oldExe);
            Environment.SetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR", oldExtract);
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void HelpMissingInjectionShowsTheGuideEvenWithTheFile()
    {
        using var app = AppDriver.Launch("--demo", "steady", "--screen", "settings", "--help-dry-run", "--help-missing");
        app.WaitDiag(d => M5Fixtures.Str(d, "screen"), s => s == "settings", "설정");
        app.Invoke("nav.help");
        app.WaitDiag(d => M5Fixtures.Str(d, "help"), s => s == "fallback-missing", "도움말 없음 안내");
        app.Invoke("dialog.cancel");
        Assert.Equal(0, app.Close());
    }
}
