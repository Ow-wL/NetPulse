using NetPulse.Core.Demo;
using NetPulse.Core.Live;
using NetPulse.Core.Measurement;
using NetPulse.Core.Records;
using static NetPulse.Core.Tests.TestSupport;

namespace NetPulse.Core.Tests;

/// <summary>
/// 이전 이름의 기록 위치는 읽기 전용 (M13 설계 A1-8): 목록에는 보이되 메모 쓰기·옮기기 원본과 목적지·이동 복구·기록 폴더 지정을
/// 서비스에서 막는다 (UI가 막지 못해도). 표기가 다른 별칭 경로도 같은 위치로 본다.
/// </summary>
public sealed class M13ReadOnlyTests : IDisposable
{
    private readonly TempDir dir = new();
    public void Dispose() => dir.Dispose();

    private sealed class FakeSettings : IRecordFolderSettings
    {
        public RecordFolders Current = new(null, [], null);
        public readonly List<RecordFolders> Saves = [];
        public bool Writable { get; set; } = true;
        public RecordFolders Read() => Current;
        public bool Save(RecordFolders next) { Saves.Add(next); Current = next; return true; }
    }

    private (RecordMoveService Service, DemoAppWorld World, FakeSettings Settings, RecordWorkGate Gate) New(string legacy)
    {
        var userData = dir.Sub("u");
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "scenarios", "steady.json"));
        var world = new DemoAppWorld(new DemoWorld(Scenario.Parse(text), new DemoTimeBase(Start, 600)), userData, new DemoRunRules(), dir.Sub("fb"));
        world.SetReadOnlyRecordFolders([legacy]);
        var gate = new RecordWorkGate();
        var host = new MeasurementHost(world, userData, new HostOptions { WorkGate = gate });
        var settings = new FakeSettings();
        return (new RecordMoveService(world, gate, host, settings, _ => null), world, settings, gate);
    }

    private static string Id(int n) => $"20261113T0{n}0000Z_abcde{n}";

    [Fact]
    public void ReadOnlyPathsAreListedLast()
    {
        var legacy = dir.Sub("legacy");
        var (_, world, _, _) = New(legacy);
        Assert.Equal(legacy, world.RecordPaths[^1]);
        Assert.Equal([legacy], world.ReadOnlyRecordPaths);
    }

    [Fact]
    public void UnderAnySeesCaseSeparatorChildAndAlias()
    {
        var legacy = dir.Sub("legacy");
        Assert.True(RecordFolderRules.UnderAny(legacy.ToUpperInvariant() + Path.DirectorySeparatorChar, [legacy]));
        Assert.True(RecordFolderRules.UnderAny(Path.Combine(legacy, "20261113T010000Z_abcde1"), [legacy]));
        Assert.True(RecordFolderRules.UnderAny(Path.Combine(legacy, "없는", "폴더", "리포트.html"), [legacy]));
        Assert.False(RecordFolderRules.UnderAny(legacy + "-other", [legacy]));
        Assert.False(RecordFolderRules.UnderAny(dir.Sub("elsewhere"), [legacy]));
        // 별칭 (정션·짧은 이름): 실제 경로를 풀면 같은 곳
        var alias = dir.Sub("alias");
        string? Resolve(string p) => RecordFolderRules.Same(p, alias) ? legacy : p;
        Assert.False(RecordFolderRules.UnderAny(Path.Combine(alias, "x"), [legacy]));
        Assert.True(RecordFolderRules.UnderAny(Path.Combine(alias, "x"), [legacy], Resolve));
        Assert.False(RecordFolderRules.UnderAny(Path.Combine(alias, "x"), []));
    }

    [Fact]
    public void ReadOnlyFolderCannotBeChosenAsRecordFolder()
    {
        var userData = dir.Sub("user");
        var def = Directory.CreateDirectory(Path.Combine(userData, "records")).FullName;
        var legacy = dir.Sub("legacy");
        var inside = Directory.CreateDirectory(Path.Combine(legacy, "sub")).FullName;
        var parent = dir.Sub("parent");
        var under = Directory.CreateDirectory(Path.Combine(parent, "records")).FullName;
        var known = new KnownLocations(def, [], dir.Sub("fallback"), userData, def, [legacy, under]);
        Assert.Contains("같은 폴더", RecordFolderRules.Check(legacy, MoveKind.New, known, _ => null, 40));
        Assert.Contains("안의 폴더", RecordFolderRules.Check(inside, MoveKind.New, known, _ => null, 40));
        Assert.Contains("포함하는 폴더", RecordFolderRules.Check(parent, MoveKind.New, known, _ => null, 40));
        Assert.Contains(Product.LegacyName, RecordFolderRules.Check(legacy, MoveKind.New, known, _ => null, 40));
        // 별칭으로 골라도 막는다
        var alias = dir.Sub("alias");
        Assert.NotNull(RecordFolderRules.Check(alias, MoveKind.New, known, p => RecordFolderRules.Same(p, alias) ? legacy : p, 40));
        // 읽기 전용 위치가 없으면 같은 폴더를 고를 수 있다 (회귀)
        Assert.Null(RecordFolderRules.Check(legacy, MoveKind.New, known with { ReadOnly = null }, _ => null, 40));
    }

    [Fact]
    public async Task MoveIntoReadOnlyFolderIsRefusedByTheService()
    {
        var legacy = dir.Sub("legacy");
        var (svc, world, settings, gate) = New(legacy);
        M9RecordMoveTests.Make(world.CurrentRecordFolder, Id(1), 1);
        var preview = svc.Preview(MoveKind.New, legacy);
        Assert.Contains("읽기 전용", preview.Reason);
        var r = await svc.RunAsync(MoveKind.New, legacy, null, TestContext.Current.CancellationToken);
        Assert.Equal(MoveState.Invalid, r.State);
        Assert.Contains("읽기 전용", r.Reason);
        Assert.Empty(settings.Saves);
        Assert.Empty(Directory.EnumerateFileSystemEntries(legacy));
        Assert.Single(Directory.EnumerateDirectories(world.CurrentRecordFolder));
        Assert.False(gate.Closed);
    }

    [Fact]
    public async Task ReadOnlyFolderIsNeverAMoveSource()
    {
        var legacy = dir.Sub("legacy");
        var (svc, world, settings, _) = New(legacy);
        M9RecordMoveTests.Make(legacy, Id(2), 2);
        // 설정이 어떻게든 옛 위치 목록에 넣었어도 (UI 밖 경로) 다시 옮기기 원본이 되지 않는다
        settings.Current = new RecordFolders(null, [legacy.ToUpperInvariant()], null);
        world.SetRecordFolders(null, settings.Current.Extra);
        var r = await svc.RunAsync(MoveKind.Retry, null, null, TestContext.Current.CancellationToken);
        Assert.Equal(MoveState.Invalid, r.State);
        Assert.Single(Directory.EnumerateDirectories(legacy));
        Assert.Empty(settings.Saves);
    }

    [Fact]
    public async Task OrdinaryMoveStillWorksAndKeepsReadOnlyFolders()
    {
        var legacy = dir.Sub("legacy");
        var (svc, world, settings, _) = New(legacy);
        M9RecordMoveTests.Make(world.CurrentRecordFolder, Id(3), 3);
        M9RecordMoveTests.Make(legacy, Id(4), 4);
        var dest = dir.Sub("new");
        var r = await svc.RunAsync(MoveKind.New, dest, null, TestContext.Current.CancellationToken);
        Assert.Equal(MoveState.Done, r.State);
        Assert.Equal(1, r.Moved);
        Assert.Single(Directory.EnumerateDirectories(legacy));   // 읽기 전용 위치의 기록은 그대로
        Assert.DoesNotContain(settings.Current.Extra, e => RecordFolderRules.Same(e, legacy));
        Assert.Equal([legacy], world.ReadOnlyRecordPaths);
        Assert.Contains(legacy, world.RecordPaths);
    }

    [Fact]
    public void RecoveryDoesNotTouchJournalsPointingAtReadOnlyFolders()
    {
        var legacy = dir.Sub("legacy");
        var moving = Directory.CreateDirectory(Path.Combine(legacy, Id(5) + RecordMover.MovingSuffix)).FullName;
        File.WriteAllText(Path.Combine(moving, RecordMover.Marker), "");
        var log = new MoveLog("new", dir.Sub("from"), legacy, [Id(5)], new Dictionary<string, string> { [Id(5)] = "h" }, []);
        var (interrupted, problem) = RecordMoveService.Recover(new RecordFolders(legacy, [], log, [legacy]), legacy);
        Assert.True(interrupted);
        Assert.NotNull(problem);
        Assert.True(Directory.Exists(moving));   // 정리하지 않는다
    }

    [Fact]
    public void RecoveryResolvesAliasesOfReadOnlyFolders()
    {
        // G4 M13 3·4라운드: 일지가 다른 표기(정션·짧은 이름)로 읽기 전용 위치를 가리켜도 정리하지 않는다.
        // 일지 자체는 유효하게 만든다(원본이 옛 위치 목록에, 목적지가 지금 위치): 별칭 검사가 없으면 실제로 정리되는지 대조한다
        (string Alias, string Moving, RecordFolders F) Setup(string name)
        {
            var alias = dir.Sub(name + "-alias");
            var from = dir.Sub(name + "-from");
            var moving = Directory.CreateDirectory(Path.Combine(alias, Id(7) + RecordMover.MovingSuffix)).FullName;
            File.WriteAllText(Path.Combine(moving, RecordMover.Marker), "");
            var log = new MoveLog("new", from, alias, [Id(7)], new Dictionary<string, string> { [Id(7)] = "h" }, []);
            return (alias, moving, new RecordFolders(alias, [from], log, [dir.Sub(name + "-legacy")]));
        }
        var plain = Setup("plain");
        Assert.Equal((true, (string?)null), RecordMoveService.Recover(plain.F, plain.Alias));   // 대조: 별칭을 풀지 않으면 정리한다
        Assert.False(Directory.Exists(plain.Moving));
        var guarded = Setup("guarded");
        var legacy = guarded.F.ReadOnly![0];
        Func<string, string?> resolve = p => RecordFolderRules.Same(p, guarded.Alias) ? legacy : p;
        var (interrupted, problem) = RecordMoveService.Recover(guarded.F, guarded.Alias, resolve);
        Assert.True(interrupted);
        Assert.NotNull(problem);
        Assert.True(Directory.Exists(guarded.Moving));
    }

    [Fact]
    public async Task AMoveNeverCarriesAReadOnlyFolderInsideARecord()
    {
        // G4 M13 5라운드 차단 2: 옛 위치가 지금 위치의 기록 조각 안에 있으면(일반 폴더) 그 조각을 옮기지 않는다
        var (svc, world, _, _) = New(dir.Sub("placeholder"));
        var current = world.CurrentRecordFolder;
        var piece = M9RecordMoveTests.Make(current, Id(8), 8);
        var legacy = Directory.CreateDirectory(Path.Combine(piece, "old-records")).FullName;
        world.SetReadOnlyRecordFolders([legacy]);
        Assert.NotNull(svc.Preview(MoveKind.New, dir.Sub("dest-nested")).Reason);   // 확인 대화상자 전에도 거절
        var r = await svc.RunAsync(MoveKind.New, dir.Sub("dest-nested"), null, TestContext.Current.CancellationToken);
        Assert.Equal(MoveState.Invalid, r.State);
        Assert.True(Directory.Exists(legacy));

        // 복구도 읽기 전용 위치를 품은 우리 .moving 폴더는 통째로 지우지 않는다
        var to = dir.Sub("cleanup-to");
        var moving = Directory.CreateDirectory(Path.Combine(to, Id(9) + RecordMover.MovingSuffix)).FullName;
        File.WriteAllText(Path.Combine(moving, RecordMover.Marker), "");
        var inside = Directory.CreateDirectory(Path.Combine(moving, "kept")).FullName;
        Assert.Equal(0, RecordMover.CleanupOwnMoving(to, [inside]));
        Assert.True(Directory.Exists(inside));
        Assert.Equal(1, RecordMover.CleanupOwnMoving(to));   // 대조: 보호 목록이 없으면 지운다

        // 최종 이름으로 바뀐 조각의 표식: 유효한 일지의 목적지가 일반 폴더여도, 그 아래 읽기 전용으로 등록된 조각의 표식은 남긴다 (G4 M13 6라운드 차단)
        (string To, string Kept, string Cleared, RecordFolders F) Setup(string name)
        {
            var dest = dir.Sub(name + "-to");
            var from = dir.Sub(name + "-from");
            var kept = M9RecordMoveTests.Make(dest, Id(10), 10);
            var cleared = M9RecordMoveTests.Make(dest, Id(11), 11);
            File.WriteAllText(Path.Combine(kept, RecordMover.Marker), "");
            File.WriteAllText(Path.Combine(cleared, RecordMover.Marker), "");
            var log = new MoveLog("new", from, dest, [Id(10), Id(11)], new Dictionary<string, string>(), []);
            return (dest, kept, cleared, new RecordFolders(dest, [from], log, [kept]));
        }
        var s = Setup("marker");
        Assert.Equal((true, (string?)null), RecordMoveService.Recover(s.F, s.To, p => p));
        Assert.True(File.Exists(Path.Combine(s.Kept, RecordMover.Marker)));      // 읽기 전용 조각은 그대로
        Assert.False(File.Exists(Path.Combine(s.Cleared, RecordMover.Marker)));  // 보호되지 않은 조각은 정리
    }

    [Fact]
    public void ReadOnlyFoldersStayWriteBlockedButAreListedOnce()
    {
        // G4 M13 3라운드 차단 2: 쓰기 금지는 옛 위치 전체, 기록 목록에는 다른 위치와 겹치지 않는 것만
        var legacy = dir.Sub("legacy-list");
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "scenarios", "steady.json"));
        var world = new DemoAppWorld(new DemoWorld(Scenario.Parse(text), new DemoTimeBase(Start, 600)), dir.Sub("ud-list"), new DemoRunRules(), dir.Sub("fb-list"));
        world.SetReadOnlyRecordFolders([legacy, world.DefaultRecordFolder], [legacy]);
        Assert.Equal([legacy, world.DefaultRecordFolder], world.ReadOnlyRecordPaths);
        Assert.Single(world.RecordPaths, p => RecordFolderRules.Same(p, world.DefaultRecordFolder));
        Assert.Contains(legacy, world.RecordPaths);
    }

    [Fact]
    public async Task MemoWriteIsRefusedForReadOnlyRecords()
    {
        var legacy = dir.Sub("legacy");
        var folder = M9RecordMoveTests.Make(legacy, Id(6), 6);
        var memos = new RecordMemos(new NotesWriter(), () => Start) { ReadOnlyRoots = () => [legacy] };
        Assert.True(memos.IsReadOnly([folder]));
        var r = await memos.SaveAsync("k", [folder], Id(6), "k1", 10_000, "글");
        Assert.Equal(EventWriteState.Lost, r.State);
        Assert.True(r.ReadOnly);
        Assert.False(File.Exists(Path.Combine(folder, "notes.jsonl")));
        // 별칭 경로로 들어와도 막는다
        var alias = dir.Sub("alias");
        var viaAlias = new RecordMemos(new NotesWriter(), () => Start)
        {
            ReadOnlyRoots = () => [legacy], Resolve = p => RecordFolderRules.Same(p, alias) ? legacy : p,
        };
        Assert.True(viaAlias.IsReadOnly([Path.Combine(alias, Path.GetFileName(folder))]));
    }

    [Fact]
    public async Task MemoWriteStillWorksElsewhere()
    {
        var legacy = dir.Sub("legacy");
        var folder = M9RecordMoveTests.Make(dir.Sub("mine"), Id(7), 7);
        var memos = new RecordMemos(new NotesWriter(), () => Start) { ReadOnlyRoots = () => [legacy] };
        Assert.False(memos.IsReadOnly([folder]));
        var r = await memos.SaveAsync("k", [folder], Id(7), "k1", 10_000, "글");
        Assert.Equal(EventWriteState.Saved, r.State);
        Assert.False(r.ReadOnly);
        Assert.True(File.Exists(Path.Combine(folder, "notes.jsonl")));
    }
}
