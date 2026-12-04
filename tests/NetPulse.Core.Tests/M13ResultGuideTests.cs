using System.Net;
using System.Text.Json.Nodes;
using NetPulse.Core.Analysis;
using NetPulse.Core.Measurement;
using NetPulse.Core.Presentation;
using NetPulse.Core.Records;
using NetPulse.Core.Statistics;
using NetPulse.Core.Targets;

namespace NetPulse.Core.Tests;

/// <summary>
/// 결과 요약 (M13 설계 C2): 관측 문장(원인 단정 없음), 큰 숫자 셋, 렉 순간과 관측 잇기, 상황별 다음 확인 둘 이하,
/// 인터넷 쪽에서 여럿이 함께 응답하지 않았을 때만 통신사 문의로 이어 줌, 연결이 아예 없을 때 점검 순서.
/// </summary>
public sealed class M13ResultGuideTests
{
    private static readonly DateTimeOffset W0 = new(2026, 11, 13, 4, 20, 0, TimeSpan.Zero);
    private static readonly Target Router = new("router", "공유기", IPAddress.Parse("192.0.2.254"), TargetRole.Local, null, ProbeMethod.Icmp);
    private static readonly Target ExtA = new("a", "A", IPAddress.Parse("198.51.100.1"), TargetRole.External, "A사", ProbeMethod.Icmp);
    private static readonly Target ExtB = new("b", "B", IPAddress.Parse("203.0.113.1"), TargetRole.External, "B사", ProbeMethod.Icmp);

    private static RecordHeader Header() => new("m", 0, "t", W0, 540, [Router, ExtA, ExtB], 1000, 800, 600_000, "primary", ExpectedConnection.Any);

    private static IEnumerable<JsonObject> Routes() => new[] { "router", "a", "b" }.Select(t => new JsonObject
    {
        ["id"] = "m", ["type"] = "route", ["round"] = 0, ["at"] = 0, ["wall"] = RecordSchema.Iso(W0), ["target"] = t,
        ["status"] = "ok", ["interfaceIndex"] = 7, ["kind"] = "wired",
    });

    private static JsonObject Mark(string id, long atMs) => new()
    {
        ["id"] = "m", ["type"] = SymptomMarks.MarkType, ["mark"] = id, ["round"] = atMs / 1000, ["at"] = atMs, ["wall"] = RecordSchema.Iso(W0.AddMilliseconds(atMs)),
    };

    private static ResultGuideView Guide(string router, string a, string b, params JsonObject[] marks)
    {
        var rounds = M7RecordViewTests.Build(router, a, b);
        var events = Routes().Concat(marks).ToArray();
        var record = new MeasurementRecord(RecordStatus.Ok, null, Header(), rounds, [], events, null, EndReason.Completed,
            new DamageCounts(0, 0, 0, 0, 0, 0, 0, 0, 0), [], null, null);
        var analysis = MeasurementAnalysis.Analyze(record.Header!, record.Rounds, record.Gaps, record.Events, record.Summary);
        var stats = StatsCalculator.Compute(rounds, ["router", "a", "b"], []);
        var m = SymptomMarks.FromEvents(events).Marks;
        return ResultGuide.Build(record.Header!, rounds, analysis, stats, m);
    }

    private static string Ok(int n) => new('o', n);
    private static string Lost(int n) => new('x', n);

    /// <summary>원인을 단정하는 말이 없다 (통신사 탓·고장·원인은 등).</summary>
    private static void NoBlame(ResultGuideView g)
    {
        var all = string.Join(" ", new[] { g.Headline, g.Limits }.Concat(g.Observations).Concat(g.Checks.Select(c => c.Title + " " + c.Body)).Concat(g.Marks.Select(m => m.Text)));
        foreach (var word in new[] { "통신사 장애", "통신사 문제", "고장", "원인은", "때문에", "탓" }) Assert.DoesNotContain(word, all);
    }

    [Fact]
    public void InternetSideOutageIsDescribedAsObservationAndLeadsToIspSummary()
    {
        // 공유기는 응답, 외부 둘이 15초 함께 무응답
        var g = Guide(Ok(150), Ok(60) + Lost(15) + Ok(75), Ok(60) + Lost(15) + Ok(75));
        Assert.Contains("공유기는 응답했고 인터넷 쪽 대상들이 함께 응답하지 않은 순간이 1번", g.Headline);
        Assert.True(g.SuggestIsp);
        Assert.Contains(g.Checks, c => c.Id == "repeat");
        Assert.True(g.Checks.Count <= 2);
        Assert.Equal("1번", g.Numbers.Single(n => n.Id == "outages").Value);
        Assert.Contains("이상", g.Numbers.Single(n => n.Id == "outages").Note);
        NoBlame(g);
    }

    [Fact]
    public void RouterAlsoSilentPointsToTheHomeSideNotTheIsp()
    {
        var g = Guide(Ok(60) + Lost(15) + Ok(75), Ok(60) + Lost(15) + Ok(75), Ok(60) + Lost(15) + Ok(75));
        Assert.Contains("공유기도, 인터넷 쪽 대상들도 함께 응답하지 않은", g.Headline);
        Assert.False(g.SuggestIsp);   // 원인을 못 가렸으면 통신사 지목부터 하지 않는다
        Assert.Equal("router", g.Checks[0].Id);
        NoBlame(g);
    }

    [Fact]
    public void SingleTargetIsNotTreatedAsAnOutage()
    {
        var g = Guide(Ok(150), Ok(60) + Lost(15) + Ok(75), Ok(150));
        Assert.Contains(g.Observations, o => o.Contains("대상 하나만", StringComparison.Ordinal) && o.Contains("그 대상 쪽", StringComparison.Ordinal));
        Assert.False(g.SuggestIsp);
        Assert.Equal("0번", g.Numbers.Single(n => n.Id == "outages").Value);
        Assert.Contains(g.Checks, c => c.Id == "single");
    }

    [Fact]
    public void QuietMeasurementSaysSoAndSuggestsMarking()
    {
        var g = Guide(Ok(150), Ok(150), Ok(150));
        Assert.Contains("관측되지 않았습니다", g.Headline);
        Assert.Equal("10 ms", g.Numbers.Single(n => n.Id == "usual").Value);
        Assert.NotNull(g.Numbers.Single(n => n.Id == "spiky").Value);
        Assert.Contains(g.Checks, c => c.Id == "mark");
        Assert.Empty(g.Marks);
        Assert.Contains("게임 서버는 재지 않습니다", g.Limits);
    }

    [Fact]
    public void MarkNearAnOutageIsExplainedAndMarkInQuietTimeIsNot()
    {
        // 60~74초 인터넷 쪽 무응답. 표시 하나는 65초(안), 하나는 130초(밖)
        var g = Guide(Ok(150), Ok(60) + Lost(15) + Ok(75), Ok(60) + Lost(15) + Ok(75), Mark("k1", 65_000), Mark("k2", 130_000));
        Assert.Equal(2, g.Marks.Count);
        Assert.True(g.Marks[0].Explained);
        Assert.Contains("공유기는 응답했고", g.Marks[0].Text);
        Assert.False(g.Marks[1].Explained);
        Assert.Contains("이 측정으로는 그 렉의 원인을 볼 수 없습니다", g.Marks[1].Text);
        Assert.Equal("13:21:05", g.Marks[0].Clock);   // 기록의 시간대(+9시간)로
        Assert.True(g.Checks.Count <= 2);
        NoBlame(g);
    }

    [Fact]
    public void NoTargetEverAnsweredGivesTheOfflineChecklistOnly()
    {
        var g = Guide(Lost(150), Lost(150), Lost(150));
        Assert.Contains("인터넷 연결이 아예 없는", g.Headline);
        Assert.Single(g.Checks);
        Assert.Equal("offline", g.Checks[0].Id);
        Assert.Contains("비행기 모드", g.Checks[0].Body);
        Assert.False(g.SuggestIsp);
    }

    [Fact]
    public void ShortMeasurementAsksForALongerOne()
    {
        var g = Guide(Ok(20), Ok(20), Ok(20));
        Assert.Contains(g.Checks, c => c.Id == "longer");
    }

    [Fact]
    public void IspSummaryHasObservationsAndAQuestionButNoAddressesOrBlame()
    {
        var rounds = M7RecordViewTests.Build(Ok(150), Ok(60) + Lost(15) + Ok(75), Ok(60) + Lost(15) + Ok(75));
        var events = Routes().ToArray();
        var record = new MeasurementRecord(RecordStatus.Ok, null, Header(), rounds, [], events, null, EndReason.Completed,
            new DamageCounts(0, 0, 0, 0, 0, 0, 0, 0, 0), [], null, null);
        var analysis = MeasurementAnalysis.Analyze(record.Header!, record.Rounds, record.Gaps, record.Events, record.Summary);
        var guide = ResultGuide.For(record, analysis)!;
        Assert.True(guide.SuggestIsp);
        var text = IspSummary.Text(record, analysis, guide);
        Assert.Contains("공유기는 응답했고", text);
        Assert.Contains("13:21:00", text);                       // 끊긴 시각 (기록 시간대)
        Assert.Contains("점검해 주실 수 있을까요?", text);
        Assert.Contains("(직접 적어 주세요)", text);
        foreach (var leak in new[] { "192.0.2.254", "198.51.100.1", "203.0.113.1", "A사", "B사" }) Assert.DoesNotContain(leak, text);
        foreach (var blame in new[] { "통신사 장애", "통신사 문제", "고장", "탓" }) Assert.DoesNotContain(blame, text);
        Assert.Equal(["KT", "SK브로드밴드", "LG U+"], IspSummary.Contacts.Select(c => c.Company).ToArray());
    }

    [Theory]
    [InlineData(0, "0초")]
    [InlineData(59_999, "59초")]
    [InlineData(754_000, "12분 34초")]
    [InlineData(3_600_000, "1시간")]
    public void DurationsAreFloored(long ms, string text) => Assert.Equal(text, ResultGuide.Duration(ms));
}
