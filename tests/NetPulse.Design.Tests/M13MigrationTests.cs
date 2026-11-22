using System.Security.Cryptography;
using System.Text.Json.Nodes;
using NetPulse.Design.Settings;

namespace NetPulse.Design.Tests;

/// <summary>이전 이름의 데이터 이어받기 (M13 설계 A1): 상태 기계, 중단 복구, 새 앱 저장값 보존, 원본 보존, 읽기 전용 위치 모으기.</summary>
public sealed class M13MigrationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "clutchlink-migration-" + Guid.NewGuid().ToString("N")[..8]);
    private string Legacy => Path.Combine(root, "NetPulse");
    private string Target => Path.Combine(root, "ClutchLink");
    private string LegacyTemp => Path.Combine(root, "temp", "NetPulse", "records");

    public M13MigrationTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private MigrationPaths Paths => new(Legacy, Target, [LegacyTemp]);

    private sealed class Lock : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private MigrationResult Run(Lock? held = null, Func<string, string?>? resolve = null)
    {
        held ??= new Lock();
        return LegacyMigration.Run(Paths, () => held, resolve ?? (_ => null));
    }

    private MigrationResult RunLocked() => LegacyMigration.Run(Paths, () => null, _ => null);

    private static string Settings(string theme = "light", string? folder = null, string[]? extra = null, bool journal = false)
    {
        var records = new JsonObject
        {
            ["folder"] = folder,
            ["extraFolders"] = new JsonArray((extra ?? []).Select(e => (JsonNode?)JsonValue.Create(e)).ToArray()),
            ["move"] = journal ? new JsonObject { ["kind"] = "new", ["from"] = @"C:\a", ["to"] = @"C:\b", ["ids"] = new JsonArray(), ["hashes"] = new JsonObject(), ["step"] = "moving", ["done"] = new JsonArray() } : null,
        };
        return new JsonObject
        {
            ["version"] = 2,
            ["look"] = new JsonObject { ["theme"] = theme, ["aurora"] = true, ["reduceEffects"] = false, ["reduceMotion"] = false },
            ["resident"] = new JsonObject { ["closeToTray"] = false, ["notifyDropout"] = true, ["notifyRecovered"] = true, ["notifyFinished"] = true, ["trayHintShown"] = true },
            ["records"] = records,
            ["diagnosis"] = new JsonObject { ["tcpTargets"] = null, ["domains"] = null },
        }.ToJsonString();
    }

    private const string Profiles = """{"version":1,"lastUsedId":"p1","profiles":[]}""";

    private void MakeLegacy(string? settings = null)
    {
        Directory.CreateDirectory(Legacy);
        File.WriteAllText(Path.Combine(Legacy, "settings.json"), settings ?? Settings());
        File.WriteAllText(Path.Combine(Legacy, "profiles.json"), Profiles);
        File.WriteAllText(Path.Combine(Legacy, "terms.json"), """{"terms":"terms-1","acceptedAt":"2026-01-01T00:00:00Z"}""");
        Directory.CreateDirectory(Path.Combine(Legacy, "diagnoses"));
        File.WriteAllText(Path.Combine(Legacy, "diagnoses", "diagnosis-20261101-120000.json"), """{"version":1}""");
        File.WriteAllText(Path.Combine(Legacy, "diagnoses", "diagnosis-20261102-120000.json"), """{"version":1}""");
        Directory.CreateDirectory(Path.Combine(Legacy, "logs"));
        File.WriteAllText(Path.Combine(Legacy, "logs", "app-log.jsonl"), "{}");
        File.WriteAllText(Path.Combine(Legacy, "startup-trace.json"), "{}");
        Directory.CreateDirectory(Path.Combine(Legacy, "records"));
    }

    /// <summary>원본 폴더 전체의 (상대 경로, 해시) 목록: 이관 전후가 같아야 한다.</summary>
    private Dictionary<string, string> Snapshot(string folder) =>
        Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).ToDictionary(
            p => Path.GetRelativePath(folder, p),
            p => File.Exists(p) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))) : "dir");

    [Fact]
    public void NoLegacyFolderIsNone()
    {
        var r = Run();
        Assert.Equal(MigrationState.None, r.State);
        Assert.False(r.Ran);
        Assert.Equal((MigrationState.None, (string?)null), LegacyMigration.Read(Target));
        Assert.False(File.Exists(Path.Combine(Target, "settings.json")));
    }

    [Fact]
    public void CopiesSettingsProfilesDiagnosesOnlyAndLeavesSourceUntouched()
    {
        MakeLegacy();
        var before = Snapshot(Legacy);
        var held = new Lock();
        var r = Run(held);
        Assert.Equal(MigrationState.Done, r.State);
        Assert.True(r.Ran);
        Assert.True(held.Disposed);   // 옛 앱 잠금은 끝나면 놓는다
        Assert.Equal(["diagnoses", "profiles", "settings"], r.Copied.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(2, r.DiagnosesCopied);
        Assert.Empty(r.Skipped);
        Assert.Equal(before, Snapshot(Legacy));   // 원본은 그대로 (지우지도 고치지도 않음)
        // 동의·앱 기록·시작 기록은 가져오지 않는다 (A1-6, A1-10)
        Assert.False(File.Exists(Path.Combine(Target, "terms.json")));
        Assert.False(Directory.Exists(Path.Combine(Target, "logs")));
        Assert.False(File.Exists(Path.Combine(Target, "startup-trace.json")));
        Assert.False(Directory.Exists(Path.Combine(Target, LegacyMigration.TempFolder)));
        Assert.Equal(Profiles, File.ReadAllText(Path.Combine(Target, "profiles.json")));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(Target, "diagnoses")).Length);
        var load = SettingsFormat.Load(Target);
        Assert.Equal(SettingsLoadStatus.Loaded, load.Status);
        Assert.Equal(ThemePreference.Light, load.Settings.Look.Theme);
        Assert.False(load.Settings.Resident.CloseToTray);
        Assert.Null(load.Settings.Records.Folder);
        Assert.Empty(load.Settings.Records.ExtraFolders);   // 옛 위치는 쓰기 위치(ExtraFolders)로 넣지 않는다 (A1-8)
        Assert.Equal([Path.Combine(Legacy, "records")], load.Settings.Records.Legacy);
        Assert.Equal((MigrationState.Done, (string?)null), LegacyMigration.Read(Target));
    }

    [Fact]
    public void DoneIsNotRepeated()
    {
        MakeLegacy();
        Assert.Equal(MigrationState.Done, Run().State);
        File.WriteAllText(Path.Combine(Legacy, "diagnoses", "diagnosis-20261103-120000.json"), """{"version":1}""");
        var again = Run();
        Assert.Equal(MigrationState.Done, again.State);
        Assert.False(again.Ran);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(Target, "diagnoses")).Length);
    }

    [Fact]
    public void LegacyRunningIsDeferredAndRetriedNextStart()
    {
        MakeLegacy();
        var r = RunLocked();
        Assert.Equal(MigrationState.Deferred, r.State);
        Assert.Equal(MigrationReason.LegacyRunning, r.Reason);
        Assert.True(r.Ran);
        Assert.False(File.Exists(Path.Combine(Target, "settings.json")));
        Assert.False(File.Exists(Path.Combine(Target, "profiles.json")));
        // 옛 앱을 닫고 다시 시작하면 이어받는다
        Assert.Equal(MigrationState.Done, Run().State);
        Assert.True(File.Exists(Path.Combine(Target, "profiles.json")));
    }

    [Fact]
    public void LegacyMoveJournalIsDeferredWithoutTouchingAnything()
    {
        MakeLegacy(Settings(journal: true));
        var before = Snapshot(Legacy);
        var r = Run();
        Assert.Equal(MigrationState.Deferred, r.State);
        Assert.Equal(MigrationReason.LegacyMoving, r.Reason);
        Assert.Equal(before, Snapshot(Legacy));
        Assert.False(File.Exists(Path.Combine(Target, "settings.json")));
        Assert.False(File.Exists(Path.Combine(Target, "profiles.json")));
        Assert.False(Directory.Exists(Path.Combine(Target, LegacyMigration.TempFolder)));
    }

    [Fact]
    public void InterruptedRunStartsOverAndCleansTemp()
    {
        MakeLegacy();
        Directory.CreateDirectory(Path.Combine(Target, LegacyMigration.TempFolder, "settings"));
        File.WriteAllText(Path.Combine(Target, LegacyMigration.TempFolder, "settings", "settings.json"), "half");
        File.WriteAllText(Path.Combine(Target, LegacyMigration.FileName), """{"version":1,"state":"running"}""");
        var r = Run();
        Assert.Equal(MigrationState.Done, r.State);
        Assert.False(Directory.Exists(Path.Combine(Target, LegacyMigration.TempFolder)));
        Assert.Equal(SettingsLoadStatus.Loaded, SettingsFormat.Load(Target).Status);
    }

    [Fact]
    public void ExistingNewSettingsAndProfilesAreKept()
    {
        MakeLegacy(Settings(theme: "light"));
        Directory.CreateDirectory(Target);
        var mine = SettingsFile.Default with { Look = AppSettings.Default with { Theme = ThemePreference.System } };
        File.WriteAllText(Path.Combine(Target, "settings.json"), SettingsFormat.Serialize(mine));
        const string myProfiles = """{"version":1,"lastUsedId":"mine","profiles":[]}""";
        File.WriteAllText(Path.Combine(Target, "profiles.json"), myProfiles);
        Directory.CreateDirectory(Path.Combine(Target, "diagnoses"));
        File.WriteAllText(Path.Combine(Target, "diagnoses", "diagnosis-20261101-120000.json"), """{"mine":true}""");
        File.WriteAllText(Path.Combine(Target, LegacyMigration.FileName), """{"version":1,"state":"pending"}""");

        var r = Run();
        Assert.Equal(MigrationState.Done, r.State);
        var load = SettingsFormat.Load(Target);
        Assert.Equal(ThemePreference.System, load.Settings.Look.Theme);   // 새 앱이 저장한 값은 덮지 않는다 (A1-7)
        Assert.Equal([Path.Combine(Legacy, "records")], load.Settings.Records.Legacy);   // 읽기 전용 위치만 더한다
        Assert.Equal(myProfiles, File.ReadAllText(Path.Combine(Target, "profiles.json")));
        Assert.Equal("""{"mine":true}""", File.ReadAllText(Path.Combine(Target, "diagnoses", "diagnosis-20261101-120000.json")));
        Assert.Equal(1, r.DiagnosesCopied);
        Assert.DoesNotContain("settings", r.Copied);
        Assert.DoesNotContain("profiles", r.Copied);
    }

    [Fact]
    public void FailedWaitsForRetryRequest()
    {
        MakeLegacy();
        Directory.CreateDirectory(Target);
        File.WriteAllText(Path.Combine(Target, LegacyMigration.FileName), """{"version":1,"state":"failed","reason":"IOException"}""");
        var r = Run();
        Assert.Equal(MigrationState.Failed, r.State);
        Assert.False(r.Ran);
        Assert.False(File.Exists(Path.Combine(Target, "profiles.json")));
        Assert.True(LegacyMigration.RequestRetry(Target));
        Assert.Equal(MigrationState.Pending, LegacyMigration.Read(Target).State);
        Assert.Equal(MigrationState.Done, Run().State);
        Assert.True(File.Exists(Path.Combine(Target, "profiles.json")));
    }

    [Fact]
    public void RetryRequestOnlyFromDeferredOrFailed()
    {
        Directory.CreateDirectory(Target);
        Assert.False(LegacyMigration.RequestRetry(Target));   // 상태 파일 없음
        File.WriteAllText(Path.Combine(Target, LegacyMigration.FileName), """{"version":1,"state":"done"}""");
        Assert.False(LegacyMigration.RequestRetry(Target));
        File.WriteAllText(Path.Combine(Target, LegacyMigration.FileName), """{"version":1,"state":"deferred","reason":"legacy-running"}""");
        Assert.True(LegacyMigration.RequestRetry(Target));
    }

    [Fact]
    public void CorruptLegacySettingsAreSkippedWithoutMovingTheSource()
    {
        MakeLegacy("{ not json");
        var before = Snapshot(Legacy);
        var r = Run();
        Assert.Equal(MigrationState.Done, r.State);
        Assert.Contains("settings", r.Skipped);
        Assert.Contains("profiles", r.Copied);
        Assert.Equal(before, Snapshot(Legacy));   // 손상 설정을 .corrupt로 옮기는 동작이 원본에 닿지 않는다
        var load = SettingsFormat.Load(Target);
        Assert.Equal(ThemePreference.Dark, load.Settings.Look.Theme);   // 기본값
        Assert.Single(load.Settings.Records.Legacy);
    }

    [Fact]
    public void CollectsLegacyRecordFoldersOnceEach()
    {
        var custom = Path.Combine(root, "custom");
        var extraA = Path.Combine(root, "old-a");
        var missingCustom = Path.Combine(root, "usb", "records");   // 지금 없는 사용자 지정 폴더도 연결해 둔다 (나중에 꽂으면 보인다)
        Directory.CreateDirectory(custom);
        Directory.CreateDirectory(extraA);
        Directory.CreateDirectory(LegacyTemp);
        MakeLegacy(Settings(folder: custom, extra: [extraA, extraA.ToUpperInvariant() + Path.DirectorySeparatorChar, missingCustom,
            Path.Combine(Target, "records")]));   // 새 사용자 폴더와 겹치는 곳은 빼낸다
        var r = Run();
        Assert.Equal(MigrationState.Done, r.State);
        var legacy = SettingsFormat.Load(Target).Settings.Records.Legacy;
        Assert.Equal([Path.Combine(Legacy, "records"), custom, extraA, missingCustom, LegacyTemp], legacy);
        Assert.Equal(5, r.Linked);
    }

    [Fact]
    public void JunctionAliasIsLinkedOnce()
    {
        var real = Path.Combine(root, "real-records");
        var alias = Path.Combine(root, "alias-records");
        Directory.CreateDirectory(real);
        Directory.CreateDirectory(alias);
        MakeLegacy(Settings(folder: real, extra: [alias]));
        // 실제 경로 풀기를 흉내: alias → real
        string? Resolve(string p) => string.Equals(Path.TrimEndingDirectorySeparator(p), alias, StringComparison.OrdinalIgnoreCase) ? real : p;
        Run(resolve: Resolve);
        var legacy = SettingsFormat.Load(Target).Settings.Records.Legacy;
        Assert.Equal([Path.Combine(Legacy, "records"), real], legacy);
    }

    [Fact]
    public void UnreadableProfilesAreSkipped()
    {
        MakeLegacy();
        File.WriteAllText(Path.Combine(Legacy, "profiles.json"), "[1,2");
        var r = Run();
        Assert.Equal(MigrationState.Done, r.State);
        Assert.Contains("profiles", r.Skipped);
        Assert.False(File.Exists(Path.Combine(Target, "profiles.json")));
    }

    [Fact]
    public void LegacyFoldersRoundTripInSettings()
    {
        Directory.CreateDirectory(Target);
        var s = SettingsFile.Default with { Records = new RecordsSettings(null, [], null, [@"C:\old\records", @"D:\games\rec"]) };
        File.WriteAllText(Path.Combine(Target, "settings.json"), SettingsFormat.Serialize(s));
        var load = SettingsFormat.Load(Target);
        Assert.Equal(SettingsLoadStatus.Loaded, load.Status);
        Assert.Empty(load.Repaired);
        Assert.Equal([@"C:\old\records", @"D:\games\rec"], load.Settings.Records.Legacy);
        // 옛 파일(칸 없음)은 빈 목록, 고친 칸으로 세지 않는다
        File.WriteAllText(Path.Combine(Target, "settings.json"), Settings());
        var old = SettingsFormat.Load(Target);
        Assert.Empty(old.Settings.Records.Legacy);
        Assert.DoesNotContain(old.Repaired, r => r.Contains("legacy", StringComparison.Ordinal));
    }
}
