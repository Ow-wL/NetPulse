using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using NetPulse.Core.Update;

namespace NetPulse.Platform.Update;

public enum CheckOutcome { Found, None, Failed, Limited }

/// <summary>확인 결과. <see cref="Release"/>는 새 판일 때만이 아니라 받은 최신 판 (비교는 부르는 쪽).</summary>
public sealed record CheckResult(CheckOutcome Outcome, LatestRelease? Release, string? Problem, int? Status, DateTimeOffset? RetryAfter);

/// <summary>받기 실패의 종류 (앱이 문구를 고른다).</summary>
public sealed class UpdateDownloadException(string kind, int? status = null) : Exception(kind)
{
    public string Kind { get; } = kind;
    public int? Status { get; } = status;
}

/// <summary>
/// 업데이트 접속 (M13 설계 U4 1.2). 자동 리다이렉트를 끄고 홉마다 보내기 전에 <see cref="UpdateHops"/>로 검사한다.
/// 크기는 읽는 동안 세고, 시간 제한은 본문 끝까지 걸린다. 쿠키·인증 정보는 보내지 않는다.
/// 동의·측정 상태는 부르는 쪽이 요청 직전에 본다 (이 클래스는 상태를 모른다).
/// </summary>
public sealed class UpdateClient : IDisposable
{
    private readonly HttpClient http;
    private readonly string userAgent;

    /// <param name="handler">시험이 바꿔 끼우는 전송 계층. 없으면 리다이렉트를 따르지 않는 기본 처리기</param>
    public UpdateClient(string appVersion, HttpMessageHandler? handler = null)
    {
        handler ??= new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.None,
            SslOptions = { EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 },
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };
        http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        userAgent = $"{NetPulse.Core.Product.Name}/{appVersion}";
    }

    public void Dispose() => http.Dispose();

    /// <summary>
    /// 보내기 직전마다(리다이렉트 홉 포함) 그 요청의 취소 신호와 함께 부르는 문 (G4 M13 1·2라운드 차단 1): 거짓이면 보내지 않고 "state"로 실패.
    /// 동의·측정·종료와 그 요청을 만든 시도인지(신호)를 부르는 쪽이 본다. 어느 스레드에서든 불릴 수 있다.
    /// </summary>
    public Func<CancellationToken, bool>? Gate { get; set; }

    private int sent;

    /// <summary>실제로 보낸 요청 수 (홉마다 하나, 시험·진단용)</summary>
    public int Sent => Volatile.Read(ref sent);

    /// <summary>최신 정식 판을 묻는다.</summary>
    public async Task<CheckResult> CheckAsync(CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(UpdateSource.ApiTimeout);
        try
        {
            using var response = await SendAsync(UpdateSource.Latest, UpdateHops.Kind.Api, null, null, cts.Token).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status is 403 or 429) return new(CheckOutcome.Limited, null, "limit", status, RetryAfter(response));
            if (status == 404) return new(CheckOutcome.None, null, "no-release", status, null);
            if (status != 200) return new(CheckOutcome.Failed, null, "status", status, null);
            using var buffer = new MemoryStream();
            await CopyLimitedAsync(response, buffer, UpdateSource.ApiLimitBytes, null, cts.Token).ConfigureAwait(false);
            var (release, problem) = UpdateFeed.Parse(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
            return release is null ? new(CheckOutcome.Failed, null, problem, status, null) : new(CheckOutcome.Found, release, null, status, null);
        }
        catch (UpdateDownloadException ex) { return new(CheckOutcome.Failed, null, ex.Kind, ex.Status, null); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(CheckOutcome.Failed, null, "timeout", null, null); }
        catch (HttpRequestException) { return new(CheckOutcome.Failed, null, "network", null, null); }
        catch (IOException) { return new(CheckOutcome.Failed, null, "network", null, null); }
    }

    /// <summary>해시 목록 글 (64 KB 상한).</summary>
    public async Task<string> SumsAsync(LatestRelease release, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await DownloadAsync(release, UpdateSource.SumsName, buffer, UpdateSource.SumsLimitBytes, UpdateSource.SumsTimeout, null, ct).ConfigureAwait(false);
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>설치 파일을 <paramref name="destination"/>에 쓴다 (200 MB 상한, 메모리에 다 담지 않음). 진행은 받은 바이트.</summary>
    public Task InstallerAsync(LatestRelease release, Stream destination, IProgress<long>? progress, CancellationToken ct) =>
        DownloadAsync(release, release.InstallerName, destination, UpdateSource.InstallerLimitBytes, UpdateSource.InstallerTimeout, progress, ct);

    private async Task DownloadAsync(LatestRelease release, string name, Stream destination, long limit, TimeSpan timeout, IProgress<long>? progress, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            var start = name == UpdateSource.SumsName ? release.SumsUri : release.InstallerUri;
            using var response = await SendAsync(start, UpdateHops.Kind.Asset, release, name, cts.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK) throw new UpdateDownloadException("status", (int)response.StatusCode);
            // 저장소 ID가 든 CDN 주소의 200만 받는다 (설계 U4 1.1)
            if (response.RequestMessage?.RequestUri is not { } final || !UpdateHops.FinalAsset(final)) throw new UpdateDownloadException("not-cdn");
            await CopyLimitedAsync(response, destination, limit, progress, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new UpdateDownloadException("timeout"); }
        catch (HttpRequestException) { throw new UpdateDownloadException("network"); }
    }

    /// <summary>홉마다 검사하며 보낸다. 리다이렉트가 아니면 그 응답(본문 전, 헤더만)을 돌려준다.</summary>
    private async Task<HttpResponseMessage> SendAsync(Uri start, UpdateHops.Kind kind, LatestRelease? release, string? name, CancellationToken ct)
    {
        var uri = start;
        for (int hop = 0; ; hop++)
        {
            if (!UpdateHops.Allowed(uri, kind, hop, release, name)) throw new UpdateDownloadException(hop == 0 ? "address" : "redirect");
            ct.ThrowIfCancellationRequested();
            if (Gate is { } gate && !gate(ct)) throw new UpdateDownloadException("state");
            Interlocked.Increment(ref sent);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd(userAgent);
            if (kind == UpdateHops.Kind.Api)
            {
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            }
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status is 301 or 302 or 303 or 307 or 308)
            {
                var location = response.Headers.Location;
                response.Dispose();
                if (location is null) throw new UpdateDownloadException("redirect");
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                continue;
            }
            return response;
        }
    }

    /// <summary>읽는 동안 상한을 센다. 길이 머리가 상한을 넘으면 읽기 전에 거절. 본문을 끝까지 받아야 성공.</summary>
    private static async Task CopyLimitedAsync(HttpResponseMessage response, Stream destination, long limit, IProgress<long>? progress, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is long length && length > limit) throw new UpdateDownloadException("too-large");
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[81920];
        long total = 0;
        while (true)
        {
            int read = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
            if (total > limit) throw new UpdateDownloadException("too-large");
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            progress?.Report(total);
        }
        if (response.Content.Headers.ContentLength is long expected && expected != total) throw new UpdateDownloadException("short");
    }

    /// <summary>다시 시도할 시각: Retry-After(초·날짜) 또는 X-RateLimit-Reset(유닉스 초). 없으면 한 시간 뒤.</summary>
    private static DateTimeOffset RetryAfter(HttpResponseMessage response)
    {
        var now = DateTimeOffset.UtcNow;
        if (response.Headers.RetryAfter is { } ra)
        {
            if (ra.Delta is { } d) return now + d;
            if (ra.Date is { } at) return at;
        }
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var values)
            && long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out long unix))
            return DateTimeOffset.FromUnixTimeSeconds(unix);
        return now.AddHours(1);
    }
}
