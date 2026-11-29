using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using NetPulse.Design.Tokens;
using Rect = Windows.Foundation.Rect;

namespace NetPulse.App.Design;

/// <summary>
/// 배치 검사 (M2 설계 5.8, M5 설계 7.4): 이름 있는 요소마다 경계와 보이는 영역(조상 스크롤·클립·창과의 교차),
/// 글자 잘림, 상호작용 요소 겹침. 전시 화면과 메인 창이 같은 검사를 쓴다.
/// </summary>
public static class LayoutProbe
{
    /// <param name="overlays">겹쳐 뜨는 층(알림 등): 그 안의 요소는 그 층 안의 요소끼리만 겹침을 본다 (내용 위에 뜨는 것이 설계이므로)</param>
    public static object Report(FrameworkElement root, DependencyObject? skip, IReadOnlyList<DependencyObject>? overlays = null)
    {
        // 밀린 배치를 먼저 끝낸다: 실시간 타임라인은 시각 글을 다시 만들어 붙이므로, 배치 전에 재면 새 글의 배치 칸이 0이라
        // 거짓 넘침이 된다 (M13 부분 실행: 측정 중 장면의 "오후 1:20:30 (칸 0 < 글 72)", 캡처에는 끝까지 보임)
        root.UpdateLayout();
        var items = new List<object>();
        var interactive = new List<(string Id, Rect Bounds, int Layer)>();
        int layer = 0;
        var trimmed = new List<string>();
        var overflowed = new List<string>();
        var rootRect = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        void Walk(DependencyObject node, Rect clip, bool inScroll)
        {
            if (node is UIElement { Visibility: Visibility.Collapsed }) return;
            // 자동화에서 빠진 하위 트리(대화상자 뒤 화면, 장식)는 검사하지 않는다
            if (node is UIElement ue && !ReferenceEquals(node, root) && AutomationProperties.GetAccessibilityView(ue) == AccessibilityView.Raw) return;
            if (ReferenceEquals(node, skip)) return;   // 진단 출력용 글자는 화면 요소가 아니다
            if (node is FrameworkElement { Width: 0, Height: 0 }) return;   // 크기 0인 시험 전용 요소
            if (node is FrameworkElement fe && fe.ActualWidth > 0)
            {
                // 명시적 Clip도 보이는 영역을 줄인다 (G4 M2 1라운드 지적 6)
                if (fe.Clip is RectangleGeometry rg)
                    clip = Intersect(clip, fe.TransformToVisual(root).TransformBounds(rg.Rect));
                var bounds = fe.TransformToVisual(root).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
                var id = AutomationProperties.GetAutomationId(fe);
                if (fe is TextBlock { IsTextTrimmed: true } tb) trimmed.Add(id.Length > 0 ? id : tb.Text);
                else if (fe is TextBlock plain && Overflow(plain, root, clip) is { } why) overflowed.Add((id.Length > 0 ? id : plain.Text) + " (" + why + ")");
                if (id.Length > 0 && AutomationProperties.GetAccessibilityView(fe) != AccessibilityView.Raw)
                {
                    var visible = Intersect(bounds, clip);
                    items.Add(new { id, x = bounds.X, y = bounds.Y, w = bounds.Width, h = bounds.Height, vw = visible.Width, vh = visible.Height, inScroll });
                    // 겹침은 보이는 부분끼리 본다 (스크롤로 가려진 요소가 머리 아래에 겹쳐 보이는 거짓 겹침을 빼려고)
                    if (fe is ButtonBase or ToggleButton or TextBox && visible.Width > 0 && visible.Height > 0) interactive.Add((id, visible, layer));
                }
                if (fe is ScrollViewer sv)
                {
                    clip = Intersect(clip, bounds);
                    inScroll = true;
                }
            }
            int saved = layer;
            if (overlays is not null && overlays.Any(o => ReferenceEquals(o, node))) layer = overlays.ToList().FindIndex(o => ReferenceEquals(o, node)) + 1;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Walk(VisualTreeHelper.GetChild(node, i), clip, inScroll);
            layer = saved;
        }
        Walk(root, rootRect, false);   // 오버레이(대화상자, 알림)까지 포함
        var overlaps = new List<string>();
        for (int a = 0; a < interactive.Count; a++)
            for (int b = a + 1; b < interactive.Count; b++)
            {
                if (interactive[a].Layer != interactive[b].Layer) continue;
                var r = Intersect(interactive[a].Bounds, interactive[b].Bounds);
                if (r.Width > 1 && r.Height > 1) overlaps.Add(interactive[a].Id + "|" + interactive[b].Id);
            }
        return new { root = new { w = root.ActualWidth, h = root.ActualHeight }, items, trimmed, overflowed, overlaps };
    }

    /// <summary>
    /// 말줄임표 없이 넘쳐 잘린 한 줄 글 (M13 최종 게이트 시각 검토: '아주 크게'에서 "측정 시간 (분)"·리포트 메모 스위치 이름이
    /// 끝이 잘렸는데 <see cref="TextBlock.IsTextTrimmed"/>는 말줄임표가 있을 때만 참이라 검사를 통과했다).
    /// 같은 글꼴의 트리 밖 글로 제약 없는 폭을 잰다 (줄바꿈 글은 배치된 글 자체의 폭: 끊을 곳 없는 긴 낱말은 줄바꿈 글도 칸을 넘는다, G4 15·16라운드).
    /// <see cref="FrameworkElement.ActualWidth"/>는 TextBlock에서 글 자체 폭이라 쓰지 않고
    /// (G4 12라운드), 글이 받은 배치 칸(layout slot)과 조상이 자르는 오른쪽 끝(배치 칸보다 큰 조상, 스크롤·명시적 Clip)에 견준다.
    /// 세로로 보이지 않는 글(스크롤 밖)은 조상 자름을 보지 않는다. 여러 조각(Inline)으로 된 글은 글꼴이 섞여 재지 않는다.
    /// 조상이 자르는 끝은 그 조상의 배치 칸 위치로 잰다: 칸보다 큰 요소를 가운데·오른쪽 정렬하면 요소 자신은 칸 왼쪽 밖에서 시작하므로
    /// 요소 위치로 재면 끝이 실제보다 왼쪽이 된다. (M13 부분 실행의 고대비 150% 타임라인 시각 경보도 이것보다는, 뒤에 찾은
    /// 배치 전에 잰 새 글(<see cref="Report"/> 첫머리의 UpdateLayout)이 원인이었을 가능성이 크다. 실행으로 특정하지는 않았다.)
    /// 조상이 자르는지는 배치된 실제 폭(<see cref="FrameworkElement.ActualWidth"/>)과 여백을 뺀 배치 칸으로 가른다:
    /// <see cref="UIElement.DesiredSize"/>는 부모가 준 폭으로 줄여 저장되어 칸보다 큰 조상을 놓친다 (G4 13라운드).
    /// 글의 끝과 높이는 글 사각형 전체를 루트 좌표로 바꿔 잰다: Viewbox처럼 줄여 보이는 조상 안에서는 로컬 폭을 더하면 안 된다 (G4 13라운드).
    /// </summary>
    /// <returns>넘치면 까닭 (자기 칸, 또는 자르는 조상의 형식), 아니면 null</returns>
    private static string? Overflow(TextBlock tb, UIElement root, Rect clip)
    {
        if (tb.TextTrimming != TextTrimming.None) return null;
        if (string.IsNullOrEmpty(tb.Text) || tb.Inlines.Count > 1) return null;
        var own = LayoutInformation.GetLayoutSlot(tb);
        double room = own.Width - tb.Margin.Left - tb.Margin.Right;
        // 줄바꿈 글(G4 M13 15라운드: 줄바꿈 단추 이름이 검사에서 빠졌다)은 배치된 글 자체의 폭(ActualWidth)으로 본다.
        // 트리 밖 글을 칸 폭으로 재면 DesiredSize가 그 폭으로 줄어 끊을 곳 없는 긴 낱말(WrapWholeWords)의 넘침을 가린다 (G4 16라운드)
        double natural = tb.TextWrapping == TextWrapping.NoWrap ? NaturalWidth(tb) : tb.ActualWidth;
        if (natural > room + 1) return $"칸 {room:0} < 글 {natural:0}";
        var box = tb.TransformToVisual(root).TransformBounds(new Rect(0, 0, natural, tb.ActualHeight));
        if (box.Y + box.Height <= clip.Y || box.Y >= clip.Y + clip.Height) return null;
        double right = clip.X + clip.Width;
        string by = "보이는 영역";
        for (var n = VisualTreeHelper.GetParent(tb); n is not null && !ReferenceEquals(n, root); n = VisualTreeHelper.GetParent(n))
        {
            if (n is not FrameworkElement a) continue;
            var slot = LayoutInformation.GetLayoutSlot(a);
            if (a.ActualWidth <= slot.Width - a.Margin.Left - a.Margin.Right + 0.5) continue;   // 배치 칸 안에 들어간 조상은 자르지 않는다 (Canvas처럼 크기 0인 조상도 여기서 빠진다)
            if (VisualTreeHelper.GetParent(a) is not UIElement parent) continue;
            // Canvas와 그 자식은 배치 칸으로 잘리지 않는다 (WinUI Canvas 배치, G4 M13 14라운드). 명시적 Clip은 Report가 따로 본다
            if (a is Canvas || parent is Canvas) continue;
            double slotRight = parent.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(slot.X + slot.Width - a.Margin.Right, 0)).X;
            if (slotRight < right) (right, by) = (slotRight, "조상 " + a.GetType().Name);
        }
        double end = box.X + box.Width;
        return end > right + 1 ? $"{by} 끝 {right:0} < 글 끝 {end:0}" : null;
    }

    /// <summary><paramref name="scope"/> 안에서 말줄임표로 잘렸거나 넘친 글 (자체 시험용, 클립은 <paramref name="root"/> 전체).</summary>
    public static List<string> OverflowedTexts(DependencyObject scope, FrameworkElement root)
    {
        var found = new List<string>();
        var all = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        void Walk(DependencyObject node)
        {
            if (node is UIElement { Visibility: Visibility.Collapsed }) return;   // Report와 같은 기준: 숨김·폭 0인 글은 보지 않는다 (G4 16라운드)
            if (node is TextBlock { IsTextTrimmed: true, ActualWidth: > 0 } t) found.Add(t.Text + " (말줄임)");
            else if (node is TextBlock { ActualWidth: > 0 } tb && Overflow(tb, root, all) is { } why) found.Add(tb.Text + " (" + why + ")");
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Walk(VisualTreeHelper.GetChild(node, i));
        }
        Walk(scope);
        return found;
    }

    /// <summary>같은 글꼴의 트리 밖 한 줄 글을 제약 없는 폭으로 잰 폭.</summary>
    private static double NaturalWidth(TextBlock tb)
    {
        var probe = new TextBlock
        {
            Text = tb.Text, FontFamily = tb.FontFamily, FontSize = tb.FontSize, FontWeight = tb.FontWeight, FontStyle = tb.FontStyle,
            FontStretch = tb.FontStretch, CharacterSpacing = tb.CharacterSpacing, Padding = tb.Padding, TextLineBounds = tb.TextLineBounds,
            OpticalMarginAlignment = tb.OpticalMarginAlignment, IsTextScaleFactorEnabled = tb.IsTextScaleFactorEnabled,
            FlowDirection = tb.FlowDirection, Language = tb.Language,
        };
        probe.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }

    /// <summary>
    /// 넘침 검사 자체 시험 (G4 12·13라운드). <paramref name="host"/>에 잠시 붙여 배치한 뒤 떼어 낸다. 부품 전시 <c>--selftest overflow</c>.
    /// <list type="bullet">
    /// <item>Narrow: 좁은 칸(입력 칸 작은 폭)에 넣은 긴 한 줄 → 넘침 (자기 칸)</item>
    /// <item>Wide: 창 폭 칸에 넣은 같은 글 → 넘침 아님</item>
    /// <item>Clipped: 자기 칸은 넉넉하지만(창 폭 묶음) 그 묶음이 좁은 칸에 잘림 → 넘침 (조상)</item>
    /// <item>Scaled: 같은 좁은 칸 안에서 Viewbox로 그 폭에 맞게 줄인 같은 글 → 넘침 아님 (루트 좌표로 잼)</item>
    /// <item>WholeWords: 좁은 칸에 끊을 곳 없는 긴 영문 낱말을 WrapWholeWords로 → 넘침 (줄바꿈 글도 봄, G4 16라운드)</item>
    /// <item>Forced: 같은 낱말을 Wrap으로 → 넘침 아님 (칸 폭에서 강제로 줄을 바꿈)</item>
    /// </list>
    /// </summary>
    public static (bool Narrow, bool Wide, bool Clipped, bool Scaled, bool WholeWords, bool Forced) SelfCheck(Panel host)
    {
        const string text = "넘침 검사 자체 시험 문장 (끝까지 보여야 합니다)";
        const string token = "OverflowProbeSelfTestUnbreakableToken";
        TextBlock Token(TextWrapping wrapping)
        {
            var t = new TextBlock { Text = token, TextWrapping = wrapping };
            Fonts.Apply(t, Typography.Body);
            return t;
        }
        TextBlock Line()
        {
            var t = new TextBlock { Text = text };
            Fonts.Apply(t, Typography.Body);
            return t;
        }
        StackPanel Fixed(double width, UIElement child)
        {
            var p = new StackPanel { Width = width, HorizontalAlignment = HorizontalAlignment.Left };
            p.Children.Add(child);
            return p;
        }
        Grid Clipper(UIElement child)   // 좁은 칸 안에 창 폭 묶음: 묶음이 칸보다 커서 칸 끝에서 잘린다
        {
            var g = new Grid { Width = NetPulse.Design.Tokens.Size.FieldS, HorizontalAlignment = HorizontalAlignment.Left };
            g.Children.Add(Fixed(NetPulse.Design.Tokens.Size.WindowWidth, child));
            return g;
        }
        TextBlock narrowText = Line(), wideText = Line(), clippedText = Line(), scaledText = Line();
        var scaler = new Viewbox { Width = NetPulse.Design.Tokens.Size.FieldS, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Child = scaledText };
        var box = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        box.Children.Add(Fixed(NetPulse.Design.Tokens.Size.FieldS, narrowText));
        box.Children.Add(Fixed(NetPulse.Design.Tokens.Size.WindowWidth, wideText));
        box.Children.Add(Clipper(clippedText));
        box.Children.Add(Clipper(scaler));
        TextBlock wholeWords = Token(TextWrapping.WrapWholeWords), forced = Token(TextWrapping.Wrap);
        box.Children.Add(Fixed(NetPulse.Design.Tokens.Size.FieldS, wholeWords));
        box.Children.Add(Fixed(NetPulse.Design.Tokens.Size.FieldS, forced));
        host.Children.Add(box);
        try
        {
            host.UpdateLayout();
            var all = new Rect(0, 0, host.ActualWidth, host.ActualHeight);
            return (Overflow(narrowText, host, all) is not null, Overflow(wideText, host, all) is not null,
                Overflow(clippedText, host, all) is not null, Overflow(scaledText, host, all) is not null,
                Overflow(wholeWords, host, all) is not null, Overflow(forced, host, all) is not null);
        }
        finally { host.Children.Remove(box); }
    }

    public static Rect Intersect(Rect a, Rect b)
    {
        double x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y);
        double r = Math.Min(a.X + a.Width, b.X + b.Width), btm = Math.Min(a.Y + a.Height, b.Y + b.Height);
        return r <= x || btm <= y ? new Rect(x, y, 0, 0) : new Rect(x, y, r - x, btm - y);
    }

    public static string Id(object? element) => element is DependencyObject d ? AutomationProperties.GetAutomationId(d) is { Length: > 0 } id ? id : d.GetType().Name : "(none)";

    public static DependencyObject? FindById(DependencyObject node, string id)
    {
        if (AutomationProperties.GetAutomationId(node) == id) return node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindById(VisualTreeHelper.GetChild(node, i), id) is { } found) return found;
        return null;
    }
}
