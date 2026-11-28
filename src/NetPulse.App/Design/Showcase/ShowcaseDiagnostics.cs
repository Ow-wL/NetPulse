using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NetPulse.App.Design.Controls;
using NetPulse.Design.Tokens;
using Rect = Windows.Foundation.Rect;

namespace NetPulse.App.Design.Showcase;

/// <summary>
/// 진단과 자체 시험 (M2 설계 5.3, 5.8, 7.1).
/// - diag.state: 지금 모드, 재질, 모션 수, 열린 오버레이, 초점 요소 (UI 테스트가 읽음)
/// - --selftest dialog: 열 때 첫 버튼 초점, Esc 경로, 닫은 뒤 초점 복귀 (탭 순서·가둠은 실제 키로만 확인 가능 → KeyboardTests)
/// - --selftest snapshot: 원형 전환과 같은 방법으로 찍은 화면
/// - --selftest layout: 이름 있는 요소의 잘림·넘침·겹침, 글자 잘림
/// 결과는 app-log.jsonl의 "selftest" 기록.
/// </summary>
public sealed partial class ShowcaseWindow
{
    private void QueueDiag()
    {
        if (diagQueued || closeAllowed) return;   // 닫기로 넘어간 뒤에는 예약하지 않는다 (G4 M13 8라운드: 결 정리가 닫기 직전 진단을 예약했다)
        diagQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            diagQueued = false;
            if (closeAllowed) return;
            try { WriteDiag(); }
            catch (Exception ex) { log.Write("diagFailed", new { type = ex.GetType().Name, message = ex.Message, at = ex.StackTrace?.Split(Environment.NewLine).Take(4) }); }
        });
    }

    private void WriteDiag()
    {
        var mode = ui.Effects.Mode;
        var focused = root.XamlRoot is { } xr ? FocusManager.GetFocusedElement(xr) as DependencyObject : null;
        var state = new
        {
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
            section = rail.Current,
            dialogOpen = dialog.IsOpen,
            toasts = toasts.Count,
            focused = focused is null ? null : AutomationProperties.GetAutomationId(focused),
            uiScale = options.UiScale,
            reasons = mode.Reasons,
            transitions = ui.Theme.Transitions,
            inTransition = ui.Theme.InTransition,
            fallbacks = ui.Theme.Fallbacks,
            unclippedNewThemeFrames = ui.Theme.UnclippedNewThemeFrames,
            snapshotLayers = ui.Theme.SnapshotLayersInTree,
            lowPerformance = ui.Pacer.Low,
            frameBaselineMs = ui.Pacer.Baseline,
            settle = SettleDiag(),
        };
        diag.Text = JsonSerializer.Serialize(state);
    }

    private DrawSettle? drawSettle;
    private int sectionGeneration, pendingWork;

    /// <summary>
    /// "그리기 끝남" (M12 설계 G1-B [2-4]): 예약된 그리기 = 대화상자 절의 열기 예약, 장면 세대 = 절 바꾸기, 배치 = 지금 절의 카드. 타임라인 조건 없음.
    /// </summary>
    private object SettleDiag()
    {
        drawSettle ??= new DrawSettle(root, QueueDiag);
        // 결(배경 무늬) 그리기도 예약된 그리기·세대에 넣는다 (셸과 같음, G4 M12 3라운드 2)
        return drawSettle.Diag(ui, pendingWork + (ui.Lights.GrainPending ? 1 : 0), sectionGeneration + ui.Lights.GrainGeneration, 0,
            () => DrawSettle.LaidOut(sectionHost, sectionHost.Children), () => true);
    }

    private void RunSelfTest()
    {
        try { RunSelfTestCore(); }
        catch (Exception ex) { log.Write("selftest", new { kind = options.SelfTest, error = ex.GetType().Name, message = ex.Message, at = ex.StackTrace?.Split(Environment.NewLine).Take(5) }); }
    }

    private void RunSelfTestCore()
    {
        switch (options.SelfTest)
        {
            case "dialog": DialogSelfTest(); break;
            case "layout": log.Write("selftest", new { kind = "layout", report = LayoutReport() }); break;
            case "snapshot": SnapshotSelfTest(); break;
            case "overflow":   // 넘침 검사가 잘린 한 줄을 잡고 넉넉한 칸의 같은 글은 통과시키는지 (G4 M13 12라운드)
                var (narrow, wide, clipped, scaled) = LayoutProbe.SelfCheck(root);
                log.Write("selftest", new { kind = "overflow", narrow, wide, clipped, scaled });
                break;
            case "actionrow": log.Write("selftest", ActionRowSelfTest()); break;
            default: log.Write("selftest", new { kind = options.SelfTest, error = "unknown" }); break;
        }
    }

    /// <summary>
    /// 머리 단추 줄 자체 시험 (G4 M13 14라운드): 줄보다 넓은 이름의 단추와 탭 묶음을 좁은 폭(입력 칸 중간 폭)의 단추 줄에 넣는다.
    /// fits = 모든 항목이 줄 폭 안, wrapped = 넓은 단추의 이름이 줄을 바꿔 단추가 높아짐, lines = 항목이 두 줄 이상에 놓임.
    /// </summary>
    private object ActionRowSelfTest()
    {
        double width = Size.FieldM;
        var tabs = new SegmentedChoice(ui, "selftest.actionrow.tabs", "보기", [("a", "측정 목록"), ("b", "진단 기록")], "a");
        var small = new GlassButton(ui, ButtonKind.Secondary, "selftest.actionrow.small", "비교", Icons.Layers);
        var wide = new GlassButton(ui, ButtonKind.Ghost, "selftest.actionrow.wide", "다른 위치의 기록 열기 (단추 줄보다 넓은 이름)", Icons.Layers);
        var actions = new ActionRow { Spacing = Space.S2, LineSpacing = Space.S2 };
        actions.Children.Add(tabs);
        actions.Children.Add(small);
        actions.Children.Add(wide);
        var box = new StackPanel { Width = width, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        box.Children.Add(actions);
        root.Children.Add(box);
        try
        {
            root.UpdateLayout();
            var items = new FrameworkElement[] { tabs, small, wide };
            var bounds = items.Select(e => e.TransformToVisual(box).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight))).ToArray();
            bool fits = bounds.All(b => b.X >= -0.5 && b.X + b.Width <= width + 0.5);
            bool wrapped = wide.ActualHeight > small.ActualHeight + 1;
            int lines = bounds.Select(b => Math.Round(b.Y)).Distinct().Count();
            return new { kind = "actionrow", width, natural = actions.NaturalWidth, fits, wrapped, lines,
                items = bounds.Select(b => new { x = b.X, y = b.Y, w = b.Width, h = b.Height }) };
        }
        finally { root.Children.Remove(box); }
    }

    /// <summary>원형 전환이 쓰는 것과 같은 방법(RenderTargetBitmap)으로 화면을 찍어 파일로 남긴다. UI 테스트가 같은 순간의 창 캡처와 비교한다 (설계 5.4).</summary>
    private async void SnapshotSelfTest()
    {
        var shot = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        await shot.RenderAsync(liveContent);
        var pixels = await shot.GetPixelsAsync();
        var path = System.IO.Path.Combine(options.UserData, "snapshot.png");
        using (var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream())
        {
            var enc = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
            enc.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                (uint)shot.PixelWidth, (uint)shot.PixelHeight, root.XamlRoot.RasterizationScale * 96, root.XamlRoot.RasterizationScale * 96,
                System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(pixels));
            await enc.FlushAsync();
            var bytes = new byte[stream.Size];
            stream.Seek(0);
            await stream.ReadAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bytes), (uint)stream.Size, Windows.Storage.Streams.InputStreamOptions.None);
            await System.IO.File.WriteAllBytesAsync(path, bytes);
        }
        log.Write("selftest", new { kind = "snapshot", file = "snapshot.png", w = shot.PixelWidth, h = shot.PixelHeight });
    }

    private async void DialogSelfTest()
    {
        try { await DialogSelfTestCore(); }
        catch (Exception ex) { log.Write("selftest", new { kind = "dialog", error = ex.GetType().Name, message = ex.Message, at = ex.StackTrace?.Split(Environment.NewLine).Take(5) }); }
    }

    private async Task DialogSelfTestCore()
    {
        rail.Select("dialog");
        await Task.Delay(MotionTokens.Slow);
        var opener = FindById(root, "dialog.open") as Control;
        if (opener is null) { log.Write("selftest", new { kind = "dialog", error = "no-opener" }); return; }
        opener.Focus(FocusState.Keyboard);
        OpenDialog(opener, FocusState.Keyboard);
        await Task.Delay(MotionTokens.Slow);
        // 탭 순환 가둠은 실제 Tab 키로만 확인할 수 있다 (WinUI 데스크톱에서 FocusManager로 다음 요소를 계산할 수 없음, 관측). KeyboardTests가 맡는다.
        var xr = root.XamlRoot;
        var initial = Id(FocusManager.GetFocusedElement(xr));
        dialog.CloseFromEscape();
        await Task.Delay(MotionTokens.Fast);
        var after = Id(FocusManager.GetFocusedElement(xr));
        log.Write("selftest", new { kind = "dialog", initialFocus = initial, focusAfterClose = after, closed = !dialog.IsOpen });
    }

    private object LayoutReport() => LayoutProbe.Report(root, diag);

    private static string Id(object? element) => LayoutProbe.Id(element);

    private static DependencyObject? FindById(DependencyObject node, string id) => LayoutProbe.FindById(node, id);
}
