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
    Task<CheckResult> CheckAsync(CancellationToken ct);
    Task<string> SumsAsync(LatestRelease release, CancellationToken ct);
    Task InstallerAsync(LatestRelease release, Stream destination, IProgress<long>? progress, CancellationToken ct);
}

internal sealed class GitHubFeed(UpdateClient client) : IUpdateFeed
{
    public bool Local => false;
    public Task<CheckResult> CheckAsync(CancellationToken ct) => client.CheckAsync(ct);
    public Task<string> SumsAsync(LatestRelease release, CancellationToken ct) => client.SumsAsync(release, ct);
    public Task InstallerAsync(LatestRelease release, Stream destination, IProgress<long>? progress, CancellationToken ct) => client.InstallerAsync(release, destination, progress, ct);
    public void Dispose() => client.Dispose();
}

/// <summary>
/// 시험 피드 (설계 U4 5절, 시험 주입 조건에서만): 폴더의 <c>latest.json</c>을 GitHub 응답처럼 해석하고, 자산은 같은 폴더의 같은 이름 파일.
/// <c>latest.status</c>에 숫자가 있으면 그 HTTP 상태로 응답한다 (429면 한 시간 뒤 다시). 크기 상한은 실제와 같다.
/// </summary>
internal sealed class LocalFeed(string folder) : IUpdateFeed
{
    public bool Local => true;

    public Task<CheckResult> CheckAsync(CancellationToken ct)
    {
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
        var path = Path.Combine(folder, UpdateSource.SumsName);
        if (!File.Exists(path)) throw new UpdateDownloadException("status", 404);
        if (new FileInfo(path).Length > UpdateSource.SumsLimitBytes) throw new UpdateDownloadException("too-large");
        return Task.FromResult(File.ReadAllText(path));
    }

    public async Task InstallerAsync(LatestRelease release, Stream destination, IProgress<long>? progress, CancellationToken ct)
    {
        var path = Path.Combine(folder, release.InstallerName);
        if (!File.Exists(path)) throw new UpdateDownloadException("status", 404);
        if (new FileInfo(path).Length > UpdateSource.InstallerLimitBytes) throw new UpdateDownloadException("too-large");
        await using var s = File.OpenRead(path);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await s.ReadAsync(buffer, ct)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), ct);
            total += read;
            progress?.Report(total);
            // 시험이 받는 중 취소·측정 시작을 끼워 넣을 수 있게 조금씩 (파일 이름에 slow가 있으면)
            if (folder.Contains("slow", StringComparison.Ordinal)) await Task.Delay(200, ct);
        }
    }

    public void Dispose() { }
}

/// <summary>
/// 업데이트 알림과 설치 (M13 설계 U4). UI 스레드에서만 부른다.
/// - 접속은 동의가 켜졌고 측정 중이 아닐 때만, 요청 직전마다 확인한다 (1.3). 끄면 진행 중인 요청·받기를 취소한다.
/// - 새 판은 앱 안 알림(단추 셋). 창을 숨긴 동안에는 알림이 쌓였다가 다시 열 때 보인다 (ToastHost.Hold).
/// - [업데이트]: 고정 ID로 다시 확인 → 안내 → 새 시도 폴더에 받기 → 해시 → 출처 표시 → 설치 확인 → 잠금 쥔 채 재해시 → 셸 직전 상태 확인 → 설치기 → 앱 정상 종료.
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
    private CancellationTokenSource? work;
    private int seq;
    private int requests;
    private string phase = "idle";   // idle·checking·downloading·launching
    private string? lastOutcome;
    private bool wasMeasuring;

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
    private bool Consented => Prefs.Check == true;
    private bool Idle => host.Snapshot.State is HostState.Idle or HostState.NoProfile;

    /// <summary>동의 질문을 띄워야 하는가 (설계 U4 2절): 이번 실행에서 접속할 수 있고 아직 답하지 않았다</summary>
    public bool NeedsConsent => Enabled && Prefs.Check is null;

    /// <summary>앱이 뜬 뒤 한 번: 오래된 시도 폴더 정리, 첫 자동 확인 예약, 저장해 둔 새 판 알림 (접속 없이).</summary>
    public void Start()
    {
        try { UpdateFolder.CleanupOld(userData, UpdateSource.Interval, DateTime.UtcNow); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        wasMeasuring = !Idle;
        host.Changed += () => dispatcher.TryEnqueue(OnHostChanged);
        Schedule(UpdateSource.StartDelay);
        ShowSavedNotice();
    }

    /// <summary>동의를 바꾼다 (첫 실행 질문·설정 카드). 끄면 진행 중인 요청·받기를 바로 취소한다.</summary>
    public void SetConsent(bool on)
    {
        settings.Update(f => f with { Update = f.UpdateOrDefault with { Check = on, AskedAt = f.UpdateOrDefault.AskedAt ?? DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture) } });
        log.Write("updateConsent", new { on });
        if (!on) CancelWork("consent-off");
        else Schedule(UpdateSource.StartDelay);
        Changed?.Invoke();
        queueDiag();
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

    // ---------------- 확인 ----------------

    private void Schedule(TimeSpan after)
    {
        timer.Stop();
        if (feed is null || closing()) return;
        timer.Interval = after;
        timer.Start();
    }

    private void OnHostChanged()
    {
        bool measuring = !Idle;
        // 받는 중에 측정이 시작되면 받기를 멈춘다 (설계 U4 1.3)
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
        if (closing() || feed is null) return;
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

    /// <summary>한 번 확인한다. 요청 직전에 동의·측정을 다시 본다. 응답을 받았으면 true.</summary>
    private async Task<bool> CheckAsync(bool manual)
    {
        if (feed is null || !Consented || !Idle || phase != "idle") return false;
        int mySeq = ++seq;
        phase = "checking";
        work = new CancellationTokenSource();
        var ct = work.Token;
        queueDiag();
        CheckResult result;
        try
        {
            requests++;
            result = await feed.CheckAsync(ct);
        }
        catch (OperationCanceledException) { result = new CheckResult(CheckOutcome.Failed, null, "cancelled", null, null); }
        finally { if (mySeq == seq) { phase = "idle"; work?.Dispose(); work = null; } }
        if (mySeq != seq || !Consented) { log.Write("updateCheck", new { outcome = "dropped", manual }); return false; }   // 끈 뒤 늦게 온 결과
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
        if (r is null) return;
        if (feed!.Local) { log.Write("updatePage", new { dryRun = true, url = r.PageUri.AbsoluteUri }); return; }
        try { using var _ = Process.Start(new ProcessStartInfo(r.PageUri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { toasts.Show(ToastKind.Warning, "페이지를 열지 못했습니다", "브라우저를 열 수 없습니다."); }
    }

    /// <summary>저장한 새 판이 지금도 같은 저장소의 같은 판인가 (요청 하나). 아니면 알림을 띄우고 null.</summary>
    private async Task<LatestRelease?> ConfirmAsync()
    {
        if (feed is null) return null;
        if (!Consented) { toasts.Show(ToastKind.Info, "새 판 알림이 꺼져 있습니다", "설정 → 업데이트에서 켜면 확인할 수 있습니다."); return null; }
        if (!Idle) { toasts.Show(ToastKind.Info, "측정 중에는 업데이트하지 않습니다", "측정을 멈춘 뒤 다시 눌러 주세요."); return null; }
        if (phase != "idle") return null;
        if (Prefs.Found is not { } saved) return null;
        int mySeq = ++seq;
        phase = "checking";
        work = new CancellationTokenSource();
        CheckResult result;
        try
        {
            requests++;
            result = await feed.CheckAsync(work.Token);
        }
        catch (OperationCanceledException) { result = new CheckResult(CheckOutcome.Failed, null, "cancelled", null, null); }
        finally { if (mySeq == seq) { phase = "idle"; work?.Dispose(); work = null; } }
        if (mySeq != seq || !Consented) return null;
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
        if (r is null || closing()) return;
        if (!r.Ready) { toasts.Show(ToastKind.Info, "아직 받을 수 없습니다", "설치 파일이 아직 올라오지 않았습니다."); return; }
        string size = r.InstallerBytes is long b ? Math.Max(1, (int)Math.Round(b / 1048576.0)).ToString(CultureInfo.InvariantCulture) : "?";
        if (!await AskAsync(opener, "업데이트를 받을까요?",
            $"설치 프로그램을 받아 엽니다 (약 {size} MB). 기록과 설정은 그대로 이어집니다.", "받기", "취소")) return;
        if (!Consented || !Idle || phase != "idle") return;

        int mySeq = ++seq;
        phase = "downloading";
        work = new CancellationTokenSource();
        var ct = work.Token;
        queueDiag();
        UpdateFolder? folder = null;
        string? sha = null;
        var progressText = Fonts.Wrapped("받는 중… 0%", Typography.Body, ui.Brushes.Ink);
        try
        {
            folder = UpdateFolder.Create(userData);
            OpenProgress(opener, progressText);
            var sums = await feed!.SumsAsync(r, ct);
            requests++;
            sha = UpdateSums.Find(sums, r.InstallerName) ?? throw new UpdateDownloadException("sums");
            var installer = folder.PathOf(r.InstallerName);
            await using (var file = folder.CreateNew(r.InstallerName))
            {
                long total = r.InstallerBytes ?? 0;
                var progress = new Progress<long>(n => { if (total > 0) progressText.Text = $"받는 중… {Math.Min(100, n * 100 / total)}%"; });
                requests++;
                await feed.InstallerAsync(r, file, progress, ct);
            }
            string got;
            await using (var check = new FileStream(installer, FileMode.Open, FileAccess.Read, FileShare.Read))
                got = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(check, ct));
            if (got != sha) throw new UpdateDownloadException("hash");
            ZoneMark.Write(installer, r.InstallerUri);   // 쓰지 못하면 IOException → 앱 안 실행을 멈춘다
        }
        catch (Exception ex) when (ex is UpdateDownloadException or IOException or UnauthorizedAccessException or OperationCanceledException or NotSupportedException)
        {
            CloseProgress();
            bool mine = mySeq == seq;
            if (mine) { phase = "idle"; work?.Dispose(); work = null; }
            folder?.Delete();
            string kind = ex switch { UpdateDownloadException d => d.Kind, OperationCanceledException => "cancelled", _ => "file" };
            log.Write("updateDownload", new { outcome = "failed", kind });
            if (kind != "cancelled") Failed(kind == "hash" || kind == "sums" ? "받은 파일이 올라온 파일과 다릅니다." : kind == "file" ? "받은 파일을 준비하지 못했습니다." : "설치 파일을 받지 못했습니다.");
            queueDiag();
            return;
        }
        CloseProgress();
        if (mySeq != seq) { folder.Delete(); return; }
        phase = "idle";
        work?.Dispose();
        work = null;
        log.Write("updateDownload", new { outcome = "ok" });
        queueDiag();

        if (!await AskAsync(opener, "설치를 시작할까요?",
            "설치 프로그램이 열리면 ClutchLink는 닫힙니다. 'Windows의 PC 보호'가 뜨면 게시자를 확인할 수 없다는 뜻입니다. 이 앱의 [업데이트]로 받은 파일이 맞으면 [추가 정보] → [실행]으로 진행할 수 있습니다. 설치가 취소되면 바탕 화면이나 시작 메뉴의 ClutchLink로 다시 열 수 있습니다.",
            "설치 시작", "취소"))
        {
            folder.Delete();
            return;
        }
        phase = "launching";
        queueDiag();
        bool blocked = false;
        LaunchOutcome outcome;
        try
        {
            outcome = InstallerLauncher.Launch(folder.PathOf(r.InstallerName), sha!,
                finalCheck: () => Consented && !closing() && (blocked = host.TryBlockStartsWhileIdle(LaunchReason)),
                dryRun: feed!.Local, dryRunRecord: p => log.Write("updateLaunch", new { dryRun = true, file = Path.GetFileName(p) }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { outcome = LaunchOutcome.Failed; }
        log.Write("updateLaunch", new { outcome = outcome.ToString() });
        if (outcome == LaunchOutcome.Started)
        {
            folder.Dispose();   // 핸들을 놓는다 (파일은 설치기가 쓰는 중)
            beginClose();       // 기존 정상 종료 (기록 저장·트레이 정리). 시작했다는 것이지 설치 성공은 아니다
            return;
        }
        if (blocked) host.UnblockStarts();
        phase = "idle";
        folder.Delete();
        queueDiag();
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

    private Task<bool> AskAsync(Control? opener, string title, string message, string confirm, string cancel)
    {
        var done = new TaskCompletionSource<bool>();
        if (dialog.IsOpen || closing()) { done.SetResult(false); return done.Task; }
        void Closed(bool ok) { dialog.Closed -= Closed; done.TrySetResult(ok); }
        dialog.Closed += Closed;
        dialog.Open(opener, title, message, confirm, cancel);
        return done.Task;
    }

    private bool progressOpen;

    private void OpenProgress(Control? opener, Microsoft.UI.Xaml.Controls.TextBlock text)
    {
        if (dialog.IsOpen) return;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(text, "update.progress");
        progressOpen = true;
        void Closed(bool _) { dialog.Closed -= Closed; if (progressOpen) { progressOpen = false; CancelWork("user"); } }   // [취소]
        dialog.Closed += Closed;
        dialog.OpenContent(opener, "업데이트 받는 중", text, "취소", Size.DialogWidth, 200);
    }

    private void CloseProgress()
    {
        if (!progressOpen) return;
        progressOpen = false;
        dialog.Close(false);
    }

    private void CancelWork(string why)
    {
        if (work is null) return;
        seq++;   // 늦게 온 결과는 버린다
        try { work.Cancel(); } catch (ObjectDisposedException) { }
        log.Write("updateCancel", new { why, phase });
        phase = "idle";
        queueDiag();
    }

    /// <summary>진단 값 (UI 시험)</summary>
    public object Diag() => new
    {
        enabled = Enabled, check = Prefs.Check, found = Prefs.Found?.Version, ready = Prefs.Found?.Ready, skipped = Prefs.Skipped,
        phase, requests, lastOutcome, local = feed?.Local, installed,
    };

    private static DateTimeOffset? Time(string? s) =>
        s is not null && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : null;

    public void Dispose()
    {
        timer.Stop();
        CancelWork("closing");
        feed?.Dispose();
    }
}
