using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using NetPulse.Design.Settings;

namespace NetPulse.UiTests;

/// <summary>
/// 이전 이름의 데이터 이어받기 (M13 설계 A1) 화면 시험: 동의 경계(A1-2), 동의 뒤 설정·측정 설정·진단 기록·읽기 전용 기록 위치가 이어짐(A1-6·8),
/// 옛 이동 일지가 있으면 보류(A1-3). 옛 폴더는 시험 전용 <c>--legacy-data</c>(데모 + 격리 사용자 폴더에서만 받음)로 준다.
/// 상태 기계·중단 복구 같은 세부는 단위 시험(Design.Tests M13MigrationTests)이 본다.
/// </summary>
public sealed class M13MigrationUiTests
{
    private static string Screen(JsonElement d) => d.TryGetProperty("screen", out var s) ? s.GetString() ?? "" : "";

    private const string Profiles = """{"version":1,"lastUsedId":"p1","profiles":[]}""";

    /// <summary>옛 앱 사용자 폴더 (설정 라이트·트레이로 닫기 끔, 측정 설정, 진단 기록 2개, 기록 폴더, 동의·앱 기록). 경로를 돌려준다.</summary>
    private static string MakeLegacy(bool moveJournal = false)
    {
        string legacy = Path.Combine(Path.GetTempPath(), "clutchlink-ui-legacy-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(legacy);
        var records = new JsonObject
        {
            ["folder"] = null,
            ["extraFolders"] = new JsonArray(),
            ["move"] = moveJournal
                ? new JsonObject { ["kind"] = "new", ["from"] = @"C:\a", ["to"] = @"C:\b", ["ids"] = new JsonArray(), ["hashes"] = new JsonObject(), ["step"] = "moving", ["done"] = new JsonArray() }
                : null,
        };
        var settings = new JsonObject
        {
            ["version"] = 2,
            ["look"] = new JsonObject { ["theme"] = "light", ["aurora"] = true, ["reduceEffects"] = false, ["reduceMotion"] = false },
            ["resident"] = new JsonObject { ["closeToTray"] = false, ["notifyDropout"] = true, ["notifyRecovered"] = true, ["notifyFinished"] = true, ["trayHintShown"] = true },
            ["records"] = records,
            ["diagnosis"] = new JsonObject { ["tcpTargets"] = null, ["domains"] = null },
        };
        File.WriteAllText(Path.Combine(legacy, "settings.json"), settings.ToJsonString());
        File.WriteAllText(Path.Combine(legacy, "profiles.json"), Profiles);
        File.WriteAllText(Path.Combine(legacy, "terms.json"), """{"terms":"terms-1","acceptedAt":"2026-01-01T00:00:00Z"}""");
        Directory.CreateDirectory(Path.Combine(legacy, "diagnoses"));
        File.WriteAllText(Path.Combine(legacy, "diagnoses", "diagnosis-20261101-120000.json"), """{"version":1}""");
        File.WriteAllText(Path.Combine(legacy, "diagnoses", "diagnosis-20261102-120000.json"), """{"version":1}""");
        Directory.CreateDirectory(Path.Combine(legacy, "logs"));
        File.WriteAllText(Path.Combine(legacy, "logs", "app-log.jsonl"), "{}");
        Directory.CreateDirectory(Path.Combine(legacy, "records"));
        return legacy;
    }

    /// <summary>폴더 전체의 (상대 경로, 해시): 옛 폴더는 이어받기 전후가 같아야 한다 (지우지도 고치지도 않음).</summary>
    private static Dictionary<string, string> Snapshot(string folder) =>
        Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).ToDictionary(
            p => Path.GetRelativePath(folder, p),
            p => File.Exists(p) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))) : "dir");

    private static JsonElement? LogEvent(AppDriver app, string kind) =>
        app.ReadLog().Where(e => e.GetProperty("kind").GetString() == kind).Select(e => (JsonElement?)e.GetProperty("data")).LastOrDefault();

    private static void DeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void DecliningTermsMigratesNothing()
    {
        string legacy = MakeLegacy();
        try
        {
            var before = Snapshot(legacy);
            using var app = AppDriver.LaunchUnconsented(null, "--demo", "steady", "--legacy-data", legacy);
            app.WaitDiag(Screen, s => s == "terms", "사용 조건 화면");
            Thread.Sleep(1000);   // 동의 전에 이어받기가 시작되지 않는지 잠깐 지켜본다 (A1-2)
            Assert.Null(LogEvent(app, "migration"));
            app.Invoke("terms.decline");
            Assert.Equal(0, app.WaitExit(TimeSpan.FromSeconds(20)));
            Assert.Null(LogEvent(app, "migration"));
            foreach (var name in new[] { SettingsFormat.FileName, "profiles.json", "diagnoses", LegacyMigration.FileName, TermsConsent.FileName })
                Assert.False(File.Exists(Path.Combine(app.UserData, name)) || Directory.Exists(Path.Combine(app.UserData, name)), name + "이(가) 동의 거절 뒤에 생겼다");
            Assert.Equal(before, Snapshot(legacy));
        }
        finally { DeleteFolder(legacy); }
    }

    [Fact]
    public void AfterConsentSettingsProfilesDiagnosesAndReadOnlyRecordsCarryOver()
    {
        string legacy = MakeLegacy();
        try
        {
            var before = Snapshot(legacy);
            using var app = AppDriver.LaunchUnconsented(null, "--demo", "steady", "--screen", "home", "--legacy-data", legacy);
            app.WaitDiag(Screen, s => s == "terms", "사용 조건 화면");
            app.Invoke("terms.accept");   // 옛 동의는 이어받지 않고 다시 묻는다 (A1-10)
            app.FollowNextWindow();
            app.WaitDiag(Screen, s => s == "home", "홈");

            Assert.Equal((MigrationState.Done, (string?)null), LegacyMigration.Read(app.UserData));
            var load = SettingsFormat.Load(app.UserData);
            Assert.Equal(ThemePreference.Light, load.Settings.Look.Theme);
            Assert.False(load.Settings.Resident.CloseToTray);
            Assert.Empty(load.Settings.Records.ExtraFolders);   // 옛 위치는 쓰기 위치가 아니라 읽기 전용 (A1-8)
            Assert.Single(load.Settings.Records.Legacy);
            Assert.Equal(Profiles, File.ReadAllText(Path.Combine(app.UserData, "profiles.json")));
            Assert.Equal(2, Directory.GetFiles(Path.Combine(app.UserData, "diagnoses")).Length);
            Assert.Equal(1, LogEvent(app, "records")!.Value.GetProperty("legacy").GetInt32());   // 세계에 읽기 전용 위치로 들어감

            // 홈 안내 (이번 시작에서 이어받았을 때만, A1-9)와 설정 화면의 읽기 전용 위치
            AppDriver.WaitFor(() => app.Exists("home.migration"), b => b, "홈 이어받기 안내");
            app.Select("nav.settings");
            app.WaitDiag(Screen, s => s == "settings", "설정");
            var legacyDiag = app.WaitDiag(d => d.GetProperty("screenDiag").GetProperty("legacy"), l => l.ValueKind == JsonValueKind.Object, "설정 진단 값");
            Assert.Equal(1, legacyDiag.GetProperty("readOnly").GetInt32());
            Assert.False(legacyDiag.GetProperty("retryVisible").GetBoolean());
            Assert.Equal(0, app.Close());
            Assert.Equal(before, Snapshot(legacy));   // 옛 폴더는 그대로
        }
        finally { DeleteFolder(legacy); }
    }

    [Fact]
    public void ARecordFolderInsideTheOldAppsFolderIsResetToTheDefault()
    {
        // G4 M13 2~4라운드: 이관이 보류된 동안 옛 앱 기록 폴더의 하위 폴더를 저장 위치로 고른 상태. 다음 시작은 저장 위치를 기본으로 되돌려 저장하고
        // 그 하위 폴더를 읽기 전용 위치로 더해 그 안의 기록을 계속 보이며, 설정 카드에 알린다. 이어서 [위치 바꾸기]가 끝까지 된다
        string legacy = MakeLegacy();
        var userData = AppDriver.NewUserData();
        var scratch = AppDriver.NewUserData();
        var dest = userData + "-dest";
        try
        {
            string legacyRecords;
            using (var app = AppDriver.LaunchUnconsented(userData, "--demo", "steady", "--screen", "home", "--legacy-data", legacy))
            {
                app.WaitDiag(Screen, s => s == "terms", "사용 조건 화면");
                app.Invoke("terms.accept");
                app.FollowNextWindow();
                app.WaitDiag(Screen, s => s == "home", "홈");
                legacyRecords = SettingsFormat.Load(userData).Settings.Records.Legacy.Single();
                Assert.Equal(0, app.Close());
            }
            // 옛 기록 폴더의 하위 폴더에 그동안 쓴 기록 하나
            var custom = Path.Combine(legacyRecords, "custom");
            Directory.CreateDirectory(custom);
            var id = M5Fixtures.MakeRecord(scratch, "steady", new DateTimeOffset(2026, 11, 12, 20, 0, 0, TimeSpan.FromHours(9)), 2);
            Directory.Move(Path.Combine(scratch, "records", id), Path.Combine(custom, id));
            var path = Path.Combine(userData, "settings.json");
            var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            json["records"]!["folder"] = custom;
            File.WriteAllText(path, json.ToJsonString());
            Directory.CreateDirectory(dest);
            using (var again = AppDriver.LaunchWith(userData, "--demo", "steady", "--screen", "home", "--pick-folder", dest))
            {
                var rec = LogEvent(again, "records")!.Value;
                Assert.True(rec.GetProperty("legacyConflict").GetBoolean());
                Assert.True(rec.GetProperty("legacyReset").GetBoolean());
                Assert.False(rec.GetProperty("writeBlocked").GetBoolean());
                Assert.Equal(2, rec.GetProperty("legacy").GetInt32());   // 옛 기록 폴더 + 고른 하위 폴더 (둘 다 쓰기 금지)
                var saved = SettingsFormat.Load(userData).Settings.Records;
                Assert.Null(saved.Folder);
                Assert.Contains(custom, saved.Legacy);
                // 하위 폴더의 기록이 목록에 보인다
                again.Select("nav.records");
                again.WaitDiag(x => x.GetProperty("recent").GetProperty("items").GetArrayLength(), n => n == 1, "하위 폴더 기록");
                // 설정 카드 안내, 이어서 다른 위치로 바꾸기가 끝까지 된다 (설정과 실제 위치가 같다)
                again.Select("nav.settings");
                again.WaitDiag(Screen, s => s == "settings", "설정");
                AppDriver.WaitFor(() => again.Find("settings.records.legacy").Current.Name, n => n.Contains("기본 위치로 되돌렸습니다"), "충돌 안내");
                // 기본 위치에 옮길 기록이 없으면 확인 대화상자 없이 바로 바꾼다 (M13 최종 게이트: 확인창을 기다리다 시간 초과). 있으면 확인한다
                again.WaitDiag(x => x.GetProperty("screenDiag").GetProperty("records").GetProperty("changeEnabled").GetBoolean(), b => b, "바꾸기 켜짐");
                again.Invoke("settings.records.change");
                static bool Ended(System.Text.Json.JsonElement x) => M9SettingsTests.RecState(x) is "Done" or "Failed" or "Partial" or "Invalid" or "Conflict" or "Busy" or "Leftover" or "Stopped";
                var next = again.WaitDiag(x => x, x => x.GetProperty("dialogOpen").GetBoolean() || Ended(x), "확인창 또는 옮기기 끝");
                if (next.GetProperty("dialogOpen").GetBoolean()) again.Invoke("dialog.confirm");
                var d = again.WaitDiag(x => x, Ended, "옮기기 끝");
                Assert.Equal("Done", M9SettingsTests.RecState(d));
                Assert.Equal(dest, SettingsFormat.Load(userData).Settings.Records.Folder);
                Assert.True(Directory.Exists(Path.Combine(custom, id)));   // 읽기 전용 위치의 기록은 옮기지 않는다
                AppDriver.WaitFor(() => again.Find("settings.records.legacy").Current.Name, n => !n.Contains("기본 위치로 되돌렸습니다"), "안내 사라짐");
                Assert.Equal(0, again.Close());
            }
        }
        finally { AppDriver.DeleteUserData(userData); AppDriver.DeleteUserData(scratch); DeleteFolder(legacy); if (Directory.Exists(dest)) Directory.Delete(dest, true); }
    }

    [Fact]
    public void LegacyMoveInProgressDefersWithoutTouchingAnything()
    {
        string legacy = MakeLegacy(moveJournal: true);
        try
        {
            var before = Snapshot(legacy);
            using var app = AppDriver.LaunchUnconsented(null, "--demo", "steady", "--screen", "home", "--legacy-data", legacy);
            app.WaitDiag(Screen, s => s == "terms", "사용 조건 화면");
            app.Invoke("terms.accept");
            app.FollowNextWindow();
            app.WaitDiag(Screen, s => s == "home", "홈");

            Assert.Equal((MigrationState.Deferred, MigrationReason.LegacyMoving), LegacyMigration.Read(app.UserData));
            AppDriver.WaitFor(() => app.Exists("home.migration"), b => b, "홈 보류 안내");
            app.Select("nav.settings");
            app.WaitDiag(Screen, s => s == "settings", "설정");
            var legacyDiag = app.WaitDiag(d => d.GetProperty("screenDiag").GetProperty("legacy"), l => l.ValueKind == JsonValueKind.Object, "설정 진단 값");
            Assert.True(legacyDiag.GetProperty("retryVisible").GetBoolean(), "보류인데 [다시 시도]가 없다 (A1-7)");
            Assert.Equal(0, app.Close());
            Assert.Equal(before, Snapshot(legacy));
        }
        finally { DeleteFolder(legacy); }
    }
}
