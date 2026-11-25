using System.Globalization;
using System.Text.Json;

namespace NetPulse.Core.Update;

/// <summary>
/// 업데이트를 묻는 곳 (M13 설계 U4 1.1·1.2). 저장소 이름이 아닌 <b>숫자 ID</b>로 묶는다: 이름이 바뀌어도 같은 저장소만 믿는다.
/// ID 주소(<c>/repositories/&lt;id&gt;/...</c>)와 CDN 경로 꼴은 2026-11-26 실측 근거라 게시 전에 다시 확인한다.
/// </summary>
public static class UpdateSource
{
    /// <summary>Ow-wL/NetPulse의 저장소 ID (2026-11-26 <c>GET /repos/Ow-wL/NetPulse</c>)</summary>
    public const long RepoId = 1456928189;

    public const string ApiHost = "api.github.com";
    public const string WebHost = "github.com";
    public const string AssetHost = "release-assets.githubusercontent.com";

    /// <summary>최신 정식 판 (초안·사전 판 제외)</summary>
    public static readonly Uri Latest = new($"https://{ApiHost}/repositories/{RepoId}/releases/latest");

    /// <summary>CDN 홉 경로 앞부분: 저장소 ID가 들어 있다</summary>
    public static readonly string AssetPathPrefix = $"/github-production-release-asset/{RepoId}/";

    public const string SumsName = "SHA256SUMS.txt";

    public static string InstallerName(ReleaseVersion v) => $"{Product.Name}-{v}-setup.exe";

    /// <summary>요청 하나의 홉 상한 (첫 요청 포함 3번)</summary>
    public const int MaxHops = 3;

    public const long ApiLimitBytes = 1024 * 1024;
    public const long SumsLimitBytes = 64 * 1024;
    public const long InstallerLimitBytes = 200L * 1024 * 1024;

    public static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan SumsTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan InstallerTimeout = TimeSpan.FromMinutes(10);

    /// <summary>앱 시작 뒤 첫 자동 확인까지, 측정이 끝난 뒤 미룬 확인까지</summary>
    public static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(30);

    /// <summary>자동 확인 간격</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);
}

/// <summary>세 마디 판 번호. 앞 0이 있는 마디·네 마디·문자는 받지 않는다.</summary>
public readonly record struct ReleaseVersion(int Major, int Minor, int Patch) : IComparable<ReleaseVersion>
{
    /// <summary><c>v1.2.3</c> 꼴의 태그만.</summary>
    public static ReleaseVersion? ParseTag(string? tag) =>
        tag is { Length: > 1 } && tag[0] == 'v' && !tag.Contains('+') ? Parse(tag[1..]) : null;   // 빌드 정보(+...)가 붙은 태그는 받지 않는다 (G4 M13 1라운드 사소)

    /// <summary><c>1.2.3</c> (앱 버전 글처럼 <c>+</c> 뒤가 붙어 있으면 그 앞만).</summary>
    public static ReleaseVersion? Parse(string? text)
    {
        if (text is null) return null;
        int plus = text.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0) text = text[..plus];
        var parts = text.Split('.');
        if (parts.Length != 3) return null;
        var n = new int[3];
        for (int i = 0; i < 3; i++)
        {
            var p = parts[i];
            if (p.Length == 0 || p.Length > 9 || (p.Length > 1 && p[0] == '0')) return null;
            foreach (char c in p) if (c is < '0' or > '9') return null;
            n[i] = int.Parse(p, NumberStyles.None, CultureInfo.InvariantCulture);
        }
        return new ReleaseVersion(n[0], n[1], n[2]);
    }

    public int CompareTo(ReleaseVersion other) =>
        Major != other.Major ? Major.CompareTo(other.Major) : Minor != other.Minor ? Minor.CompareTo(other.Minor) : Patch.CompareTo(other.Patch);

    public static bool operator >(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) < 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
}

/// <summary>최신 판 응답에서 쓰는 것. <see cref="Owner"/>·<see cref="Repo"/>는 고정 ID 주소의 응답에서 읽은 지금 이름.</summary>
public sealed record LatestRelease(ReleaseVersion Version, string Tag, string Owner, string Repo, bool Ready, long? InstallerBytes)
{
    public string InstallerName => UpdateSource.InstallerName(Version);

    /// <summary>앱이 만드는 주소 (응답의 문자열을 그대로 쓰지 않는다)</summary>
    public Uri InstallerUri => Asset(InstallerName);
    public Uri SumsUri => Asset(UpdateSource.SumsName);
    public Uri PageUri => new($"https://{UpdateSource.WebHost}/{Owner}/{Repo}/releases/tag/{Uri.EscapeDataString(Tag)}");

    private Uri Asset(string name) => new($"https://{UpdateSource.WebHost}/{Owner}/{Repo}/releases/download/{Uri.EscapeDataString(Tag)}/{Uri.EscapeDataString(name)}");
}

/// <summary>최신 판 응답 해석 (설계 U4 1.1·1.4). 어긋나면 null과 이유.</summary>
public static class UpdateFeed
{
    public static (LatestRelease? Release, string? Problem) Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return (null, "json"); }
        using (doc)
        {
            var o = doc.RootElement;
            if (o.ValueKind != JsonValueKind.Object) return (null, "json");
            if (Str(o, "tag_name") is not { } tag) return (null, "tag");
            if (ReleaseVersion.ParseTag(tag) is not { } version) return (null, "tag");
            if (!o.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number || !idEl.TryGetInt64(out long id)) return (null, "id");
            if (Str(o, "url") is not { } apiUrl || ApiName(apiUrl, id) is not { } a) return (null, "url");
            if (Str(o, "html_url") is not { } htmlUrl || PageName(htmlUrl, tag) is not { } h) return (null, "html_url");
            if (!string.Equals(a.Owner, h.Owner, StringComparison.Ordinal) || !string.Equals(a.Repo, h.Repo, StringComparison.Ordinal)) return (null, "name-mismatch");
            if (o.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return (null, "draft");
            if (o.TryGetProperty("prerelease", out var pr) && pr.ValueKind == JsonValueKind.True) return (null, "prerelease");
            string installer = UpdateSource.InstallerName(version);
            int installers = 0, sums = 0;
            long? size = null;
            if (o.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var x in assets.EnumerateArray())
                {
                    if (x.ValueKind != JsonValueKind.Object || Str(x, "name") is not { } name) continue;
                    if (name == installer)
                    {
                        installers++;
                        if (x.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetInt64(out long b) && b >= 0) size = b;
                    }
                    else if (name == UpdateSource.SumsName) sums++;
                }
            bool ready = installers == 1 && sums == 1 && size is long s && s <= UpdateSource.InstallerLimitBytes;
            return (new LatestRelease(version, tag, a.Owner, a.Repo, ready, size), null);
        }
    }

    private static string? Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary><c>https://api.github.com/repos/&lt;owner&gt;/&lt;repo&gt;/releases/&lt;id&gt;</c>, 끝 숫자 = 응답 id</summary>
    internal static (string Owner, string Repo)? ApiName(string url, long id)
    {
        if (!Plain(url, UpdateSource.ApiHost, out var segs) || segs.Length != 5) return null;
        if (segs[0] != "repos" || segs[3] != "releases" || segs[4] != id.ToString(CultureInfo.InvariantCulture)) return null;
        return Name(segs[1], segs[2]);
    }

    /// <summary><c>https://github.com/&lt;owner&gt;/&lt;repo&gt;/releases/tag/&lt;tag&gt;</c>, 끝 = 응답 tag_name</summary>
    internal static (string Owner, string Repo)? PageName(string url, string tag)
    {
        if (!Plain(url, UpdateSource.WebHost, out var segs) || segs.Length != 5) return null;
        if (segs[2] != "releases" || segs[3] != "tag" || segs[4] != tag) return null;
        return Name(segs[0], segs[1]);
    }

    /// <summary>HTTPS·기본 포트·사용자 정보·쿼리·프래그먼트 없음·정확한 호스트. 경로 마디(이스케이프를 푼 값).</summary>
    private static bool Plain(string url, string host, out string[] segments)
    {
        segments = [];
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || u.UserInfo.Length > 0 || u.Query.Length > 0 || u.Fragment.Length > 0) return false;
        if (!string.Equals(u.Host, host, StringComparison.OrdinalIgnoreCase)) return false;
        segments = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        return true;
    }

    /// <summary>GitHub 계정·저장소 이름 꼴 (영숫자·하이픈·밑줄·점, 경로 문자 없음)</summary>
    private static (string, string)? Name(string owner, string repo) =>
        Valid(owner) && Valid(repo) ? (owner, repo) : null;

    private static bool Valid(string s) =>
        s.Length is > 0 and <= 100 && s != "." && s != ".." && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}

/// <summary>요청 홉 검사 (설계 U4 1.2). 요청을 보내기 <b>전에</b> 부른다.</summary>
public static class UpdateHops
{
    public enum Kind { Api, Asset }

    /// <param name="hop">0 = 첫 요청</param>
    /// <param name="release">자산 요청일 때 그 판 (이름·태그)</param>
    /// <param name="assetName">자산 요청일 때 정확한 파일 이름</param>
    public static bool Allowed(Uri u, Kind kind, int hop, LatestRelease? release = null, string? assetName = null)
    {
        if (hop < 0 || hop >= UpdateSource.MaxHops) return false;
        if (!u.IsAbsoluteUri || u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || u.UserInfo.Length > 0 || u.Fragment.Length > 0) return false;
        if (kind == Kind.Api)
            return hop == 0 && u.Query.Length == 0 && string.Equals(u.Host, UpdateSource.ApiHost, StringComparison.OrdinalIgnoreCase)
                && u.AbsolutePath == UpdateSource.Latest.AbsolutePath;
        if (release is null || assetName is null) return false;
        if (hop == 0)
            return u.Query.Length == 0 && string.Equals(u.Host, UpdateSource.WebHost, StringComparison.OrdinalIgnoreCase)
                && u.AbsoluteUri == new Uri($"https://{UpdateSource.WebHost}/{release.Owner}/{release.Repo}/releases/download/{Uri.EscapeDataString(release.Tag)}/{Uri.EscapeDataString(assetName)}").AbsoluteUri;
        // CDN: 서명 쿼리는 허용 (그대로 보낸다), 경로에 저장소 ID
        return string.Equals(u.Host, UpdateSource.AssetHost, StringComparison.OrdinalIgnoreCase)
            && u.AbsolutePath.StartsWith(UpdateSource.AssetPathPrefix, StringComparison.Ordinal)
            && u.AbsolutePath.Length > UpdateSource.AssetPathPrefix.Length;
    }

    /// <summary>자산 응답을 받아들일 마지막 홉인가 (저장소 ID가 든 CDN 주소의 200만, 설계 U4 1.1)</summary>
    public static bool FinalAsset(Uri u) =>
        string.Equals(u.Host, UpdateSource.AssetHost, StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.StartsWith(UpdateSource.AssetPathPrefix, StringComparison.Ordinal);

    /// <summary>앱 기록에 남길 주소 (서명 쿼리 없이 호스트와 경로 앞부분)</summary>
    public static string ForLog(Uri u)
    {
        var path = u.AbsolutePath;
        return u.Host + (path.Length > 60 ? path[..60] + "…" : path);
    }
}

/// <summary>해시 목록 (<c>SHA256SUMS.txt</c>, 줄마다 <c>&lt;64자 16진수&gt;  &lt;이름&gt;</c>).</summary>
public static class UpdateSums
{
    /// <summary>그 이름의 줄이 정확히 하나면 소문자 16진수 해시, 아니면 null.</summary>
    public static string? Find(string text, string name)
    {
        string? found = null;
        int count = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            int sep = line.IndexOf("  ", StringComparison.Ordinal);
            if (sep != 64) continue;
            var hash = line[..64];
            var file = line[66..];
            if (file != name) continue;
            if (!hash.All(Uri.IsHexDigit)) return null;
            found = hash.ToLowerInvariant();
            count++;
        }
        return count == 1 ? found : null;
    }
}

/// <summary>언제 확인하고 무엇을 알리나 (설계 U4 1.3·3).</summary>
public static class UpdatePolicy
{
    /// <summary>자동 확인 차례인가: 마지막 확인에서 24시간, 한도 응답의 다시 시도 시각이 지났는가. 동의·측정은 부르는 쪽이 요청 직전에 본다.</summary>
    public static bool Due(DateTimeOffset now, DateTimeOffset? lastCheck, DateTimeOffset? retryAfter) =>
        (lastCheck is not { } l || now - l >= UpdateSource.Interval || l > now) && (retryAfter is not { } r || now >= r);

    /// <summary>알릴 새 판인가: 지금 판보다 크고, 건너뛴 판이 아니다.</summary>
    public static bool Notify(ReleaseVersion found, ReleaseVersion current, string? skipped) =>
        found > current && skipped != found.ToString();
}
