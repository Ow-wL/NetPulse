using System.Text.Json.Nodes;
using NetPulse.Design.Settings;

namespace NetPulse.Design.Tests;

/// <summary>업데이트 확인 설정 (M13 설계 U4 2절): 아직 묻지 않음이 기본, 저장·읽기, 잘못된 값은 그 값만 비움.</summary>
public sealed class M13UpdatePrefsTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "clutchlink-updateprefs-" + Guid.NewGuid().ToString("N")[..8]);

    public M13UpdatePrefsTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private SettingsLoad RoundTrip(SettingsFile s)
    {
        File.WriteAllText(Path.Combine(folder, SettingsFormat.FileName), SettingsFormat.Serialize(s));
        return SettingsFormat.Load(folder);
    }

    [Fact]
    public void NotAskedYetIsTheDefaultAndOldFilesStayNotAsked()
    {
        Assert.Null(SettingsFile.Default.UpdateOrDefault.Check);
        var load = RoundTrip(SettingsFile.Default);
        Assert.Null(load.Settings.UpdateOrDefault.Check);
        Assert.Empty(load.Repaired);
        // update 칸이 없는 옛 파일 (M13 이전)
        var node = JsonNode.Parse(SettingsFormat.Serialize(SettingsFile.Default))!.AsObject();
        node.Remove("update");
        File.WriteAllText(Path.Combine(folder, SettingsFormat.FileName), node.ToJsonString());
        var old = SettingsFormat.Load(folder);
        Assert.Null(old.Settings.UpdateOrDefault.Check);
        Assert.Empty(old.Repaired);
    }

    [Fact]
    public void AnswersAndAFoundReleaseRoundTrip()
    {
        var prefs = new UpdatePrefs(true, "2026-11-26T12:00:00+09:00", "2026-11-26T12:00:30+09:00", null,
            new UpdateFound("1.2.0", "v1.2.0", "Ow-wL", "NetPulse", true, 49_000_000), "1.1.5");
        var load = RoundTrip(SettingsFile.Default with { Update = prefs });
        Assert.Equal(prefs, load.Settings.UpdateOrDefault);
        Assert.Empty(load.Repaired);
        var off = RoundTrip(SettingsFile.Default with { Update = UpdatePrefs.Default with { Check = false, AskedAt = "2026-11-26T12:00:00+09:00" } });
        Assert.False(off.Settings.UpdateOrDefault.Check);
    }

    [Theory]
    [InlineData("check", "\"yes\"", "update.check")]
    [InlineData("lastCheckAt", "\"어제\"", "update.lastCheckAt")]
    [InlineData("skipped", "\"v1.2\"", "update.skipped")]
    [InlineData("found", "{\"version\":\"1.2.0\",\"tag\":\"v9.9.9\",\"owner\":\"Ow-wL\",\"repo\":\"NetPulse\",\"ready\":true}", "update.found")]
    [InlineData("found", "{\"version\":\"1.2.0\",\"tag\":\"v1.2.0\",\"owner\":\"..\",\"repo\":\"NetPulse\",\"ready\":true}", "update.found")]
    [InlineData("found", "{\"version\":\"1.2.0\",\"tag\":\"v1.2.0\",\"owner\":\"a/b\",\"repo\":\"NetPulse\",\"ready\":true}", "update.found")]
    [InlineData("found", "\"1.2.0\"", "update.found")]
    public void ABadValueIsDroppedAlone(string field, string json, string repaired)
    {
        var good = new UpdatePrefs(true, "2026-11-26T12:00:00+09:00", null, null, null, null);
        var node = JsonNode.Parse(SettingsFormat.Serialize(SettingsFile.Default with { Update = good }))!.AsObject();
        node["update"]![field] = JsonNode.Parse(json);
        File.WriteAllText(Path.Combine(folder, SettingsFormat.FileName), node.ToJsonString());
        var load = SettingsFormat.Load(folder);
        Assert.Contains(repaired, load.Repaired);
        var u = load.Settings.UpdateOrDefault;
        if (field != "check") Assert.True(u.Check);   // 다른 값은 그대로
        Assert.Equal("2026-11-26T12:00:00+09:00", u.AskedAt);
    }
}
