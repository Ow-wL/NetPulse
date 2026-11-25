using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using NetPulse.App.Design;
using NetPulse.App.Design.Controls;
using NetPulse.Design.Tokens;
using NetPulse.Core.Live;
using NetPulse.Core.Update;
using NetPulse.Design.Settings;
using NetPulse.Platform.Update;

namespace NetPulse.App.Update;

/// <summary>업데이트를 묻고 받는 곳 (실제 GitHub 또는 시험 피드).</summary>
internal interface IUpdateFeed : IDisposable
{
    /// <summary>시험 피드면 참: 설치기 실행은 늘 모의 실행 (설계 U4 5절)</summary>
    bool Local { get; }
    /// <summary>보내기 직전마다(리다이렉트 홉 포함) 부르는 문. 거짓이면 보내지 않는다 (G4 M13 1라운드 차단 1)</summary>
    Func<bool>? Gate { get; set; }
    /// <summary>실제로 보낸 요청 수 (홉마다)</summary>
    int Sent { get; }
    Task<CheckResult> CheckAsync(CancellationToken ct);
    Task<string> SumsAsync(LatestRelease release, CancellationToken ct);
    Task InstallerAsync(LatestRelease release, Stream destination, IProgress<long>? progress, CancellationToken ct);
}

internal sealed class GitHubFeed(UpdateClient client) : IUpdateFeed
{
    public bool Local => false;
    public Func<bool>? Gate { get => client.Gate; set => client.Gate = value; }
    public int Sent => client.Sent;
    public Task<CheckResult> CheckAsync(CancellationToken ct) => client.CheckAsync(ct);
    public Task<string> SumsAsync(LatestRelease release, CancellationToken ct) => client.SumsAsync(release, ct);
    public Task InstallerAsync(LatestRelease release, Stream destination, IProgress<long>? progress, CancellationToken ct) => client.InstallerAsync(release, destination, progress, ct);
    public void Dispose() => client.Dispose();
}

/// <summary>
/// 시험 피드 (설계 U4 5절, 시험 주입 조건에서만): 폴더의 <c>latest.json</c>을 GitHub 응답처럼 해석하고, 자산은 같은 폴더의 같은 이름 파일.
/// <c>latest.status</c>에 숫자가 있으면 그 HTTP 상태로 응답한다 (429면 한 시간 뒤 다시). 크기 상한은 실제와 같다.
/// 보내기 직전마다 문(<see cref="Gate"/>)을 보고 요청 수를 센다 (실제 전송 계층과 같은 자리). 폴더 이름에 slow가 있으면 설치 파일을 천천히 준다.
/// </summary>
internal sealed class LocalFeed(string folder) : IUpdateFeed
{
    private int sent;
    public bool Local => true;
    public Func<bool>? Gate { get; set; }
    public int Sent => Volatile.Read(ref sent);

    private void Send()
    {
        if (Gate is { } gate && !gate()) throw new UpdateDownloadException("state");
        Interlocked.Increment(ref sent);
    }

    public Task<CheckResult> CheckAsync(CancellationToken ct)
    {
        try { Send(); }
        catch (UpdateDownloadException ex) { return Task.FromResult(new CheckResult(CheckOutcome.Failed, null, ex.Kind, null, null)); }
        var status = Path.Combine(folder, "latest.status");
        if (File.Exists(status) && int.TryParse(File.ReadAllText(status).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int code))
            return Task.FromResult(code is 403 or 429 ? new CheckResult(CheckOutcome.Limited, null, "limit", code, DateTimeOffset.UtcNow.AddHours(1))
                : new CheckResult(CheckOutcome.Failed, null, "status", code, null));
        var path = Path.Combine(folder, "latest.json");
        if (!File.Exists(path)) return Task.FromResult(new CheckResult(CheckOutcome.Failed, null, "network", null, null));
        var (release, problem) = UpdateFeed.Parse(File.ReadAllText(path));
        return Task.FromResult(release is null ? new CheckResult(CheckOutcome.Failed, null, problem, 200, null) : new CheckResult(CheckOutcome.Found, release, null, 200, null));
    }

    public Task<string> SumsAsync(LatestRelease release, CancellationToken ct)
    {
        Send();
        var path = Path.Combine(folder, UpdateSource.SumsName);
        if (!File.Exists(path)) throw new UpdateDownloadException("status", 404);
        if (new FileInfo(path).Length > UpdateSource.SumsLimitBytes) throw new UpdateDownloadException("too-large");
        return Task.FromResult(File.ReadAllText(path));
    }

    public async Task InstallerAsync(LatestRelease release, Stream destination, IProgress<long>? progress, CancellationToken ct)
    {
        Send();
        var path = Path.Combine(folder, release.InstallerName);
        if (!File.Exists(path)) throw new UpdateDownloadException("status", 404);
        if (new FileInfo(path).Length > UpdateSource.InstallerLimitBytes) throw new UpdateDownloadException("too-large");
        await using var s = File.OpenRead(path);
        var buffer = new byte[folder.Contains("slow", StringComparison.Ordinal) ? 4 : 81920];
        long total = 0;
        int read;
        while ((read = await s.ReadAsync(buffer, ct)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), ct);
            total += read;
            progress?.Report(total);
            if (buffer.Length == 4) await Task.Delay(MotionTokens.Slow, ct);   // 시험이 받는 중 취소를 끼워 넣을 수 있게
        }
    }

    public void Dispose() { }
}

/// <summary>
/// 업데이트 알림과 설치 (M13 설계 U4). UI 스레드에서만 부른다 (호스트 상태 알림만 다른 스레드에서 와서 취소만 한다).
/// - 접속은 동의가 켜졌고 측정 중이 아닐 때만. 보내기 직전마다(홉 포함) 문으로 동의·측정·종료·요청 순번을 다시 본다 (G4 1라운드 차단 1).
///   측정이 시작되면 호스트 상태 게시에서 곧바로 진행 중인 요청을 취소한다 (UI 알림 순서에 기대지 않음).
/// - 끄기를 저장하지 못하면 사용자 폴더에 표식(<c>update-off</c>)을 남겨 다음 실행에서도 꺼진 것으로 본다 (차단 2).
/// - 새 판은 앱 안 알림(단추). 창을 숨긴 동안에는 알림이 쌓였다가 다시 열 때 보인다 (ToastHost.Hold).
/// - [업데이트]: 고정 ID로 다시 확인 → 안내 → 새 시도 폴더에 받기 → 해시 → 출처 표시 → 설치 확인 → 잠금 쥔 채 재해시 → 셸 직전 측정 시작 막기 → 설치기 → 앱 정상 종료.
///   시도마다 순번·취소·진행 대화상자를 함께 가진다 (중요 1). 포터블은 안내만 (사용자 결정).
/// </summary>
public sealed class UpdateService : IDisposable
{
    private readonly Ui ui;
    private readonly MeasurementHost host;
    private readonly SettingsStore settings;
    private readonly AppLog log;
    private readonly ToastHost toasts;
    private readonly DialogHost dialog;
    private readonly DispatcherQueue dispatcher;
    private readonly Func<bool> closing;
    private readonly Action beginClose;
    private readonly Action queueDiag;
    private readonly string userData;
    private readonly ReleaseVersion current;
    private readonly IUpdateFeed? feed;
    private readonly bool installed;   // 설치판이면 앱 안에서 받아 설치, 포터블이면 안내만 (사용자 결정 2026-11-26)
    private readonly DispatcherQueueTimer timer;
    private readonly HashSet<string> notifiedThisRun = [];
    private readonly string offMarker;
    private bool forcedOff;            // 끄기를 저장하지 못했거나 표식이 남아 있음: 저장된 값과 무관하게 꺼짐
    private CancellationTokenSource? work;   // 지금 시도의 취소 (호스트 상태 게시가 다른 스레드에서 Cancel한다)
    private int seq;                   // 요청 순번: 취소·끄기마다 오른다. 문은 이 값이 시도 때 값과 같을 때만 연다
    private int allowedSeq = -1;
    private string phase = "idle";     // idle·checking·downloading·launching
    private string? lastOutcome;
    private bool wasMeasuring;
    private int progressOwner = -1;    // 진행 대화상자를 연 시도의 순번
    private Action? pendingAskCancel;  // 열려 있는 확인 대화상자를 취소로 끝내기 (종료 때)
    private bool disposed;

    private const string LaunchReason = "업데이트 설치 프로그램을 여는 중입니다.";

    /// <summary>포터블 안내 (설치하지 않음)</summary>
    public const string PortableNote = "설치 없이 쓰는 포터블 판이라 앱 안에서는 설치하지 않습니다. [바뀐 것 보기]에서 새 zip이나 exe를 받아 바꿔 쓰세요.";

    internal UpdateService(Ui ui, MeasurementHost host, SettingsStore settings, AppLog log, ToastHost toasts, DialogHost dialog, DispatcherQueue dispatcher,
        Func<bool> closing, Action beginClose, Action queueDiag, string userData, string appVersion, IUpdateFeed? feed, bool installed)
    {
        this.ui = ui;
        this.host = host;
        this.settings = settings;
        this.log = log;
        this.toasts = toasts;
        this.dialog = dialog;
        this.dispatcher = dispatcher;
        this.closing = closing;
        this.beginClose = beginClose;
        this.queueDiag = queueDiag;
        this.userData = userData;
        current = ReleaseVersion.Parse(appVersion) ?? new ReleaseVersion(0, 0, 0);
        this.feed = feed;
        this.installed = installed;
        offMarker = Path.Combine(userData, "update-off");
        forcedOff = File.Exists(offMarker);
        if (feed is not null) feed.Gate = MayProceed;
        timer = dispatcher.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += (_, _) => AutoCheck();
    }

    /// <summary>
    /// 실행 인수로 만든다: <c>--update off</c>면 접속도 동의 질문도 없음, <c>--update-feed</c>면 시험 피드(모의 실행), 아니면 GitHub.
    /// </summary>
    internal static UpdateService Create(Ui ui, StartupOptions options, MeasurementHost host, SettingsStore settings, AppLog log, ToastHost toasts, DialogHost dialog,
        DispatcherQueue dispatcher, Func<bool> closing, Action beginClose, Action queueDiag)
    {
        string version = AppInfo.Current.Version;
        IUpdateFeed? feed = options.Update == false ? null
            : options.UpdateFeed is { } folder ? new LocalFeed(folder)
            : new GitHubFeed(new UpdateClient(version));
        // 설치판 판별 (설계 U4 4절 2): 설치기의 제거 정보 InstallLocation과 지금 실행 파일이 같을 때만. 시험 피드는 --update-install-kind로 정한다
        bool installed = options.UpdateFeed is not null ? options.UpdateInstalled ?? true : InstallKind.IsInstalled();
        return new UpdateService(ui, host, settings, log, toasts, dialog, dispatcher, closing, beginClose, queueDiag, options.UserData, version, feed, installed);
    }

    /// <summary>설치판인가 (포터블이면 새 판을 알리기만 하고 앱 안에서 설치하지 않는다)</summary>
    public bool Installed => installed;

    /// <summary>이번 실행에서 접속할 수 있는가 (<c>--update off</c>가 아님)</summary>
    public bool Enabled => feed is not null;

    private UpdatePrefs Prefs => settings.Current.UpdateOrDefault;

    /// <summary>알림을 켜 두었는가 (끄기를 저장하지 못한 표식이 있으면 꺼짐). 어느 스레드에서든 읽을 수 있다.</summary>
    public bool Consented => !Volatile.Read(ref forcedOff) && Prefs.Check == true;

    private bool Idle => IsIdle(host.Snapshot.State);
    private static bool IsIdle(HostState s) => s is HostState.Idle or HostState.NoProfile;

    /// <summary>동의 질문을 띄워야 하는가 (설계 U4 2절): 이번 실행에서 접속할 수 있고 아직 답하지 않았다 (끄기 표식도 없음)</summary>
    public bool NeedsConsent => Enabled && Prefs.Check is null && !Volatile.Read(ref forcedOff);

    /// <summary>보내기 직전의 문 (작업 스레드에서도 불린다): 동의·측정 아님·종료 아님·이 시도의 순번.</summary>
    private bool MayProceed() =>
        !Volatile.Read(ref disposed) && !closing() && Consented && Idle && Volatile.Read(ref seq) == Volatile.Read(ref allowedSeq);

    /// <summary>앱이 뜬 뒤 한 번: 오래된 시도 폴더 정리, 첫 자동 확인 예약, 저장해 둔 새 판 알림 (접속 없이).</summary>
    public void Start()
    {
        try { UpdateFolder.CleanupOld(userData, UpdateSource.Interval, DateTime.UtcNow); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        // 끄기 표식이 남아 있으면 이번에는 저장을 다시 시도하고, 되면 표식을 지운다
        if (forcedOff && settings.Update(f => f with { Update = f.UpdateOrDefault with { Check = false } }) == SettingsSaveResult.Saved)
            TryDeleteMarker();
        wasMeasuring = !Idle;
        host.Changed += () => dispatcher.TryEnqueue(OnHostChanged);
        // 측정 시작은 게시 순간 곧바로 취소한다 (어느 스레드든, UI 큐를 기다리지 않음)
        host.Published += s => { if (!IsIdle(s.State)) CancelToken(); };
        Schedule(UpdateSource.StartDelay);
        ShowSavedNotice();
    }

    /// <summary>
    /// 동의를 바꾼다 (첫 실행 질문·설정 카드). 끄면 진행 중인 요청·받기를 바로 취소한다.
    /// 끄기를 저장하지 못하면 표식 파일을 남기고 알린다: 다음 실행에서도 꺼진 것으로 본다 (G4 1라운드 차단 2).
    /// </summary>
    public void SetConsent(bool on)
    {
        if (!on)
        {
            Volatile.Write(ref forcedOff, true);   // 저장 결과와 무관하게 이번 실행은 곧바로 꺼짐
            CancelWork("consent-off");
        }
        var result = settings.Update(f => f with { Update = f.UpdateOrDefault with { Check = on, AskedAt = f.UpdateOrDefault.AskedAt ?? DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture) } });
        log.Write("updateConsent", new { on, saved = result.ToString() });
        if (on)
        {
            if (TryDeleteMarker()) Volatile.Write(ref forcedOff, false);   // 표식을 못 지우면 꺼진 채로 둔다 (안전한 쪽)
            Schedule(UpdateSource.StartDelay);
        }
        else if (result == SettingsSaveResult.Saved)
        {
            // 저장됐으면 표식은 필요 없다. 끄기는 저장된 값(false)이 지킨다
            TryDeleteMarker();
            Volatile.Write(ref forcedOff, false);
        }
        else
        {
            try { File.WriteAllText(offMarker, DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Write("updateConsentMarker", new { written = false }); }
            toasts.Show(ToastKind.Warning, "설정을 저장하지 못했습니다", "이번 실행에서는 새 판 알림이 꺼졌습니다. 다음 실행에서 다시 켜져 있으면 설정 → 업데이트에서 한 번 더 꺼 주세요.");
            // forcedOff는 참으로 남는다 (이번 실행), 표식이 남았으면 다음 실행도
        }
        Changed?.Invoke();
        queueDiag();
    }

    private bool TryDeleteMarker()
    {
        try { if (File.Exists(offMarker)) File.Delete(offMarker); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>설정의 [지금 확인] (24시간 규칙만 건너뛴다). 확인 중이면 무시. 돌려주는 글은 카드에 보일 결과.</summary>
    public async Task<string> CheckNowAsync()
    {
        if (!Enabled) return "이번 실행에서는 업데이트 확인이 꺼져 있습니다.";
        if (!Consented) return "새 판 알림이 꺼져 있습니다.";
        if (!Idle) return "측정 중에는 확인하지 않습니다. 측정이 끝난 뒤 다시 눌러 주세요.";
        if (phase != "idle") return "확인하는 중입니다.";
        var found = await CheckAsync(manual: true);
        return Prefs.Found is { } f && ReleaseVersion.Parse(f.Version) is { } v && v > current ? $"ClutchLink {f.Version}이 나왔습니다."
            : found ? "지금 쓰는 판이 최신입니다." : "확인하지 못했습니다. 인터넷 연결을 확인한 뒤 다시 눌러 주세요.";
    }

    public event Action? Changed;

    // ---------------- 시도 (순번·취소) ----------------

    /// <summary>새 시도를 연다: 순번을 올리고 문을 이 순번에만 연다.</summary>
    private (int Seq, CancellationTokenSource Cts) BeginAttempt(string newPhase)
    {
        int mySeq = Interlocked.Increment(ref seq);
        Volatile.Write(ref allowedSeq, mySeq);
        var cts = new CancellationTokenSource();
        Volatile.Write(ref work, cts);
        phase = newPhase;
        queueDiag();
        return (mySeq, cts);
    }

    /// <summary>시도를 닫는다 (이 시도가 아직 지금 시도일 때만 상태를 되돌린다). 취소 원본은 늘 버린다.</summary>
    private void EndAttempt(int mySeq, CancellationTokenSource cts)
    {
        if (Volatile.Read(ref seq) == mySeq)
        {
            phase = "idle";
            Interlocked.CompareExchange(ref work, null, cts);
        }
        cts.Dispose();
        queueDiag();
    }

    private bool Current(int mySeq) => Volatile.Read(ref seq) == mySeq;

    private void CancelToken()
    {
        try { Volatile.Read(ref work)?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>지금 시도를 취소한다: 순번을 올려 늦게 온 결과·다음 요청을 막는다.</summary>
    private void CancelWork(string why)
    {
        Interlocked.Increment(ref seq);
        CancelToken();
        if (phase != "idle") log.Write("updateCancel", new { why, phase });
        phase = "idle";
        queueDiag();
    }

    // ---------------- 확인 ----------------

    private void Schedule(TimeSpan after)
    {
        timer.Stop();
        if (feed is null || closing() || disposed) return;
        timer.Interval = after;
        timer.Start();
    }

    private void OnHostChanged()
    {
        if (disposed) return;
        bool measuring = !Idle;
        // 받는 중에 측정이 시작되면 받기를 멈춘다 (설계 U4 1.3, 취소 신호는 게시에서 이미 보냈다)
        if (measuring && phase == "downloading")
        {
            CancelWork("measuring");
            toasts.Show(ToastKind.Info, "업데이트 받기를 멈췄습니다", "측정 중에는 받지 않습니다. 측정이 끝난 뒤 다시 [업데이트]를 눌러 주세요.");
        }
        // 측정이 끝나면 미뤘던 확인을 30초 뒤에
        if (wasMeasuring && !measuring) Schedule(UpdateSource.StartDelay);
        wasMeasuring = measuring;
    }

    private async void AutoCheck()
    {
        if (closing() || feed is null || disposed) return;
        var p = Prefs;
        if (!UpdatePolicy.Due(DateTimeOffset.Now, Time(p.LastCheckAt), Time(p.RetryAfter)))
        {
            var last = Time(p.LastCheckAt) ?? DateTimeOffset.Now;
            var wait = last + UpdateSource.Interval - DateTimeOffset.Now;
            if (Time(p.RetryAfter) is { } r && r > DateTimeOffset.Now && r - DateTimeOffset.Now > wait) wait = r - DateTimeOffset.Now;
            Schedule(wait < UpdateSource.StartDelay ? UpdateSource.StartDelay : wait);
            return;
        }
        if (!Consented || !Idle || phase != "idle") { if (Consented) Schedule(UpdateSource.Interval); return; }   // 측정 중이면 끝날 때 다시 예약된다
        await CheckAsync(manual: false);
        Schedule(UpdateSource.Interval);
    }

    /// <summary>한 번 확인한다. 보내기 직전에 문이 동의·측정을 다시 본다. 응답을 받았으면 true.</summary>
    private async Task<bool> CheckAsync(bool manual)
    {
        if (feed is null || !Consented || !Idle || phase != "idle") return false;
        var (mySeq, cts) = BeginAttempt("checking");
        CheckResult result;
        try { result = await feed.CheckAsync(cts.Token); }
        catch (OperationCanceledException) { result = new CheckResult(CheckOutcome.Failed, null, "cancelled", null, null); }
        finally { EndAttempt(mySeq, cts); }
        if (!Current(mySeq) || !Consented || disposed) { log.Write("updateCheck", new { outcome = "dropped", manual }); return false; }   // 끈 뒤 늦게 온 결과
        lastOutcome = result.Problem ?? result.Outcome.ToString().ToLowerInvariant();
        log.Write("updateCheck", new { outcome = result.Outcome.ToString(), problem = result.Problem, status = result.Status, manual });
        string now = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture);
        switch (result.Outcome)
        {
            case CheckOutcome.Found when result.Release is { } r:
                var found = new UpdateFound(r.Version.ToString(), r.Tag, r.Owner, r.Repo, r.Ready, r.InstallerBytes);
                settings.Update(f => f with { Update = f.UpdateOrDefault with { LastCheckAt = now, RetryAfter = null, Found = r.Version > current ? found : null } });
                if (UpdatePolicy.Notify(r.Version, current, Prefs.Skipped)) Notify(found);
                break;
            case CheckOutcome.None:
                settings.Update(f => f with { Update = f.UpdateOrDefault with { LastCheckAt = now, RetryAfter = null, Found = null } });
                break;
            case CheckOutcome.Limited:
                settings.Update(f => f with { Update = f.UpdateOrDefault with { RetryAfter = result.RetryAfter?.ToString("o", CultureInfo.InvariantCulture) } });
                break;
        }
        Changed?.Invoke();
        queueDiag();
        return result.Outcome is CheckOutcome.Found or CheckOutcome.None;
    }

    // ---------------- 알림 ----------------

    private void ShowSavedNotice()
    {
        if (!Enabled || !Consented || Prefs.Found is not { } f || ReleaseVersion.Parse(f.Version) is not { } v) return;
        if (UpdatePolicy.Notify(v, current, Prefs.Skipped)) Notify(f);
    }

    private void Notify(UpdateFound f)
    {
        if (!notifiedThisRun.Add(f.Version)) return;
        var actions = new List<ToastAction>();
        if (f.Ready && installed) actions.Add(new ToastAction("update.notice.install", "업데이트", () => _ = UpdateAsync(null)));
        actions.Add(new ToastAction("update.notice.page", "바뀐 것 보기", () => _ = OpenPageAsync()));
        actions.Add(new ToastAction("update.notice.skip", "이 판 건너뛰기", () => Skip(f.Version)));
        string body = !installed ? PortableNote : f.Ready ? "지금 업데이트하거나 나중에 설정에서 받을 수 있습니다." : "설치 파일이 아직 올라오지 않았습니다. 바뀐 것은 먼저 볼 수 있습니다.";
        toasts.Show(ToastKind.Info, $"ClutchLink {f.Version}이 나왔습니다", body, actions: actions);
        log.Write("updateNotice", new { version = f.Version, ready = f.Ready });
        queueDiag();
    }

    public void Skip(string version)
    {
        settings.Update(f => f with { Update = f.UpdateOrDefault with { Skipped = version } });
        log.Write("updateSkip", new { version });
        Changed?.Invoke();
        queueDiag();
    }

    /// <summary>
    /// [바뀐 것 보기] (설계 U4 1.1): 동의가 켜져 있을 때만, 고정 ID 주소를 다시 물어 이름·태그가 같은지 보고 그 판의 페이지를 연다.
    /// </summary>
    public async Task OpenPageAsync()
    {
        var r = await ConfirmAsync();
        if (r is null || disposed) return;
        if (feed!.Local) { log.Write("updatePage", new { dryRun = true, url = r.PageUri.AbsoluteUri }); return; }
        try { using var _ = Process.Start(new ProcessStartInfo(r.PageUri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { toasts.Show(ToastKind.Warning, "페이지를 열지 못했습니다", "브라우저를 열 수 없습니다."); }
    }

    /// <summary>저장한 새 판이 지금도 같은 저장소의 같은 판인가 (요청 하나). 아니면 알림을 띄우고 null.</summary>
    private async Task<LatestRelease?> ConfirmAsync()
    {
        if (feed is null || disposed) return null;
        if (!Consented) { toasts.Show(ToastKind.Info, "새 판 알림이 꺼져 있습니다", "설정 → 업데이트에서 켜면 확인할 수 있습니다."); return null; }
        if (!Idle) { toasts.Show(ToastKind.Info, "측정 중에는 업데이트하지 않습니다", "측정을 멈춘 뒤 다시 눌러 주세요."); return null; }
        if (phase != "idle") return null;
        if (Prefs.Found is not { } saved) return null;
        var (mySeq, cts) = BeginAttempt("checking");
        CheckResult result;
        try { result = await feed.CheckAsync(cts.Token); }
        catch (OperationCanceledException) { result = new CheckResult(CheckOutcome.Failed, null, "cancelled", null, null); }
        finally { EndAttempt(mySeq, cts); }
        if (!Current(mySeq) || !Consented || disposed) return null;
        if (result.Release is not { } r || r.Tag != saved.Tag || r.Owner != saved.Owner || r.Repo != saved.Repo)
        {
            log.Write("updateConfirm", new { ok = false, outcome = result.Outcome.ToString(), problem = result.Problem });
            toasts.Show(ToastKind.Warning, "업데이트 정보를 다시 확인하지 못했습니다", "잠시 뒤 설정 → 업데이트에서 [지금 확인]을 눌러 주세요.");
            return null;
        }
        return r;
    }

    // ---------------- 받아서 설치 ----------------

    /// <summary>[업데이트] (설계 U4 4절).</summary>
    public async Task UpdateAsync(Control? opener)
    {
        if (!installed) { toasts.Show(ToastKind.Info, "포터블 판은 안내만 합니다", PortableNote); return; }   // 사용자 결정 "포터블은 안내만"
        var r = await ConfirmAsync();
        if (r is null || closing() || disposed) return;
        if (!r.Ready) { toasts.Show(ToastKind.Info, "아직 받을 수 없습니다", "설치 파일이 아직 올라오지 않았습니다."); return; }
        string size = r.InstallerBytes is long b ? Math.Max(1, (int)Math.Round(b / 1048576.0)).ToString(CultureInfo.InvariantCulture) : "?";
        if (!await AskAsync(opener, "업데이트를 받을까요?",
            $"설치 프로그램을 받아 엽니다 (약 {size} MB). 기록과 설정은 그대로 이어집니다.", "받기", "취소")) return;
        if (!Consented || !Idle || phase != "idle" || disposed) return;

        var (mySeq, cts) = BeginAttempt("downloading");
        var ct = cts.Token;
        UpdateFolder? folder = null;
        string? sha = null;
        var progressText = Fonts.Wrapped("받는 중… 0%", Typography.Body, ui.Brushes.Ink);
        string? failKind = null;
        try
        {
            folder = UpdateFolder.Create(userData);
            OpenProgress(opener, progressText, mySeq);
            var sums = await feed!.SumsAsync(r, ct);   // 보내기 전에 문이 동의·측정·순번을 본다
            ct.ThrowIfCancellationRequested();
            sha = UpdateSums.Find(sums, r.InstallerName) ?? throw new UpdateDownloadException("sums");
            var installer = folder.PathOf(r.InstallerName);
            await using (var file = folder.CreateNew(r.InstallerName))
            {
                long total = r.InstallerBytes ?? 0;
                var progress = new Progress<long>(n => { if (total > 0 && Current(mySeq)) progressText.Text = $"받는 중… {Math.Min(100, n * 100 / total)}%"; });
                await feed.InstallerAsync(r, file, progress, ct);
            }
            ct.ThrowIfCancellationRequested();
            string got;
            await using (var check = new FileStream(installer, FileMode.Open, FileAccess.Read, FileShare.Read))
                got = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(check, ct));
            if (got != sha) throw new UpdateDownloadException("hash");
            ZoneMark.Write(installer, r.InstallerUri);   // 쓰지 못하면 IOException → 앱 안 실행을 멈춘다
        }
        catch (Exception ex) when (ex is UpdateDownloadException or IOException or UnauthorizedAccessException or OperationCanceledException or NotSupportedException)
        {
            failKind = ex switch { UpdateDownloadException { Kind: "state" } => "cancelled", UpdateDownloadException d => d.Kind, OperationCanceledException => "cancelled", _ => "file" };
        }
        CloseProgress(mySeq);
        EndAttempt(mySeq, cts);
        if (failKind is not null || !Current(mySeq) || disposed)
        {
            folder?.Delete();
            log.Write("updateDownload", new { outcome = "failed", kind = failKind ?? "cancelled" });
            if (failKind is not null and not "cancelled" && !disposed)
                Failed(failKind is "hash" or "sums" ? "받은 파일이 올라온 파일과 다릅니다." : failKind == "file" ? "받은 파일을 준비하지 못했습니다." : "설치 파일을 받지 못했습니다.");
            return;
        }
        log.Write("updateDownload", new { outcome = "ok" });

        if (!await AskAsync(opener, "설치를 시작할까요?",
            "설치 프로그램이 열리면 ClutchLink는 닫힙니다. 'Windows의 PC 보호'가 뜨면 게시자를 확인할 수 없다는 뜻입니다. 이 앱의 [업데이트]로 받은 파일이 맞으면 [추가 정보] → [실행]으로 진행할 수 있습니다. 설치가 취소되면 바탕 화면이나 시작 메뉴의 ClutchLink로 다시 열 수 있습니다.",
            "설치 시작", "취소") || disposed)
        {
            folder!.Delete();
            return;
        }
        phase = "launching";
        queueDiag();
        bool blocked = false;
        LaunchOutcome outcome = LaunchOutcome.Failed;
        try
        {
            outcome = InstallerLauncher.Launch(folder!.PathOf(r.InstallerName), sha!,
                finalCheck: () => Consented && !closing() && !disposed && (blocked = host.TryBlockStartsWhileIdle(LaunchReason)),
                dryRun: feed!.Local, dryRunRecord: p => log.Write("updateLaunch", new { dryRun = true, file = Path.GetFileName(p) }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { outcome = LaunchOutcome.Failed; }
        finally
        {
            // 시작해서 종료로 넘기는 경우만 막은 채로 둔다. 그 밖(실패·취소·예외)은 반드시 푼다 (G4 1라운드 중요 1)
            if (blocked && outcome != LaunchOutcome.Started) host.UnblockStarts();
            if (outcome != LaunchOutcome.Started) { phase = "idle"; folder!.Delete(); queueDiag(); }
        }
        log.Write("updateLaunch", new { outcome = outcome.ToString() });
        if (outcome == LaunchOutcome.Started)
        {
            folder!.Dispose();   // 핸들을 놓는다 (파일은 설치기가 쓰는 중)
            beginClose();        // 기존 정상 종료 (기록 저장·트레이 정리). 시작했다는 것이지 설치 성공은 아니다
            return;
        }
        switch (outcome)
        {
            case LaunchOutcome.DryRun: toasts.Show(ToastKind.Info, "모의 실행", "시험 피드라 설치 프로그램을 열지 않았습니다."); break;
            case LaunchOutcome.Cancelled: toasts.Show(ToastKind.Info, "설치를 시작하지 않았습니다", "Windows 실행 확인이 취소됐습니다. 다시 하려면 [업데이트]를 누르세요."); break;
            case LaunchOutcome.StateChanged: toasts.Show(ToastKind.Info, "설치를 시작하지 않았습니다", "측정이 시작됐거나 새 판 알림이 꺼졌습니다."); break;
            case LaunchOutcome.HashMismatch: Failed("받은 파일이 바뀌었습니다."); break;
            default: Failed("설치 프로그램을 열지 못했습니다. 이 PC에서 막혔을 수 있습니다."); break;
        }
    }

    private void Failed(string why) =>
        toasts.Show(ToastKind.Warning, "업데이트하지 못했습니다", why, actions:
        [
            new ToastAction("update.fail.retry", "다시 받기", () => _ = UpdateAsync(null)),
            new ToastAction("update.fail.page", "릴리스 페이지 열기", () => _ = OpenPageAsync()),
        ]);

    /// <summary>확인 대화상자. 종료(<see cref="Dispose"/>)하면 취소로 끝나고 구독을 푼다.</summary>
    private Task<bool> AskAsync(Control? opener, string title, string message, string confirm, string cancel)
    {
        var done = new TaskCompletionSource<bool>();
        if (dialog.IsOpen || closing() || disposed) { done.SetResult(false); return done.Task; }
        void Closed(bool ok) { dialog.Closed -= Closed; pendingAskCancel = null; done.TrySetResult(ok); }
        dialog.Closed += Closed;
        pendingAskCancel = () => { dialog.Closed -= Closed; done.TrySetResult(false); };
        dialog.Open(opener, title, message, confirm, cancel);
        return done.Task;
    }

    /// <summary>진행 대화상자: 연 시도(순번)만 닫을 수 있다. 사용자가 [취소]로 닫으면 그 시도를 취소한다 (G4 1라운드 중요 1).</summary>
    private void OpenProgress(Control? opener, Microsoft.UI.Xaml.Controls.TextBlock text, int mySeq)
    {
        if (dialog.IsOpen) return;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(text, "update.progress");
        progressOwner = mySeq;
        void Closed(bool _)
        {
            dialog.Closed -= Closed;
            if (progressOwner != mySeq) return;   // 이 시도가 스스로 닫음 (CloseProgress)
            progressOwner = -1;
            if (Current(mySeq)) CancelWork("user");   // [취소]
        }
        dialog.Closed += Closed;
        dialog.OpenContent(opener, "업데이트 받는 중", text, "취소", Size.DialogWidth, 200);
    }

    private void CloseProgress(int mySeq)
    {
        if (progressOwner != mySeq) return;   // 다른 시도의 대화상자는 닫지 않는다
        progressOwner = -1;
        if (dialog.IsOpen) dialog.Close(false);
    }

    /// <summary>진단 값 (UI 시험). requests는 실제로 보낸 요청 수 (전송 계층 자리에서 센다).</summary>
    public object Diag() => new
    {
        enabled = Enabled, check = Prefs.Check, consented = Consented, found = Prefs.Found?.Version, ready = Prefs.Found?.Ready, skipped = Prefs.Skipped,
        phase, requests = feed?.Sent ?? 0, lastOutcome, local = feed?.Local, installed,
    };

    private static DateTimeOffset? Time(string? s) =>
        s is not null && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : null;

    /// <summary>종료: 예약을 멈추고, 진행 중인 요청을 취소하고, 열린 확인 대화상자를 취소로 끝낸다. 남은 시도 폴더는 다음 시작의 정리가 지운다.</summary>
    public void Dispose()
    {
        if (disposed) return;
        Volatile.Write(ref disposed, true);
        timer.Stop();
        CancelWork("closing");
        pendingAskCancel?.Invoke();
        pendingAskCancel = null;
        feed?.Dispose();
    }
}
