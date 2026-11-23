using NetPulse.Design.Settings;
using NetPulse.Design.Tokens;

namespace NetPulse.Design.Tests;

/// <summary>앱 글자 크기를 바꾸는 시험은 전역 배율을 건드리므로 다른 시험과 동시에 돌리지 않는다.</summary>
[CollectionDefinition("TextScale", DisableParallelization = true)]
public sealed class TextScaleCollection;

/// <summary>글자 크기 (M13 설계 D): 기본 크기 상향, 앱 글자 크기 3단계, 그림 안 글자 상한, 설정 저장.</summary>
[Collection("TextScale")]
public sealed class M13TextSizeTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "clutchlink-textsize-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        Typography.SetScale(1.0);
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void BaseSizesAreRaised()
    {
        Typography.SetScale(1.0);
        Assert.Equal(15, Typography.Body.Size);
        Assert.Equal(14, Typography.Label.Size);
        Assert.Equal(13.5, Typography.Caption.Size);
        Assert.Equal(22, Typography.Headline.Size);   // 제목은 그대로
        Assert.Equal(30, Typography.Title.Size);
        Assert.Equal(52, Typography.Display.Size);
    }

    [Fact]
    public void BodyLabelCaptionUseAutomaticLineHeight()
    {
        Assert.True(Typography.BaseBody.AutoLine);
        Assert.True(Typography.BaseLabel.AutoLine);
        Assert.True(Typography.BaseCaption.AutoLine);
        Assert.False(Typography.BaseDisplay.AutoLine);   // 숫자 굴림이 고정 줄 높이를 쓴다
    }

    [Theory]
    [InlineData(1.0, 15, 14)]
    [InlineData(1.15, 17.25, 16.1)]
    [InlineData(1.3, 19.5, 18.2)]
    public void AppScaleMultipliesTextTokens(double scale, double body, double label)
    {
        Typography.SetScale(scale);
        Assert.Equal(scale, Typography.Scale);
        Assert.Equal(body, Typography.Body.Size, 2);
        Assert.Equal(label, Typography.Label.Size, 2);
        Assert.InRange(Typography.Caption.Size, 13.5 * scale - 0.01, 13.5 * scale + 0.01);
        Assert.InRange(Typography.Headline.Size, 22 * scale - 0.01, 22 * scale + 0.01);
        Assert.Equal(52, Typography.Display.Size);   // 고리 안 큰 숫자는 따르지 않는다
        double fig = 13.5 * Math.Min(scale, Typography.FigureScaleCap);
        Assert.InRange(Typography.FigureCaption.Size, fig - 0.01, fig + 0.01);
        Assert.Equal(Typography.Body.Size, Typography.All.Single(s => s.Name == "body").Size);
    }

    [Fact]
    public void UnknownScaleFallsBackToNormal()
    {
        Typography.SetScale(2.0);
        Assert.Equal(1.0, Typography.Scale);
        Assert.Equal(15, Typography.Body.Size);
    }

    [Theory]
    [InlineData(TextSize.Normal, "normal", 1.0)]
    [InlineData(TextSize.Large, "large", 1.15)]
    [InlineData(TextSize.Larger, "larger", 1.3)]
    public void TextSizeKeysAndFactorsMatchTheScales(TextSize size, string key, double factor)
    {
        Assert.Equal(key, TextSizes.Key(size));
        Assert.Equal(size, TextSizes.Parse(key));
        Assert.Equal(factor, TextSizes.Factor(size));
        Assert.Contains(factor, Typography.Scales);
    }

    [Fact]
    public void TextSizeIsSavedAndRead()
    {
        Directory.CreateDirectory(folder);
        var s = SettingsFile.Default with { Look = AppSettings.Default with { TextSize = TextSize.Larger } };
        File.WriteAllText(Path.Combine(folder, SettingsFormat.FileName), SettingsFormat.Serialize(s));
        var load = SettingsFormat.Load(folder);
        Assert.Equal(SettingsLoadStatus.Loaded, load.Status);
        Assert.Empty(load.Repaired);
        Assert.Equal(TextSize.Larger, load.Settings.Look.TextSize);
    }

    [Fact]
    public void OldFileWithoutTextSizeIsNormalAndNotRepaired()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, SettingsFormat.FileName), """
            {"version": 2,
             "look": {"theme": "light", "aurora": false, "reduceEffects": false, "reduceMotion": false},
             "resident": {"closeToTray": true, "notifyDropout": true, "notifyRecovered": false, "notifyFinished": true, "trayHintShown": false},
             "records": {"folder": null, "extraFolders": [], "move": null},
             "diagnosis": {"tcpTargets": null, "domains": null}}
            """);
        var load = SettingsFormat.Load(folder);
        Assert.Equal(TextSize.Normal, load.Settings.Look.TextSize);
        Assert.DoesNotContain("look.textSize", load.Repaired);
        Assert.Equal(ThemePreference.Light, load.Settings.Look.Theme);
    }

    [Fact]
    public void WrongTextSizeIsRepairedToNormal()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, SettingsFormat.FileName), """
            {"version": 2,
             "look": {"theme": "dark", "aurora": false, "reduceEffects": false, "reduceMotion": false, "textSize": "huge"},
             "resident": {"closeToTray": true, "notifyDropout": true, "notifyRecovered": false, "notifyFinished": true, "trayHintShown": false},
             "records": {"folder": null, "extraFolders": [], "move": null},
             "diagnosis": {"tcpTargets": null, "domains": null}}
            """);
        var load = SettingsFormat.Load(folder);
        Assert.Equal(TextSize.Normal, load.Settings.Look.TextSize);
        Assert.Contains("look.textSize", load.Repaired);
    }
}
