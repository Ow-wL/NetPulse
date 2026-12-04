using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using NetPulse.App.Design;
using NetPulse.App.Screens;
using NetPulse.Core.Live;
using NetPulse.Design.Tokens;

namespace NetPulse.App;

/// <summary>
/// 진단 값과 자체 시험 (M5 설계 7.4). diag.state의 이름(JSON)으로 화면·측정 상태를 내보낸다 (UI 시험이 읽는다).
/// --selftest layout: 지금 화면의 잘림·겹침·글자 잘림. --bench: 측정 화면 프레임·분석 시간 (설계 5절).
/// </summary>
public sealed partial class AppShell
{
    private void QueueDiag()
    {
        if (diagQueued || closeAllowed) return;
        diagQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            diagQueued = false;
            if (closeAllowed) return;
            try { RenderProfile.Time("shell.diag", WriteDiag); }
            catch (Exception ex) { log.Write("diagFailed", new { type = ex.GetType().Name, message = ex.Message, at = ex.StackTrace?.Split(Environment.NewLine).Take(4) }); }
        });
    }

    private void WriteDiag()
    {
        var mode = ui.Effects.Mode;
        var s = host.Snapshot;
        var focused = root.XamlRoot is { } xr ? FocusManager.GetFocusedElement(xr) as DependencyObject : null;
        var state = new
        {
            screen = screens.CurrentId,
            host = s.State.ToString(),
            world = host.World.Kind,
            held = host.World is DemoAppWorld dw && dw.World.TimeBase.Held,
            session = s.SessionId,
            rounds = s.Rounds.Count,
            elapsedMs = s.ElapsedMs,
            gaps = s.Gaps.Count,
            marks = s.Marks.Select(m => new { m.Mark, m.AtMs, m.Memo, state = m.State.ToString() }),
            map = new { candidate = s.Map.Candidate.ToString(), note = s.Map.CandidateNote, text = s.Map.AccessibleText },
            analysis = s.AnalysisAt is { } a ? new { a.Seq, a.ElapsedMs, a.Rounds, a.Events, a.DurationMs, grade = s.Analysis?.Grade.Grade.ToString() } : null,
            finished = s.Finished is { } f ? new { f.Result.Id, end = f.Result.EndReason.ToString(), grade = f.Analysis?.Grade.Grade.ToString(), outages = f.Analysis?.Episodes.Count, f.Result.Unsaved } : null,
            startError = s.StartError,
            holds = TestHolds.Active ? TestHolds.Diag() : null,   // 시험 전용 멈춤 (M10 D3)
            profile = s.Profile?.Name,
            loadStatus = host.LoadStatus.ToString(),
            recent = new { listed = recent.Listed, items = recent.Items.Select(i => new { i.Entry.Id, i.Analyzing, grade = i.Grade?.ToString(), i.Outages, i.Error, life = i.Entry.Lifecycle.ToString() }) },
            help = helpLast,   // M13 설계 F
            guide = screenContext is { } sc ? NetPulse.App.Screens.FirstGuide.Diag(sc) : null,   // M13 설계 E
            update = updates?.Diag(),   // M13 설계 U4
            screenDiag = screens.Current?.Diag(),
            settle = SettleDiag(),
            outage =observation.Current != NetPulse.Core.Presentation.ObservationKind.None,
            observation = observation.Current.ToString(),
            theme = mode.Theme.ToString().ToLowerInvariant(),
            material = mode.Material.ToString().ToLowerInvariant(),
            glassAcrylic = ui.Glass.IsAcrylic,
            lightsVisible = mode.LightsVisible,
            lightsMoving = mode.LightsMoving,
            problem = ui.Lights.Problem,
            aurora = ui.Lights.AuroraOn,
            reduceMotion = ui.Motion.Reduced,
            frozen = ui.Motion.Frozen,
            simulated = options.AnySimulation,
            active = ui.Motion.ActiveByKind.ToDictionary(k => k.Key.ToString().ToLowerInvariant(), k => k.Value),
            created = ui.Motion.CreatedByKind.ToDictionary(k => k.Key.ToString().ToLowerInvariant(), k => k.Value),
            dialogOpen = dialog.IsOpen,
            toasts = toasts.Count,
            focused = focused is null ? null : AutomationProperties.GetAutomationId(focused),
            uiScale = options.UiScale,
            reasons = mode.Reasons,
            transitions = ui.Theme.Transitions,
            inTransition = ui.Theme.InTransition,
            fallbacks = ui.Theme.Fallbacks,
            snapshotLayers = ui.Theme.SnapshotLayersInTree,
            lowPerformance = ui.Pacer.Low,
            resident = ResidentDiag(),
        };
        diag.Text = JsonSerializer.Serialize(state);
    }

    private DrawSettle? drawSettle;

    /// <summary>
    /// "그리기 끝남" (M12 설계 G1-B [2-4]): 예약된 그리기 = 셸 렌더 큐(<see cref="QueueRender"/>) + 화면 호스트(공통 요소 이동 대기·지금 화면의 프레임 작업),
    /// 장면 세대 = 화면 호스트(이동·다시 그리기) + 화면 안의 다시 그리기, 배치 = 지금 화면의 등장 카드, 타임라인 = 지금 화면의 타임라인.
    /// </summary>
    private object SettleDiag()
    {
        drawSettle ??= new DrawSettle(root, QueueDiag);
        var current = screens.Current;
        // 결(배경 무늬) 그리기도 예약된 그리기·장면 세대에 넣는다 (G4 M12 1라운드 5)
        return drawSettle.Diag(ui, (renderQueued ? 1 : 0) + screens.PendingDraws + (ui.Lights.GrainPending ? 1 : 0), screens.Generation + ui.Lights.GrainGeneration, current?.SceneGeneration ?? 0,
            () => screens.LaidOut, () => screens.Current?.SettleTimeline is not { } t || t.FrameMatches);
    }

    private void RunSelfTest()
    {
        try
        {
            switch (options.SelfTest)
            {
                case "layout": log.Write("selftest", new { kind = "layout", screen = screens.CurrentId, report = LayoutProbe.Report(root, diag, [toasts]) }); break;
                default: log.Write("selftest", new { kind = options.SelfTest, error = "unknown" }); break;
            }
        }
        catch (Exception ex) { log.Write("selftest", new { kind = options.SelfTest, error = ex.GetType().Name, message = ex.Message }); }
    }

    /// <summary>
    /// 측정 화면 bench (M5 설계 5절): 채우기(재지 않음) → 1배속 전환 뒤 준비 → idle-live → zoom-full → pan → nav.
    /// 잠정 분석 시간은 준비를 뺀 구간에서 5초마다의 분석 기록을 모은다.
    /// </summary>
    private async void RunBench()
    {
        // 실행 중 최고 전용 메모리 (강제 수집 뒤 값만으로는 최고치를 모른다, G4 1라운드 b 마무리 말)
        long peakMb = 0;
        // 시간축 (M8 이월 5, 관찰 도구·판정 기준은 그대로): 0.5초마다 구간·그 사이 최대 프레임 간격·GC 횟수와 멈춤 누계·스레드 풀 상태·전용 메모리.
        // 튐이 있으면 같은 시각의 GC·스레드 풀과 맞춰 본다.
        var timeline = new List<object>();
        var benchClock = System.Diagnostics.Stopwatch.StartNew();
        string? current = null;
        int lastAt = 0;
        var sampler = DispatcherQueue.CreateTimer();
        sampler.Interval = BenchTokens.MemorySample;
        sampler.Tick += (_, _) =>
        {
            long mb = PrivateMb();
            peakMb = Math.Max(peakMb, mb);
            int at = ui.Pacer.SegmentSamples;
            if (at < lastAt) lastAt = 0;   // 새 구간
            timeline.Add(new
            {
                t = benchClock.ElapsedMilliseconds, segment = current, frames = at - lastAt, frameMaxMs = Math.Round(ui.Pacer.SegmentMaxFrom(lastAt), 1),
                gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2), gcPauseMs = Math.Round(GC.GetTotalPauseDuration().TotalMilliseconds, 1),
                poolThreads = ThreadPool.ThreadCount, poolQueued = ThreadPool.PendingWorkItemCount, privateMb = mb,
            });
            lastAt = at;
        };
        sampler.Start();
        try
        {
            if (screens.CurrentId != "measure") Navigate("measure", null);
            // 채우기: 시간축이 1배속이 될 때까지 (데모 규칙의 배속 전환 회차)
            while (host.World is DemoAppWorld demo && demo.World.TimeBase.Speed > NetPulse.Core.Demo.DemoTimeBase.VirtualAbove)
                await Task.Delay(MotionTokens.Slow);
            await Task.Delay(BenchTokens.Warmup);
            var analyses = new Dictionary<long, double>();
            void Sample() { if (host.Snapshot.AnalysisAt is { } a) analyses[a.Seq] = a.DurationMs; }
            host.Changed += Sample;
            var segments = new List<object>();
            var profile = new List<object>();
            async Task Segment(string name, Func<Task> body)
            {
                RenderProfile.Take();
                RenderProfile.On = true;
                int[] gcBefore = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
                var pauseBefore = GC.GetTotalPauseDuration();
                ui.Pacer.BeginSegment();
                current = name;
                lastAt = 0;
                await body();
                current = null;
                segments.Add(ui.Pacer.EndSegment(name));
                RenderProfile.On = false;
                var gc = new
                {
                    gen0 = GC.CollectionCount(0) - gcBefore[0], gen1 = GC.CollectionCount(1) - gcBefore[1], gen2 = GC.CollectionCount(2) - gcBefore[2],
                    pauseMs = (GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds,
                    lastPausesMs = GC.GetGCMemoryInfo(GCKind.Any).PauseDurations.ToArray().Select(d => d.TotalMilliseconds),
                };
                profile.Add(new { segment = name, parts = RenderProfile.Take(), gc, longFrames = ui.Pacer.LastLongFrames });
            }
            var measure = screens.Get("measure") as MeasureScreen;
            await Segment("idle-live", () => Task.Delay(BenchTokens.IdleLive));
            await Segment("zoom-full", async () => { measure?.Command(Design.Controls.TimelineCommand.ShowAll); await Task.Delay(BenchTokens.ZoomFull); });
            await Segment("pan", async () =>
            {
                measure?.Command(Design.Controls.TimelineCommand.ZoomIn);
                for (int i = 0; i < BenchTokens.PanCount; i++) { measure?.Command(Design.Controls.TimelineCommand.PanLeft); await Task.Delay(BenchTokens.PanStep); }
                measure?.Command(Design.Controls.TimelineCommand.ToNow);
            });
            var navSteps = new List<object>();
            await Segment("nav", async () =>
            {
                for (int i = 0; i < BenchTokens.NavCount; i++)
                {
                    int at = ui.Pacer.SegmentSamples;
                    string to = i % 2 == 0 ? "home" : "measure";
                    Navigate(to, null);
                    await Task.Delay(BenchTokens.NavStep);
                    navSteps.Add(new { to, maxMs = ui.Pacer.SegmentMaxFrom(at) });
                }
            });
            // 진단 구간 (M6 설계 5절): 첫 진입 → 진단 한 번(진행 → 결과) → 홈 ↔ 진단 6번
            await Segment("diag-enter", async () => { Navigate("diagnose", null); await Task.Delay(BenchTokens.DiagEnter); });
            await Segment("diag-run", async () =>
            {
                (screens.Get("diagnose") as DiagnoseScreen)?.Start();
                var limit = DateTime.UtcNow + BenchTokens.DiagRunLimit;
                while (DateTime.UtcNow < limit && !(diagnosis.Snapshot is { Operation: Core.Live.DiagnosisOperation.None, Last: not null }))
                    await Task.Delay(MotionTokens.Fast);
                await Task.Delay(BenchTokens.DiagSettle);
            });
            await Segment("diag-reenter", async () =>
            {
                for (int i = 0; i < BenchTokens.DiagReenterCount; i++)
                {
                    int at = ui.Pacer.SegmentSamples;
                    string to = i % 2 == 0 ? "home" : "diagnose";
                    Navigate(to, null);
                    await Task.Delay(BenchTokens.NavStep);
                    navSteps.Add(new { to, maxMs = ui.Pacer.SegmentMaxFrom(at), segment = "diag-reenter" });
                }
            });
            host.Changed -= Sample;
            var durations = analyses.Values.OrderBy(v => v).ToArray();
            double P95(double[] v) => v.Length == 0 ? 0 : v[Math.Min(v.Length - 1, (int)Math.Ceiling(v.Length * 0.95) - 1)];
            GC.Collect();
            GC.WaitForPendingFinalizers();
            long privateMb = System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 / (1024 * 1024);
            log.Write("bench", new
            {
                kind = "measure", segments, profile, navSteps, rounds = host.Snapshot.Rounds.Count,
                analysis = new { samples = durations.Length, p95Ms = P95(durations), maxMs = durations.LastOrDefault() },
                baselineMs = ui.Pacer.Baseline, privateMb, peakPrivateMb = Math.Max(peakMb, privateMb), timeline,
            });
        }
        catch (Exception ex) { log.Write("bench", new { kind = "measure", error = ex.GetType().Name, message = ex.Message }); }
        sampler.Stop();
        BeginClose();
    }

    /// <summary>
    /// 기록 화면 bench (M7 설계 5절, 구현 중 결정 3·6): 시험이 미리 만든 기록 40개(12시간 2개 포함)로
    /// records-enter → records-open(12시간, 캐시 없음) → records-timeline → records-switch(다른 12시간 → 짧은 기록)
    /// → records-compare(12시간 둘) → records-nav-during-analysis → records-reenter → records-after-memo.
    /// 구간마다 프레임과 끝 시점 전용 메모리, 실행 전체의 최고 전용 메모리(0.5초 표본)를 남긴다. 분석 시간은 따로.
    /// </summary>
    private async void RunRecordsBench()
    {
        long peakMb = 0;
        var sampler = DispatcherQueue.CreateTimer();
        sampler.Interval = BenchTokens.MemorySample;
        sampler.Tick += (_, _) => peakMb = Math.Max(peakMb, PrivateMb());
        try
        {
            sampler.Start();
            await Task.Delay(BenchTokens.Warmup);
            var library = recent.Library;
            var segments = new List<object>();
            var memory = new List<object>();
            var timings = new List<object>();
            var profile = new List<object>();
            async Task Segment(string name, Func<Task> body)
            {
                // 구간마다 그리기 부분별 시간과 GC (M6 bench와 같은 방식, M7 UI 시험 1차: 예산 초과 원인 찾기)
                RenderProfile.Take();
                RenderProfile.On = true;
                int[] gcBefore = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
                var pauseBefore = GC.GetTotalPauseDuration();
                ui.Pacer.BeginSegment();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                await body();
                segments.Add(ui.Pacer.EndSegment(name));
                RenderProfile.On = false;
                profile.Add(new
                {
                    segment = name, parts = RenderProfile.Take(),
                    gc = new { gen0 = GC.CollectionCount(0) - gcBefore[0], gen1 = GC.CollectionCount(1) - gcBefore[1], gen2 = GC.CollectionCount(2) - gcBefore[2], pauseMs = (GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds },
                    longFrames = ui.Pacer.LastLongFrames,   // M13 노트북 성능: 긴 간격마다 겹친 부분·GC
                });
                timings.Add(new { segment = name, ms = watch.ElapsedMilliseconds });
                memory.Add(new { segment = name, privateMb = PrivateMb(), held = library.HeldCount });
            }
            // 준비를 기다리다 한도를 넘으면 bench 실패 (프레임만 좋고 화면이 준비되지 않은 구간을 통과시키지 않게, G4 M7 1라운드 b7)
            async Task Until(Func<bool> done, string what)
            {
                var limit = DateTime.UtcNow + BenchTokens.RecordsOpenLimit;
                while (!done())
                {
                    if (DateTime.UtcNow >= limit) throw new TimeoutException(what + " 준비가 한도 안에 끝나지 않았습니다");
                    await Task.Delay(MotionTokens.Fast);
                }
            }
            // 캐시 없는 열기·비교 (설계 5절): 구간 전에 화면이 쥔 기록을 놓고 보유분을 비운 뒤, 정말 비었는지 확인한다
            void NoCache(string what)
            {
                library.DropUnpinned();
                if (library.HeldCount != 0) throw new InvalidOperationException($"{what}: 보유분이 비지 않았습니다 ({library.HeldCount})");
            }
            RecordsScreen Screen() => (RecordsScreen)screens.Get("records");

            await Segment("records-enter", async () => { Navigate("records", null); await Task.Delay(BenchTokens.RecordsEnter); });
            await library.AnalyzedAsync(library.Items.Select(i => i.Key).ToArray());
            var longs = library.Items.Where(i => i.Entry.PlannedMs >= 12 * 3_600_000L).Select(i => i.Key).ToArray();
            var shorts = library.Items.Where(i => i.Entry.PlannedMs < 12 * 3_600_000L && i.Summary.Error is null).Select(i => i.Key).ToArray();
            if (longs.Length < 2 || shorts.Length < 2) throw new InvalidOperationException($"bench 준비가 모자랍니다 (12시간 {longs.Length}, 짧은 기록 {shorts.Length})");

            // 목록 분석이 끝난 뒤 보유분을 비워 "캐시 없는 열기"로 시작한다
            library.SetPinned([]);
            NoCache("records-open");
            await Segment("records-open", async () =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Screen().Show(longs[0]);
                await Until(() => Screen().DetailReady, "records-open 상세");
                timings.Add(new { segment = "records-open-analysis", ms = watch.ElapsedMilliseconds });
                await Task.Delay(BenchTokens.RecordsSettle);
            });
            await Segment("records-timeline", async () =>
            {
                Screen().Timeline(Design.Controls.TimelineCommand.ShowAll);
                await Task.Delay(BenchTokens.PanStep);
                Screen().Timeline(Design.Controls.TimelineCommand.ZoomIn);
                for (int i = 0; i < BenchTokens.PanCount; i++) { Screen().Timeline(Design.Controls.TimelineCommand.PanLeft); await Task.Delay(BenchTokens.PanStep); }
            });
            await Segment("records-switch", async () =>
            {
                Screen().Show(null);
                await Task.Delay(BenchTokens.NavStep);
                Screen().Show(longs[1]);
                await Until(() => Screen().DetailReady, "records-switch 둘째 상세");
                Screen().Show(shorts[0]);
                await Until(() => Screen().DetailReady, "records-switch 셋째 상세");
                await Task.Delay(BenchTokens.RecordsSettle);
            });
            // 앞 구간에서 연 12시간 기록 둘이 보유분에 남아 있었다: 목록으로 돌아가 놓고 비운 뒤 비교한다 (b7)
            Screen().Show(null);
            await Task.Delay(BenchTokens.NavStep);
            NoCache("records-compare");
            await Segment("records-compare", async () =>
            {
                _ = Screen().Compare(longs[0], longs[1]);
                await Until(() => Screen().CompareReady, "records-compare 비교");
                await Task.Delay(BenchTokens.RecordsSettle);
            });
            await Segment("records-nav-during-analysis", async () =>
            {
                Screen().Show(shorts[1]);
                for (int i = 0; i < BenchTokens.RecordsReenterCount; i++)
                {
                    Navigate(i % 2 == 0 ? "home" : "records", null);
                    await Task.Delay(BenchTokens.NavStep);
                }
            });
            await Segment("records-reenter", async () =>
            {
                for (int i = 0; i < BenchTokens.RecordsReenterCount; i++)
                {
                    Navigate(i % 2 == 0 ? "home" : "records", null);
                    await Task.Delay(BenchTokens.NavStep);
                }
            });
            await Segment("records-after-memo", async () =>
            {
                var item = library.Items.First(i => i.Key == shorts[0]);
                var opened = await library.OpenAsync(item.Key);
                var mark = opened is null ? null : Core.Records.SymptomMarks.FromEvents(opened.Record.Events, opened.Record.NoteLines).Marks.FirstOrDefault();
                if (opened is not null && mark is not null)
                {
                    await memos.SaveAsync(item.Key, item.Entry.Segments, opened.Record.Header!.Id, mark.Mark, mark.AtMs, "bench 메모");
                    await library.RefreshAsync(host.RunningId);
                    Screen().Show(item.Key);
                    await Until(() => Screen().DetailReady, "records-after-memo 상세");
                }
                await Task.Delay(BenchTokens.RecordsSettle);
            });
            sampler.Stop();
            log.Write("bench", new { kind = "records", segments, timings, memory, profile, peakPrivateMb = Math.Max(peakMb, PrivateMb()), records = library.Items.Count, baselineMs = ui.Pacer.Baseline });
        }
        catch (Exception ex)
        {
            sampler.Stop();
            log.Write("bench", new { kind = "records", error = ex.GetType().Name, message = ex.Message });
        }
        BeginClose();
    }

    /// <summary>
    /// 리포트 화면 bench (M8 설계 5절 report-preview): 12시간 기록(보통)과 최악 사례 기록(대상 8·끊김 약 2만)의 미리 보기.
    /// 구간: 들어가 만들고 그리기, 스크롤, 옵션 바꿔 다시 그리기, 최악 사례 열기. 프레임은 기록 화면 bench와 같은 기준.
    /// </summary>
    private async void RunReportBench()
    {
        long peakMb = 0, segmentPeakMb = 0;
        var sampler = DispatcherQueue.CreateTimer();
        sampler.Interval = BenchTokens.MemorySample;
        sampler.Tick += (_, _) => { long now = PrivateMb(); peakMb = Math.Max(peakMb, now); segmentPeakMb = Math.Max(segmentPeakMb, now); };
        try
        {
            sampler.Start();
            await Task.Delay(BenchTokens.Warmup);
            var library = recent.Library;
            await library.RefreshAsync(host.RunningId);
            // M7 bench와 같은 조건: 목록 분석이 끝난 뒤 보유분을 비우고 캐시 없이 연다 (다른 기록 작업이 측정 구간과 겹치지 않게)
            await library.AnalyzedAsync(library.Items.Select(i => i.Key).ToArray());
            library.SetPinned([]);
            library.DropUnpinned();
            var typical = library.Items.FirstOrDefault(i => i.Entry.PlannedMs >= 12 * 3_600_000L && i.Entry.Targets.Count < 8)?.Key;
            var worst = library.Items.FirstOrDefault(i => i.Entry.Targets.Count >= 8)?.Key;
            if (typical is null || worst is null) throw new InvalidOperationException("bench 준비가 모자랍니다 (12시간 기록·최악 사례)");
            var segments = new List<object>();
            var timings = new List<object>();
            ReportScreen Screen() => (ReportScreen)screens.Get("report");
            async Task Until(Func<bool> done, string what)
            {
                var limit = DateTime.UtcNow + BenchTokens.RecordsOpenLimit;
                while (!done())
                {
                    if (DateTime.UtcNow >= limit) throw new TimeoutException(what + " 준비가 한도 안에 끝나지 않았습니다");
                    await Task.Delay(MotionTokens.Fast);
                }
            }
            async Task Segment(string name, Func<Task> body)
            {
                int[] gcBefore = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
                var pauseBefore = GC.GetTotalPauseDuration();
                segmentPeakMb = PrivateMb();
                long allocBefore = GC.GetTotalAllocatedBytes();
                RenderProfile.Take();
                RenderProfile.On = true;   // M13 노트북 성능: 리포트 bench도 부분별 시간과 긴 간격마다 겹친 부분·GC를 남긴다
                ui.Pacer.BeginSegment();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                await body();
                segments.Add(ui.Pacer.EndSegment(name));
                RenderProfile.On = false;
                timings.Add(new
                {
                    segment = name, ms = watch.ElapsedMilliseconds, privateMb = PrivateMb(), peakMb = Math.Max(segmentPeakMb, PrivateMb()),
                    parts = RenderProfile.Take(), longFrames = ui.Pacer.LastLongFrames, allocMb = Math.Round((GC.GetTotalAllocatedBytes() - allocBefore) / (1024.0 * 1024.0), 1),
                    gc = new { gen0 = GC.CollectionCount(0) - gcBefore[0], gen1 = GC.CollectionCount(1) - gcBefore[1], gen2 = GC.CollectionCount(2) - gcBefore[2], pauseMs = (GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds },
                });
            }
            await Segment("report-enter", async () =>
            {
                OpenReport(typical);
                await Until(() => Screen().PreviewReady, "report-enter 미리 보기");
                await Task.Delay(BenchTokens.RecordsSettle);
            });
            await Segment("report-scroll", async () =>
            {
                for (int i = 1; i <= BenchTokens.ReportScrollSteps; i++) { Screen().BenchScroll((double)i / BenchTokens.ReportScrollSteps); await Task.Delay(BenchTokens.PanStep); }
                Screen().BenchScroll(0);
                await Task.Delay(BenchTokens.PanStep);
            });
            await Segment("report-options", async () =>
            {
                Screen().BenchOptions(new Core.Report.ReportOptions(Masked: false, IncludeMemos: true, EpisodeDetails: Core.Report.ReportOptions.MaxEpisodeDetails));
                await Until(() => Screen().PreviewReady, "report-options 미리 보기");
                await Task.Delay(BenchTokens.RecordsSettle);
            });
            await Segment("report-worst", async () =>
            {
                // 최악 사례는 가장 무거운 옵션으로 (메모 넣기·끊김 상세 10, 앞 구간에서 정한 것을 명시)
                Screen().BenchOptions(new Core.Report.ReportOptions(Masked: false, IncludeMemos: true, EpisodeDetails: Core.Report.ReportOptions.MaxEpisodeDetails));
                Screen().Show(worst);
                await Until(() => Screen().PreviewReady, "report-worst 미리 보기");
                await Task.Delay(BenchTokens.RecordsSettle);
            });
            await Segment("report-worst-scroll", async () =>
            {
                for (int i = 1; i <= BenchTokens.ReportScrollSteps; i++) { Screen().BenchScroll((double)i / BenchTokens.ReportScrollSteps); await Task.Delay(BenchTokens.PanStep); }
            });
            // M13 노트북 성능 (GPT 검토 C): 보통·최악 기록 한 번의 읽기·분석·요약·통신사 요약·문서 만들기 단계별 할당.
            // 측정 구간이 끝난 뒤 백그라운드 한 스레드에서 따로 돈다 (프레임 측정에 끼지 않게). 옵션은 최악 구간과 같다.
            // 최고 전용 메모리(400 MB 기준)는 이 측정 전에 잡는다 (측정이 기록·문서를 한 벌 더 만든다)
            sampler.Stop();
            long peakFinal = Math.Max(peakMb, PrivateMb());
            var alloc = new List<object>();
            string version = AppInfo.Current.Version;
            foreach (var (label, k) in new[] { ("typical", typical), ("worst", worst) })
            {
                var entry = library.Items.First(i => i.Key == k).Entry;
                var opts = new Core.Report.ReportOptions(Masked: false, IncludeMemos: true, EpisodeDetails: Core.Report.ReportOptions.MaxEpisodeDetails);
                alloc.Add(await Task.Run(() =>
                {
                    static double Mb(long from, long to) => Math.Round((to - from) / (1024.0 * 1024.0), 1);
                    long t0 = GC.GetAllocatedBytesForCurrentThread();
                    var rec = Core.Records.RecordReader.Read(entry.Segments);
                    long t1 = GC.GetAllocatedBytesForCurrentThread();
                    var an = Core.Analysis.MeasurementAnalysis.Analyze(rec);
                    long t2 = GC.GetAllocatedBytesForCurrentThread();
                    var g = Core.Presentation.ResultGuide.For(rec, an);
                    long t3 = GC.GetAllocatedBytesForCurrentThread();
                    _ = g is { SuggestIsp: true } ? Core.Presentation.IspSummary.Text(rec, an, g) : null;
                    long t4 = GC.GetAllocatedBytesForCurrentThread();
                    _ = Core.Report.ReportBuilder.Build(new Core.Report.ReportInput(k, "bench", rec, an, entry.Lifecycle, [], opts, DateTimeOffset.Now, version));
                    long t5 = GC.GetAllocatedBytesForCurrentThread();
                    return (object)new { record = label, rounds = rec.Rounds.Count, readMb = Mb(t0, t1), analyzeMb = Mb(t1, t2), guideMb = Mb(t2, t3), ispMb = Mb(t3, t4), reportMb = Mb(t4, t5) };
                }));
            }
            log.Write("bench", new { kind = "report", segments, timings, alloc, peakPrivateMb = peakFinal, baselineMs = ui.Pacer.Baseline });
        }
        catch (Exception ex)
        {
            sampler.Stop();
            log.Write("bench", new { kind = "report", error = ex.GetType().Name, message = ex.Message });
        }
        BeginClose();
    }

    private static long PrivateMb() => System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 / (1024 * 1024);
}
