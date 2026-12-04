using System.Diagnostics;
using System.Net;
using System.Text;
using NetPulse.Core.Update;
using NetPulse.Platform.Update;

namespace NetPulse.Platform.Tests;

/// <summary>M13 설계 U4: 업데이트 접속(가짜 전송 계층으로 요청 수·홉·크기), 안전한 폴더, 출처 표시, 설치기 시작.</summary>
public sealed class UpdateClientTests
{
    private const string Cdn = "https://release-assets.githubusercontent.com/github-production-release-asset/1456928189/";

    private static string Feed(long size = 4) => $$"""
        {"id": 7, "tag_name": "v1.2.0", "url": "https://api.github.com/repos/Ow-wL/NetPulse/releases/7",
         "html_url": "https://github.com/Ow-wL/NetPulse/releases/tag/v1.2.0",
         "assets": [{"name": "ClutchLink-1.2.0-setup.exe", "size": {{size}}}, {"name": "SHA256SUMS.txt", "size": 100}]}
        """;

    /// <summary>주소마다 응답을 정하고 보낸 요청을 모두 남긴다 (설계 U4 5절: 요청 수는 전송 계층에서 센다).</summary>
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Sent { get; } = [];
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent.Add(request.RequestUri!);
            Requests.Add(request);
            var r = respond(request);
            r.RequestMessage = request;
            return Task.FromResult(r);
        }
    }

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    private static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    private static HttpResponseMessage Redirect(string to) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(to) } };

    private static LatestRelease Release(long size = 4) => UpdateFeed.Parse(Feed(size)).Release!;

    [Fact]
    public async Task CheckAsksTheIdAddressOnceWithAUserAgentAndNoCookies()
    {
        var fake = new FakeHandler(_ => Ok(Feed()));
        using var client = new UpdateClient("1.1.0", fake);
        var r = await client.CheckAsync(CancellationToken.None);
        Assert.Equal(CheckOutcome.Found, r.Outcome);
        Assert.Equal(new ReleaseVersion(1, 2, 0), r.Release!.Version);
        Assert.Equal([UpdateSource.Latest], fake.Sent);
        Assert.Equal("ClutchLink/1.1.0", fake.Requests[0].Headers.UserAgent.ToString());
        Assert.False(fake.Requests[0].Headers.Contains("Cookie"));
        Assert.False(fake.Requests[0].Headers.Contains("Authorization"));
    }

    [Fact]
    public async Task TheApiMustNotRedirect()
    {
        var fake = new FakeHandler(_ => Redirect("https://api.github.com/repositories/1456928189/releases/latest?x"));
        using var client = new UpdateClient("1.1.0", fake);
        var r = await client.CheckAsync(CancellationToken.None);
        Assert.Equal((CheckOutcome.Failed, "redirect"), (r.Outcome, r.Problem));
        Assert.Single(fake.Sent);   // 넘겨받은 곳으로는 보내지 않았다
    }

    [Fact]
    public async Task RateLimitsGiveTheRetryTime()
    {
        var fake = new FakeHandler(_ => new HttpResponseMessage((HttpStatusCode)429) { Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(10)) } });
        using var client = new UpdateClient("1.1.0", fake);
        var before = DateTimeOffset.UtcNow;
        var r = await client.CheckAsync(CancellationToken.None);
        Assert.Equal(CheckOutcome.Limited, r.Outcome);
        Assert.InRange(r.RetryAfter!.Value, before.AddMinutes(9), before.AddMinutes(11));
    }

    [Fact]
    public async Task OversizedApiAnswersAreRefusedWithOrWithoutALength()
    {
        var big = new string(' ', (int)UpdateSource.ApiLimitBytes + 10);
        using (var client = new UpdateClient("1.1.0", new FakeHandler(_ => Ok(big))))
            Assert.Equal("too-large", (await client.CheckAsync(CancellationToken.None)).Problem);
        // 길이 머리 없이 흘러오는 본문 (읽는 동안 세어 끊는다)
        using (var client = new UpdateClient("1.1.0", new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new UnknownLengthStream(UpdateSource.ApiLimitBytes + 10)) })))
            Assert.Equal("too-large", (await client.CheckAsync(CancellationToken.None)).Problem);
    }

    [Fact]
    public async Task AssetsFollowGitHubToTheCdnWithTheRepositoryId()
    {
        var body = Encoding.ASCII.GetBytes("abcd");
        var fake = new FakeHandler(req => req.RequestUri!.Host == "github.com" ? Redirect(Cdn + "x?sig=1") : Ok(body));
        using var client = new UpdateClient("1.1.0", fake);
        using var dest = new MemoryStream();
        await client.InstallerAsync(Release(), dest, null, CancellationToken.None);
        Assert.Equal(body, dest.ToArray());
        Assert.Equal(["https://github.com/Ow-wL/NetPulse/releases/download/v1.2.0/ClutchLink-1.2.0-setup.exe", Cdn + "x?sig=1"], fake.Sent.Select(u => u.AbsoluteUri));
    }

    [Theory]
    [InlineData("other-host")]
    [InlineData("other-repo")]
    [InlineData("direct-200")]
    [InlineData("too-many-hops")]
    [InlineData("http")]
    public async Task AssetsRefuseOtherPlacesBeforeSending(string kind)
    {
        var fake = new FakeHandler(req =>
        {
            var u = req.RequestUri!;
            return kind switch
            {
                "other-host" => Redirect("https://objects.example/github-production-release-asset/1456928189/x"),
                "other-repo" => Redirect("https://release-assets.githubusercontent.com/github-production-release-asset/1/x"),
                "direct-200" => Ok("abcd"),
                "too-many-hops" => Redirect(Cdn + "n" + u.AbsolutePath.Length),
                "http" => Redirect("http://release-assets.githubusercontent.com/github-production-release-asset/1456928189/x"),
                _ => throw new ArgumentException(kind),
            };
        });
        using var client = new UpdateClient("1.1.0", fake);
        var ex = await Assert.ThrowsAsync<UpdateDownloadException>(() => client.InstallerAsync(Release(), new MemoryStream(), null, CancellationToken.None));
        Assert.Contains(ex.Kind, new[] { "redirect", "not-cdn" });
        Assert.All(fake.Sent, u => Assert.True(u.Host is "github.com" || UpdateHops.FinalAsset(u), u.AbsoluteUri));   // 허용 밖으로는 하나도 보내지 않았다
        Assert.True(fake.Sent.Count <= UpdateSource.MaxHops);
    }

    [Fact]
    public async Task AShortBodyIsNotAccepted()
    {
        var fake = new FakeHandler(req => req.RequestUri!.Host == "github.com" ? Redirect(Cdn + "x")
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(new byte[3])) { Headers = { ContentLength = 4 } } });
        using var client = new UpdateClient("1.1.0", fake);
        var ex = await Assert.ThrowsAsync<UpdateDownloadException>(() => client.InstallerAsync(Release(), new MemoryStream(), null, CancellationToken.None));
        Assert.Equal("short", ex.Kind);
    }

    private static string NewUserData()
    {
        var d = Path.Combine(Path.GetTempPath(), "clutchlink-update-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void EachAttemptGetsANewFolderThatCannotBeRenamedWhileHeld()
    {
        var root = NewUserData();
        try
        {
            using var a = UpdateFolder.Create(root);
            using var b = UpdateFolder.Create(root);
            Assert.NotEqual(a.FullPath, b.FullPath);
            using (var f = a.CreateNew("x.bin")) f.WriteByte(1);
            Assert.Throws<IOException>(() => a.CreateNew("x.bin"));                                           // 이미 있으면 실패
            Assert.ThrowsAny<IOException>(() => Directory.Move(a.FullPath, a.FullPath + "-moved"));          // 쥔 동안 이름 바꾸기 막힘
            var updates = Path.Combine(root, UpdateFolder.UpdatesName);
            Assert.ThrowsAny<IOException>(() => Directory.Move(updates, updates + "-moved"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void AJunctionOnThePathIsRefused()
    {
        var root = NewUserData();
        var elsewhere = NewUserData();
        try
        {
            var updates = Path.Combine(root, UpdateFolder.UpdatesName);
            var mk = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{updates}\" \"{elsewhere}\"") { CreateNoWindow = true, UseShellExecute = false })!;
            mk.WaitForExit(10000);
            Assert.True(Directory.Exists(updates));
            Assert.Throws<IOException>(() => UpdateFolder.Create(root));
            Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));   // 링크 너머에 아무것도 만들지 않았다
            Assert.Equal(0, UpdateFolder.CleanupOld(root, TimeSpan.Zero, DateTime.UtcNow));
        }
        finally
        {
            var updates = Path.Combine(root, UpdateFolder.UpdatesName);
            if (Directory.Exists(updates)) Directory.Delete(updates);   // 링크만 지운다
            Directory.Delete(root, true);
            Directory.Delete(elsewhere, true);
        }
    }

    [Fact]
    public void TheOriginMarkHasNoSignatureQueryAndTheLauncherChecksBeforeStarting()
    {
        var root = NewUserData();
        try
        {
            using var folder = UpdateFolder.Create(root);
            var exe = folder.PathOf("probe.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), exe);
            ZoneMark.Write(exe, new Uri(Cdn + "x?sig=secret"));
            var mark = ZoneMark.Read(exe)!;
            Assert.Contains("ZoneId=3", mark);
            Assert.DoesNotContain("secret", mark);
            string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(exe)));

            Assert.Equal(LaunchOutcome.HashMismatch, InstallerLauncher.Launch(exe, new string('0', 64), () => true, dryRun: true));
            bool checkedAfterHash = false;
            Assert.Equal(LaunchOutcome.StateChanged, InstallerLauncher.Launch(exe, sha, () => { checkedAfterHash = true; return false; }, dryRun: false));
            Assert.True(checkedAfterHash);
            string? recorded = null;
            Assert.Equal(LaunchOutcome.DryRun, InstallerLauncher.Launch(exe, sha, () => true, dryRun: true, p => recorded = p));
            Assert.Equal(Path.GetFullPath(exe), recorded);
            // 쓰기·삭제를 막은 핸들을 쥔 채 실제로 연다 (숨긴 창, 시스템 프로그램 복사본)
            Assert.Equal(LaunchOutcome.Started, InstallerLauncher.Launch(exe, sha, () => true, dryRun: false, windowStyle: ProcessWindowStyle.Hidden));
        }
        finally
        {
            Thread.Sleep(500);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void CleanupRemovesOnlyOldAttemptFoldersAndNeverFollowsLinks()
    {
        // G4 M13 1라운드 차단 3: 앱이 만든 이름(32자 16진수)의 오래된 보통 폴더만, 링크는 따라가지도 지우지도 않는다
        var root = NewUserData();
        var elsewhere = NewUserData();
        try
        {
            var updates = Path.Combine(root, UpdateFolder.UpdatesName);
            var old = Path.Combine(updates, Guid.NewGuid().ToString("N"));
            var notMine = Path.Combine(updates, "keep-me");
            Directory.CreateDirectory(old);
            Directory.CreateDirectory(notMine);
            File.WriteAllText(Path.Combine(old, "x.exe"), "x");
            File.WriteAllText(Path.Combine(elsewhere, "victim.txt"), "v");
            var link = Path.Combine(updates, Guid.NewGuid().ToString("N"));
            var mk = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{elsewhere}\"") { CreateNoWindow = true, UseShellExecute = false })!;
            mk.WaitForExit(10000);
            Assert.Equal(1, UpdateFolder.CleanupOld(root, TimeSpan.Zero, DateTime.UtcNow.AddMinutes(1)));
            Assert.False(Directory.Exists(old));
            Assert.True(Directory.Exists(notMine));
            Assert.True(File.Exists(Path.Combine(elsewhere, "victim.txt")));   // 링크 너머는 그대로
            Directory.Delete(link);

            // 새 폴더는 나이 기준 안이면 남긴다. 하위 폴더가 있거나 쓰는 중(설치기 실행 중)인 파일이 있으면 지우지 않고 세지 않는다 (G4 M13 2라운드 중요 2·4)
            var fresh = Path.Combine(updates, Guid.NewGuid().ToString("N"));
            var nested = Path.Combine(updates, Guid.NewGuid().ToString("N"));
            var busy = Path.Combine(updates, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(nested, "inner"));
            File.WriteAllText(Path.Combine(nested, "n.exe"), "n");
            Directory.CreateDirectory(fresh);
            Directory.CreateDirectory(busy);
            File.WriteAllText(Path.Combine(busy, "b.exe"), "b");
            Assert.Equal(0, UpdateFolder.CleanupOld(root, TimeSpan.FromHours(1), DateTime.UtcNow));
            Assert.True(Directory.Exists(fresh));
            using (new FileStream(Path.Combine(busy, "b.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Equal(1, UpdateFolder.CleanupOld(root, TimeSpan.Zero, DateTime.UtcNow.AddMinutes(1)));   // fresh만
                Assert.True(File.Exists(Path.Combine(busy, "b.exe")));
                Assert.True(Directory.Exists(Path.Combine(nested, "inner")));
            }
            Assert.False(Directory.Exists(fresh));
            Assert.Equal(1, UpdateFolder.CleanupOld(root, TimeSpan.Zero, DateTime.UtcNow.AddMinutes(1)));   // 놓은 뒤 busy
            Assert.False(Directory.Exists(busy));
            Assert.True(Directory.Exists(nested));   // 하위 폴더가 있어 남는다

            // 시도 폴더 지우기는 만들 때 연 핸들들을 쥔 채, 안의 보통 파일만
            using var a = UpdateFolder.Create(root);
            using (var f = a.CreateNew("y.bin")) f.WriteByte(1);
            Assert.True(a.Delete());
            Assert.False(Directory.Exists(a.FullPath));
            using var b = UpdateFolder.Create(root);
            using (b.CreateNew("z.bin"))
                Assert.False(b.Delete());   // 쓰는 중이면 지우지 못했다고 알린다
            Assert.True(Directory.Exists(b.FullPath));
        }
        finally
        {
            Directory.Delete(root, true);
            Directory.Delete(elsewhere, true);
        }
    }

    [Fact]
    public async Task TheGateIsCheckedBeforeEverySendIncludingRedirects()
    {
        // G4 M13 1라운드 차단 1: 문이 닫히면 보내지 않는다 (리다이렉트 다음 홉도)
        int calls = 0;
        var fake = new FakeHandler(req => req.RequestUri!.Host == "github.com" ? Redirect(Cdn + "x") : Ok("abcd"));
        using var client = new UpdateClient("1.1.0", fake) { Gate = _ => ++calls < 2 };   // 첫 홉만 열린다
        var ex = await Assert.ThrowsAsync<UpdateDownloadException>(() => client.InstallerAsync(Release(), new MemoryStream(), null, TestContext.Current.CancellationToken));
        Assert.Equal("state", ex.Kind);
        Assert.Single(fake.Sent);
        Assert.Equal(1, client.Sent);

        // 문은 그 요청의 취소 신호를 받는다: 시도가 취소되면 다음 홉을 보내지 않는다 (G4 M13 2라운드 차단 1)
        using var attempt = new CancellationTokenSource();
        var fake2 = new FakeHandler(req => { attempt.Cancel(); return req.RequestUri!.Host == "github.com" ? Redirect(Cdn + "x") : Ok("abcd"); });
        using var client2 = new UpdateClient("1.1.0", fake2) { Gate = ct => !ct.IsCancellationRequested };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client2.InstallerAsync(Release(), new MemoryStream(), null, attempt.Token));
        Assert.Single(fake2.Sent);
        Assert.Equal(1, client2.Sent);
    }

    [Fact]
    public void OnlyTheExeAtTheInstallersRecordedLocationIsInstalled()
    {
        // 시험용 AppId (실제 설치 정보를 건드리지 않는다)
        string guid = Guid.NewGuid().ToString().ToUpperInvariant();
        var root = NewUserData();
        try
        {
            var exe = Path.Combine(root, "ClutchLink.exe");
            Assert.False(InstallKind.IsInstalled(exe, guid));   // 제거 정보 없음 = 포터블
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(InstallKind.UninstallKey(guid)))
                key.SetValue("InstallLocation", root + Path.DirectorySeparatorChar);   // Inno는 끝에 역슬래시를 붙인다
            Assert.True(InstallKind.IsInstalled(exe, guid));
            Assert.True(InstallKind.IsInstalled(exe.ToUpperInvariant(), guid));
            Assert.False(InstallKind.IsInstalled(Path.Combine(root, "sub", "ClutchLink.exe"), guid));   // 다른 폴더의 같은 이름 = 포터블
            Assert.False(InstallKind.IsInstalled(Path.Combine(root, "ClutchLink-1.1.0-win-x64.exe"), guid));   // 배포 이름 그대로 쓰는 단일 exe
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(InstallKind.UninstallKey(guid), throwOnMissingSubKey: false);
            Directory.Delete(root, true);
        }
    }

    /// <summary>길이를 모르는 스트림 (길이 머리 없이 흘러오는 본문 흉내)</summary>
    private sealed class UnknownLengthStream(long total) : Stream
    {
        private long left = total;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, left);
            Array.Fill(buffer, (byte)' ', offset, n);
            left -= n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
