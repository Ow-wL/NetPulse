using System.Diagnostics;
using NetPulse.Design.Tokens;

namespace NetPulse.App.Design;

/// <summary>
/// 그리기 부분별 시간 (측정 화면 bench 진단용). bench가 켤 때만 잰다. 구간마다 부분별 횟수·95백분위·최대를 돌려주고 비운다.
/// 프레임 예산을 넘었을 때 어느 부분이 무거운지 보려고 둔다 (M5 bench 1차 실패).
/// </summary>
internal static class RenderProfile
{
    private static readonly Dictionary<string, List<double>> samples = [];
    // 부분마다 시작·끝 시각 (M13 노트북 성능: 긴 프레임 하나에 어느 부분이 겹쳤는지 FramePacer가 맞춰 본다)
    private static readonly List<(string Part, long Start, long End)> events = [];

    public static bool On { get; set; }

    public static void Time(string part, Action action)
    {
        if (!On) { action(); return; }
        long start = Stopwatch.GetTimestamp();
        try { action(); }
        finally
        {
            if (!samples.TryGetValue(part, out var list)) samples[part] = list = [];
            list.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            if (events.Count < BenchTokens.ProfileEventLimit) events.Add((part, start, Stopwatch.GetTimestamp()));
        }
    }

    /// <summary>지금까지 쌓인 부분별 시작·끝 (Stopwatch 시각). 비우지 않는다 (<see cref="Take"/>가 함께 비운다).</summary>
    public static IReadOnlyList<(string Part, long Start, long End)> Events => events;

    public static object Take()
    {
        var result = samples.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
        {
            var v = p.Value.OrderBy(x => x).ToArray();
            return new { part = p.Key, count = v.Length, p95 = v[Math.Min(v.Length - 1, (int)Math.Ceiling(v.Length * 0.95) - 1)], max = v[^1], total = v.Sum() };
        }).ToArray();
        samples.Clear();
        events.Clear();
        return result;
    }
}
