using Microsoft.Win32;

namespace NetPulse.Platform.Update;

/// <summary>
/// 설치판인지 포터블(zip·단일 exe)인지 (M13 설계 U4 4절 2, 사용자 결정 2026-11-26 "포터블은 안내만").
/// 설치기(Inno Setup, 사용자별 설치 <c>PrivilegesRequired=lowest</c>)가 남긴 제거 정보의 <c>InstallLocation</c>을 읽어,
/// <c>&lt;InstallLocation&gt;\ClutchLink.exe</c>가 지금 실행 파일과 같은 경로일 때만 설치판으로 본다.
/// 읽지 못하거나 값이 없거나 다르면 포터블로 본다 (안전한 쪽: 앱 안에서 설치하지 않고 안내만).
/// </summary>
public static class InstallKind
{
    /// <summary>설치기의 AppId (<c>build/installer/ClutchLink.iss</c>의 AppGuid와 같아야 한다)</summary>
    public const string AppGuid = "F0D20969-296C-4483-ABAF-37CA7EFEA358";

    public static string UninstallKey(string appGuid = AppGuid) => $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{{{appGuid}}}_is1";

    /// <summary>지금 실행 파일이 설치판인가.</summary>
    public static bool IsInstalled(string? exePath = null, string appGuid = AppGuid)
    {
        exePath ??= Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath)) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey(appGuid));
            if (key?.GetValue("InstallLocation") is not string location || location.Trim().Length == 0) return false;
            var expected = Path.GetFullPath(Path.Combine(location.Trim(), Path.GetFileName(exePath)));
            return string.Equals(expected, Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetFileName(exePath), NetPulse.Core.Product.Name + ".exe", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
