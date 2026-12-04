using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NetPulse.App.Design;
using NetPulse.App.Design.Controls;
using NetPulse.Core.Live;
using NetPulse.Design.Tokens;

namespace NetPulse.App.Screens;

/// <summary>화면들이 함께 쓰는 것 (M5 설계 4.2).</summary>
public sealed class ScreenContext
{
    public required Ui Ui { get; init; }
    public required MeasurementHost Host { get; init; }
    /// <summary>진단 수명 (M6).</summary>
    public required DiagnosisHost Diagnosis { get; init; }
    public required RecentRecords Recent { get; init; }
    /// <summary>기록 목록과 분석 (M7). <see cref="RecentRecords"/>와 같은 캐시.</summary>
    public RecordLibrary Records => Recent.Library;
    /// <summary>끝난 측정의 메모 고치기 (M7, 측정 화면과 같은 쓰기 작업).</summary>
    public required RecordMemos Memos { get; init; }
    /// <summary>기록 화면으로 가서 그 항목 상세를 연다 (null이면 목록).</summary>
    public required Action<string?> OpenRecord { get; init; }
    /// <summary>리포트 화면으로 가서 그 기록을 고른다 (M8, 기록 상세의 "리포트 만들기").</summary>
    public required Action<string> OpenReport { get; init; }
    /// <summary>두 기록을 나란히 비교 (M13 설계 C2: 같은 설정으로 다시 잰 뒤). 열쇠는 <see cref="NetPulse.Core.Live.RecentRecords.KeyOf"/>.</summary>
    public required Action<string, string> OpenCompare { get; init; }
    /// <summary>창 핸들 (폴더 선택 대화상자 연결용).</summary>
    public required Func<nint> WindowHandle { get; init; }
    /// <summary>설정 저장 경계 (M9 설계 B1).</summary>
    public required NetPulse.Design.Settings.SettingsStore Settings { get; init; }
    /// <summary>기록 옮기기·출입문·시작 상태 (M9 설계 B3).</summary>
    public required NetPulse.App.Resident.ResidentServices Resident { get; init; }
    /// <summary>트레이를 쓸 수 있는가 (상주 카드).</summary>
    public required Func<bool> TrayAvailable { get; init; }
    public required ToastHost Toasts { get; init; }
    public required DialogHost Dialog { get; init; }
    public required StartupOptions Options { get; init; }
    public required AppLog Log { get; init; }
    /// <summary>화면 이동 (id, 이동을 일으킨 요소: 공통 요소 이동의 출발점).</summary>
    public required Action<string, FrameworkElement?> Navigate { get; init; }
    /// <summary>진단 값 다시 쓰기 요청.</summary>
    public required Action QueueDiag { get; init; }
    /// <summary>테마 원형 전환의 시작점.</summary>
    public required Action<FrameworkElement?> SetRevealOrigin { get; init; }
    /// <summary>창을 닫는 중 (그 뒤 큐에서 도는 작업은 화면 요소를 건드리지 않는다: 닫힌 뒤 요소를 읽으면 앱이 죽었다).</summary>
    public required Func<bool> IsClosing { get; init; }
    /// <summary>업데이트 알림과 설치 (M13 설계 U4). 시험 등에서 없을 수 있다.</summary>
    public NetPulse.App.Update.UpdateService? Updates { get; init; }
    public DateTimeOffset Now => Host.World.Now;
}

/// <summary>화면 하나 (M5 설계 4.5). 장면이 바뀌면 보이는 화면만 다시 그린다 (설계 4.3).</summary>
public abstract class Screen : Grid
{
    protected Screen(ScreenContext context, string id)
    {
        Context = context;
        Id = id;
    }

    protected ScreenContext Context { get; }
    protected Ui Ui => Context.Ui;
    public string Id { get; }

    /// <summary>들어올 때 차례로 등장할 요소 (카드).</summary>
    public abstract IReadOnlyList<UIElement> Parts { get; }

    /// <summary>공통 요소 이동의 도착점 (없으면 교차 페이드만).</summary>
    public virtual FrameworkElement? SharedTarget => null;

    /// <summary>호스트 장면이나 최근 측정이 바뀜 (UI 스레드). 보이는 화면에만 불린다.</summary>
    public abstract void Render(HostSnapshot snapshot);

    /// <summary>화면에 들어올 때.</summary>
    public virtual void Entered() { }

    /// <summary>Esc (메모 패널 닫기, 편집 화면 뒤로). 처리했으면 true.</summary>
    public virtual bool Escape() => false;

    /// <summary>진단 값 (UI 시험이 읽는다).</summary>
    public virtual object? Diag() => null;

    /// <summary>창이 숨어 있는 동안 (M9 설계 A1 숨김 계약). 프레임 작업은 이 동안 아무것도 하지 않는다.</summary>
    public bool Suspended { get; private set; }

    internal void SetSuspended(bool value)
    {
        if (value == Suspended) return;
        Suspended = value;
        if (value) OnSuspend(); else OnResume();
    }

    /// <summary>숨김 [2-6]: 프레임 구독·쌓인 프레임 작업을 끊고 예약 표시를 지운다 (세대를 올려 이미 넘긴 작업도 무효).</summary>
    protected virtual void OnSuspend() { }

    /// <summary>이 화면이 지금 걸어 둔 프레임(CompositionTarget.Rendering) 구독 수 (숨김 계약 확인용 진단).</summary>
    public virtual int FrameHooks => 0;

    // ---- "그리기 끝남" (M12 설계 G1-B [2-4], 기록 docs/loop/m12/capture-wait.md) ----

    /// <summary>이 화면이 예약해 두고 아직 실행이 끝나지 않은 그리기 작업 수 (프레임 목록·낮은 우선순위 큐에 넘긴 것 포함).</summary>
    public virtual int PendingDraws => 0;

    /// <summary>화면 안에서 스스로 다시 그릴 때 오르는 번호 (셸을 거치지 않는 다시 그리기). 없으면 0.</summary>
    public virtual int SceneGeneration => 0;

    /// <summary>장면을 가질 수 있는 타임라인 (없으면 null). 장면이 있으면 열 수 일치를 본다.</summary>
    public virtual TimelinePanel? SettleTimeline => null;

    /// <summary>다시 열기 [2-6]: 렌더 캐시를 무효화해 한 번 다시 그린다. 입력 초안·초점·스크롤은 그대로.</summary>
    protected virtual void OnResume() { }
}

/// <summary>
/// 화면 바꾸기 (M5 설계 4.3): 화면 객체는 처음 열 때 만들고 유지한다. 나가는 화면은 짧게 흐리고 들어오는 화면의 카드는 차례로 등장한다.
/// 홈의 "최근 2분" → 측정 화면의 타임라인은 공통 요소 이동.
/// </summary>
public sealed class ScreenHost : Grid
{
    private readonly Ui ui;
    private readonly Dictionary<string, Func<Screen>> factories = [];
    private readonly Dictionary<string, Screen> screens = [];

    public ScreenHost(Ui ui) => this.ui = ui;

    public Screen? Current { get; private set; }
    public string? CurrentId => Current?.Id;

    public void Register(string id, Func<Screen> create) => factories[id] = create;

    /// <summary>이미 만든 화면 (없으면 null, 만들지 않는다).</summary>
    public Screen? Prepared(string id) => screens.GetValueOrDefault(id);

    public Screen Get(string id)
    {
        if (!screens.TryGetValue(id, out var s)) screens[id] = s = factories[id]();
        return s;
    }

    /// <summary>
    /// 화면을 미리 만들고 한 번 배치해 둔 뒤 숨긴다 (시작 직후 한가할 때, 홈·측정). 처음 이동할 때 만들고 배치하는 비용이
    /// 한 프레임 예산(50 ms)을 넘었다 (M5 bench). 숨긴 채로는 배치가 일어나지 않으므로 배치 한 번은 투명·입력 없음으로 보인 채 한다.
    /// </summary>
    public void Prepare(string id)
    {
        var s = Get(id);
        if (Children.Contains(s)) return;
        s.Opacity = 0;
        s.IsHitTestVisible = false;
        Children.Insert(0, s);   // 지금 화면 뒤
        void Done(object? sender, object e)
        {
            s.LayoutUpdated -= Done;
            if (!ReferenceEquals(s, Current)) s.Visibility = Visibility.Collapsed;
            s.Opacity = Emphasis.Full;
            s.IsHitTestVisible = true;
        }
        s.LayoutUpdated += Done;
    }

    public void Show(string id, HostSnapshot snapshot, FrameworkElement? from)
    {
        var next = Get(id);
        if (ReferenceEquals(next, Current)) return;
        var previous = Current;
        // 출발 요소의 경계는 나가는 화면을 빼기 전에 잰다
        Windows.Foundation.Rect? fromRect = from is not null && from.ActualWidth > 0 && from.XamlRoot is not null
            ? from.TransformToVisual(this).TransformBounds(new Windows.Foundation.Rect(0, 0, from.ActualWidth, from.ActualHeight)) : null;
        // 나가는 화면은 트리에서 빼지 않고 숨긴다: 빼고 다시 넣으면 유리 표면·글자 배치를 처음부터 다시 만들어
        // 12시간 측정 중 홈↔측정 이동에서 한 프레임이 예산(50 ms)을 넘었다 (M5 bench)
        if (previous is not null) previous.Visibility = Visibility.Collapsed;
        if (!Children.Contains(next)) Children.Add(next);
        next.Visibility = Visibility.Visible;
        Current = next;
        Generation++;
        next.Render(snapshot);
        next.Entered();
        // 공통 요소 이동은 도착점이 배치된 뒤에만 (줄이기면 모션 도구가 페이드로 바꾼다)
        if (fromRect is { } rect && next.SharedTarget is { } target)
        {
            sharedPending++;   // 배치를 기다리는 동안도 예약된 그리기 (M12 G1-B)
            void Once(object? s, object e)
            {
                target.LayoutUpdated -= Once;
                sharedPending--;
                ui.Motion.SharedMove(rect, target, this);
            }
            target.LayoutUpdated += Once;
            ui.Motion.CrossFade(null, next.Parts.Where(p => !ReferenceEquals(p, target)).ToArray());
        }
        else ui.Motion.CrossFade(null, next.Parts);
    }

    /// <summary>보이는 화면만 다시 그린다. 숨은 화면은 돌아올 때 Show가 최신 값으로 한 번 그린다.</summary>
    public void Render(HostSnapshot snapshot)
    {
        Generation++;
        Current?.Render(snapshot);
    }

    // ---- "그리기 끝남" (M12 설계 G1-B [2-4]) ----

    private int sharedPending;

    /// <summary>장면 세대: 화면 이동(<see cref="Show"/>)과 셸의 다시 그리기(<see cref="Render"/>)마다 오른다.</summary>
    public int Generation { get; private set; }

    /// <summary>예약된 그리기: 배치를 기다리는 공통 요소 이동 + 지금 화면의 <see cref="Screen.PendingDraws"/>.</summary>
    public int PendingDraws => sharedPending + (Current?.PendingDraws ?? 0);

    /// <summary>
    /// 지금 화면의 필수 요소가 배치됐는가: 화면이 트리에 붙어 크기가 있고, 보이는 <see cref="Screen.Parts"/>(차례로 등장하는 카드)가 모두 크기를 가졌다.
    /// 화면마다 따로 자동화 ID 목록을 두지 않고 이미 있는 등장 목록을 필수 요소로 쓴다.
    /// </summary>
    public bool LaidOut => Current is { } c && DrawSettle.LaidOut(c, c.Parts);

    /// <summary>창 숨김: 준비된 모든 화면에 (M9 설계 A1).</summary>
    public void Suspend() { foreach (var s in screens.Values) s.SetSuspended(true); }

    /// <summary>다시 열기: 준비된 모든 화면에.</summary>
    public void Resume() { foreach (var s in screens.Values) s.SetSuspended(false); }

    /// <summary>진단: 숨김 상태인 화면 수.</summary>
    public int SuspendedCount => screens.Values.Count(s => s.Suspended);

    /// <summary>모든 화면의 프레임 구독 수.</summary>
    public int FrameHooks => screens.Values.Sum(s => s.FrameHooks);
}
