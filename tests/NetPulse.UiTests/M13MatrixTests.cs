using System.IO;
using System.Text.Json;
using Size = NetPulse.Design.Tokens.Size;

namespace NetPulse.UiTests;

/// <summary>
/// M13 설계 D 글씨 크기: 앞 마일스톤의 대표 장면(m13-scenes.txt)을 앱 글자 보통·아주 크게 × 배율 100%·150%로 찍고
/// 배치 검사(잘림·글자 잘림·겹침 0)와 진단 값의 글자 배율을 본다. 글자 크기는 실행 인수(--text-size, 저장 안 함)로 준다.
/// Windows 텍스트 크기는 앱이 곱하지 않으므로(WinUI가 적용) 여기서 흉내 내지 않는다 (노트북 사람 점검).
/// </summary>
public sealed class M13MatrixTests
{
    private static string G5Dir { get { var d = Path.Combine(AppDriver.OutputDirectory, "g5"); Directory.CreateDirectory(d); return d; } }

    private static void Record(string name, object result) =>
        File.WriteAllText(Path.Combine(G5Dir, name + ".json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));

    private static readonly Dictionary<string, double> Factor = new() { ["normal"] = 1.0, ["large"] = 1.15, ["larger"] = 1.3 };

    public static TheoryData<string, string, string> Matrix()
    {
        var d = new TheoryData<string, string, string>();
        foreach (var s in M5MatrixTests.Scenes("m13-scenes.txt"))
            foreach (var size in new[] { "normal", "larger" })
                foreach (var scale in new[] { "1", "1.5" })
                    d.Add(s.Id, size, scale);
        return d;
    }

    /// <summary>
    /// 추가 장면 (이름, 장면 목록 파일, 장면, 인수): 앱 글자 "크게", 라이트, 고대비, 좁은 배율 조합. 형식은 M12MatrixTests.Extras와 같다
    /// (ui-test.ps1이 이 줄에서 필수 결과 이름을 읽는다).
    /// </summary>
    public static TheoryData<string, string, string, string> Extras() => new()
    {
        { "m13-home-recent-large-light", "m13-scenes.txt", "home-recent", "--text-size large --theme light" },
        { "m13-measure-done-large-150", "m13-scenes.txt", "measure-done", "--text-size large --ui-scale 1.5" },
        { "m13-report-preview-larger-light-150", "m13-scenes.txt", "report-preview", "--text-size larger --theme light --ui-scale 1.5" },
        { "m13-settings-normal-larger-hc-aquatic", "m13-scenes.txt", "settings-normal", "--text-size larger --simulate-high-contrast aquatic" },
        { "m13-terms-larger-light-150", "m13-scenes.txt", "terms", "--text-size larger --theme light --ui-scale 1.5" },
    };

    private static void Shoot(string name, string sceneId, string[] extra, string size, object meta)
    {
        var scene = M5MatrixTests.Scenes("m13-scenes.txt").Single(s => s.Id == sceneId);
        using var app = M5MatrixTests.Open(scene, extra);
        if (sceneId != "terms") app.CloseToasts();   // 사용 조건 창에는 알림 진단 값이 없다 (M11ContrastTests와 같음)
        var (settledShot, shotWait) = app.WaitSettledAndCapture();
        using var shot = settledShot;
        var path = app.Save(shot, "matrix-" + name);
        var problems = M5MatrixTests.LayoutProblems(app.LayoutNow());
        var privacy = M9MatrixTests.PrivateText(app.Window);
        var diag = app.Diag();
        problems.AddRange(M5MatrixTests.TimelineProblems(diag));
        // 앱 기록의 글자 크기 (사용 조건 창은 설정을 읽기 전이라 실행 인수만 따른다)
        var sizes = app.ReadLog().Where(e => e.GetProperty("kind").GetString() == "textSize").Select(e => e.GetProperty("data").GetProperty("size").GetString()).ToArray();
        if (sceneId != "terms" && !sizes.Contains(size)) problems.Add($"앱 기록의 글자 크기 [{string.Join(",", sizes)}]에 {size}가 없음");
        Record("matrix-" + name, new { name, sceneFile = "m13-scenes.txt", scene = sceneId, meta, factor = Factor[size], file = Path.GetFileName(path), w = shot.Width, h = shot.Height,
            captureWait = shotWait.Json, layoutProblems = problems, privacy, diag });
        Assert.Equal((Size.WindowWidth, Size.WindowHeight), (shot.Width, shot.Height));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(privacy.Count == 0, string.Join("\n", privacy));
        Assert.True(app.ReadLog().All(e => e.GetProperty("kind").GetString() is not ("unhandled" or "renderFailed" or "diagFailed")), "앱 기록에 오류");
        Assert.Equal(0, app.Close());
    }

    [Theory, MemberData(nameof(Matrix))]
    public void SceneFitsAtTextSize(string id, string size, string scale) =>
        Shoot($"m13-{id}-{size}-{(scale == "1" ? "100" : "150")}", id, ["--text-size", size, "--ui-scale", scale], size, new { size, scale });

    [Theory, MemberData(nameof(Extras))]
    public void ExtraSceneRenders(string name, string file, string sceneId, string extra)
    {
        var parts = extra.Split(' ');
        string size = parts[Array.IndexOf(parts, "--text-size") + 1];
        Shoot(name, sceneId, parts, size, new { extra, file });
    }
}
