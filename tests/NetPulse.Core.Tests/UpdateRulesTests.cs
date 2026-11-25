using NetPulse.Core.Update;

namespace NetPulse.Core.Tests;

/// <summary>M13 설계 U4: 업데이트 판 비교·응답 해석·홉 검사·해시 목록·확인 시각.</summary>
public sealed class UpdateRulesTests
{
    private const string Owner = "Ow-wL", Repo = "NetPulse";

    private static string Feed(string tag = "v1.2.0", long id = 454728937, string? apiOwner = null, string? pageOwner = null, string? pageTag = null,
        bool installer = true, bool sums = true, long size = 50_000_000, bool dupInstaller = false, string extra = "") =>
        $$"""
        {"id": {{id}}, "tag_name": "{{tag}}", "draft": false, "prerelease": false,
         "url": "https://api.github.com/repos/{{apiOwner ?? Owner}}/{{Repo}}/releases/{{id}}",
         "html_url": "https://github.com/{{pageOwner ?? Owner}}/{{Repo}}/releases/tag/{{pageTag ?? tag}}",
         "assets": [
           {{(installer ? $$"""{"name": "ClutchLink-{{tag.TrimStart('v')}}-setup.exe", "size": {{size}}},""" : "")}}
           {{(dupInstaller ? $$"""{"name": "ClutchLink-{{tag.TrimStart('v')}}-setup.exe", "size": {{size}}},""" : "")}}
           {{(sums ? """{"name": "SHA256SUMS.txt", "size": 300},""" : "")}}
           {"name": "ClutchLink-{{tag.TrimStart('v')}}-win-x64.zip", "size": 1}
         ]{{extra}}}
        """;

    [Theory]
    [InlineData("v1.2.3", true)]
    [InlineData("v10.0.0", true)]
    [InlineData("1.2.3", false)]      // v 없음
    [InlineData("v1.2", false)]
    [InlineData("v1.2.3.4", false)]
    [InlineData("v01.2.3", false)]    // 앞 0
    [InlineData("v1.2.3-beta", false)]
    [InlineData("v1.2.3+build", false)]   // 빌드 정보가 붙은 태그 (G4 1라운드 사소)
    [InlineData("v1.2.x", false)]
    [InlineData("v", false)]
    [InlineData(null, false)]
    public void TagsAreThreePlainNumbers(string? tag, bool ok) => Assert.Equal(ok, ReleaseVersion.ParseTag(tag) is not null);

    [Fact]
    public void VersionsCompareByNumberNotText()
    {
        Assert.True(ReleaseVersion.Parse("1.10.0") > ReleaseVersion.Parse("1.9.9"));
        Assert.True(ReleaseVersion.Parse("2.0.0") > ReleaseVersion.Parse("1.99.99"));
        Assert.Equal(ReleaseVersion.Parse("1.1.0"), ReleaseVersion.Parse("1.1.0+762addc822e7e6865a456fe4b68330e3e0926119"));
        Assert.Equal("1.2.3", ReleaseVersion.Parse("1.2.3")!.Value.ToString());
    }

    [Fact]
    public void AGoodFeedGivesNameTagAndBuildsItsOwnAddresses()
    {
        var (r, problem) = UpdateFeed.Parse(Feed());
        Assert.Null(problem);
        Assert.NotNull(r);
        Assert.Equal((new ReleaseVersion(1, 2, 0), "v1.2.0", Owner, Repo, true, 50_000_000L), (r.Version, r.Tag, r.Owner, r.Repo, r.Ready, r.InstallerBytes));
        Assert.Equal("https://github.com/Ow-wL/NetPulse/releases/download/v1.2.0/ClutchLink-1.2.0-setup.exe", r.InstallerUri.AbsoluteUri);
        Assert.Equal("https://github.com/Ow-wL/NetPulse/releases/download/v1.2.0/SHA256SUMS.txt", r.SumsUri.AbsoluteUri);
        Assert.Equal("https://github.com/Ow-wL/NetPulse/releases/tag/v1.2.0", r.PageUri.AbsoluteUri);
    }

    [Fact]
    public void ARenamedRepositoryIsReadFromTheResponse()
    {
        var (r, _) = UpdateFeed.Parse(Feed(apiOwner: "Ow-wL", pageOwner: "Ow-wL").Replace("/NetPulse/", "/ClutchLink/"));
        Assert.Equal("ClutchLink", r!.Repo);
        Assert.Equal("https://github.com/Ow-wL/ClutchLink/releases/download/v1.2.0/ClutchLink-1.2.0-setup.exe", r.InstallerUri.AbsoluteUri);
    }

    [Theory]
    [InlineData("name-mismatch")]
    [InlineData("tag-mismatch")]
    [InlineData("id-mismatch")]
    [InlineData("draft")]
    [InlineData("prerelease")]
    [InlineData("bad-tag")]
    [InlineData("not-json")]
    [InlineData("query-in-url")]
    [InlineData("path-in-name")]
    public void InconsistentFeedsAreRejected(string kind)
    {
        string json = kind switch
        {
            "name-mismatch" => Feed(pageOwner: "someone"),
            "tag-mismatch" => Feed(pageTag: "v9.9.9"),
            "id-mismatch" => Feed().Replace("releases/454728937", "releases/1"),
            "draft" => Feed().Replace("\"draft\": false", "\"draft\": true"),
            "prerelease" => Feed().Replace("\"prerelease\": false", "\"prerelease\": true"),
            "bad-tag" => Feed(tag: "v1.2"),
            "not-json" => "{",
            "query-in-url" => Feed().Replace("releases/454728937\"", "releases/454728937?x=1\""),
            "path-in-name" => Feed(apiOwner: "..", pageOwner: ".."),
            _ => throw new ArgumentException(kind),
        };
        var (r, problem) = UpdateFeed.Parse(json);
        Assert.Null(r);
        Assert.NotNull(problem);
    }

    [Theory]
    [InlineData(false, true, 50_000_000, false)]   // 설치 파일 없음
    [InlineData(true, false, 50_000_000, false)]   // 해시 목록 없음
    [InlineData(true, true, 300_000_000, false)]   // 200 MB 넘음
    [InlineData(true, true, 50_000_000, true)]     // 설치 파일 둘
    public void WithoutExactlyTheTwoAssetsTheReleaseIsNotReady(bool installer, bool sums, long size, bool dup)
    {
        var (r, problem) = UpdateFeed.Parse(Feed(installer: installer, sums: sums, size: size, dupInstaller: dup));
        Assert.Null(problem);
        Assert.False(r!.Ready);
    }

    private static LatestRelease Release() => UpdateFeed.Parse(Feed()).Release!;

    [Fact]
    public void TheApiRequestHasNoFurtherHops()
    {
        Assert.True(UpdateHops.Allowed(UpdateSource.Latest, UpdateHops.Kind.Api, 0));
        Assert.False(UpdateHops.Allowed(UpdateSource.Latest, UpdateHops.Kind.Api, 1));
        Assert.False(UpdateHops.Allowed(new Uri("https://api.github.com/repos/Ow-wL/NetPulse/releases/latest"), UpdateHops.Kind.Api, 0));
        Assert.False(UpdateHops.Allowed(new Uri("http://api.github.com/repositories/1456928189/releases/latest"), UpdateHops.Kind.Api, 0));
    }

    [Theory]
    [InlineData("https://github.com/Ow-wL/NetPulse/releases/download/v1.2.0/ClutchLink-1.2.0-setup.exe", 0, true)]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1456928189/abc?sig=x&exp=1", 1, true)]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1456928189/abc", 2, true)]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1456928189/abc", 3, false)]   // 홉 상한
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/999/abc", 1, false)]         // 다른 저장소
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1456928189/", 1, false)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/1456928189/abc", 1, false)]         // 실측하지 못한 호스트
    [InlineData("https://evil.example/github-production-release-asset/1456928189/abc", 1, false)]
    [InlineData("http://release-assets.githubusercontent.com/github-production-release-asset/1456928189/abc", 1, false)]
    [InlineData("https://release-assets.githubusercontent.com:8443/github-production-release-asset/1456928189/abc", 1, false)]
    [InlineData("https://user@release-assets.githubusercontent.com/github-production-release-asset/1456928189/abc", 1, false)]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1456928189/abc#x", 1, false)]
    [InlineData("https://github.com/Ow-wL/NetPulse/releases/download/v1.2.0/other.exe", 0, false)]
    [InlineData("https://github.com/Ow-wL/NetPulse/releases/download/v1.2.0/ClutchLink-1.2.0-setup.exe?x=1", 0, false)]
    [InlineData("https://github.com/someone/NetPulse/releases/download/v1.2.0/ClutchLink-1.2.0-setup.exe", 0, false)]
    public void AssetHopsMustStayOnTheSameRepositoryAndFile(string url, int hop, bool ok) =>
        Assert.Equal(ok, UpdateHops.Allowed(new Uri(url), UpdateHops.Kind.Asset, hop, Release(), "ClutchLink-1.2.0-setup.exe"));

    [Fact]
    public void OnlyTheCdnWithTheRepositoryIdIsAFinalAssetAndLogsDropTheSignature()
    {
        var cdn = new Uri("https://release-assets.githubusercontent.com/github-production-release-asset/1456928189/abc?sig=secret");
        Assert.True(UpdateHops.FinalAsset(cdn));
        Assert.False(UpdateHops.FinalAsset(new Uri("https://github.com/Ow-wL/NetPulse/releases/download/v1.2.0/SHA256SUMS.txt")));
        Assert.DoesNotContain("secret", UpdateHops.ForLog(cdn));
    }

    [Fact]
    public void SumsNeedExactlyOneLineForTheName()
    {
        string h1 = new('a', 64), h2 = new('B', 64);
        Assert.Equal(new string('b', 64), UpdateSums.Find($"{h1}  ClutchLink-1.2.0-win-x64.zip\r\n{h2}  ClutchLink-1.2.0-setup.exe\n", "ClutchLink-1.2.0-setup.exe"));
        Assert.Null(UpdateSums.Find($"{h1}  ClutchLink-1.2.0-win-x64.zip\n", "ClutchLink-1.2.0-setup.exe"));                                         // 없음
        Assert.Null(UpdateSums.Find($"{h1}  ClutchLink-1.2.0-setup.exe\n{h2}  ClutchLink-1.2.0-setup.exe\n", "ClutchLink-1.2.0-setup.exe"));     // 둘
        Assert.Null(UpdateSums.Find($"{new string('z', 64)}  ClutchLink-1.2.0-setup.exe\n", "ClutchLink-1.2.0-setup.exe"));                      // 16진수 아님
        Assert.Null(UpdateSums.Find($"{h1} ClutchLink-1.2.0-setup.exe\n", "ClutchLink-1.2.0-setup.exe"));                                         // 한 칸
        Assert.Null(UpdateSums.Find($"{h1}  clutchlink-1.2.0-setup.exe\n", "ClutchLink-1.2.0-setup.exe"));                                        // 대소문자 다름
    }

    [Fact]
    public void ChecksAreDailyAndWaitForTheRetryTime()
    {
        var now = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        Assert.True(UpdatePolicy.Due(now, null, null));
        Assert.False(UpdatePolicy.Due(now, now.AddHours(-23), null));
        Assert.True(UpdatePolicy.Due(now, now.AddHours(-24), null));
        Assert.True(UpdatePolicy.Due(now, now.AddHours(1), null));          // 시계가 뒤로 감: 미래 기록은 믿지 않는다
        Assert.False(UpdatePolicy.Due(now, null, now.AddMinutes(5)));
        Assert.True(UpdatePolicy.Due(now, null, now.AddMinutes(-1)));
    }

    [Fact]
    public void OnlyNewerAndNotSkippedReleasesAreNotified()
    {
        var current = new ReleaseVersion(1, 1, 0);
        Assert.True(UpdatePolicy.Notify(new(1, 2, 0), current, null));
        Assert.False(UpdatePolicy.Notify(new(1, 1, 0), current, null));
        Assert.False(UpdatePolicy.Notify(new(1, 0, 9), current, null));
        Assert.False(UpdatePolicy.Notify(new(1, 2, 0), current, "1.2.0"));
        Assert.True(UpdatePolicy.Notify(new(1, 3, 0), current, "1.2.0"));
    }
}
