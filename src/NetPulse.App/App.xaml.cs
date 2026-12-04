using Microsoft.UI.Xaml;
using NetPulse.App.Design.Showcase;
using NetPulse.Core.Demo;
using NetPulse.Core.Live;
using NetPulse.Design.Settings;
using NetPulse.App.Resident;
using NetPulse.Platform;

namespace NetPulse.App;

/// <summary>
/// 앱 (M5 설계 4.1): 세계(실측/데모)를 고르고 측정 수명 호스트와 메인 창을 만든다. <b>측정을 시작하지 않고</b> 뜬다
/// (첫 실행이면 첫 실행 안내, 아니면 홈). 종료 순서는 창이 정한다: 테마 전환 정리 → 메모 초안·측정 저장 → 닫기.
/// </summary>
public partial class App : Application
{
    private Window? window;
    private MeasurementHost? host;
    private AppLog? log;

    public App()
    {
        StartupTrace.Step("app");
        InitializeComponent();
        // 처리되지 않은 예외는 종류·HRESULT·우리 코드 쪽 스택 줄까지 남긴다 (드문 종료 충돌의 원인을 다음에 바로 보려고)
        UnhandledException += (_, e) => log?.Write("unhandled", new
        {
            type = e.Exception.GetType().Name, hresult = e.Exception.HResult, message = e.Message,
            at = e.Exception.StackTrace?.Split(Environment.NewLine).Where(l => l.Contains("NetPulse", StringComparison.Ordinal)).Take(8),
        });
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log?.Write("unhandledDomain", new
        {
            type = e.ExceptionObject.GetType().Name,
            at = (e.ExceptionObject as Exception)?.StackTrace?.Split(Environment.NewLine).Where(l => l.Contains("NetPulse", StringComparison.Ordinal)).Take(8),
        });
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 화면 앱: 전체(2세대) 수집이 프레임을 막지 않게 (M5 이월 2, M6 bench: 긴 측정의 잠정 분석이 2세대 수집을 일으켜
        // 화면 이동 프레임이 예산 가까이 튀었다). 메모리가 모자라면 런타임이 그래도 막는 수집을 한다
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        StartupTrace.Step("launched");
        StartupOptions parsed;
        try { parsed = StartupOptions.Parse(Environment.GetCommandLineArgs().Skip(1).ToArray()); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        {
            // 잘못된 인수 (시험 주입 조건 포함, M10 D3): 아무것도 만들지 않고 종료 코드 64로 끝낸다 (충돌 보고 없이)
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "clutchlink-startup-error.log"), "arguments: " + ex.GetType().Name);
            Environment.Exit(64);
            return;
        }
        try { Launch(parsed); }
        catch (Exception ex)
        {
            // 기록을 만들기 전에 실패해도 원인을 남긴다 (임시 폴더, 예외 종류와 메시지만)
            var text = NetPulse.Core.Records.RecordFolderRules.Sanitize(ex.GetType().Name + ": " + ex.Message + Environment.NewLine + ex.StackTrace);
            if (log is not null) log.Write("startupFailed", new { type = ex.GetType().Name, message = ex.Message, hresult = ex.HResult, at = ex.StackTrace?.Split(Environment.NewLine).Take(6) });
            else File.WriteAllText(Path.Combine(Path.GetTempPath(), "clutchlink-startup-error.log"), text);
            throw;
        }
    }

    /// <summary>
    /// 두 번째 실행이 보낸 요청을 처리하는 곳. 동의 화면 → 셸 순서로 바뀐다 (단일 실행 서버는 한 번만 연다).
    /// UI 스레드에서만 읽고 바꾼다: 요청은 <see cref="RouteInstance"/>가 UI 큐에 넣은 뒤 <b>실행할 때</b> 이 값을 고른다.
    /// 동의 → 셸 전환(셸 만들기·처리기 교체·동의 창 닫기)은 UI 스레드의 한 동작이라, 요청은 그 앞(동의 화면) 아니면 뒤(셸)에서만 처리된다
    /// (G4 M10 1라운드 b1: 받을 때 처리기를 고르면 전환 직전 큐에 넣은 작업이 닫힌 동의 창을 다뤘다).
    /// </summary>
    private Func<string, Task<bool>> instanceHandler = _ => Task.FromResult(false);
    private Microsoft.UI.Dispatching.DispatcherQueue? uiQueue;

    /// <summary>단일 실행 서버(다른 스레드)에서 받은 요청을 UI 스레드로 넘기고, 그때의 처리기에 맡긴다. 큐에 넣지 못하면 false (closing).</summary>
    private Task<bool> RouteInstance(string command)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (uiQueue is null || !uiQueue.TryEnqueue(async () =>
        {
            try { done.TrySetResult(await instanceHandler(command)); }
            catch (Exception ex)
            {
                done.TrySetResult(false);   // 답을 먼저 (기록이 실패해도 두 번째 실행은 답을 받는다)
                try { log?.Write("instanceCommandFailed", new { type = ex.GetType().Name }); } catch (Exception) { /* 기록 실패는 무시 */ }
            }
        })) done.TrySetResult(false);
        return done.Task;
    }

    /// <summary>
    /// 시작 (M10 설계 A2 [2-1]): 동의 전에는 인수 읽기, 앱 기록, 단일 실행 소유권, 사용 조건 화면만 한다.
    /// 설정·세계·기록 복구·도서관·측정 호스트·진단·트레이·셸은 동의 뒤(<see cref="LaunchAfterConsent"/>)에 만든다.
    /// 명령줄 기능 요청(<c>--start</c>, <c>--screen</c>, 기록 열기)은 그 뒤에서 한 번 처리된다.
    /// </summary>
    private void Launch(StartupOptions options)
    {
        Directory.CreateDirectory(options.UserData);
        log = new AppLog(options.UserData);
        // 시작 단계 기록 (M12 설계 B2): 앞 실행이 정상 종료 표시 없이 끝났으면 그 도달 지점, 기록 파일을 쓰지 못했으면 그 사실
        if (StartupTrace.PreviousInterrupted is { } previous)
            log.Write("previousRunInterrupted", new { run = previous.Run, lastStep = previous.LastStep, at = previous.LastAt, steps = previous.Steps });
        if (StartupTrace.Failure is { } traceFailure) log.Write("startTraceFailed", new { type = traceFailure });
        if (options.TestInjectionAllowed)
        {
            if (options.FakeVersion is { } fake) AppInfo.Override(fake);
            NetPulse.App.Legal.LegalTexts.FailForTest = options.NoticesFail;
            TestHolds.Configure(options);
        }
        // 앱 글자 크기 (M13 설계 D): 사용 조건 창은 설정을 읽기 전이라 실행 인수만 따른다 (설정 값은 동의 뒤 로드에서)
        NetPulse.Design.Tokens.Typography.SetScale(TextSizes.Factor(options.TextSize ?? TextSize.Normal));
        SingleInstance? owner = null;
        uiQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (!options.Showcase)
        {
            owner = ClaimInstance(options, log);
            if (owner is null) return;   // 요청을 넘기고 끝남 (Environment.Exit)
            owner.Serve(RouteInstance);
        }
        if (TermsConsent.IsAccepted(options.UserData))
        {
            StartupTrace.Step("consented");
            LaunchAfterConsent(options, log, owner, termsSaved: true);
            return;
        }
        StartupTrace.Step("terms");
        var terms = new TermsWindow(options, log);
        window = terms;
        instanceHandler = command =>
        {
            if (command == "exit") { terms.CloseNow(); Quit(owner); }
            else terms.BringToFront();
            return Task.FromResult(true);
        };
        terms.Declined += () => { terms.CloseNow(); Quit(owner); };
        terms.Accepted += saved =>
        {
            var current = log;
            LaunchAfterConsent(options, current!, owner, saved);
            terms.CloseNow();
        };
        terms.Activate();
    }

    /// <summary>동의하지 않음·동의 화면 중 종료 요청: 기록·설정을 만들지 않고 끝낸다 (종료 코드 0).</summary>
    private void Quit(SingleInstance? owner)
    {
        log?.Write("shutdown", new { stopCompleted = true, rounds = 0, skipped = 0, terms = "declined" });
        owner?.MarkClosing();
        owner?.Dispose();
        Exit();
    }

    private void LaunchAfterConsent(StartupOptions options, AppLog log, SingleInstance? owner, bool termsSaved)
    {
        // 이전 이름의 데이터 이어받기 (M13 설계 A1-2): 단일 실행 소유권 → 동의 → 이관 → 설정·세계·호스트 로드
        var migration = Migrate(options, log);
        var load = SettingsFormat.Load(options.UserData);
        log.Write("settings", new { status = load.Status.ToString().ToLowerInvariant(), detail = load.Detail, repaired = load.Repaired });   // 칸 이름만, 값 없음
        var settings = new SettingsStore(options.UserData, load);
        // 이번 실행 인수는 저장하지 않는다 (메모리에만): 저장소를 거치지 않고 시작 값만 바꾼다
        var look = settings.Current.Look;
        if (options.Theme is { } t) look = look with { Theme = t };
        if (options.Aurora is { } a) look = look with { Aurora = a };
        if (look != settings.Current.Look) settings = new SettingsStore(options.UserData, load with { Settings = load.Settings with { Look = look } });
        // 글자 크기는 화면을 만들기 전에 한 번 (실행 인수가 있으면 그것, 저장하지 않음). 바꾸면 다음 실행부터
        NetPulse.Design.Tokens.Typography.SetScale(TextSizes.Factor(options.TextSize ?? settings.Current.Look.TextSize));
        log.Write("textSize", new { size = TextSizes.Key(options.TextSize ?? settings.Current.Look.TextSize), overridden = options.TextSize is not null });
        if (options.Showcase)
        {
            LaunchShowcase(options, log, settings);
            return;
        }

        string version = AppInfo.Current.Version;
        IAppWorld world;
        if (options.Demo is { } demo)
        {
            var scenario = Scenario.Load(ResolveScenario(demo));
            var timeBase = new DemoTimeBase(scenario.StartAt ?? DateTimeOffset.Now, options.DemoSpeed);
            // 데모의 대체 위치도 사용자 폴더 안에 둔다 (공용 임시 폴더면 다른 실행의 데모 기록이 최근 측정에 섞인다)
            // 재현 인수 --demo-mark: 시간축이 정확히 그 회차일 때 렉 순간 표시 + 메모 (실제 버튼과 같은 호스트 경로).
            // 화면 쪽 알림에서 누르면 600배속에서는 이미 멈춤 회차까지 지나 있었다
            (long, Action)? mark = options.DemoMark is long m ? (m, MarkForReplay) : null;
            world = new DemoAppWorld(new DemoWorld(scenario, timeBase), options.UserData, new DemoRunRules(options.DemoHold, options.DemoSpeedAfter, mark),
                Path.Combine(options.UserData, "demo-fallback"));
        }
        else world = new LiveAppWorld(options.UserData);
        // 기록 위치 (M9 설계 B3): 설정의 기본 위치·옛 위치. 끊긴 옮기기의 일지를 먼저 검증한다 (흐름 9, [2-8])
        var folders = new RecordFolderSettings(settings);
        var recordStartup = StartRecords(world, settings, folders, load, log);
        var workGate = new RecordWorkGate();
        host = new MeasurementHost(world, options.UserData, new HostOptions { AppVersion = version, HoldStart = options.HoldStart, WorkGate = workGate });
        if (recordStartup.WriteBlocked is { } blockedWhy) host.BlockStartsForThisRun(blockedWhy);   // 쓸 기록 위치가 옛 앱 위치에 걸림: 세션 종료 취소로도 풀리지 않게 (G4 M13 3·5라운드)
        var recent = new RecentRecords(new RecordLibrary(() => world.RecordPaths, options.HoldAnalysis, options.HoldList) { WorkGate = workGate });
        var memos = new RecordMemos(host.Notes, () => world.Now)
        {
            WorkGate = workGate, ReadOnlyRoots = () => world.ReadOnlyRecordPaths, Resolve = p => SingleInstance.FinalPath(p),   // M13 A1-8
        };
        memos.Saving += host.MemoSavingElsewhere;   // 측정 화면에 남은 옛 초안을 버리고 넣은 옛 쓰기도 건너뛴다 (M7 구현 중 결정 4, G4 M7 1라운드 a1)
        memos.Saved += host.MemoSavedElsewhere;
        memos.SavingFailed += ex => log?.Write("memoSavingFailed", new { type = ex.GetType().Name });   // 예외 종류만 (글·경로 없음, G4 M7 4라운드 3)
        var resources = new
        {
            fonts = File.Exists(Path.Combine(AppContext.BaseDirectory, "Fonts", "Pretendard-Bold.otf")),
            scenarios = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "demo", "scenarios")),
        };
        log.Write("startup", new
        {
            mode = world.Kind, speed = options.DemoSpeed, version, resources, profiles = host.LoadStatus.ToString(),
            replay = new { options.Screen, options.Start, options.DemoHold, speedAfter = options.DemoSpeedAfter?.ToString(), options.HoldAnalysis, options.HoldStart,
                options.HoldList, openRecord = options.OpenRecord is null ? null : "external" },   // 경로는 남기지 않는다
        });
        var mh = host;
        var diagnosis = new DiagnosisHost(world.Diagnostics, new DiagnosisStore(Path.Combine(options.UserData, "diagnoses")), () => mh.RunningId, () => world.Now, version);
        ApplyDiagnosisDefaults(diagnosis, world.Diagnostics.Settings, settings, log);
        var moves = new RecordMoveService(world, workGate, host, folders, path => SingleInstance.FinalPath(path));
        // 옮기기 고장 주입(프로세스 강제 종료 포함)은 데모 + 직접 준 격리 사용자 폴더에서만 (G4 M9 1라운드 b7: 실측 기본 폴더의 실제 기록에서 켜지지 않게)
        if (options.MoveFail is { } moveFail)
        {
            if (options.Demo is not null && options.UserDataGiven) FaultMoveOps.Configure(moves, moveFail);
            else log.Write("moveFailRefused", new { });
        }
        StartupTrace.Step("host");
        var shell = new AppShell(options, log, settings, host, recent, memos, diagnosis, ShutdownAsync,
            new ResidentServices(moves, workGate, recordStartup, TermsNotSaved: !termsSaved, Migration: migration));
        StartupTrace.Step("shell");
        window = shell;
        shell.AttachInstance(owner!);
        instanceHandler = shell.OnInstanceCommand;
        window.Activate();
        StartupTrace.Step("activated");
    }

    private void MarkForReplay()
    {
        if (host?.MarkSymptom() is { } t && host.Snapshot.SessionId is { } sid) _ = host.SaveMemoAsync(sid, t.Mark, "화상회의 중 끊김");
    }

    /// <summary>부품 전시 화면 (M2). 측정 없이 뜬다. 이번 실행의 테마·오로라 인수는 저장하지 않는다.</summary>
    private void LaunchShowcase(StartupOptions options, AppLog appLog, SettingsStore settings)
    {
        appLog.Write("startup", new { mode = "showcase", version = AppInfo.Current.Version });
        window = new ShowcaseWindow(options, appLog, settings, () =>
        {
            appLog.Write("shutdown", new { stopCompleted = true, rounds = 0, skipped = 0 });
            return Task.CompletedTask;
        });
        window.Activate();
    }

    /// <summary>창이 측정을 멈추고 저장한 뒤 부른다: 끝 기록.</summary>
    private Task ShutdownAsync()
    {
        var s = host?.Snapshot;
        log?.Write("shutdown", new
        {
            stopCompleted = s?.Finished?.Result.SealFailed != true, rounds = s?.Rounds.Count ?? 0,
            endReason = s?.Finished?.Result.EndReason.ToString(), unsaved = s?.Finished?.Result.Unsaved,
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// 단일 실행 (M9 설계 A5). 첫 실행이면 그 개체(프로세스가 끝날 때까지 쥔다), 아니면 떠 있는 실행에 열기·종료를 넘기고
    /// 프로세스를 끝낸다: 0 = 넘김(종료는 대상이 끝남까지), 2 = <c>--exit</c>인데 떠 있는 것 없음, 3 = 10초 안에 답 없음.
    /// </summary>
    /// <summary>
    /// 이전 이름(NetPulse)의 기본 프로필을 이어받는다 (M13 설계 A1). 기본 실사용 프로필에서만 (<c>--user-data</c>·데모·부품 전시 제외).
    /// 시험은 <c>--legacy-data</c>(데모 + 격리 폴더)로 옛 폴더를 준다. 결과는 앱 기록(경로 없음)과 홈 안내에 쓴다. 실패해도 새로 시작한다 (A1-9).
    /// </summary>
    private static MigrationResult? Migrate(StartupOptions options, AppLog log)
    {
        MigrationPaths? paths = options.LegacyData is { } test && options.TestInjectionAllowed ? new MigrationPaths(Path.GetFullPath(test), options.UserData, [])
            : !options.UserDataGiven && options.Demo is null && !options.Showcase
                ? new MigrationPaths(NetPulse.Core.Product.LegacyUserData, options.UserData,
                    [Path.Combine(Path.GetTempPath(), NetPulse.Core.Product.LegacyFolderName, "records")])
                : null;
        if (paths is null) return null;
        try
        {
            // 옛 앱의 단일 실행 뮤텍스(이전 이름 + 옛 사용자 폴더 키)를 복사가 끝날 때까지 쥔다 (A1-4)
            var result = LegacyMigration.Run(paths, () => SingleInstance.TryAcquire(SingleInstance.KeyFor(paths.Legacy), NetPulse.Core.Product.LegacyName),
                p => SingleInstance.FinalPath(p));
            log.Write("migration", new { state = result.State, reason = result.Reason, ran = result.Ran, copied = result.Copied, diagnoses = result.DiagnosesCopied,
                linked = result.Linked, skipped = result.Skipped });
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write("migration", new { state = "error", type = ex.GetType().Name });
            return new MigrationResult(MigrationState.Failed, ex.GetType().Name, true, [], 0, 0, []);
        }
    }

    private static SingleInstance? ClaimInstance(StartupOptions options, AppLog log)
    {
        string key = SingleInstance.KeyFor(options.UserData);
        string command = options.Exit ? "exit" : "open";
        if (!options.Exit && SingleInstance.TryAcquire(key) is { } first) return first;
        AllowSetForegroundWindow(-1);   // 받는 쪽이 창을 앞으로 가져올 수 있게 (사용자가 연 이 실행이 전경 권한을 가진다)
        var (owner, delivered, sawOther) = SingleInstance.ClaimOrSendAsync(key, command, NetPulse.Design.Tokens.Waits.InstanceClaim).GetAwaiter().GetResult();
        int code;
        if (options.Exit)
        {
            owner?.Dispose();
            code = !sawOther ? 2 : owner is not null ? 0 : 3;
        }
        else if (owner is not null) return owner;   // 앞 실행이 종료 중이었다: 이어서 첫 실행으로
        else code = delivered ? 0 : 3;
        log.Write("instance", new { command, delivered, sawOther, code });
        Environment.Exit(code);
        return null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>
    /// 시작 때 기록 위치 (M9 설계 B3 흐름 9): 일지가 있으면 한 덩어리로 검증해 맞으면 우리 .moving만 정리하고, 맞지 않으면 records 묶음을
    /// 저장 금지로 두고 아무것도 자동으로 하지 않는다. 그다음 세계에 위치를 준다 (경로는 기록에 남기지 않는다).
    /// </summary>
    private static RecordStartup StartRecords(IAppWorld world, SettingsStore settings, RecordFolderSettings folders, SettingsLoad load, AppLog log)
    {
        var f = folders.Read();
        string? problem = null;
        bool interrupted = false;
        if (load.Repaired.Contains("records.move")) { problem = "shape"; interrupted = true; }
        else if (f.Move is not null) (interrupted, problem) = RecordMoveService.Recover(f, f.Folder ?? world.DefaultRecordFolder, p => SingleInstance.FinalPath(p));
        if (problem is not null) settings.BlockRecords();
        // 이전 이름의 기록 위치 (M13 A1-8, 읽기 전용). 실제 경로(짧은 이름·정션을 푼 것)로 견준다 (G4 M13 1~3라운드):
        // - 쓰기 금지는 옛 위치 전체에 건다 (메모·리포트·옮기기가 이 목록을 본다). 기록 목록에는 다른 위치와 실제 경로가 같은 것을 빼고 더한다
        // - 고른 저장 위치가 옛 위치(또는 그 안)이면 저장 위치를 기본으로 되돌려 저장한다: 설정과 실제 위치가 같아야 설정 카드에서 다른 위치로 옮길 수 있다
        //   (이관이 보류된 동안 옛 외부 폴더를 저장 위치로 고르면 두 앱이 같은 폴더에 쓸 수 있었다). 끊긴 옮기기 일지가 있으면 일지를 건드리지 않게 이번 실행만 우회한다
        // - 기본·대체 위치가 옛 위치에 걸리면(사용자가 만든 링크) 쓸 곳이 없다: 측정 시작을 이유와 함께 막는다
        Func<string, string?> resolve = p => SingleInstance.FinalPath(p);
        static string Real(string p) { try { return SingleInstance.FinalPath(p) ?? Path.GetFullPath(p); } catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException) { return p; } }
        IReadOnlyList<string> legacyAll = settings.Current.Records.Legacy;
        bool conflict = f.Folder is not null && NetPulse.Core.Records.RecordFolderRules.UnderAny(f.Folder, legacyAll, resolve);
        bool reset = false;
        if (conflict)
        {
            // 옛 위치의 하위 폴더였으면 그 폴더를 읽기 전용 위치로 더해 그 안의 기록을 계속 읽는다 (목록은 위치의 바로 아래만 훑는다, G4 M13 4라운드 중요)
            var picked = f.Folder!;
            IReadOnlyList<string> keep = legacyAll.Any(l => string.Equals(Real(l), Real(picked), StringComparison.OrdinalIgnoreCase)) ? legacyAll : [.. legacyAll, picked];
            if (f.Move is null && problem is null)
            {
                reset = settings.Update(x => x with { Records = x.Records with { Folder = null, LegacyFolders = keep } }) == SettingsSaveResult.Saved;
                if (reset) f = folders.Read();
            }
            legacyAll = reset ? settings.Current.Records.Legacy : keep;   // 되돌리지 못했으면 이번 실행에만
        }
        world.SetRecordFolders(conflict ? null : f.Folder, f.Extra);
        // 실제로 쓰는 곳(지금 위치·대체 위치)이 옛 위치에 걸릴 때만 막는다 (사용자가 만든 링크, G4 M13 4라운드)
        string? writeBlocked = NetPulse.Core.Records.RecordFolderRules.UnderAny(world.CurrentRecordFolder, legacyAll, resolve) || NetPulse.Core.Records.RecordFolderRules.UnderAny(world.FallbackRecordFolder, legacyAll, resolve)
            ? MigrationTexts.WriteBlocked : null;
        var builtIn = new[] { world.CurrentRecordFolder, world.DefaultRecordFolder, world.FallbackRecordFolder }.Concat(f.Extra).Select(Real).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var listed = legacyAll.Where(l => !builtIn.Contains(Real(l))).ToArray();
        world.SetReadOnlyRecordFolders(legacyAll, listed);
        log.Write("records", new { folder = f.Folder is null ? "default" : "custom", extra = f.Extra.Count, legacy = legacyAll.Count, legacyOverlap = legacyAll.Count - listed.Length, legacyConflict = conflict, legacyReset = reset, writeBlocked = writeBlocked is not null, interrupted, problem });
        return new RecordStartup(interrupted, problem, conflict, reset, writeBlocked);
    }

    /// <summary>진단 기본값 (B4): 설정 값이 있고 맞으면 세계의 기본 위에. 맞지 않는 쌍은 기본값 + 기록(칸 이름만).</summary>
    /// <param name="baseSettings">세계의 기본 진단 설정 (실측: Core 기본값, 데모: 시나리오 값). 설정 값은 이 위에 얹는다</param>
    internal static void ApplyDiagnosisDefaults(DiagnosisHost diagnosis, NetPulse.Core.Diagnostics.DiagnosisSettings baseSettings, SettingsStore settings, AppLog log)
    {
        var d = settings.Current.Diagnosis;
        var (parsed, rejected) = NetPulse.Core.Diagnostics.DiagnosisDefaults.From(d.TcpTargets, d.Domains);
        var next = baseSettings;
        if (d.TcpTargets is not null && !rejected.Contains("tcpTargets")) next = next with { TcpTargets = parsed.TcpTargets };
        if (d.Domains is not null && !rejected.Contains("domains")) next = next with { Domains = parsed.Domains };
        diagnosis.SetSettings(next);
        if (rejected.Count > 0) log.Write("diagnosisDefaults", new { rejected });
    }

    /// <summary>보기 설정 저장 (Effects가 부른다). 실패는 종류만 기록.</summary>
    internal static Action<AppSettings> PersistLook(SettingsStore store, AppLog log) => look =>
    {
        if (store.Update(f => f with { Look = look }, out var why) == SettingsSaveResult.Failed) log.Write("settingsSaveFailed", new { what = "look", type = why });
    };

    private static string ResolveScenario(string nameOrPath)
    {
        if (File.Exists(nameOrPath)) return nameOrPath;
        return Path.Combine(AppContext.BaseDirectory, "demo", "scenarios", nameOrPath + ".json");
    }
}
