using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NetPulse.Design.Tokens;

namespace NetPulse.App.Design.Controls;

/// <summary>
/// 글 상자 (M5 설계 4.8): 이름표, 입력 칸, 오류 줄. 바탕은 투명(뒤의 두꺼운 유리)이고 테두리와 초점 테두리만 토큰 색으로 바꾼다.
/// 보조색 글자(자리표시)를 옅은 바탕 위에 두지 않는다 (대비 계산 규칙). 시각 상태는 색만 즉시 바뀐다.
/// 오류는 색이 아니라 아이콘 + 본문색 글로 알린다.
/// </summary>
public sealed class GlassTextBox : GroupPanel
{
    private readonly Ui ui;
    private readonly TextBlock error;
    private readonly FrameworkElement errorRow;

    public GlassTextBox(Ui ui, string automationId, string label, string text, string? placeholder = null, double width = double.NaN, bool multiline = false)
        : base(automationId + ".field", label)
    {
        this.ui = ui;
        var stack = new StackPanel { Spacing = Space.S1 };
        // 이름표는 칸보다 길어도 다 보인다: 묶음 폭을 칸 폭으로 고정하면 '아주 크게'에서 "측정 시간 (분)"의 끝이 잘렸다 (M13 최종 게이트 시각 검토).
        // 좁은 곳에서는 줄을 바꾼다
        stack.Children.Add(Fonts.Wrapped(label, Typography.Label, ui.Brushes.Muted));
        Box = new TextBox
        {
            Text = text,
            PlaceholderText = placeholder ?? "",
            Width = width,
            MinHeight = multiline ? Size.MemoMinHeight : Size.ControlM,
            AcceptsReturn = false,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            BorderThickness = new Thickness(Size.Hairline),
            Padding = new Thickness(Space.S3, Space.S2, Space.S3, Space.S2),
            CornerRadius = new CornerRadius(Radius.Inner),
        };
        Fonts.Apply(Box, Typography.Body);
        var r = Box.Resources;
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBackgroundDisabled" })
            r[key] = ui.Brushes.Transparent;
        foreach (var key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" })
            r[key] = ui.Brushes.Ink;
        r["TextControlForegroundDisabled"] = ui.Brushes.Disabled;
        foreach (var key in new[] { "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused", "TextControlPlaceholderForegroundDisabled" })
            r[key] = ui.Brushes.Disabled;   // 자리표시는 고대비에서 GrayText 그대로 (보조 글이 WindowText가 되어도 입력한 글과 구별되게, M11 C3)
        r["TextControlBorderBrush"] = ui.Brushes.Edge;
        r["TextControlBorderBrushPointerOver"] = ui.Brushes.Muted;
        r["TextControlBorderBrushDisabled"] = ui.Brushes.Edge;
        r["TextControlBorderBrushFocused"] = ui.Brushes.FocusOuter;
        r["TextControlBorderThemeThicknessFocused"] = new Thickness(Size.FocusOuter);
        r["TextControlSelectionHighlightColor"] = ui.Brushes.Accent;
        r["TextControlButtonForeground"] = ui.Brushes.Muted;
        r["TextControlButtonForegroundPointerOver"] = ui.Brushes.Ink;
        AutomationProperties.SetAutomationId(Box, automationId);
        AutomationProperties.SetName(Box, label);
        stack.Children.Add(Box);
        error = Fonts.Wrapped("", Typography.Caption, ui.Brushes.Ink);
        // 오류 글은 입력 칸 폭 안에서 줄을 바꾼다 (가로 StackPanel이면 폭 제한 없이 늘어 옆 단추를 밀어냈다)
        var row = new Grid { ColumnSpacing = Space.S1, Visibility = Visibility.Collapsed };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var alert = Icons.Make(Icons.Alert, ui.Brushes.Bad, Size.IconS);
        alert.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(alert);
        Grid.SetColumn(error, 1);
        row.Children.Add(error);
        if (!double.IsNaN(width)) row.Width = width;   // 오류 글만 칸 폭 안에서 줄을 바꾼다
        AutomationProperties.SetAutomationId(row, automationId + ".error");
        errorRow = row;
        stack.Children.Add(row);
        Children.Add(stack);
    }

    public TextBox Box { get; }
    public string Text { get => Box.Text; set => Box.Text = value; }

    /// <summary>오류 문장 (없으면 숨김). 화면 읽기에는 입력 칸의 도움말로도 준다.</summary>
    public void SetError(string? message)
    {
        bool appeared = message is not null && errorRow.Visibility == Visibility.Collapsed;
        error.Text = Fonts.KeepAll(message ?? "");
        AutomationProperties.SetName(error, message ?? "");
        errorRow.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(Box, message ?? "");
        AutomationProperties.SetName((DependencyObject)errorRow, message ?? "");
        // 입력 중에 오류가 생기면 스크롤이 글 상자까지만 보여 줘 아래 오류 글이 잘렸다: 배치가 끝난 뒤 오류 줄까지 보이게
        if (appeared && Box.FocusState != FocusState.Unfocused)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => errorRow.StartBringIntoView());
    }
}

/// <summary>진행 막대 (M5 설계 4.8). 이름 = "10분 중 3분 12초".</summary>
public sealed class Meter : GroupPanel
{
    private readonly Border fill;
    private double fraction;

    public Meter(Ui ui, string automationId) : base(automationId, "")
    {
        Height = Size.MeterHeight;
        var track = Pill.Apply(new Border { Background = ui.Brushes.Faint, BorderBrush = ui.Brushes.Edge, BorderThickness = new Thickness(Size.Hairline) });
        fill = Pill.Apply(new Border { Background = ui.Brushes.Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 });
        Children.Add(track);
        Children.Add(fill);
        SizeChanged += (_, _) => Layout();
    }

    public void Set(double value, string label)
    {
        fraction = Math.Clamp(value, 0, 1);
        AutomationProperties.SetName(this, label);
        AutomationProperties.SetItemStatus(this, Math.Round(fraction * 100).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Layout();
    }

    private void Layout() => fill.Width = Math.Max(0, ActualWidth * fraction);
}

/// <summary>
/// 등급 고리 (M5 설계 4.5, 4.8). 채움은 등급 단계(A 4칸 … D 1칸), 관측 부족·판단 불가는 점선 고리. 점수를 만들지 않는다.
/// 색만으로 전하지 않도록 글자(A~D, –, ?)와 등급 이름을 함께 쓴다.
/// </summary>
public sealed class GradeRing : GroupPanel
{
    private readonly Ui ui;
    private readonly Ellipse track;
    private readonly Microsoft.UI.Xaml.Shapes.Path arc;
    private readonly TextBlock letter, caption;

    public GradeRing(Ui ui, string automationId) : base(automationId, "")
    {
        this.ui = ui;
        Width = Height = Size.GradeRing;
        track = new Ellipse { Stroke = ui.Brushes.Faint, StrokeThickness = Size.GradeRingStroke };
        arc = new Microsoft.UI.Xaml.Shapes.Path { StrokeThickness = Size.GradeRingStroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        letter = Fonts.Text("–", Typography.Display, ui.Brushes.Ink);
        caption = Fonts.Text("", Typography.FigureCaption, ui.Brushes.Muted);   // 고리 크기가 고정이라 상한 (M13 D)
        var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        letter.HorizontalAlignment = caption.HorizontalAlignment = HorizontalAlignment.Center;
        center.Children.Add(letter);
        center.Children.Add(caption);
        AutomationProperties.SetAccessibilityView(track, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(arc, AccessibilityView.Raw);
        Children.Add(track);
        Children.Add(arc);
        Children.Add(center);
    }

    public void Set(string letterText, string name, int fill, bool dashed, Brush brush, string accessible)
    {
        letter.Text = letterText;
        caption.Text = name;
        AutomationProperties.SetName(this, accessible);
        track.StrokeDashArray = dashed ? [ChartStyle.DashOn, ChartStyle.DashOff] : null;
        arc.Stroke = brush;
        double r = (Size.GradeRing - Size.GradeRingStroke) / 2;
        double c = Size.GradeRing / 2;
        double sweep = Math.Clamp(fill, 0, 4) / 4.0 * Math.PI * 2;
        if (fill <= 0) { arc.Data = null; return; }
        if (fill >= 4) sweep = Math.PI * 2 * 0.9999;
        var start = new Windows.Foundation.Point(c, c - r);
        var end = new Windows.Foundation.Point(c + r * Math.Sin(sweep), c - r * Math.Cos(sweep));
        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment { Point = end, Size = new Windows.Foundation.Size(r, r), IsLargeArc = sweep > Math.PI, SweepDirection = SweepDirection.Clockwise });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        arc.Data = geometry;
    }
}

public enum BannerKind { Info, Warn, Error }

/// <summary>카드 안 한 줄 알림 (M5 설계 4.8): 상태 아이콘 + 본문색 글. 색만으로 전하지 않는다.</summary>
public sealed class Banner : GroupPanel
{
    public Banner(Ui ui, string automationId, BannerKind kind, string text) : base(automationId, text)
    {
        var (icon, brush) = kind switch { BannerKind.Error => (Icons.Alert, ui.Brushes.Bad), BannerKind.Warn => (Icons.Alert, ui.Brushes.Warn), _ => (Icons.Info, ui.Brushes.Accent) };
        var ink = ui.Brushes.Ink;
        // 실측 대비 시험 (M12 설계 F): 아이콘과 글만 투명하게 그려 배너 유리를 찍는다
        if (ui.Options.HideMeasuredText) brush = ink = ui.Brushes.Transparent;
        var row = new Grid { ColumnSpacing = Space.S3 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var i = Icons.Make(icon, brush, Size.IconM);
        i.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(i);
        var t = Fonts.Wrapped(text, Typography.Body, ink);
        AutomationProperties.SetAutomationId(t, automationId + ".text");
        Grid.SetColumn(t, 1);
        row.Children.Add(t);
        AutomationProperties.SetItemStatus(this, kind.ToString().ToLowerInvariant());
        Children.Add(ui.Glass.Surface(GlassLevel.Content, row, Radius.Inner, new Thickness(Space.S4, Space.S3, Space.S4, Space.S3)));
    }
}

/// <summary>화면 머리 (M5): 작은 위 글, 제목, 오른쪽 행동. 스크롤 영역 밖에 둔다.</summary>
public sealed class PageHeader : GroupPanel
{
    private readonly Grid grid;

    public PageHeader(Ui ui, string automationId, string? overline, string title, params UIElement[] actions) : base(automationId, title)
    {
        grid = new Grid { ColumnSpacing = Space.S4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Spacing = Space.S1, VerticalAlignment = VerticalAlignment.Center };
        Overline = Fonts.Text(overline ?? "", Typography.Caption, ui.Brushes.Muted);
        AutomationProperties.SetAutomationId(Overline, automationId + ".overline");
        if (overline is null) Overline.Visibility = Visibility.Collapsed;
        Title = Fonts.Text(title, Typography.Title, ui.Brushes.Ink);
        AutomationProperties.SetAutomationId(Title, automationId + ".title");
        // 실측 대비 시험 (M11 설계 C2): 화면 머리 글자만 투명하게
        if (ui.Options.HideMeasuredText) Overline.Foreground = Title.Foreground = ui.Brushes.Transparent;
        left.Children.Add(Overline);
        left.Children.Add(Title);
        grid.Children.Add(left);
        Actions = new ActionRow { Spacing = Space.S2, LineSpacing = Space.S2, VerticalAlignment = VerticalAlignment.Center };
        foreach (var a in actions) Actions.Children.Add(a);
        Grid.SetColumn(Actions, 1);
        grid.Children.Add(Actions);
        Children.Add(grid);
        // 제목(과 위 글)과 동작 단추가 한 줄에 다 들어가지 않으면 단추를 제목 아래 줄로 내린다. 한 줄에 두면 별(*) 칸의 제목이 0 폭이 되어
        // 사라졌다 (M13 부분 실행: '아주 크게' 150%의 기록 화면 제목). 아래 줄에서도 넘치면 단추가 다음 줄로 넘어간다 (G4 13라운드)
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.SizeChanged += (_, _) => Reflow();
        Actions.SizeChanged += (_, _) => Reflow();
    }

    public TextBlock Overline { get; }
    public TextBlock Title { get; }
    public ActionRow Actions { get; }

    public void SetOverline(string? text)
    {
        Overline.Text = text ?? "";
        Overline.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        Reflow();
    }

    /// <summary>한 줄(제목 | 단추)인지 두 줄(제목 / 단추)인지 정한다. 단추 폭은 줄바꿈 없는 자연 폭으로 재서 판단이 오가지 않는다.</summary>
    private void Reflow()
    {
        double width = grid.ActualWidth;
        if (width <= 0) return;
        double actions = Actions.NaturalWidth;
        double text = Natural(Title, Typography.Title);
        if (Overline.Visibility == Visibility.Visible) text = Math.Max(text, Natural(Overline, Typography.Caption));
        bool stacked = actions > 0 && text + grid.ColumnSpacing + actions > width;
        if (stacked == (Grid.GetRow(Actions) == 1)) return;
        Grid.SetRow(Actions, stacked ? 1 : 0);
        Grid.SetColumn(Actions, stacked ? 0 : 1);
        Grid.SetColumnSpan(Actions, stacked ? 2 : 1);
        Actions.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        grid.RowSpacing = stacked ? Space.S3 : 0;   // 한 줄일 때는 빈 둘째 줄 간격이 생기지 않게
    }

    private static double Natural(TextBlock source, TypeStyle style)
    {
        var probe = new TextBlock { Text = source.Text };
        Fonts.Apply(probe, style);
        probe.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }
}

/// <summary>
/// 화면 머리 동작 단추 줄: 폭이 넉넉하면 가로 StackPanel과 같게 놓고(보이는 단추 사이만 간격, 줄 높이로 배치),
/// 줄 폭을 넘으면 다음 줄로 넘긴다 (G4 M13 13라운드: 둘째 줄에서도 단추 합이 창보다 넓으면 잘렸다).
/// </summary>
public sealed class ActionRow : Panel
{
    public double Spacing { get; set; }
    public double LineSpacing { get; set; }

    /// <summary>모든 보이는 단추를 한 줄에 놓을 때의 폭 (마지막 측정 기준).</summary>
    public double NaturalWidth { get; private set; }

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size available)
    {
        double natural = 0;
        int shown = 0;
        foreach (var c in Children)
        {
            c.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            if (c.Visibility == Visibility.Collapsed) continue;
            natural += c.DesiredSize.Width;
            shown++;
        }
        NaturalWidth = shown > 1 ? natural + Spacing * (shown - 1) : natural;
        // 혼자서도 줄보다 넓은 단추는 줄 폭으로 다시 재서 그 안에서 줄을 바꾸게 한다 (G4 M13 14라운드: 새 줄 첫 단추는 폭 검사 없이 자연 폭으로 놓여 잘렸다)
        if (!double.IsInfinity(available.Width))
            foreach (var c in Children)
                if (c.Visibility != Visibility.Collapsed && c.DesiredSize.Width > available.Width)
                    c.Measure(new Windows.Foundation.Size(available.Width, double.PositiveInfinity));
        var (w, h) = Lines(available.Width, null);
        return new Windows.Foundation.Size(w, h);
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size final)
    {
        Lines(final.Width, final.Height);
        return final;
    }

    /// <summary>줄을 나눠 (폭, 높이)를 돌려준다. <paramref name="arrangeHeight"/>가 있으면 배치까지 (한 줄이면 받은 높이를 그 줄 높이로).</summary>
    private (double Width, double Height) Lines(double width, double? arrangeHeight)
    {
        var lines = new List<List<UIElement>>();
        var current = new List<UIElement>();
        double x = 0, used = 0;
        foreach (var c in Children)
        {
            if (c.Visibility == Visibility.Collapsed) continue;
            double w = c.DesiredSize.Width;
            if (current.Count > 0 && x + Spacing + w > width) { lines.Add(current); current = []; x = 0; }
            x = current.Count > 0 ? x + Spacing + w : w;
            used = Math.Max(used, x);
            current.Add(c);
        }
        if (current.Count > 0) lines.Add(current);
        double y = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            double h = 0;
            foreach (var c in lines[i]) h = Math.Max(h, c.DesiredSize.Height);
            if (arrangeHeight is double total && lines.Count == 1) h = Math.Max(h, total);
            if (arrangeHeight is not null)
            {
                double cx = 0;
                foreach (var c in lines[i])
                {
                    c.Arrange(new Windows.Foundation.Rect(cx, y, c.DesiredSize.Width, h));
                    cx += c.DesiredSize.Width + Spacing;
                }
            }
            y += h + (i < lines.Count - 1 ? LineSpacing : 0);
        }
        if (arrangeHeight is not null)
            foreach (var c in Children)
                if (c.Visibility == Visibility.Collapsed) c.Arrange(new Windows.Foundation.Rect(0, 0, 0, 0));
        return (double.IsInfinity(width) ? used : Math.Min(used, width), y);
    }
}

/// <summary>
/// 눌러서 이동하는 줄 (M5: 최근 측정, 증상 목록, 측정 상태 알약). 템플릿 없는 버튼 + 포인터 덮개 + 두 겹 초점 표시.
/// </summary>
public class RowButton : Button
{
    private readonly Border hover;

    public RowButton(Ui ui, string automationId, string name, UIElement content, bool pill = false)
    {
        Template = Templates.Plain("Button");
        AutomationProperties.SetAutomationId(this, automationId);
        AutomationProperties.SetName(this, name);
        UseSystemFocusVisuals = true;
        FocusVisualPrimaryBrush = ui.Brushes.FocusOuter;
        FocusVisualSecondaryBrush = ui.Brushes.FocusInner;
        FocusVisualPrimaryThickness = new Thickness(Size.FocusOuter);
        FocusVisualSecondaryThickness = new Thickness(Size.FocusInner);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        hover = new Border { Background = ui.Brushes.Faint, CornerRadius = new CornerRadius(Radius.Inner), Opacity = 0, IsHitTestVisible = false };
        var grid = new Grid();
        grid.Children.Add(hover);
        if (content is FrameworkElement fe) fe.Margin = new Thickness(Space.S3, Space.S2, Space.S3, Space.S2);
        grid.Children.Add(content);
        if (pill)
        {
            var border = new Border { Background = ui.Brushes.Faint, BorderBrush = ui.Brushes.Edge, BorderThickness = new Thickness(Size.Hairline), CornerRadius = new CornerRadius(Radius.Inner), Child = grid };
            Content = border;
        }
        else Content = grid;
        RegisterPropertyChangedCallback(IsPointerOverProperty, (_, _) => hover.Opacity = IsPointerOver ? Emphasis.Full : 0);
        ui.Motion.AttachPress(this);
    }
}

/// <summary>등급 배지 (최근 측정 줄): 둥근 칸 + 글자. 색은 등급 상태색이고 글자가 함께 있다.</summary>
public static class Badges
{
    public static FrameworkElement Grade(Ui ui, string letter, Brush brush)
    {
        var t = Fonts.Text(letter, Typography.Headline, ui.Brushes.Ink);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border
        {
            Width = Size.RowBadge, Height = Size.RowBadge, CornerRadius = new CornerRadius(Radius.Inner),
            BorderBrush = brush, BorderThickness = new Thickness(Size.FocusOuter), Background = ui.Brushes.Faint, Child = t,
        };
        AutomationProperties.SetAccessibilityView(b, AccessibilityView.Raw);
        return b;
    }
}
