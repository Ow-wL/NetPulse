using System.Globalization;
using NetPulse.Core.Analysis;
using NetPulse.Core.Measurement;
using NetPulse.Core.Records;
using NetPulse.Core.Statistics;
using NetPulse.Core.Targets;

namespace NetPulse.Core.Presentation;

/// <summary>결과 요약의 큰 숫자 하나 (M13 설계 C2). Value가 null이면 "—"로 그린다.</summary>
public sealed record KeyNumber(string Id, string Label, string? Value, string Note);

/// <summary>렉 순간 표시 하나와 그 전후에 관측된 것.</summary>
public sealed record MarkNote(string Mark, DateTimeOffset Wall, string Clock, string Text, bool Explained);

/// <summary>다음 확인 하나 (근거가 있는 것만, 효과를 약속하지 않음).</summary>
public sealed record NextCheck(string Id, string Title, string Body);

/// <summary>
/// 결과 요약 (M13 설계 C2, 과제 시험 2·4·8): 관측 문장, 큰 숫자 셋, 렉 순간과 관측 잇기, 다음 확인 한두 개, 한계.
/// <see cref="SuggestIsp"/>는 인터넷 쪽에서 여러 대상이 함께 응답하지 않은 일이 있었을 때만 참 (통신사 문의 요약으로 이어 줌).
/// </summary>
public sealed record ResultGuideView(
    string Headline,
    IReadOnlyList<string> Observations,
    IReadOnlyList<KeyNumber> Numbers,
    IReadOnlyList<MarkNote> Marks,
    IReadOnlyList<NextCheck> Checks,
    string Limits,
    bool SuggestIsp);

/// <summary>
/// 분석 결과를 처음 쓰는 사람이 읽을 요약으로 바꾼다 (M13 설계 C2). 순수 함수.
/// <list type="bullet">
/// <item>문장은 <b>관측</b>만: 무엇이 응답했고 무엇이 응답하지 않았는지. 원인·책임을 단정하지 않는다 (GPT 검토 r1 3).</item>
/// <item>다음 확인은 상황별로 많아야 둘. 5 GHz 전환·모뎀 재시작 같은 처방을 기본으로 두지 않는다. 원인을 못 가렸으면 통신사 지목부터 하지 않는다.</item>
/// <item>외부 대상 하나만 빠진 것은 그 대상 쪽일 수 있다고 먼저 말한다.</item>
/// </list>
/// </summary>
public static class ResultGuide
{
    /// <summary>렉 순간 앞뒤로 함께 보는 시간.</summary>
    public const long MarkWindowMs = 10_000;

    public const string LimitsText =
        "1초마다 잰 결과라 아주 짧은 끊김은 놓칠 수 있고, 응답 없음이 이어진 길이가 게임이 멈춘 시간과 같지는 않습니다. "
        + "게임 서버는 재지 않습니다. 이 요약은 관측한 것을 적은 것이고 원인을 확정하지 않습니다.";

    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    private enum Kind { LinkDown, RouterToo, InternetOnly, InternetUnknownRouter, SingleTarget, Unclear }

    private sealed record Found(Kind Kind, int Count, long LongestMs, string? LinkKind);

    /// <summary>읽은 기록과 그 분석으로 (통계·렉 순간 표시를 여기서 구한다).</summary>
    public static ResultGuideView? For(MeasurementRecord record, AnalysisResult analysis)
    {
        if (record.Header is not { } header) return null;
        // 기록을 읽을 때 같은 입력(회차·헤더의 모든 대상·공백)으로 이미 구한 통계를 쓴다 (RecordView.Detail과 같음).
        // 직접 만든 기록처럼 없을 때만 다시 구한다 (M13 노트북 bench: 최악 기록에서 요약 하나에 111 MB 할당)
        var stats = record.Stats ?? StatsCalculator.Compute(record.Rounds, header.Targets.Select(t => t.Id).ToArray(), record.Gaps);
        var marks = SymptomMarks.FromEvents(record.Events, record.NoteLines).Marks;
        return Build(header, record.Rounds, analysis, stats, marks);
    }

    public static ResultGuideView Build(RecordHeader header, IReadOnlyList<RoundData> rounds, AnalysisResult analysis,
        MeasurementStats stats, IReadOnlyList<SymptomMark> marks)
    {
        var found = Classify(analysis.Episodes.SelectMany(e => e.Parts));
        var observations = new List<string>();
        foreach (var f in found.OrderBy(f => (int)f.Kind)) observations.Add(Sentence(f));
        long latencyRounds = analysis.Coverage.LatencyHighRounds;
        if (latencyRounds > 0)
            observations.Add($"응답은 있었지만 지연이 평소보다 크게 튄 순간이 {latencyRounds.ToString(Ko)}번 있었습니다.");

        bool started = analysis.Grade.Reason == "started-disconnected" || analysis.StartedDisconnected;
        bool insufficient = analysis.Grade.Grade == Grade.Insufficient;
        string headline = started ? "어느 대상도 응답하지 않았습니다. 인터넷 연결이 아예 없는 상태였을 수 있습니다."
            : insufficient ? analysis.Grade.Sentence
            : observations.Count > 0 ? observations[0]
            : "재는 동안 끊김이나 큰 지연이 관측되지 않았습니다.";
        if (observations.Count == 0 && !started) observations.Add("재는 동안 끊김이나 큰 지연이 관측되지 않았습니다.");

        var markNotes = Marks(header, rounds, analysis, marks);
        var checks = Checks(found, latencyRounds > 0, started, insufficient, markNotes, header).Take(2).ToArray();
        bool isp = found.Any(f => f.Kind == Kind.InternetOnly);
        return new ResultGuideView(headline, observations, Numbers(header, analysis, stats), markNotes, checks, LimitsText, isp);
    }

    // ---------------- 관측 분류 ----------------

    private static List<Found> Classify(IEnumerable<SubRun> parts)
    {
        Kind? KindOf(SubRun p) => p.Verdict switch
        {
            Verdict.LinkDown => Kind.LinkDown,
            Verdict.ExternalOutage => p.Candidate.Kind switch
            {
                CandidateKind.AfterRouter => Kind.InternetOnly,
                CandidateKind.PcToRouterOrRouter => Kind.RouterToo,
                _ => Kind.InternetUnknownRouter,
            },
            Verdict.TargetFailure => Kind.SingleTarget,
            Verdict.RouteHold or Verdict.Insufficient => Kind.Unclear,
            _ => null,
        };
        return parts.Select(p => (Part: p, Kind: KindOf(p))).Where(x => x.Kind is not null)
            .GroupBy(x => x.Kind!.Value)
            .Select(g => new Found(g.Key, g.Count(), g.Max(x => x.Part.MinDurationMs),
                g.Select(x => x.Part.Candidate.LinkKind).FirstOrDefault(k => k is not null)))
            .ToList();
    }

    private static string Sentence(Found f)
    {
        string n = f.Count.ToString(Ko), longest = Duration(f.LongestMs);
        return f.Kind switch
        {
            Kind.LinkDown => $"이 PC의 {LinkName(f.LinkKind)} 연결 자체가 끊긴 순간이 {n}번 있었습니다 (가장 길게 {longest} 이상).",
            Kind.RouterToo => $"공유기도, 인터넷 쪽 대상들도 함께 응답하지 않은 순간이 {n}번 있었습니다 (가장 길게 {longest} 이상).",
            Kind.InternetOnly => $"공유기는 응답했고 인터넷 쪽 대상들이 함께 응답하지 않은 순간이 {n}번 있었습니다 (가장 길게 {longest} 이상).",
            Kind.InternetUnknownRouter => $"인터넷 쪽 대상들이 함께 응답하지 않은 순간이 {n}번 있었습니다 (가장 길게 {longest} 이상). 그때 공유기가 응답했는지는 가릴 수 없었습니다.",
            Kind.SingleTarget => $"인터넷 쪽 대상 하나만 응답하지 않은 순간이 {n}번 있었습니다. 그 대상 쪽 문제일 수 있습니다.",
            _ => $"응답이 없었지만 경로가 바뀌었거나 근거가 엇갈려 어디서인지 가릴 수 없는 순간이 {n}번 있었습니다.",
        };
    }

    private static string LinkName(string? kind) => kind switch { "wired" => "유선(랜선)", "wireless" => "Wi‑Fi", _ => "네트워크" };

    // ---------------- 큰 숫자 셋 ----------------

    private static IReadOnlyList<KeyNumber> Numbers(RecordHeader header, AnalysisResult analysis, MeasurementStats stats)
    {
        var externals = header.Targets.Where(t => t.Role == TargetRole.External).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var medians = analysis.Latency.Where(b => externals.Contains(b.TargetId) && b.MedianMs is not null).Select(b => b.MedianMs!.Value).OrderBy(v => v).ToArray();
        double? usual = medians.Length == 0 ? null : medians[medians.Length / 2];
        var p95 = stats.Targets.Where(t => externals.Contains(t.TargetId) && t.P95RttMs is not null).Select(t => t.P95RttMs!.Value).ToArray();
        double? spiky = p95.Length == 0 ? null : p95.Max();
        int count = analysis.Episodes.Count(e => e.Parts.Any(p => p.Verdict is Verdict.LinkDown or Verdict.ExternalOutage));
        long total = analysis.Episodes.SelectMany(e => e.Parts).Where(p => p.Verdict is Verdict.LinkDown or Verdict.ExternalOutage).Sum(p => p.MinDurationMs);
        return
        [
            new("usual", "평소 지연", usual is double u ? PathMapModel.Ms(u) : null, "인터넷 쪽 대상까지 걸린 시간의 가운데 값"),
            new("spiky", "느릴 때", spiky is double s ? PathMapModel.Ms(s) : null, "100번 중 5번은 이보다 느렸습니다"),
            new("outages", "끊긴 횟수", count == 0 ? "0번" : $"{count.ToString(Ko)}번", count == 0 ? "관측된 끊김 없음" : $"합계 {Duration(total)} 이상"),
        ];
    }

    // ---------------- 렉 순간 ----------------

    private static IReadOnlyList<MarkNote> Marks(RecordHeader header, IReadOnlyList<RoundData> rounds, AnalysisResult analysis, IReadOnlyList<SymptomMark> marks)
    {
        if (marks.Count == 0) return [];
        var atByRound = rounds.ToDictionary(r => r.Round, r => r.AtMs);
        var offset = TimeSpan.FromMinutes(header.UtcOffsetMinutes);
        // 표시마다 모든 끊김의 부분 목록·회차 판정을 다시 훑지 않게 한 번만 펼친다 (같은 순서, 결과 같음)
        var allParts = analysis.Episodes.SelectMany(e => e.Parts).ToArray();
        var latencyAt = analysis.Rounds.Where(j => j.Verdict == Verdict.LatencyHigh && atByRound.ContainsKey(j.Round)).Select(j => atByRound[j.Round]).ToArray();
        var result = new List<MarkNote>();
        foreach (var m in marks.OrderBy(m => m.AtMs))
        {
            long from = m.AtMs - MarkWindowMs, to = m.AtMs + MarkWindowMs;
            var near = allParts.Where(p =>
                atByRound.TryGetValue(p.FirstRound, out var a) && atByRound.TryGetValue(p.LastRound, out var b) && a <= to && b >= from).ToArray();
            bool latency = latencyAt.Any(at => at >= from && at <= to);
            string clock = m.Wall.ToOffset(offset).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            string text;
            bool explained = true;
            if (near.Length > 0)
            {
                var kinds = Classify(near);
                text = "그 앞뒤 10초에 " + string.Join(" ", kinds.OrderBy(k => (int)k.Kind).Select(k => Near(k.Kind)));
            }
            else if (latency) text = "그 앞뒤 10초에 응답은 있었지만 지연이 평소보다 크게 튀었습니다.";
            else
            {
                text = "그 앞뒤 10초에는 끊김이나 큰 지연이 관측되지 않았습니다. 이 측정으로는 그 렉의 원인을 볼 수 없습니다 (게임 서버 쪽이거나 네트워크 밖 렉일 수 있음).";
                explained = false;
            }
            result.Add(new MarkNote(m.Mark, m.Wall, clock, text, explained));
        }
        return result;
    }

    private static string Near(Kind k) => k switch
    {
        Kind.LinkDown => "이 PC의 연결 자체가 끊겼습니다.",
        Kind.RouterToo => "공유기도 인터넷 쪽 대상들도 응답하지 않았습니다.",
        Kind.InternetOnly => "공유기는 응답했고 인터넷 쪽 대상들이 응답하지 않았습니다.",
        Kind.InternetUnknownRouter => "인터넷 쪽 대상들이 응답하지 않았습니다.",
        Kind.SingleTarget => "인터넷 쪽 대상 하나만 응답하지 않았습니다.",
        _ => "응답이 없었지만 어디서인지 가릴 수 없었습니다.",
    };

    // ---------------- 다음 확인 ----------------

    private static IEnumerable<NextCheck> Checks(List<Found> found, bool latency, bool started, bool insufficient, IReadOnlyList<MarkNote> marks, RecordHeader header)
    {
        if (started)
        {
            yield return Offline;
            yield break;
        }
        var kinds = found.Select(f => f.Kind).ToHashSet();
        if (kinds.Contains(Kind.LinkDown))
        {
            var link = found.First(f => f.Kind == Kind.LinkDown).LinkKind ?? (header.Expected == ExpectedConnection.Wired ? "wired" : header.Expected == ExpectedConnection.Wireless ? "wireless" : null);
            yield return link == "wired"
                ? new("link-wired", "랜선 연결 확인", "랜선을 양쪽 끝까지 다시 꽂거나 다른 케이블·공유기 포트로 바꾼 뒤, 같은 설정으로 다시 재서 비교해 보세요.")
                : new("link-wifi", "Wi‑Fi 연결 확인", "같은 때 휴대폰 같은 다른 기기도 Wi‑Fi가 끊겼는지 보세요. 할 수 있으면 공유기 가까운 자리나 랜선으로 한 번 다시 재서 비교해 보세요.");
        }
        if (kinds.Contains(Kind.RouterToo))
            yield return new("router", "공유기 쪽 확인", "같은 때 다른 기기도 인터넷이 끊겼는지 보세요. Wi‑Fi로 재었다면 랜선으로 한 번 다시 재서 비교하면 무선 구간인지 가릴 수 있습니다.");
        if (kinds.Contains(Kind.InternetOnly))
            yield return new("repeat", "반복되는지 확인", "같은 일이 다른 시간에도, 다른 기기에서도 생기는지 보세요. 반복되면 계약한 인터넷 업체(통신사)에 문의할 근거가 됩니다. 리포트 화면에 문의할 때 쓸 요약이 있습니다.");
        if (kinds.Contains(Kind.SingleTarget) && kinds.Count == 1)
            yield return new("single", "다른 대상과 같이 보기", "대상 하나만 응답하지 않은 것은 그 대상 쪽 문제일 수 있습니다. 같은 시각 다른 대상들이 응답했는지 타임라인에서 보세요.");
        if (latency)
            yield return new("latency", "지연이 튈 때 확인", "그때 같은 네트워크에서 다운로드·영상 시청·업데이트가 있었는지 보세요. Wi‑Fi라면 랜선으로 한 번 다시 재서 비교해 보세요.");
        if (insufficient)
            yield return new("longer", "더 길게 재기", "판단할 관측이 모자랍니다. 10분 이상, PC가 절전에 들어가지 않게 두고 다시 재 보세요.");
        if (marks.Any(m => !m.Explained))
            yield return new("unexplained", "네트워크 밖도 보기", "표시한 렉 순간에 네트워크 문제가 보이지 않았습니다. 게임 서버 상태 공지를 확인하거나, 화면 버벅임(프레임)·입력 지연처럼 네트워크가 아닌 렉인지 보세요.");
        if (marks.Count == 0)
            yield return new("mark", "다음엔 렉 순간 표시", "게임 중 렉을 느끼면 [렉 순간 표시](Ctrl+M)를 눌러 두세요. 그 순간에 무엇이 관측됐는지 여기에 보입니다.");
    }

    /// <summary>연결이 아예 없을 때 인터넷 없이 따라 할 점검 순서 (과제 8).</summary>
    public static readonly NextCheck Offline = new("offline", "연결부터 확인",
        "1) 작업 표시줄의 네트워크 아이콘에서 Wi‑Fi가 켜져 있고 비행기 모드가 꺼져 있는지 봅니다. 2) 랜선이면 PC와 공유기 양쪽에 꽂혀 있는지 봅니다. "
        + "3) 휴대폰 같은 다른 기기도 같은 공유기에서 인터넷이 안 되는지 봅니다. 다른 기기도 안 되면 공유기·인터넷 쪽, 이 PC만 안 되면 이 PC의 연결 쪽부터 봅니다.");

    /// <summary>"12분 34초" (버림, "○ 이상"에 쓴다).</summary>
    public static string Duration(long ms)
    {
        long s = Math.Max(0, ms) / 1000;
        if (s < 60) return $"{s}초";
        if (s < 3600) return s % 60 == 0 ? $"{s / 60}분" : $"{s / 60}분 {s % 60}초";
        long m = s / 60;
        return m % 60 == 0 ? $"{m / 60}시간" : $"{m / 60}시간 {m % 60}분";
    }
}
