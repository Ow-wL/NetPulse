using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NetPulse.Core.Presentation;
using NetPulse.Design.Tokens;

namespace NetPulse.App.Design.Controls;

/// <summary>
/// 결과 요약 (M13 설계 C2): 관측 문장, 큰 숫자 셋, 렉 순간과 관측, 다음 확인, 한계, 그리고 다시 재기·통신사 요약·비교로 가는 단추.
/// 측정 화면의 결과와 기록 상세가 같은 모양을 쓴다. 자동화 ID는 <c>{id}.…</c>.
/// </summary>
public static class ResultParts
{
    /// <summary>단추 동작 (없으면 단추를 내지 않는다).</summary>
    public sealed record Actions(Action? Remeasure = null, Action? Isp = null, Action? Compare = null, string? CompareLabel = null);

    public static StackPanel Guide(Ui ui, string id, ResultGuideView g, Actions actions, bool hideText = false)
    {
        var ink = hideText ? ui.Brushes.Transparent : ui.Brushes.Ink;
        var stack = new StackPanel { Spacing = Space.S4 };

        var headline = Fonts.Wrapped(g.Headline, Typography.Body, ink);
        AutomationProperties.SetAutomationId(headline, id + ".headline");
        stack.Children.Add(headline);

        // 큰 숫자 셋 (글이 커지면 칸 안에서 줄을 바꾼다)
        var numbers = new Grid { ColumnSpacing = Space.S4 };
        foreach (var (n, i) in g.Numbers.Select((n, i) => (n, i)))
        {
            numbers.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var tile = new StackPanel { Spacing = Space.S1 };
            tile.Children.Add(Fonts.Wrapped(n.Label, Typography.Label, ui.Brushes.Muted));
            tile.Children.Add(Fonts.Wrapped(n.Value ?? "—", Typography.Headline, ink));
            tile.Children.Add(Fonts.Wrapped(n.Note, Typography.Caption, ui.Brushes.Muted));
            var group = new GroupPanel($"{id}.number.{n.Id}", $"{n.Label} {n.Value ?? "값 없음"}, {n.Note}");
            group.Children.Add(tile);
            Grid.SetColumn(group, i);
            numbers.Children.Add(group);
        }
        stack.Children.Add(numbers);

        // 관측 (머리글과 같은 첫 문장은 다시 쓰지 않는다)
        var observations = g.Observations.Where(o => o != g.Headline).ToArray();
        if (observations.Length > 0)
        {
            var list = new StackPanel { Spacing = Space.S1 };
            foreach (var (o, i) in observations.Select((o, i) => (o, i)))
            {
                var t = Fonts.Wrapped("· " + o, Typography.Body, ink);
                AutomationProperties.SetAutomationId(t, $"{id}.observation.{i}");
                AutomationProperties.SetName(t, o);
                list.Children.Add(t);
            }
            stack.Children.Add(list);
        }

        // 렉 순간
        if (g.Marks.Count > 0)
        {
            var marks = new StackPanel { Spacing = Space.S2 };
            marks.Children.Add(Fonts.Text("표시한 렉 순간", Typography.Label, ui.Brushes.Ink));
            foreach (var (m, i) in g.Marks.Select((m, i) => (m, i)))
            {
                var t = Fonts.Wrapped($"{m.Clock} — {m.Text}", Typography.Body, ink);
                AutomationProperties.SetAutomationId(t, $"{id}.mark.{i}");
                AutomationProperties.SetName(t, $"{m.Clock} {m.Text}");
                marks.Children.Add(t);
            }
            stack.Children.Add(marks);
        }

        // 다음 확인
        if (g.Checks.Count > 0)
        {
            var checks = new StackPanel { Spacing = Space.S2 };
            checks.Children.Add(Fonts.Text("다음에 확인해 볼 것", Typography.Label, ui.Brushes.Ink));
            foreach (var c in g.Checks)
            {
                var box = new StackPanel { Spacing = Space.S0 };
                box.Children.Add(Fonts.Wrapped(c.Title, Typography.Label, ui.Brushes.Ink));
                box.Children.Add(Fonts.Wrapped(c.Body, Typography.Body, ui.Brushes.Ink));
                var group = new GroupPanel($"{id}.check.{c.Id}", c.Title + ". " + c.Body);
                group.Children.Add(box);
                checks.Children.Add(group);
            }
            stack.Children.Add(checks);
        }

        // 단추
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Space.S3 };
        if (actions.Remeasure is { } remeasure)
        {
            var b = new GlassButton(ui, ButtonKind.Secondary, id + ".remeasure", "같은 설정으로 다시 재기", Icons.Refresh);
            b.Click += (_, _) => remeasure();
            buttons.Children.Add(b);
        }
        if (actions.Compare is { } compare)
        {
            var b = new GlassButton(ui, ButtonKind.Secondary, id + ".compare", actions.CompareLabel ?? "이전 측정과 나란히 보기", Icons.Chevron);
            b.Click += (_, _) => compare();
            buttons.Children.Add(b);
        }
        if (g.SuggestIsp && actions.Isp is { } isp)
        {
            var b = new GlassButton(ui, ButtonKind.Secondary, id + ".isp", "통신사에 문의할 때 쓸 요약", Icons.Report);
            b.Click += (_, _) => isp();
            buttons.Children.Add(b);
        }
        if (buttons.Children.Count > 0)
        {
            // 단추가 여럿이면 좁은 창·큰 글자에서 넘치지 않게 줄을 바꾼다
            stack.Children.Add(WrapButtons(buttons));
        }

        var limits = Fonts.Wrapped("이 결과로 알 수 없는 것: " + g.Limits, Typography.Caption, ui.Brushes.Muted);
        AutomationProperties.SetAutomationId(limits, id + ".limits");
        stack.Children.Add(limits);
        return stack;
    }

    /// <summary>단추 줄: 한 줄에 다 들어가지 않으면 세로로 쌓는다 (글자 크기·배율에서 잘리지 않게).</summary>
    private static UIElement WrapButtons(StackPanel row)
    {
        var items = row.Children.ToArray();
        row.Children.Clear();
        var panel = new ButtonWrap { HorizontalSpacing = Space.S3, VerticalSpacing = Space.S2 };
        foreach (var e in items) panel.Children.Add(e);
        return panel;
    }
}

/// <summary>왼쪽부터 채우고 넘치면 다음 줄로 (단추 줄용 단순 흐름 배치).</summary>
public sealed class ButtonWrap : Panel
{
    public double HorizontalSpacing { get; set; }
    public double VerticalSpacing { get; set; }

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size available)
    {
        double x = 0, y = 0, line = 0, width = 0;
        foreach (var c in Children)
        {
            c.Measure(new Windows.Foundation.Size(available.Width, double.PositiveInfinity));
            var d = c.DesiredSize;
            if (x > 0 && x + d.Width > available.Width) { y += line + VerticalSpacing; x = 0; line = 0; }
            x += d.Width + HorizontalSpacing;
            line = Math.Max(line, d.Height);
            width = Math.Max(width, x - HorizontalSpacing);
        }
        return new Windows.Foundation.Size(double.IsInfinity(available.Width) ? width : Math.Min(width, available.Width), y + line);
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size final)
    {
        double x = 0, y = 0, line = 0;
        foreach (var c in Children)
        {
            var d = c.DesiredSize;
            if (x > 0 && x + d.Width > final.Width) { y += line + VerticalSpacing; x = 0; line = 0; }
            c.Arrange(new Windows.Foundation.Rect(x, y, d.Width, d.Height));
            x += d.Width + HorizontalSpacing;
            line = Math.Max(line, d.Height);
        }
        return final;
    }
}
