using System.Globalization;
using NetPulse.Core.Analysis;
using NetPulse.Core.Records;
using NetPulse.Core.Targets;

namespace NetPulse.Core.Presentation;

/// <summary>통신사 연락처 하나 (공식 고객지원 페이지에서 확인한 것만, <see cref="IspSummary.CheckedOn"/>).</summary>
public sealed record IspContact(string Company, string Number, string Note);

/// <summary>
/// 통신사에 문의할 때 쓸 요약 (M13 설계 C2, 과제 시험 5). 전화로 읽거나 문의창에 붙일 짧은 글.
/// <list type="bullet">
/// <item>관측만 적는다. 통신사 책임·원인을 단정하지 않고 "점검할 수 있나요?"로 묻는다.</item>
/// <item>주소·어댑터 이름·네트워크 이름은 넣지 않는다 (대상은 "공유기"·"인터넷 쪽 대상"으로만).</item>
/// <item>다른 기기 여부·이미 해 본 확인은 앱이 모르므로 사용자가 채울 자리로 둔다.</item>
/// </list>
/// </summary>
public static class IspSummary
{
    /// <summary>연락처를 공식 페이지에서 확인한 날. 공개 직전에 다시 확인한다 (DECISIONS).</summary>
    public const string CheckedOn = "2026-11-23";

    public static readonly IReadOnlyList<IspContact> Contacts =
    [
        new("KT", "100", "휴대폰에서는 지역번호 + 100 또는 080-000-9999"),
        new("SK브로드밴드", "106", ""),
        new("LG U+", "101", ""),
    ];

    /// <summary>끊긴 시각을 이만큼까지 적는다 (긴 측정에서 글이 길어지지 않게).</summary>
    public const int MaxTimes = 5;

    public static string Text(MeasurementRecord record, AnalysisResult analysis, ResultGuideView guide)
    {
        var h = record.Header!;
        var offset = TimeSpan.FromMinutes(h.UtcOffsetMinutes);
        var ko = CultureInfo.GetCultureInfo("ko-KR");
        long span = record.Rounds.Count == 0 ? 0 : record.Rounds[^1].AtMs - record.Rounds[0].AtMs + h.IntervalMs;
        string connection = h.Expected switch { ExpectedConnection.Wired => "유선(랜선)", ExpectedConnection.Wireless => "Wi‑Fi", _ => "유선/Wi‑Fi (직접 적어 주세요)" };
        var wall = record.Rounds.ToDictionary(r => r.Round, r => r.Wall);
        var outages = analysis.Episodes.SelectMany(e => e.Parts)
            .Where(p => p.Verdict is Verdict.LinkDown or Verdict.ExternalOutage && wall.ContainsKey(p.FirstRound))
            .OrderBy(p => p.FirstRound).ToArray();
        var times = outages.Take(MaxTimes).Select(p => $"{wall[p.FirstRound].ToOffset(offset).ToString("HH:mm:ss", CultureInfo.InvariantCulture)}(약 {ResultGuide.Duration(p.MinDurationMs)} 이상)");
        var lines = new List<string>
        {
            "인터넷이 끊기는 문제로 문의드립니다.",
            $"· 측정: {h.StartedAt.ToOffset(offset).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}부터 {ResultGuide.Duration(span)}, 연결: {connection}",
        };
        foreach (var o in guide.Observations) lines.Add("· 관측: " + o);
        if (outages.Length > 0)
            lines.Add($"· 끊긴 시각: {string.Join(", ", times)}" + (outages.Length > MaxTimes ? $" 외 {(outages.Length - MaxTimes).ToString(ko)}번" : ""));
        lines.Add("· 같은 때 다른 기기(휴대폰 등)도 끊겼는지: (직접 적어 주세요)");
        lines.Add("· 이미 해 본 것: (예: 공유기 전원 껐다 켜기, 랜선 다시 꽂기 — 직접 적어 주세요)");
        lines.Add("회선과 제공 장비(모뎀·공유기) 상태를 점검해 주실 수 있을까요? 측정 리포트 파일도 보내 드릴 수 있습니다.");
        return string.Join(Environment.NewLine, lines);
    }
}
