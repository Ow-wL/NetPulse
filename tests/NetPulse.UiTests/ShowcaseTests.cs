using System.Text.Json;

[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]   // 모든 UI 테스트를 한 묶음으로 → 직렬

namespace NetPulse.UiTests;

/// <summary>
/// 부품 전시 화면 (M2 설계 7.3). 조작은 UI Automation 패턴만 쓰고 키를 보내지 않는다.
/// 같은 데스크톱을 쓰므로 어셈블리 전체를 직렬로 돈다.
/// </summary>
public sealed class ShowcaseTests
{
    private static readonly string[] Sections =
        ["overview", "colors", "materials", "contrast", "buttons", "cards", "navigation", "toasts", "dialog", "chart", "motion", "settings"];

    private static AppDriver Showcase(params string[] extra) => AppDriver.Launch(["--showcase", .. extra]);

    private static string S(JsonElement d, string name) => d.GetProperty(name).ValueKind == JsonValueKind.Null ? "" : d.GetProperty(name).ToString();

    [Fact]
    public void EverySectionOpensFromTheNavigation()
    {
        using var app = Showcase("--freeze-motion");
        app.WaitDiag(d => S(d, "section"), s => s == "overview", "개요");
        foreach (var id in Sections)
        {
            app.Select("nav." + id);
            app.WaitDiag(d => S(d, "section"), s => s == id, "절 " + id);
        }
        Assert.Equal(0, app.Close());
        Assert.DoesNotContain(app.ReadLog(), e => e.GetProperty("kind").GetString() == "unhandled");
    }

    [Fact]
    public void ThemeChoiceIsSavedAndComesBack()
    {
        var userData = AppDriver.NewUserData();
        try
        {
            using (var app = AppDriver.LaunchWith(userData, "--showcase", "--freeze-motion"))
            {
                app.WaitDiag(d => S(d, "theme"), t => t == "dark", "첫 실행은 다크");
                app.Select("toolbar.theme.light");
                app.WaitDiag(d => S(d, "theme"), t => t == "light", "라이트로");
                Assert.Equal(0, app.Close());
            }
            using (var again = AppDriver.LaunchWith(userData, "--showcase", "--freeze-motion"))
            {
                again.WaitDiag(d => S(d, "theme"), t => t == "light", "다시 실행해도 라이트");
                Assert.Equal(0, again.Close());
            }
        }
        finally { AppDriver.DeleteUserData(userData); }
    }

    [Fact]
    public void ReducingMotionAtRuntimeStopsEverythingThatMoves()
    {
        // 반복 모션(배경 빛 흐름, 불러오는 중 윤곽)이 돌고 있는 상태에서 설정을 켠다 (설계 5.3 검사)
        using var app = Showcase("--section", "motion");
        app.WaitDiag(d => d.GetProperty("active").GetProperty("repeat").GetInt32(), n => n > 0, "반복 모션이 돎");
        app.Select("nav.settings");
        app.WaitDiag(d => S(d, "section"), s => s == "settings", "설정 절");
        app.Toggle("settings.reduceMotion");
        var d = app.WaitDiag(x => x, x => x.GetProperty("reduceMotion").GetBoolean(), "움직임 줄이기 켜짐");
        app.WaitDiag(x => x.GetProperty("active"), a => a.GetProperty("move").GetInt32() + a.GetProperty("scale").GetInt32() + a.GetProperty("repeat").GetInt32() == 0, "활성 이동·크기·반복 0");
        // 켜는 순간 시작된 불투명도 전환(스위치·빛 끄기)은 끝날 때까지 둔다: 느린 PC에서는 300 ms 안에 끝나지 않았다
        // (M12 노트북 중간 확인, 평균 0.82·99백분위 12). 계속 움직이는 것이 있으면 3초 동안 어느 0.5초 쌍도 같아지지 않아 실패한다.
        var tries = new List<ImageDiff>();
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(3);
        do
        {
            Thread.Sleep(300);
            using var first = app.CaptureBitmap();
            Thread.Sleep(500);
            using var second = app.CaptureBitmap();
            tries.Add(ImageCompare.Diff(first, second));
        }
        while (!(tries[^1].Mean <= 1.0 && tries[^1].P99 <= 4) && DateTime.UtcNow < until);
        Assert.True(tries[^1].Mean <= 1.0 && tries[^1].P99 <= 4, $"움직임 줄이기 뒤에도 화면이 바뀐다: {string.Join(" / ", tries)}");
        // 버튼을 눌러도 이동·크기 모션이 생기지 않는다
        var created = app.Diag().GetProperty("created");
        int before = created.GetProperty("move").GetInt32() + created.GetProperty("scale").GetInt32();
        app.Select("nav.buttons");
        app.WaitDiag(x => S(x, "section"), s => s == "buttons", "버튼 절");
        app.Invoke("btn.primary.normal");
        Thread.Sleep(300);
        created = app.Diag().GetProperty("created");
        Assert.Equal(before, created.GetProperty("move").GetInt32() + created.GetProperty("scale").GetInt32());
        Assert.Equal(0, app.Close());
    }

    [Theory]
    [InlineData("--simulate-high-contrast", "aquatic", "highcontrast", false)]
    [InlineData("--simulate-high-contrast", "desert", "highcontrast", false)]
    [InlineData("--simulate-transparency-off", null, "opaque", true)]
    [InlineData("--simulate-energy-saver", null, "opaque", true)]
    [InlineData("--simulate-low-performance", null, "opaque", true)]
    public void SimulatedSystemSettingsTakeTheSamePathAsRealOnes(string flag, string? value, string material, bool lightsVisible)
    {
        string[] args = value is null ? ["--freeze-motion", flag] : ["--freeze-motion", flag, value];
        using var app = Showcase(args);
        var d = app.WaitDiag(x => x, x => S(x, "material") == material, "재질 " + material);
        Assert.False(d.GetProperty("glassAcrylic").GetBoolean());
        Assert.Equal(lightsVisible, d.GetProperty("lightsVisible").GetBoolean());
        Assert.False(d.GetProperty("aurora").GetBoolean());
        Assert.True(d.GetProperty("simulated").GetBoolean());
        Assert.Equal(0, app.Close());
    }

    [Fact]
    public void SimulatedAnimationsOffMeansReducedMotionFromTheStart()
    {
        using var app = Showcase("--simulate-animations-off", "--section", "motion");
        var d = app.WaitDiag(x => x, x => x.GetProperty("reduceMotion").GetBoolean(), "움직임 줄이기");
        Thread.Sleep(500);
        d = app.Diag();
        var active = d.GetProperty("active");
        Assert.Equal(0, active.GetProperty("move").GetInt32() + active.GetProperty("scale").GetInt32() + active.GetProperty("repeat").GetInt32());
        Assert.Equal(0, d.GetProperty("created").GetProperty("move").GetInt32());
        Assert.Equal(0, app.Close());
    }

    [Fact]
    public void DialogFocusesItsFirstButtonAndEscapeReturnsFocus()
    {
        // 탭 순환 가둠은 KeyboardTests가 실제 키로 확인한다 (WinUI 데스크톱에서는 앱 안에서 다음 초점 요소를 계산할 수 없다)
        using var app = Showcase("--freeze-motion", "--selftest", "dialog");
        var r = app.WaitSelfTest("dialog");
        Assert.Equal("dialog.cancel", r.GetProperty("initialFocus").GetString());
        Assert.True(r.GetProperty("closed").GetBoolean());
        Assert.Equal("dialog.open", r.GetProperty("focusAfterClose").GetString());
        Assert.Equal(0, app.Close());
    }

    public static TheoryData<string, string> LayoutCases()
    {
        var data = new TheoryData<string, string>();
        foreach (var s in Sections) { data.Add(s, "1"); data.Add(s, "1.5"); }
        return data;
    }

    /// <summary>넘침 검사가 좁은 칸의 긴 한 줄과 조상이 자르는 글은 잡고, 넉넉한 칸의 같은 글과 줄여 맞춘 글은 통과시킨다 (G4 M13 12·13라운드).</summary>
    [Fact]
    public void OverflowProbeCatchesAClippedLineButNotAFittingOne()
    {
        using var app = Showcase("--freeze-motion", "--selftest", "overflow");
        var result = app.WaitSelfTest("overflow");
        Assert.False(result.TryGetProperty("error", out var error), "자체 시험 오류: " + error);
        Assert.True(result.GetProperty("narrow").GetBoolean(), "좁은 칸(60)의 긴 한 줄을 넘침으로 잡지 못함");
        Assert.False(result.GetProperty("wide").GetBoolean(), "넉넉한 칸(1000)의 같은 글을 넘침으로 봄");
        Assert.True(result.GetProperty("clipped").GetBoolean(), "자기 칸은 넉넉하나 조상이 좁은 칸에서 자르는 글을 넘침으로 잡지 못함 (G4 13라운드)");
        Assert.False(result.GetProperty("scaled").GetBoolean(), "좁은 칸에 맞게 Viewbox로 줄인 글을 넘침으로 봄 (G4 13라운드)");
        Assert.True(result.GetProperty("wholeWords").GetBoolean(), "좁은 칸에서 끊을 곳 없는 긴 낱말의 WrapWholeWords 넘침을 잡지 못함 (G4 16라운드)");
        Assert.False(result.GetProperty("forced").GetBoolean(), "같은 낱말을 Wrap으로 칸 안에서 줄바꿈한 글을 넘침으로 봄 (G4 16라운드)");
        app.Close();
    }

    [Fact]
    public void HeaderActionsWrapAndFitInANarrowRow()
    {
        using var app = Showcase("--freeze-motion", "--selftest", "actionrow");
        var result = app.WaitSelfTest("actionrow");
        Assert.False(result.TryGetProperty("error", out var error), "자체 시험 오류: " + error);
        Assert.True(result.GetProperty("natural").GetDouble() > result.GetProperty("width").GetDouble(), "시험 단추 줄이 좁은 폭보다 넓지 않아 확인이 되지 않음: " + result);
        Assert.True(result.GetProperty("wideNatural").GetDouble() > result.GetProperty("width").GetDouble(), "넓은 단추가 줄보다 넓지 않아 확인이 되지 않음: " + result);
        Assert.True(result.GetProperty("fits").GetBoolean(), "단추·탭이 단추 줄 폭을 넘음 (G4 14라운드): " + result);
        Assert.True(result.GetProperty("tabOptionNatural").GetDouble() > result.GetProperty("width").GetDouble(), "긴 선택지가 줄보다 넓지 않아 확인이 되지 않음: " + result);
        Assert.True(result.GetProperty("clipped").GetArrayLength() == 0, "탭 선택지·단추 이름이 잘리거나 넘침 (G4 15라운드): " + result);
        Assert.True(result.GetProperty("wideLabelLines").GetDouble() > 1.5, "끊을 곳 없는 긴 단추 이름이 줄을 바꾸지 않음 (G4 16라운드): " + result);
        Assert.True(result.GetProperty("tabLabelLines").GetDouble() > 1.5, "줄보다 넓은 선택지 이름이 줄을 바꾸지 않음 (G4 16라운드): " + result);
        Assert.True(result.GetProperty("wrapped").GetBoolean(), "줄보다 넓은 단추 이름이 줄을 바꾸지 않음: " + result);
        Assert.True(result.GetProperty("lines").GetInt32() >= 2, "항목이 다음 줄로 넘어가지 않음: " + result);
        app.Close();
    }

    [Theory, MemberData(nameof(LayoutCases))]
    public void NothingIsClippedOrOverlapping(string section, string scale)
    {
        // 설계 5.8: 스크롤 밖은 잘림 0, 스크롤 안은 가로가 보기 안, 글자 잘림 0, 상호작용 요소 겹침 0
        // 대화상자 절은 대화상자를 연 채로 검사한다 (G4 M2 1라운드 지적 6)
        string[] extra = section == "dialog" ? ["--open-dialog"] : [];
        using var app = Showcase(["--freeze-motion", "--section", section, "--ui-scale", scale, "--selftest", "layout", .. extra]);
        var report = app.WaitSelfTest("layout").GetProperty("report");
        var trimmed = report.GetProperty("trimmed").EnumerateArray().Select(e => e.GetString()).ToArray();
        var overlaps = report.GetProperty("overlaps").EnumerateArray().Select(e => e.GetString()).ToArray();
        var overflowed = report.GetProperty("overflowed").EnumerateArray().Select(e => e.GetString()).ToArray();
        var problems = new List<string>();
        foreach (var item in report.GetProperty("items").EnumerateArray())
        {
            string id = item.GetProperty("id").GetString()!;
            double w = item.GetProperty("w").GetDouble(), h = item.GetProperty("h").GetDouble();
            double vw = item.GetProperty("vw").GetDouble(), vh = item.GetProperty("vh").GetDouble();
            bool inScroll = item.GetProperty("inScroll").GetBoolean();
            if (Math.Abs(vw - w) > 1) problems.Add($"{id} 가로 잘림 {vw:0}/{w:0}");
            if (!inScroll && Math.Abs(vh - h) > 1) problems.Add($"{id} 세로 잘림 {vh:0}/{h:0}");
        }
        Assert.True(trimmed.Length == 0, "글자 잘림: " + string.Join(", ", trimmed));
        Assert.True(overflowed.Length == 0, "글자 넘침: " + string.Join(", ", overflowed));
        Assert.True(overlaps.Length == 0, "겹침: " + string.Join(", ", overlaps));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.Equal(0, app.Close());
    }
}
