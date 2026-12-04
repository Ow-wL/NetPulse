using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NetPulse.Design.Settings;

/// <summary>이관 상태 (M13 설계 A1-3). 새 사용자 폴더의 migration.json에 둔다.</summary>
public static class MigrationState
{
    /// <summary>옛 폴더가 없었다.</summary>
    public const string None = "none";
    /// <summary>복사 중 (시작할 때 이 값이면 끊긴 것: 임시 폴더를 지우고 처음부터).</summary>
    public const string Running = "running";
    /// <summary>모든 항목을 복사·검증한 뒤 마지막에 쓴다.</summary>
    public const string Done = "done";
    /// <summary>보류 (옛 앱 실행 중, 옛 앱의 기록 옮기기 중). 다음 시작 때 다시 본다.</summary>
    public const string Deferred = "deferred";
    /// <summary>실패. 설정의 [다시 시도]가 <see cref="Pending"/>으로 바꿀 때까지 다시 하지 않는다.</summary>
    public const string Failed = "failed";
    /// <summary>다시 시도 요청 (다음 시작 때 한다, A1-7).</summary>
    public const string Pending = "pending";
}

/// <summary>보류·실패 사유 (경로·값은 넣지 않는다).</summary>
public static class MigrationReason
{
    public const string LegacyRunning = "legacy-running";
    public const string LegacyMoving = "legacy-moving";
    public const string TargetMoving = "target-moving";
}

/// <summary>이관에 쓰는 경로. <see cref="LegacyTempRecords"/>는 옛 임시 대체 기록 위치 (<c>%TEMP%\NetPulse\records</c>).</summary>
public sealed record MigrationPaths(string Legacy, string Target, IReadOnlyList<string> LegacyTempRecords);

/// <summary>이관 결과. <see cref="Ran"/>은 이번 시작에서 이관을 실제로 시도했는가 (홈 안내를 한 번만 띄우는 근거).</summary>
/// <param name="Copied">복사한 항목 (settings, profiles, diagnoses)</param>
/// <param name="DiagnosesCopied">복사한 진단 기록 수</param>
/// <param name="Linked">읽기 전용으로 연결한 옛 기록 위치 수</param>
/// <param name="Skipped">형식이 맞지 않아 건너뛴 항목 (settings, profiles, diagnoses)</param>
public sealed record MigrationResult(string State, string? Reason, bool Ran, IReadOnlyList<string> Copied, int DiagnosesCopied, int Linked,
    IReadOnlyList<string> Skipped)
{
    public static MigrationResult Idle(string state, string? reason) => new(state, reason, false, [], 0, 0, []);
}

/// <summary>
/// 이전 이름(NetPulse)의 기본 프로필을 새 이름(ClutchLink)의 사용자 폴더로 이어받는다 (M13 설계 A1).
/// <list type="bullet">
/// <item>부르는 쪽이 지킬 순서: 새 앱 단일 실행 소유권 → 사용 조건 동의 → 이관 → 설정·세계·호스트 로드 (A1-2). 기본 실사용 프로필에서만 부른다 (A1-1).</item>
/// <item>옛 앱의 단일 실행 뮤텍스를 복사가 끝날 때까지 쥔다. 못 쥐면 보류 (A1-4).</item>
/// <item>옛 설정에 기록 옮기기 일지가 있으면 보류 (A1-5).</item>
/// <item>설정·측정 설정(profiles.json)·진단 기록(diagnoses)을 임시 폴더에 복사·검사한 뒤 반영한다. 원본은 지우지도 고치지도 않는다.
/// 사용 조건 동의·앱 기록·시작 기록은 복사하지 않는다 (A1-6).</item>
/// <item>새 앱이 이미 저장한 값은 덮지 않는다: 새 설정이 있으면 읽기 전용 위치만 더한다 (A1-7).</item>
/// <item>옛 기록 위치는 <see cref="RecordsSettings.LegacyFolders"/>(읽기 전용)로만 연결한다 (A1-8).</item>
/// </list>
/// </summary>
public static class LegacyMigration
{
    public const string FileName = "migration.json";
    public const string TempFolder = ".migration-tmp";
    public const string ProfilesFile = "profiles.json";
    public const string DiagnosesFolder = "diagnoses";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>지금 상태와 사유. 파일이 없거나 읽지 못하면 (null, null).</summary>
    public static (string? State, string? Reason) Read(string target)
    {
        try
        {
            var path = Path.Combine(target, FileName);
            if (!File.Exists(path)) return (null, null);
            var o = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            string? state = o?["state"] is JsonValue s && s.TryGetValue(out string? v) ? v : null;
            string? reason = o?["reason"] is JsonValue r && r.TryGetValue(out string? w) ? w : null;
            return (state, reason);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return (null, null); }
    }

    /// <summary>
    /// [다시 시도] (A1-7): 보류·실패 상태면 <see cref="MigrationState.Pending"/>으로 바꾼다. 실제 이관은 다음 시작 때 한다 (실행 중인 설정 저장소가 파일을 덮지 않게).
    /// </summary>
    public static bool RequestRetry(string target)
    {
        var (state, _) = Read(target);
        if (state is not (MigrationState.Deferred or MigrationState.Failed)) return false;
        try { Write(target, MigrationState.Pending, null, [], 0, 0); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// 이관한다. <paramref name="lockLegacy"/>는 옛 앱의 단일 실행 뮤텍스를 쥔 개체 (못 쥐면 null). <paramref name="resolve"/>는 실제 경로 (없으면 null).
    /// 상태 파일을 쓰지 못하는 등 예상 못 한 입출력 오류는 던진다 (부르는 쪽이 기록하고 새로 시작한다, A1-9).
    /// </summary>
    public static MigrationResult Run(MigrationPaths paths, Func<IDisposable?> lockLegacy, Func<string, string?> resolve)
    {
        var (state, reason) = Read(paths.Target);
        if (state is MigrationState.Done or MigrationState.Failed) return MigrationResult.Idle(state, reason);
        if (!Directory.Exists(paths.Legacy))
        {
            if (state != MigrationState.None) Write(paths.Target, MigrationState.None, null, [], 0, 0);
            return MigrationResult.Idle(MigrationState.None, null);
        }
        using var held = lockLegacy();
        if (held is null) return Defer(paths.Target, MigrationReason.LegacyRunning);

        Write(paths.Target, MigrationState.Running, null, [], 0, 0);
        var temp = Path.Combine(paths.Target, TempFolder);
        try
        {
            DeleteTree(temp);   // 끊긴 앞 시도의 임시 폴더 (A1-3)
            Directory.CreateDirectory(temp);
            var skipped = new List<string>();

            // 1. 옛 설정: 임시 폴더에 복사한 사본만 읽는다 (읽기가 손상 파일을 .corrupt로 옮기는 동작이 원본에 닿지 않게)
            SettingsFile? inherited = null;
            var legacySettings = Path.Combine(paths.Legacy, SettingsFormat.FileName);
            if (File.Exists(legacySettings))
            {
                var copy = Path.Combine(temp, "legacy");
                Directory.CreateDirectory(copy);
                File.Copy(legacySettings, Path.Combine(copy, SettingsFormat.FileName));
                if (HasJournal(Path.Combine(copy, SettingsFormat.FileName)))
                {
                    DeleteTree(temp);
                    return Defer(paths.Target, MigrationReason.LegacyMoving);
                }
                var load = SettingsFormat.Load(copy);
                if (load.Status is SettingsLoadStatus.Loaded or SettingsLoadStatus.Migrated) inherited = load.Settings;
                else skipped.Add("settings");
            }

            // 2. 옛 기록 위치 (읽기 전용으로 연결): 기본 기록 폴더, 사용자 지정 폴더, 옛 위치들, 옛 임시 대체 위치. 같은 실제 경로는 한 번만
            var linked = LegacyRecordFolders(paths, inherited, resolve);

            // 3. 새 설정: 새 앱이 이미 저장했으면 읽기 전용 위치만 더한다 (A1-7)
            var copied = new List<string>();
            var targetSettings = Path.Combine(paths.Target, SettingsFormat.FileName);
            string? settingsText = null;
            if (File.Exists(targetSettings))
            {
                if (linked.Count > 0 && HasJournal(targetSettings))
                {
                    // 새 앱의 옮기기가 끊겨 있다: 그 일지를 건드리지 않고 다음 시작 때 다시 본다
                    DeleteTree(temp);
                    return Defer(paths.Target, MigrationReason.TargetMoving);
                }
                var current = SettingsFormat.Load(paths.Target);
                if (current.Status == SettingsLoadStatus.Loaded)
                {
                    var merged = Merge(current.Settings.Records.Legacy, linked);
                    if (merged.Count != current.Settings.Records.Legacy.Count)
                        settingsText = SettingsFormat.Serialize(current.Settings with { Records = current.Settings.Records with { LegacyFolders = merged } });
                }
                else if (linked.Count > 0) skipped.Add("legacyFolders");
            }
            else
            {
                var next = (inherited ?? SettingsFile.Default) with { Records = new RecordsSettings(null, [], null, linked) };
                settingsText = SettingsFormat.Serialize(next);
                if (inherited is not null) copied.Add("settings");
            }
            if (settingsText is not null)
            {
                var stage = Path.Combine(temp, "settings");
                Directory.CreateDirectory(stage);
                File.WriteAllText(Path.Combine(stage, SettingsFormat.FileName), settingsText);
                var check = SettingsFormat.Load(stage);
                if (check.Status != SettingsLoadStatus.Loaded || check.Repaired.Count > 0) throw new InvalidDataException("새 설정 검사 실패");
            }

            // 4. 측정 설정: 새 파일이 없을 때만
            var legacyProfiles = Path.Combine(paths.Legacy, ProfilesFile);
            var targetProfiles = Path.Combine(paths.Target, ProfilesFile);
            string? stagedProfiles = null;
            if (File.Exists(legacyProfiles) && !File.Exists(targetProfiles))
            {
                stagedProfiles = Path.Combine(temp, ProfilesFile);
                File.Copy(legacyProfiles, stagedProfiles);
                if (!LooksLikeProfiles(stagedProfiles)) { stagedProfiles = null; skipped.Add("profiles"); }
            }

            // 5. 진단 기록: 새 쪽에 같은 이름이 없는 것만
            var staged = new List<string>();
            var legacyDiag = Path.Combine(paths.Legacy, DiagnosesFolder);
            var targetDiag = Path.Combine(paths.Target, DiagnosesFolder);
            if (Directory.Exists(legacyDiag))
            {
                var stageDiag = Path.Combine(temp, DiagnosesFolder);
                Directory.CreateDirectory(stageDiag);
                bool bad = false;
                foreach (var file in Directory.EnumerateFiles(legacyDiag, "diagnosis-*.json"))
                {
                    var name = Path.GetFileName(file);
                    if (File.Exists(Path.Combine(targetDiag, name))) continue;
                    var to = Path.Combine(stageDiag, name);
                    File.Copy(file, to);
                    if (IsJsonObject(to)) staged.Add(name);
                    else { File.Delete(to); bad = true; }
                }
                if (bad) skipped.Add("diagnoses");
            }

            // 6. 반영: 측정 설정·진단 기록(덮지 않음) → 설정 → 마지막에 done
            if (stagedProfiles is not null && !File.Exists(targetProfiles))
            {
                File.Move(stagedProfiles, targetProfiles, overwrite: false);
                copied.Add("profiles");
            }
            int diagnoses = 0;
            if (staged.Count > 0)
            {
                Directory.CreateDirectory(targetDiag);
                foreach (var name in staged)
                {
                    var to = Path.Combine(targetDiag, name);
                    if (File.Exists(to)) continue;
                    File.Move(Path.Combine(temp, DiagnosesFolder, name), to, overwrite: false);
                    diagnoses++;
                }
                if (diagnoses > 0) copied.Add("diagnoses");
            }
            if (settingsText is not null) File.Move(Path.Combine(temp, "settings", SettingsFormat.FileName), targetSettings, overwrite: true);
            DeleteTree(temp);
            Write(paths.Target, MigrationState.Done, null, copied, diagnoses, linked.Count);
            return new MigrationResult(MigrationState.Done, null, true, copied, diagnoses, linked.Count, skipped);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            try { DeleteTree(temp); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            var why = ex.GetType().Name;
            Write(paths.Target, MigrationState.Failed, why, [], 0, 0);
            return new MigrationResult(MigrationState.Failed, why, true, [], 0, 0, []);
        }
    }

    /// <summary>옛 기록 위치 후보를 모아 실제 경로 기준으로 한 번씩만. 새 사용자 폴더와 겹치는 위치는 빼낸다 (새 앱의 쓰기 폴더가 읽기 전용이 되지 않게).</summary>
    public static IReadOnlyList<string> LegacyRecordFolders(MigrationPaths paths, SettingsFile? legacy, Func<string, string?> resolve)
    {
        var candidates = new List<(string Path, bool MustExist)> { (Path.Combine(paths.Legacy, "records"), true) };
        if (legacy?.Records.Folder is { } custom) candidates.Add((custom, false));
        foreach (var e in legacy?.Records.ExtraFolders ?? []) candidates.Add((e, false));
        foreach (var t in paths.LegacyTempRecords) candidates.Add((t, true));
        string target = Real(paths.Target, resolve);
        var result = new List<string>();
        var seen = new List<string>();
        foreach (var (p, mustExist) in candidates)
        {
            if (!IsAbsolute(p)) continue;
            if (mustExist && !Directory.Exists(p)) continue;
            string real = Real(p, resolve);
            if (seen.Any(s => Same(s, real))) continue;
            if (Same(real, target) || Inside(real, target) || Inside(target, real)) continue;
            seen.Add(real);
            result.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)));
        }
        return result;
    }

    private static IReadOnlyList<string> Merge(IReadOnlyList<string> existing, IReadOnlyList<string> add)
    {
        var list = existing.ToList();
        foreach (var a in add) if (!list.Any(e => Same(e, a))) list.Add(a);
        return list;
    }

    private static MigrationResult Defer(string target, string reason)
    {
        Write(target, MigrationState.Deferred, reason, [], 0, 0);
        return new MigrationResult(MigrationState.Deferred, reason, true, [], 0, 0, []);
    }

    /// <summary>설정 파일의 records.move가 비어 있지 않은가 (모양이 틀린 일지도 일지로 본다).</summary>
    private static bool HasJournal(string settingsPath)
    {
        try
        {
            var o = JsonNode.Parse(File.ReadAllText(settingsPath)) as JsonObject;
            return o?["records"] is JsonObject r && r["move"] is not null;
        }
        catch (JsonException) { return false; }   // 읽지 못하는 설정은 설정 검사에서 건너뛴다
    }

    private static bool LooksLikeProfiles(string path) =>
        Parse(path) is JsonObject o && o["profiles"] is JsonArray;

    private static bool IsJsonObject(string path) => Parse(path) is JsonObject;

    private static JsonNode? Parse(string path)
    {
        try { return JsonNode.Parse(File.ReadAllText(path)); }
        catch (JsonException) { return null; }
    }

    private static void Write(string target, string state, string? reason, IReadOnlyList<string> copied, int diagnoses, int linked)
    {
        Directory.CreateDirectory(target);
        var o = new JsonObject
        {
            ["version"] = 1,
            ["state"] = state,
            ["reason"] = reason,
            ["at"] = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            ["copied"] = new JsonArray(copied.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray()),
            ["diagnoses"] = diagnoses,
            ["linked"] = linked,
        };
        var path = Path.Combine(target, FileName);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, o.ToJsonString(Indented));
        File.Move(tmp, path, overwrite: true);
    }

    private static void DeleteTree(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }

    private static string Real(string p, Func<string, string?> resolve)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
        return Directory.Exists(full) && resolve(full) is { } real ? Path.TrimEndingDirectorySeparator(real) : full;
    }

    private static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static bool Inside(string child, string parent)
    {
        child = Path.TrimEndingDirectorySeparator(Path.GetFullPath(child));
        parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        return child.Length > parent.Length && child.StartsWith(parent, StringComparison.OrdinalIgnoreCase)
            && (child[parent.Length] == Path.DirectorySeparatorChar || parent.EndsWith(Path.DirectorySeparatorChar));
    }

    private static bool IsAbsolute(string p)
    {
        try { return Path.IsPathFullyQualified(p); }
        catch (ArgumentException) { return false; }
    }
}
