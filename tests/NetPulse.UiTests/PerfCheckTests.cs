using System.Text.Json;
using NetPulse.Design.Tokens;

namespace NetPulse.UiTests;

/// <summary>
/// 성능 판정의 긴 간격 미루기 (M13 사용자 결정 "2/3 판정으로 진행", DECISIONS "M13 기록 화면 후반 2/3 판정").
/// 앱을 띄우지 않는다. 지금 프로필의 상한을 읽어 그 바로 위·아래 값으로 판정한다.
/// </summary>
public class PerfCheckTests
{
    private static JsonElement Segment(double max, int longGaps) => JsonDocument.Parse(JsonSerializer.Serialize(new
    {
        Segment = "records-switch", Hz = 60.0, RefreshSource = "test", RefreshChanged = false,
        P95 = 20.0, Max = max, LongGaps = longGaps, Over33 = longGaps, Missed = 0,
    })).RootElement;

    private static (double Max, int Gaps) Caps()
    {
        var l = FrameContract.For(Perf.Profile, 60.0);
        return (l.TransitionMax, l.TransitionLongGaps);
    }

    private static bool Flag(object verdict, string name) => (bool)verdict.GetType().GetProperty(name)!.GetValue(verdict)!;

    [Fact]
    public void LongGapsOnlyAreDeferredWhenAsked()
    {
        var (max, gaps) = Caps();
        var problems = new List<string>();
        var v = Perf.Check(Segment(max - 1, gaps + 1), PerfKind.Transition, problems, deferLongGaps: true);
        Assert.Empty(problems);
        Assert.False(Flag(v, "pass"));
        Assert.True(Flag(v, "deferred"));
    }

    [Fact]
    public void LongGapsFailWithoutDeferral()
    {
        var (max, gaps) = Caps();
        var problems = new List<string>();
        var v = Perf.Check(Segment(max - 1, gaps + 1), PerfKind.Transition, problems);
        Assert.Single(problems);
        Assert.False(Flag(v, "pass"));
        Assert.False(Flag(v, "deferred"));
    }

    [Fact]
    public void MaxOverCapIsNeverDeferred()
    {
        var (max, gaps) = Caps();
        var problems = new List<string>();
        var v = Perf.Check(Segment(max + 1, gaps + 1), PerfKind.Transition, problems, deferLongGaps: true);
        Assert.Single(problems);
        Assert.False(Flag(v, "deferred"));
    }

    [Fact]
    public void WithinBudgetIsNotDeferred()
    {
        var (max, gaps) = Caps();
        var problems = new List<string>();
        var v = Perf.Check(Segment(max - 1, gaps), PerfKind.Transition, problems, deferLongGaps: true);
        Assert.Empty(problems);
        Assert.True(Flag(v, "pass"));
        Assert.False(Flag(v, "deferred"));
    }
}
