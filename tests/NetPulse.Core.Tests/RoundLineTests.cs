using NetPulse.Core.Records;

namespace NetPulse.Core.Tests;

/// <summary>회차 줄 판정 (M7 UI 시험 1차: JsonDocument로 바꾼 뒤에도 같은 판정, 예외로 새던 줄은 깨진 줄로).</summary>
public sealed class RoundLineTests
{
    private static readonly HashSet<string> Targets = ["a", "b"];

    [Theory]
    [InlineData("{\"id\":\"m\",\"id\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"results\":[]}")]       // 같은 이름 속성: 예전에는 ArgumentException이 새어 기록 전체를 못 읽을 수 있었다
    [InlineData("{\"id\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"results\":[]}")]    // wall 없음: 예전에는 ArgumentNullException
    [InlineData("{\"id\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"results\":[{\"t\":\"a\",\"t\":\"a\",\"s\":\"lost\"}]}")]
    [InlineData("[1]")]
    [InlineData("{")]
    public void BrokenLinesAreCountedAsMalformedInsteadOfThrowing(string line) =>
        Assert.Equal(RecordSchema.LineProblem.Malformed, RecordSchema.ParseRound(line, "m", Targets).Problem);

    [Fact]
    public void AResultWithoutATargetIsAnUnknownTargetAsBefore() =>
        Assert.Equal(RecordSchema.LineProblem.UnknownTarget, RecordSchema.ParseRound("{\"id\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"results\":[{\"s\":\"lost\"}]}", "m", Targets).Problem);

    [Fact]
    public void AGoodLineKeepsEveryValueAndNullCountsAsAbsent()
    {
        var (r, p) = RecordSchema.ParseRound("{\"id\":\"m\",\"r\":1,\"due\":0,\"at\":5,\"wall\":\"2026-11-15T00:00:00+09:00\",\"gap\":null,\"results\":[{\"t\":\"a\",\"s\":\"ok\",\"ms\":1.5},{\"t\":\"b\",\"s\":\"error\",\"e\":\"x\"}]}", "m", Targets);
        Assert.Equal(RecordSchema.LineProblem.None, p);
        Assert.NotNull(r);
        Assert.Equal((1L, 0L, 5L, false, 0L), (r.Round, r.DueMs, r.AtMs, r.Gap, r.Skipped));
        Assert.Equal(1.5, r.Results[0].RttMs);
        Assert.Equal("x", r.Results[1].Error);
    }

    // M13 할당 줄이기 (GPT 검토): 속성 이름 중복을 문자열 없이 가리는 길과 예전 길이 같은 판정을 내는지
    [Theory]
    [InlineData("{\"id\":\"m\",\"\\u0069d\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"results\":[]}", RecordSchema.LineProblem.Malformed)]   // 이스케이프한 같은 이름(id)
    [InlineData("{\"id\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"x\":1,\"x\":2,\"results\":[]}", RecordSchema.LineProblem.Malformed)]   // 모르는 이름이 둘
    [InlineData("{\"id\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"results\":[{\"t\":\"a\",\"\\u0074\":\"a\",\"s\":\"lost\"}]}", RecordSchema.LineProblem.Malformed)]   // 결과의 이스케이프한 같은 이름(t)
    [InlineData("{\"id\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"results\":[{\"t\":\"a\",\"s\":\"lost\"},{\"t\":\"a\",\"s\":\"lost\"}]}", RecordSchema.LineProblem.BadCombination)]   // 같은 대상 결과 둘
    [InlineData("{\"id\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"results\":[{\"t\":\"a\",\"s\":\"lost\"},{\"t\":\"a\",\"s\":\"lost\"},{\"t\":\"z\",\"s\":\"lost\"}]}", RecordSchema.LineProblem.UnknownTarget)]   // 같은 대상 둘 뒤에 모르는 대상
    public void NameAndTargetChecksKeepTheirVerdicts(string line, RecordSchema.LineProblem expected) =>
        Assert.Equal(expected, RecordSchema.ParseRound(line, "m", Targets).Problem);

    [Theory]
    [InlineData("{\"id\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"x\":1,\"results\":[{\"t\":\"a\",\"s\":\"lost\",\"y\":2}]}")]   // 모르는 이름 하나씩은 무시
    [InlineData("{\"id\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"ID\":\"m\",\"results\":[]}")]   // 대소문자가 다른 이름은 다른 이름
    [InlineData("{\"\\u0069d\":\"m\",\"r\":1,\"due\":0,\"at\":0,\"wall\":\"2026-11-15T00:00:00+09:00\",\"results\":[{\"\\u0074\":\"a\",\"s\":\"lost\"}]}")]   // 이스케이프한 이름 하나는 그 이름
    public void UnknownOrEscapedSingleNamesStillRead(string line) =>
        Assert.Equal(RecordSchema.LineProblem.None, RecordSchema.ParseRound(line, "m", Targets).Problem);
}
