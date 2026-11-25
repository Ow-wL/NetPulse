using System.Globalization;
using NetPulse.Design.Settings;

namespace NetPulse.App;

/// <summary>
/// 실행 인수. 모르는 인수는 거부한다.
/// 시험용 인수(M2 설계 5.7)는 Windows 설정을 바꾸지 않고 같은 코드 경로를 타게 한다. 기록에 "시뮬레이션"으로 남는다.
/// </summary>
public sealed record StartupOptions
{
    /// <summary>데모 시나리오 이름 또는 경로. 없으면 실제 측정</summary>
    public string? Demo { get; init; }
    public double DemoSpeed { get; init; } = 1;
    /// <summary>사용자 데이터 폴더. 없으면 %LOCALAPPDATA%\NetPulse (테스트는 실행마다 새 폴더를 준다)</summary>
    public string UserData { get; init; } = "";

    /// <summary><c>--user-data</c>로 사용자 폴더를 직접 줬는가 (시험의 격리 폴더). 파괴적인 시험 주입은 이때만 켠다.</summary>
    public bool UserDataGiven { get; init; }
    /// <summary>0보다 크면 그 시간 뒤 스스로 닫힌다 (자동화용)</summary>
    public int RunSeconds { get; init; }

    // ---- M5 (설계 4.1): 캡처·bench 재현용. 기록 머리와 앱 기록에 남는다 ----
    /// <summary>시작 화면 (home, measure, firstrun, profile, settings, diagnose, records, report)</summary>
    public string? Screen { get; init; }
    /// <summary>저장된 프로필로 바로 측정을 시작 (데모에서 프로필이 없으면 데모 탐지 제안으로)</summary>
    public bool Start { get; init; }
    /// <summary>데모: 지금 측정이 이 회차 + 0.5초에 닿으면 시간축이 멈춘다</summary>
    public long? DemoHold { get; init; }
    /// <summary>데모: 지금 측정이 이 회차에 닿으면 배속을 바꾼다</summary>
    public (long Round, double Speed)? DemoSpeedAfter { get; init; }
    /// <summary>최근 측정 분석을 시작하지 않는다 (불러오는 중 화면)</summary>
    public bool HoldAnalysis { get; init; }
    /// <summary>기록 목록을 읽지 않고 멈춤 (G5 "목록 읽는 중" 장면, M7)</summary>
    public bool HoldList { get; init; }
    /// <summary>시작할 때 다른 위치의 기록 폴더를 연다 (M7 설계 3.7, 시험·외부 열기 공용). 경로는 앱 기록에 남기지 않는다</summary>
    public string? OpenRecord { get; init; }
    /// <summary>리포트 내보내기를 대화상자 없이 이 폴더로 (시험, M8 설계 2절). 같은 이름이 있으면 바꾼다 (대화상자의 덮어쓰기 확인과 같음).</summary>
    public string? ReportOut { get; init; }
    /// <summary>
    /// 시험 전용 (M13 설계 A1): 이 폴더를 이전 이름(NetPulse)의 사용자 폴더로 보고 이관한다. 데모 + 명시한 사용자 폴더에서만
    /// (실제 기본 프로필의 이관은 인수 없이 기본 폴더끼리만 한다).
    /// </summary>
    public string? LegacyData { get; init; }
    /// <summary>시험 전용 (M13 설계 F): 도움말 단추가 브라우저를 띄우지 않고 무엇을 열려 했는지만 남긴다. 데모 + 명시한 사용자 폴더에서만.</summary>
    public bool HelpDryRun { get; init; }
    /// <summary>시험 전용 (M13 설계 F): 도움말 파일이 없는 것처럼 (exe만 옮긴 경우). 데모 + 명시한 사용자 폴더에서만.</summary>
    public bool HelpMissing { get; init; }
    /// <summary>시험 주입 (M8 설계 3.7·4.2): write·move(파일 쓰기 실패), leak(안전망 걸림), slow(내보내기 늦춤).</summary>
    public string? ReportFail { get; init; }
    /// <summary>측정 시작 직전에 멈춘다 (시작 중 화면)</summary>
    public bool HoldStart { get; init; }
    /// <summary>데모: 지금 측정이 이 회차에 닿으면 증상을 표시하고 메모를 붙인다 (캡처에서 표시가 멈춘 시각 가장자리에 오지 않게)</summary>
    public long? DemoMark { get; init; }
    /// <summary>한 번 도는 모션을 이 진행도(0~1)에서 멈춘다 (화면 전환 캡처)</summary>
    public double? MotionHold { get; init; }

    // ---- M9 (설계 A·B) ----
    /// <summary>같은 사용자 폴더로 떠 있는 실행을 저장 후 종료시키고 끝난다 (트레이 "종료"와 같은 경로). 떠 있는 것이 없으면 종료 코드 2.</summary>
    public bool Exit { get; init; }
    /// <summary>이번 실행에만: 측정 중 창을 닫으면 트레이로 숨길지 (저장하지 않음). 기존 UI 시험은 off로 지금 동작을 지킨다.</summary>
    public bool? CloseToTray { get; init; }
    /// <summary>시험: 기록 저장 위치 고르기 대화상자 대신 이 폴더 (B3).</summary>
    public string? PickFolder { get; init; }
    /// <summary>시험 주입 (B3): copy:&lt;측정 Id&gt;(그 기록 복사 실패), delete:&lt;Id&gt;(원본 삭제 실패), kill-after:&lt;n&gt;(n개 옮긴 뒤 프로세스 강제 종료), cross(다른 볼륨처럼 복사 경로).</summary>
    public string? MoveFail { get; init; }

    /// <summary>시험 전용 (M10 A1): 제품 버전 글을 바꾼다 (빌드 모름 장면). 데모 + 명시한 사용자 폴더에서만.</summary>
    public string? FakeVersion { get; init; }
    /// <summary>시험 전용 (M10 A3): 내장 고지를 읽지 못한 것처럼. 데모 + 명시한 사용자 폴더에서만.</summary>
    public bool NoticesFail { get; init; }
    /// <summary>시험 전용 (M10 D3): n번째 메모 쓰기가 쓰기를 마친 뒤 결과를 알리기 직전에 멈춘다. 데모 + 명시한 사용자 폴더에서만.</summary>
    public string? MemoHold { get; init; }
    /// <summary>시험 전용 (M10 D3): 기록 상세 열기가 작업 표를 놓은 뒤 화면 반영 직전에 멈춘다. 데모 + 명시한 사용자 폴더에서만.</summary>
    public bool RecordsApplyHold { get; init; }
    /// <summary>실측 시험 전용 (M10 D4): 시험 풍선을 한 번 보낸다. 데모가 아니고 NETPULSE_LIVE=1일 때만.</summary>
    public bool LiveBalloonTest { get; init; }
    /// <summary>
    /// 시험 전용 (M12 설계 A [2-1]): <c>--start</c> 측정이 끝날 때까지 기다린 뒤 측정 화면으로 간다. 측정 화면은 미리 배치하지 않으므로
    /// 끝난 스냅숏을 배치 전(타임라인 폭 0)에 받는다. 데모 + 명시한 사용자 폴더 + <c>--start</c>에서만.
    /// </summary>
    public bool TestFinishBeforeLayout { get; init; }

    /// <summary>
    /// 시험 주입을 받아도 되는가 (M10 설계 D3): 데모와 명시한 사용자 폴더가 둘 다 있을 때만.
    /// 실측 기본 폴더의 실제 기록에서 켜지지 않게 한다 (M9 <c>--move-fail</c>과 같은 규칙).
    /// </summary>
    public bool TestInjectionAllowed => Demo is not null && UserDataGiven;

    /// <summary>부품 전시 화면 (M2)</summary>
    public bool Showcase { get; init; }
    /// <summary>이번 실행에만 쓰는 설정 덮어쓰기 (저장하지 않음)</summary>
    public ThemePreference? Theme { get; init; }

    /// <summary>이번 실행만의 앱 글자 크기 (M13 설계 D, 시험 매트릭스). 저장하지 않는다. 사용 조건 창에도 적용된다.</summary>
    public TextSize? TextSize { get; init; }

    /// <summary>
    /// 초기 가이드를 이번 실행에서 띄울지 (M13 설계 E): on이면 본 적이 있어도, off면 안 본 적이 있어도. 저장하지 않는다.
    /// UI 시험은 기존 장면이 가이드에 가리지 않게 off로 띄우고, 가이드 시험만 on 또는 인수 없이 띄운다.
    /// </summary>
    public bool? Guide { get; init; }

    /// <summary>
    /// 업데이트 확인 (M13 설계 U4 5절): off면 이번 실행은 접속하지 않고 동의도 묻지 않는다 (저장된 동의는 바꾸지 않음). UI 시험 기본은 off.
    /// on은 아무것도 바꾸지 않는다 (저장된 동의를 따른다).
    /// </summary>
    public bool? Update { get; init; }

    /// <summary>
    /// 시험 전용 (설계 U4 5절): GitHub 대신 이 폴더의 <c>latest.json</c>·자산 파일을 읽는다. 시험 주입 조건에서만 받고, 켜지면 설치기 실행은 늘 모의 실행이다.
    /// </summary>
    public string? UpdateFeed { get; init; }

    /// <summary>시험 전용 (설계 U4 4절 2): 설치판·포터블 판별을 이 값으로 (installed|portable). <c>--update-feed</c>와 함께만.</summary>
    public bool? UpdateInstalled { get; init; }
    public bool? Aurora { get; init; }
    public bool Problem { get; init; }
    public string? Section { get; init; }
    public double UiScale { get; init; } = 1;
    public bool FreezeMotion { get; init; }
    public bool HideMeasuredText { get; init; }
    public bool Bench { get; init; }
    /// <summary>기록 화면 bench (M7 설계 5절): 미리 만든 기록 40개(12시간 2개 포함)로 목록·상세·비교·재진입·메모 뒤 갱신과 메모리</summary>
    public bool BenchRecords { get; init; }
    /// <summary>리포트 화면 bench (M8 설계 5절 report-preview): 12시간 기록과 최악 사례의 미리 보기 프레임.</summary>
    public bool BenchReport { get; init; }
    public string? SelfTest { get; init; }
    /// <summary>원형 전환을 이 진행도(0~1)에서 멈춘다 (캡처용)</summary>
    public double? RevealHold { get; init; }
    /// <summary>대비 시험 장면의 무늬를 바꾼다 (효과 줄이기 표면 검사용)</summary>
    public bool AltPattern { get; init; }
    /// <summary>시작할 때 대화상자 절의 대화상자를 연다 (배치 검사·캡처용)</summary>
    public bool OpenDialog { get; init; }

    /// <summary>시뮬레이션: 고대비(aquatic|desert), 투명 효과 끔, 애니메이션 끔, 배터리 절약, 저성능</summary>
    public string? SimulateHighContrast { get; init; }
    public bool SimulateTransparencyOff { get; init; }
    public bool SimulateAnimationsOff { get; init; }
    public bool SimulateEnergySaver { get; init; }
    public bool SimulateLowPerformance { get; init; }
    /// <summary>트레이 아이콘을 넣지 못한 것처럼 (M9 G5 "트레이 사용 불가" 장면).</summary>
    public bool SimulateTrayOff { get; init; }

    public bool AnySimulation => SimulateHighContrast is not null || SimulateTransparencyOff || SimulateAnimationsOff || SimulateEnergySaver || SimulateLowPerformance || SimulateTrayOff;

    public static StartupOptions Parse(IReadOnlyList<string> args)
    {
        var o = new StartupOptions();
        for (int i = 0; i < args.Count; i++)
        {
            string Next() => i + 1 < args.Count ? args[++i] : throw new ArgumentException($"{args[i]} 뒤에 값이 필요합니다.");
            bool OnOff(string v) => v switch { "on" => true, "off" => false, _ => throw new ArgumentException($"on 또는 off여야 합니다: {v}") };
            o = args[i] switch
            {
                "--demo" => o with { Demo = Next() },
                "--demo-speed" => o with { DemoSpeed = double.Parse(Next(), CultureInfo.InvariantCulture) },
                "--user-data" => o with { UserData = Next(), UserDataGiven = true },
                "--run-seconds" => o with { RunSeconds = int.Parse(Next(), CultureInfo.InvariantCulture) },
                "--screen" => o with { Screen = Next() is var sc && ScreenIds.Contains(sc) ? sc : throw new ArgumentException($"알 수 없는 화면입니다: {sc}") },
                "--start" => o with { Start = true },
                "--demo-hold" => o with { DemoHold = long.Parse(Next(), CultureInfo.InvariantCulture) },
                "--demo-speed-after" => o with { DemoSpeedAfter = ParseSpeedAfter(Next()) },
                "--hold-analysis" => o with { HoldAnalysis = true },
                "--hold-list" => o with { HoldList = true },
                "--open-record" => o with { OpenRecord = Next() },
                "--report-out" => o with { ReportOut = Next() },
                "--legacy-data" => o with { LegacyData = Next() },
                "--help-dry-run" => o with { HelpDryRun = true },
                "--help-missing" => o with { HelpMissing = true },
                "--report-fail" => o with { ReportFail = Next() is "write" or "move" or "leak" or "slow" or "hold" or "hold-long" ? args[i] : throw new ArgumentException("write, move, leak, slow, hold, hold-long 중 하나") },
                "--hold-start" => o with { HoldStart = true },
                "--demo-mark" => o with { DemoMark = long.Parse(Next(), CultureInfo.InvariantCulture) },
                "--motion-hold" => o with { MotionHold = double.Parse(Next(), CultureInfo.InvariantCulture) },
                "--showcase" => o with { Showcase = true },
                "--exit" => o with { Exit = true },
                "--close-to-tray" => o with { CloseToTray = OnOff(Next()) },
                "--pick-folder" => o with { PickFolder = Next() },
                "--move-fail" => o with { MoveFail = Next() is var mf && (mf == "cross" || mf == "hold" || mf == "hold-long" || mf.StartsWith("copy:", StringComparison.Ordinal) || mf.StartsWith("delete:", StringComparison.Ordinal) || mf.StartsWith("kill-after:", StringComparison.Ordinal)) ? mf : throw new ArgumentException("copy:<id>, delete:<id>, kill-after:<n>, cross 중 하나") },
                "--guide" => o with { Guide = OnOff(Next()) },
                "--update" => o with { Update = OnOff(Next()) },
                "--update-feed" => o with { UpdateFeed = Next() },
                "--update-install-kind" => o with { UpdateInstalled = Next() switch { "installed" => true, "portable" => false, var v => throw new ArgumentException($"installed 또는 portable: {v}") } },
                "--text-size" => o with { TextSize = TextSizes.Parse(Next()) ?? throw new ArgumentException("--text-size는 normal, large, larger 중 하나") },
                "--theme" => o with
                {
                    Theme = Next() switch
                    {
                        "dark" => ThemePreference.Dark, "light" => ThemePreference.Light, "system" => ThemePreference.System,
                        var v => throw new ArgumentException($"테마는 dark, light, system 중 하나여야 합니다: {v}"),
                    },
                },
                "--aurora" => o with { Aurora = OnOff(Next()) },
                "--state" => o with { Problem = Next() switch { "normal" => false, "problem" => true, var v => throw new ArgumentException($"상태는 normal 또는 problem: {v}") } },
                "--section" => o with { Section = Next() },
                "--ui-scale" => o with { UiScale = double.Parse(Next(), CultureInfo.InvariantCulture) },
                "--freeze-motion" => o with { FreezeMotion = true },
                "--hide-measured-text" => o with { HideMeasuredText = true },
                "--bench" => o with { Bench = true },
                "--bench-records" => o with { BenchRecords = true },
                "--bench-report" => o with { BenchReport = true },
                "--selftest" => o with { SelfTest = Next() },
                "--reveal-hold" => o with { RevealHold = double.Parse(Next(), CultureInfo.InvariantCulture) },
                "--alt-pattern" => o with { AltPattern = true },
                "--open-dialog" => o with { OpenDialog = true },
                "--simulate-high-contrast" => o with { SimulateHighContrast = Next() is "aquatic" or "desert" ? args[i] : throw new ArgumentException("aquatic 또는 desert") },
                "--simulate-transparency-off" => o with { SimulateTransparencyOff = true },
                "--simulate-animations-off" => o with { SimulateAnimationsOff = true },
                "--simulate-energy-saver" => o with { SimulateEnergySaver = true },
                "--simulate-low-performance" => o with { SimulateLowPerformance = true },
                "--simulate-tray-off" => o with { SimulateTrayOff = true },
                "--fake-version" => o with { FakeVersion = Next() },
                "--notices-fail" => o with { NoticesFail = true },
                "--memo-hold" => o with { MemoHold = Next() is var mh && System.Text.RegularExpressions.Regex.IsMatch(mh, "^[1-9][0-9]?$") ? mh : throw new ArgumentException("--memo-hold는 1~99") },
                "--records-apply-hold" => o with { RecordsApplyHold = true },
                "--live-balloon-test" => o with { LiveBalloonTest = true },
                "--test-finish-before-layout" => o with { TestFinishBeforeLayout = true },
                _ => throw new ArgumentException($"알 수 없는 인수입니다: {args[i]}"),
            };
        }
        // 시험 주입은 데모 + 명시한 사용자 폴더가 둘 다 있어야 시작한다 (하나라도 없으면 거절, M10 설계 D3)
        if ((o.FakeVersion is not null || o.NoticesFail || o.MemoHold is not null || o.RecordsApplyHold || o.TestFinishBeforeLayout || o.LegacyData is not null || o.HelpDryRun || o.HelpMissing || o.UpdateFeed is not null) && !o.TestInjectionAllowed)
            throw new ArgumentException("시험 주입 인수는 --demo와 --user-data를 함께 줄 때만 받습니다.");
        if (o.TestFinishBeforeLayout && !o.Start) throw new ArgumentException("--test-finish-before-layout은 --start와 함께만 받습니다.");
        if (o.UpdateInstalled is not null && o.UpdateFeed is null) throw new ArgumentException("--update-install-kind는 --update-feed와 함께만 받습니다.");
        if (o.LiveBalloonTest && (o.Demo is not null || Environment.GetEnvironmentVariable("NETPULSE_LIVE") != "1"))
            throw new ArgumentException("--live-balloon-test는 실측(데모 아님)이고 NETPULSE_LIVE=1일 때만 받습니다.");
        if (o.UiScale is < 1 or > 3) throw new ArgumentException("--ui-scale은 1~3");
        if (o.UserData.Length == 0)
        {
            // 데모 기록이 실제 기록 목록에 섞이지 않게 데모는 따로 (M5 설계 3.4)
            var baseFolder = NetPulse.Core.Product.DefaultUserData;
            o = o with { UserData = o.Demo is null ? baseFolder : Path.Combine(baseFolder, "demo") };
        }
        return o;
    }

    public static readonly IReadOnlySet<string> ScreenIds = new HashSet<string> { "home", "measure", "firstrun", "profile", "settings", "diagnose", "records", "report" };

    private static (long, double) ParseSpeedAfter(string v)
    {
        var parts = v.Split(':');
        if (parts.Length != 2) throw new ArgumentException("--demo-speed-after는 회차:배속 형식입니다 (예: 42600:1)");
        return (long.Parse(parts[0], CultureInfo.InvariantCulture), double.Parse(parts[1], CultureInfo.InvariantCulture));
    }
}
