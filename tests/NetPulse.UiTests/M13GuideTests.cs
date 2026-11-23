using System.IO;
using System.Text.Json;

namespace NetPulse.UiTests;

/// <summary>
/// M13 설계 E 초기 가이드와 C 홈 작업 세 갈래: 첫 실행 연결 확인 화면에서 한 번, 끝까지 보기·건너뛰기를 기억, 다시 보지 않음,
/// 측정 설정이 이미 있으면(이관 사용자) 첫 홈에서 한 번, 설정에서 다시 보기. 홈의 작업 갈래·범위 문구·렉 종류 대화상자.
/// </summary>
public sealed class M13GuideTests
{
    private static bool GuideOpen(JsonElement d) => d.GetProperty("guide").GetProperty("open").GetBoolean();
    private static string GuideLast(JsonElement d) => M5Fixtures.Str(d, "guide", "last");

    [Fact]
    public void GuideShowsOnFirstRunOnceAndIsRemembered()
    {
        var userData = AppDriver.NewUserData();
        try
        {
            using (var app = AppDriver.LaunchGuideDefault(userData, "--demo", "vpn"))
            {
                app.WaitDiag(d => GuideOpen(d), o => o, "초기 가이드 열림");
                Assert.Equal("1 / 4", app.Text("guide.step"));
                for (int i = 0; i < 3; i++) app.Invoke("guide.next");
                Assert.Equal("4 / 4", app.Text("guide.step"));
                Assert.Contains("게임 서버까지는 재지 않고", app.Text("guide.body"));
                Assert.Equal("시작하기", app.Find("guide.next").Current.Name);
                var problems = M5MatrixTests.LayoutProblems(app.LayoutNow());
                Assert.True(problems.Count == 0, string.Join("\n", problems));
                app.Invoke("guide.next");
                app.WaitDiag(d => GuideLast(d), s => s == "finished", "끝까지 봄");
                Assert.Equal(0, app.Close());
            }
            var settings = File.ReadAllText(Path.Combine(userData, "settings.json"));
            Assert.Contains("\"seenAt\"", settings);
            Assert.Contains("\"skipped\": false", settings);
            using (var again = AppDriver.LaunchGuideDefault(userData, "--demo", "vpn"))
            {
                again.WaitDiag(d => M5Fixtures.Str(d, "screen"), s => s == "firstrun", "첫 실행 화면");
                again.WaitDiag(d => d.GetProperty("guide").GetProperty("seen").GetBoolean(), s => s, "본 기록");
                Thread.Sleep(1500);   // 연결 확인이 끝나 제안이 그려질 시간
                Assert.False(GuideOpen(again.Diag()));
                Assert.Equal(0, again.Close());
            }
        }
        finally { AppDriver.DeleteUserData(userData); }
    }

    [Fact]
    public void SkippingIsRememberedAsSkipped()
    {
        var userData = AppDriver.NewUserData();
        try
        {
            using var app = AppDriver.LaunchWith(userData, "--demo", "vpn", "--guide", "on");
            app.WaitDiag(d => GuideOpen(d), o => o, "초기 가이드 열림");
            app.Invoke("dialog.cancel");   // 건너뛰기
            app.WaitDiag(d => GuideLast(d), s => s == "skipped", "건너뜀");
            Assert.True(app.Diag().GetProperty("guide").GetProperty("skipped").GetBoolean());
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); }
    }

    [Fact]
    public void UserWithSavedSettingsSeesTheGuideOnTheFirstHome()
    {
        var userData = AppDriver.NewUserData();
        try
        {
            M5Fixtures.Prepare(userData, "profile");   // 측정 설정을 이어받은 사용자처럼 첫 실행 화면을 건너뛴다
            using var app = AppDriver.LaunchGuideDefault(userData, "--demo", "steady", "--screen", "home");
            app.WaitDiag(d => GuideOpen(d), o => o, "첫 홈에서 초기 가이드");
            Assert.Equal("home", M5Fixtures.Str(app.Diag(), "screen"));
            app.Invoke("dialog.cancel");
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); }
    }

    [Fact]
    public void SettingsCanShowTheGuideAgain()
    {
        using var app = AppDriver.Launch("--demo", "steady", "--screen", "settings");
        app.WaitDiag(d => M5Fixtures.Str(d, "screen"), s => s == "settings", "설정");
        Assert.False(GuideOpen(app.Diag()));
        app.Invoke("settings.about.guide");
        app.WaitDiag(d => GuideOpen(d), o => o, "다시 보기");
        app.Invoke("dialog.cancel");
        Assert.Equal(0, app.Close());
    }

    [Fact]
    public void HomeShowsThreeTasksScopeAndLagTypes()
    {
        var userData = AppDriver.NewUserData();
        try
        {
            M5Fixtures.Prepare(userData, "profile");
            using var app = AppDriver.LaunchWith(userData, "--demo", "steady", "--screen", "home");
            app.WaitDiag(d => M5Fixtures.Str(d, "screen"), s => s == "home", "홈");
            foreach (var id in new[] { "home.task.quick", "home.task.record", "home.task.records" }) Assert.True(app.Exists(id), id);
            Assert.Equal("측정 시작", app.Find("home.task.record.go").Current.Name);
            Assert.Contains("게임 서버는 재지 않음", app.Text("home.scope"));
            app.Invoke("home.lagtypes");
            app.WaitDiag(d => true, _ => app.Exists("home.lagtypes.server"), "렉 종류 대화상자");
            var problems = M5MatrixTests.LayoutProblems(app.LayoutNow());
            Assert.True(problems.Count == 0, string.Join("\n", problems));
            app.Invoke("dialog.cancel");
            app.Invoke("home.task.records.go");
            app.WaitDiag(d => M5Fixtures.Str(d, "screen"), s => s == "records", "기록 화면");
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); }
    }
}
