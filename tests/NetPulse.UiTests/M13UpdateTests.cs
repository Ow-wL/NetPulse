using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NetPulse.Design.Settings;

namespace NetPulse.UiTests;

/// <summary>
/// M13 설계 U4 업데이트 알림과 설치 (GitHub에 접속하지 않음: 시험 피드 --update-feed, 설치기는 모의 실행).
/// 첫 실행 동의(가이드보다 먼저, 한 번), 끄면 접속 0, 지금 확인 → 새 판 알림·건너뛰기, 받아서 설치(모의), 해시 불일치, 측정 중 막힘.
/// </summary>
public sealed class M13UpdateTests
{
    private static JsonElement U(JsonElement d) => d.GetProperty("update");
    private static int Requests(JsonElement d) => U(d).GetProperty("requests").GetInt32();
    private static bool? Check(JsonElement d) => U(d).GetProperty("check").ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };
    private static string? Found(JsonElement d) => U(d).GetProperty("found").ValueKind == JsonValueKind.String ? U(d).GetProperty("found").GetString() : null;

    /// <summary>시험 피드 폴더: latest.json(GitHub 응답 꼴), SHA256SUMS.txt, 설치 파일(가짜 바이트). slow면 설치 파일을 천천히 준다</summary>
    private static string Feed(string version = "1.2.0", bool badHash = false, bool slow = false)
    {
        var folder = Path.Combine(Path.GetTempPath(), "clutchlink-feed-" + (slow ? "slow-" : "") + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        string name = $"ClutchLink-{version}-setup.exe";
        var bytes = Encoding.ASCII.GetBytes("fake installer " + version + (slow ? new string('.', 200) : ""));   // 느린 피드: 4바이트씩이라 취소할 틈이 있다
        File.WriteAllBytes(Path.Combine(folder, name), bytes);
        string sha = Convert.ToHexStringLower(SHA256.HashData(badHash ? [1, 2, 3] : bytes));
        File.WriteAllText(Path.Combine(folder, "SHA256SUMS.txt"), $"{sha}  {name}\n");
        File.WriteAllText(Path.Combine(folder, "latest.json"), $$"""
            {"id": 42, "tag_name": "v{{version}}", "url": "https://api.github.com/repos/Ow-wL/NetPulse/releases/42",
             "html_url": "https://github.com/Ow-wL/NetPulse/releases/tag/v{{version}}",
             "assets": [{"name": "{{name}}", "size": {{bytes.Length}}}, {"name": "SHA256SUMS.txt", "size": 80}]}
            """);
        return folder;
    }

    private static void Consented(string userData)
    {
        Directory.CreateDirectory(userData);
        File.WriteAllText(Path.Combine(userData, SettingsFormat.FileName), SettingsFormat.Serialize(SettingsFile.Default with
        {
            Update = UpdatePrefs.Default with { Check = true, AskedAt = DateTimeOffset.Now.ToString("o") },
            Guide = new GuideState(DateTimeOffset.Now.ToString("o"), false),
        }));
    }

    private static bool Logged(AppDriver app, string kind, Func<JsonElement, bool>? match = null) =>
        app.ReadLog().Any(e => e.GetProperty("kind").GetString() == kind && (match is null || match(e.GetProperty("data"))));

    private static void OpenSettings(AppDriver app)
    {
        app.Select("nav.settings");
        app.WaitDiag(d => M5Fixtures.Str(d, "screen"), s => s == "settings", "설정");
    }

    [Fact]
    public void ConsentIsAskedOnceBeforeTheGuide()
    {
        var userData = AppDriver.NewUserData();
        var feed = Feed();
        try
        {
            M5Fixtures.SaveProfile(userData, "steady");
            using (var app = AppDriver.LaunchWith(userData, "--demo", "steady", "--screen", "home", "--guide", "on", "--update-feed", feed))
            {
                AppDriver.WaitFor(() => app.Exists("dialog.confirm"), b => b, "동의 대화상자");
                Assert.Equal("새 판 알림을 받을까요?", app.Find("dialog.panel").Current.Name);
                Assert.False(M5Fixtures.Str(app.Diag(), "guide", "open") == "True");
                app.Invoke("dialog.confirm");   // 알림 받기
                app.WaitDiag(Check, c => c == true, "동의 저장");
                app.WaitDiag(d => d.GetProperty("guide").GetProperty("open").GetBoolean(), o => o, "가이드가 이어서 뜸");
                Assert.Equal(0, Requests(app.Diag()));   // 동의했어도 30초 전에는 접속하지 않는다
                Assert.Equal(0, app.Close());
            }
            Assert.Contains("\"check\": true", File.ReadAllText(Path.Combine(userData, SettingsFormat.FileName)));
            using (var again = AppDriver.LaunchWith(userData, "--demo", "steady", "--screen", "home", "--guide", "on", "--update-feed", feed))
            {
                again.WaitDiag(d => d.GetProperty("guide").GetProperty("open").GetBoolean(), o => o, "가이드만 뜸");
                Assert.True(again.Exists("guide.next"));   // 열린 것은 가이드다 (동의는 다시 묻지 않음)
                Assert.Single(again.ReadLog(), e => e.GetProperty("kind").GetString() == "updateConsentAsked");   // 앱 기록은 이어 쓴다: 첫 실행의 한 번뿐
                Assert.Equal(0, again.Close());
            }
        }
        finally { AppDriver.DeleteUserData(userData); Directory.Delete(feed, true); }
    }

    [Fact]
    public void DecliningMeansNoAccess()
    {
        var userData = AppDriver.NewUserData();
        var feed = Feed();
        try
        {
            M5Fixtures.SaveProfile(userData, "steady");
            using var app = AppDriver.LaunchWith(userData, "--demo", "steady", "--screen", "home", "--update-feed", feed);
            AppDriver.WaitFor(() => app.Exists("dialog.confirm"), b => b, "동의 대화상자");
            app.Invoke("dialog.cancel");   // 받지 않기 (Esc와 같은 경로)
            app.WaitDiag(Check, c => c == false, "거절 저장");
            OpenSettings(app);
            Assert.False(app.Find("settings.update.now").Current.IsEnabled);
            Assert.Contains("꺼져 있어", app.Text("settings.update.status"));
            Thread.Sleep(1000);
            Assert.Equal(0, Requests(app.Diag()));
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); Directory.Delete(feed, true); }
    }

    [Fact]
    public void WithUpdateOffNothingIsAskedOrSent()
    {
        var userData = AppDriver.NewUserData();
        try
        {
            M5Fixtures.SaveProfile(userData, "steady");
            using var app = AppDriver.LaunchWith(userData, "--demo", "steady", "--screen", "home", "--guide", "on");   // 시험 도구가 --update off를 넣는다
            app.WaitDiag(d => d.GetProperty("guide").GetProperty("open").GetBoolean(), o => o, "가이드");
            var d = app.Diag();
            Assert.False(U(d).GetProperty("enabled").GetBoolean());
            Assert.Null(Check(d));
            Assert.Equal(0, Requests(d));
            Assert.False(Logged(app, "updateConsentAsked"));
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); }
    }

    [Fact]
    public void CheckNowNotifiesSkipsAndInstallsAsADryRun()
    {
        var userData = AppDriver.NewUserData();
        var feed = Feed();
        try
        {
            M5Fixtures.SaveProfile(userData, "steady");
            Consented(userData);
            using var app = AppDriver.LaunchWith(userData, "--demo", "steady", "--screen", "home", "--update-feed", feed);
            OpenSettings(app);
            app.Invoke("settings.update.now");
            app.WaitDiag(Found, f => f == "1.2.0", "새 판 찾음");
            AppDriver.WaitFor(() => app.Exists("update.notice.install"), b => b, "알림 단추");
            Assert.Contains("1.2.0", app.Text("settings.update.status"));
            app.Invoke("update.notice.skip");
            app.WaitDiag(d => M5Fixtures.Str(d, "update", "skipped"), s => s == "1.2.0", "건너뛰기");
            // 설정의 [업데이트]는 건너뛴 판도 받을 수 있다
            app.Invoke("settings.update.install");
            AppDriver.WaitFor(() => app.Exists("dialog.confirm") && app.Find("dialog.panel").Current.Name == "업데이트를 받을까요?", b => b, "받기 안내");
            app.Invoke("dialog.confirm");
            AppDriver.WaitFor(() => app.Exists("dialog.confirm") && app.Find("dialog.panel").Current.Name == "설치를 시작할까요?", b => b, "설치 확인");
            Assert.True(Logged(app, "updateDownload", x => x.GetProperty("outcome").GetString() == "ok"));
            app.Invoke("dialog.confirm");
            AppDriver.WaitFor(() => Logged(app, "updateLaunch", x => x.TryGetProperty("dryRun", out var dr) && dr.GetBoolean()), b => b, "모의 실행");
            Assert.True(app.Alive);   // 모의 실행이라 앱은 그대로
            Assert.True(app.Diag().GetProperty("update").GetProperty("local").GetBoolean());
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); Directory.Delete(feed, true); }
    }

    [Fact]
    public void APortableCopyIsOnlyToldAboutTheNewRelease()
    {
        // 사용자 결정 2026-11-26 "포터블은 안내만": 받거나 설치하지 않고 알림과 릴리스 페이지만
        var userData = AppDriver.NewUserData();
        var feed = Feed();
        try
        {
            M5Fixtures.SaveProfile(userData, "steady");
            Consented(userData);
            using var app = AppDriver.LaunchWith(userData, "--demo", "steady", "--screen", "home", "--update-feed", feed, "--update-install-kind", "portable");
            OpenSettings(app);
            app.Invoke("settings.update.now");
            app.WaitDiag(Found, f => f == "1.2.0", "새 판 찾음");
            AppDriver.WaitFor(() => app.Exists("update.notice.page"), b => b, "알림");
            Assert.False(app.Exists("update.notice.install"));
            Assert.False(app.Diag().GetProperty("update").GetProperty("installed").GetBoolean());
            Assert.Contains("포터블", app.Text("settings.update.status"));
            Assert.False(app.Exists("settings.update.install"));   // [업데이트] 단추 없음 (접힌 요소는 자동화 트리에 없다)
            app.Invoke("update.notice.page");
            AppDriver.WaitFor(() => Logged(app, "updatePage", x => x.GetProperty("dryRun").GetBoolean()), b => b, "페이지 열기(모의)");
            Assert.False(Logged(app, "updateDownload"));
            Assert.False(Directory.Exists(Path.Combine(userData, "updates")) && Directory.EnumerateDirectories(Path.Combine(userData, "updates")).Any());
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); Directory.Delete(feed, true); }
    }

    [Fact]
    public void CancellingADownloadStopsItAndLeavesNoAttemptFolder()
    {
        // G4 M13 1라운드 중요 1: 진행 대화상자 [취소] → 받기 멈춤, 늦게 끝난 작업이 다른 대화상자를 닫지 않음, 시도 폴더 지움
        var userData = AppDriver.NewUserData();
        var feed = Feed(slow: true);
        try
        {
            M5Fixtures.SaveProfile(userData, "steady");
            Consented(userData);
            using var app = AppDriver.LaunchWith(userData, "--demo", "steady", "--screen", "home", "--update-feed", feed);
            OpenSettings(app);
            app.Invoke("settings.update.now");
            app.WaitDiag(Found, f => f == "1.2.0", "새 판 찾음");
            app.Invoke("settings.update.install");
            AppDriver.WaitFor(() => app.Exists("dialog.confirm"), b => b, "받기 안내");
            app.Invoke("dialog.confirm");
            AppDriver.WaitFor(() => app.Exists("update.progress"), b => b, "진행 대화상자");
            // 설치 파일 본문을 실제로 받기 시작한 뒤에 취소한다 (G4 M13 2라운드 중요 4)
            AppDriver.WaitFor(() => app.Find("update.progress").Current.Name, n => n.Contains("%") && !n.Contains(" 0%"), "받는 중");
            app.Invoke("dialog.cancel");   // 취소
            AppDriver.WaitFor(() => Logged(app, "updateDownload", x => x.GetProperty("outcome").GetString() == "failed" && x.GetProperty("kind").GetString() == "cancelled"), b => b, "받기 멈춤 (취소)");
            app.WaitDiag(d => M5Fixtures.Str(d, "update", "phase"), p => p == "idle", "업데이트 쉼");
            Assert.False(Logged(app, "updateLaunch"));
            Assert.False(app.Exists("update.fail.retry"));   // 사용자가 취소한 것은 실패 알림이 아니다
            AppDriver.WaitFor(() => !Directory.Exists(Path.Combine(userData, "updates")) || !Directory.EnumerateDirectories(Path.Combine(userData, "updates")).Any(), b => b, "시도 폴더 지움");
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); Directory.Delete(feed, true); }
    }

    [Fact]
    public void WithoutAMeasurementSetupTheInstallStillOpens()
    {
        // G4 M13 1라운드 중요 2: 측정 설정이 없는 첫 실행(NoProfile)도 측정하지 않는 상태라 설치 확인까지 간다 (모의 실행)
        var userData = AppDriver.NewUserData();
        var feed = Feed();
        try
        {
            Consented(userData);
            using var app = AppDriver.LaunchWith(userData, "--demo", "steady", "--update-feed", feed);
            app.WaitDiag(d => M5Fixtures.Str(d, "host"), s => s == "NoProfile", "측정 설정 없음");
            OpenSettings(app);
            app.Invoke("settings.update.now");
            app.WaitDiag(Found, f => f == "1.2.0", "새 판 찾음");
            app.Invoke("settings.update.install");
            AppDriver.WaitFor(() => app.Exists("dialog.confirm"), b => b, "받기 안내");
            app.Invoke("dialog.confirm");
            AppDriver.WaitFor(() => app.Exists("dialog.confirm") && app.Find("dialog.panel").Current.Name == "설치를 시작할까요?", b => b, "설치 확인");
            app.Invoke("dialog.confirm");
            AppDriver.WaitFor(() => Logged(app, "updateLaunch", x => x.TryGetProperty("dryRun", out var dr) && dr.GetBoolean()), b => b, "모의 실행");
            // 모의 실행 뒤에는 측정 시작 막기가 풀린다 (G4 M13 2라운드 중요 4)
            app.WaitDiag(d => (M5Fixtures.Str(d, "update", "phase"), M5Fixtures.Str(d, "update", "startsBlocked")), s => s == ("idle", "False"), "막기 풂");
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); Directory.Delete(feed, true); }
    }

    [Fact]
    public void AHashMismatchFailsAndKeepsTheApp()
    {
        var userData = AppDriver.NewUserData();
        var feed = Feed(badHash: true);
        try
        {
            M5Fixtures.SaveProfile(userData, "steady");
            Consented(userData);
            using var app = AppDriver.LaunchWith(userData, "--demo", "steady", "--screen", "home", "--update-feed", feed);
            OpenSettings(app);
            app.Invoke("settings.update.now");
            app.WaitDiag(Found, f => f == "1.2.0", "새 판 찾음");
            app.Invoke("settings.update.install");
            AppDriver.WaitFor(() => app.Exists("dialog.confirm"), b => b, "받기 안내");
            app.Invoke("dialog.confirm");
            AppDriver.WaitFor(() => app.Exists("update.fail.retry"), b => b, "실패 알림");
            Assert.True(Logged(app, "updateDownload", x => x.GetProperty("outcome").GetString() == "failed" && x.GetProperty("kind").GetString() == "hash"));
            Assert.False(Logged(app, "updateLaunch"));
            Assert.True(app.Alive);
            Assert.Empty(Directory.EnumerateDirectories(Path.Combine(userData, "updates")));   // 그 시도 폴더는 지웠다
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); Directory.Delete(feed, true); }
    }

    [Fact]
    public void NothingIsSentWhileMeasuring()
    {
        var userData = AppDriver.NewUserData();
        var feed = Feed();
        try
        {
            M5Fixtures.SaveProfile(userData, "steady");
            Consented(userData);
            using var app = AppDriver.LaunchWith(userData, "--demo", "steady", "--start", "--update-feed", feed);
            app.WaitDiag(d => M5Fixtures.Str(d, "host"), s => s == "Measuring", "측정 중");
            OpenSettings(app);
            app.Invoke("settings.update.now");
            AppDriver.WaitFor(() => app.Text("settings.update.status"), t => t.Contains("측정 중에는"), "측정 중 안내");
            Assert.Equal(0, Requests(app.Diag()));
            Assert.Equal(0, app.Close());
        }
        finally { AppDriver.DeleteUserData(userData); Directory.Delete(feed, true); }
    }
}
