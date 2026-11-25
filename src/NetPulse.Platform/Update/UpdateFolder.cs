using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NetPulse.Platform.Update;

/// <summary>
/// 업데이트를 받는 폴더 (M13 설계 U4 4절 3). 사용자 폴더 → <c>updates</c> → 시도마다 새 임의 이름 폴더를 마디마다 링크를 따라가지 않고 열어,
/// 재분석 지점(정션·심볼 링크)이면 거부한다. 연 폴더 핸들은 삭제 공유 없이 쥐어 이름 바꾸기·지우기·바꿔치기를 막고, 설치기 시작이 끝날 때까지 놓지 않는다.
/// 같은 사용자 권한으로 이미 침해된 PC는 막지 못한다 (신뢰 경계 밖).
/// </summary>
public sealed class UpdateFolder : IDisposable
{
    public const string UpdatesName = "updates";

    private readonly List<SafeFileHandle> held = [];

    /// <summary>시도 폴더의 전체 경로</summary>
    public string FullPath { get; }

    private UpdateFolder(string path) => FullPath = path;

    /// <summary>
    /// <paramref name="userData"/>(앱 사용자 폴더, 보통 <c>%LOCALAPPDATA%\ClutchLink</c>) 아래에 새 시도 폴더를 만들고 연다.
    /// 사용자 폴더의 부모(<c>%LOCALAPPDATA%</c>)를 믿는 기준으로 삼아 그 아래 마디만 검사한다.
    /// </summary>
    public static UpdateFolder Create(string userData)
    {
        var root = Path.GetFullPath(userData);
        var folder = new UpdateFolder(Path.Combine(root, UpdatesName, Guid.NewGuid().ToString("N")));
        try
        {
            folder.Hold(root, create: false);
            folder.Hold(Path.Combine(root, UpdatesName), create: true);
            folder.Hold(folder.FullPath, create: true, mustBeNew: true, delete: true);   // 지울 때도 이 핸들로 (이름으로 다시 열지 않는다)
            return folder;
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    /// <summary>앱이 새로 만드는 파일 (이미 있으면 실패)</summary>
    public FileStream CreateNew(string name)
    {
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..") throw new ArgumentException("파일 이름", nameof(name));
        return new FileStream(Path.Combine(FullPath, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    public string PathOf(string name) => Path.Combine(FullPath, name);

    /// <summary>쥔 핸들을 놓는다 (폴더는 지우지 않는다)</summary>
    public void Dispose()
    {
        for (int i = held.Count - 1; i >= 0; i--) held[i].Dispose();
        held.Clear();
    }

    /// <summary>
    /// 이 시도 폴더를 지운다 (G4 M13 1·2라운드): 만들 때 연 핸들들(사용자 폴더·<c>updates</c>·시도 폴더, 삭제 공유 없음)을 쥔 채
    /// 안의 보통 파일만 핸들로 지우고, 시도 폴더는 그 핸들에 삭제 표시를 해 닫을 때 지운다. 재분석 지점·하위 폴더는 따라가지도 지우지도 않는다.
    /// 지웠으면 true (남은 것이 있으면 폴더는 그대로).
    /// </summary>
    public bool Delete()
    {
        try { return held.Count == 3 && DeleteHeld(held[2], FullPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        finally { Dispose(); }
    }

    /// <summary>
    /// <c>updates</c> 아래에서 <paramref name="olderThan"/>보다 오래된 시도 폴더를 지운다 (설계 U4 4절 10, G4 M13 1라운드 차단 3).
    /// 만들 때와 같이 사용자 폴더·<c>updates</c>를 링크를 따라가지 않고 쥔 뒤에만 정리하고(경로에 링크가 있으면 아무것도 지우지 않음),
    /// 앱이 만든 이름(32자 16진수)의 보통 폴더만 지운다.
    /// </summary>
    public static int CleanupOld(string userData, TimeSpan olderThan, DateTime nowUtc)
    {
        var root = Path.GetFullPath(userData);
        var updates = Path.Combine(root, UpdatesName);
        if (!Directory.Exists(updates)) return 0;
        using var holder = new UpdateFolder(updates);
        try
        {
            holder.Hold(root, create: false);
            holder.Hold(updates, create: false);
        }
        catch (IOException) { return 0; }
        int removed = 0;
        foreach (var dir in Directory.EnumerateDirectories(updates))
        {
            var name = Path.GetFileName(dir);
            if (name.Length != 32 || !name.All(Uri.IsHexDigit)) continue;
            try
            {
                // 링크를 따라가지 않고 삭제 권한으로 쥔다 (링크·폴더 아님이면 거부). 쥔 뒤의 경로는 그 객체다 (삭제 공유가 없어 이름 바꾸기 막힘)
                try { holder.Hold(dir, create: false, delete: true); }
                catch (IOException) { continue; }
                var h = holder.held[^1];
                holder.held.RemoveAt(holder.held.Count - 1);
                using (h)
                {
                    if (nowUtc - Directory.GetCreationTimeUtc(dir) < olderThan) continue;
                    if (DeleteHeld(h, dir)) removed++;   // 실제로 지운 것만 센다 (G4 2라운드 중요 2)
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return removed;
    }

    /// <summary>
    /// 쥔 시도 폴더(<paramref name="dir"/>, 핸들 <paramref name="dirHandle"/>) 안의 보통 파일을 하나씩 링크를 따라가지 않고 삭제 권한으로 열어
    /// 보통 파일임을 핸들로 확인한 뒤 그 핸들에 삭제 표시를 한다. 하나라도 남으면 false. 다 지웠으면 폴더 핸들에 삭제 표시 (닫을 때 지워짐).
    /// </summary>
    private static bool DeleteHeld(SafeFileHandle dirHandle, string dir)
    {
        bool left = false;
        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
        {
            using var f = CreateFileW(entry, DeleteAccess | FileReadAttributes, 0, IntPtr.Zero, OpenExisting, FileFlagOpenReparsePoint | FileFlagBackupSemantics, IntPtr.Zero);
            if (f.IsInvalid || !GetFileInformationByHandleEx(f, FileAttributeTagInfoClass, out var tag, (uint)Marshal.SizeOf<FileAttributeTagInfo>())
                || (tag.FileAttributes & (FileAttributeReparsePoint | FileAttributeDirectory | FileAttributeReadOnly)) != 0 || !MarkDelete(f))
            {
                left = true;   // 쓰는 중(설치기 실행 중)·링크·하위 폴더: 건드리지 않는다
                continue;
            }
        }
        return !left && MarkDelete(dirHandle);   // 비어 있지 않으면 실패
    }

    private static bool MarkDelete(SafeFileHandle h)
    {
        byte yes = 1;
        return SetFileInformationByHandle(h, FileDispositionInfoClass, ref yes, 1);
    }

    private void Hold(string path, bool create, bool mustBeNew = false, bool delete = false)
    {
        if (create)
        {
            if (!CreateDirectoryW(path, IntPtr.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ErrorAlreadyExists || mustBeNew) throw new IOException($"폴더를 만들지 못했습니다 ({err})", err);
            }
        }
        // 링크를 따라가지 않고(OPEN_REPARSE_POINT) 폴더로(BACKUP_SEMANTICS) 연다. 삭제 공유 없이: 이름 바꾸기·지우기 막음
        // 목록 읽기 권한도 함께: 속성 읽기만 가진 핸들은 공유 규칙 검사에 들어가지 않아 이름 바꾸기를 막지 못한다
        var h = CreateFileW(path, FileListDirectory | FileReadAttributes | (delete ? DeleteAccess : 0), FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
        if (h.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            h.Dispose();
            throw new IOException($"폴더를 열지 못했습니다 ({err})", err);
        }
        if (!GetFileInformationByHandleEx(h, FileAttributeTagInfoClass, out var tag, (uint)Marshal.SizeOf<FileAttributeTagInfo>()))
        {
            int err = Marshal.GetLastWin32Error();
            h.Dispose();
            throw new IOException($"폴더 속성을 읽지 못했습니다 ({err})", err);
        }
        if ((tag.FileAttributes & FileAttributeReparsePoint) != 0 || (tag.FileAttributes & FileAttributeDirectory) == 0)
        {
            h.Dispose();
            throw new IOException("업데이트 폴더 경로에 링크가 있습니다");
        }
        held.Add(h);
    }

    private const uint FileListDirectory = 0x0001, FileReadAttributes = 0x0080, DeleteAccess = 0x00010000;
    private const uint FileShareRead = 0x1, FileShareWrite = 0x2;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000, FileFlagOpenReparsePoint = 0x00200000;
    private const int FileAttributeTagInfoClass = 9, FileDispositionInfoClass = 4;
    private const uint FileAttributeReparsePoint = 0x400, FileAttributeDirectory = 0x10, FileAttributeReadOnly = 0x1;
    private const int ErrorAlreadyExists = 183;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInfo { public uint FileAttributes; public uint ReparseTag; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(string path, IntPtr security);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int infoClass, out FileAttributeTagInfo info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle h, int infoClass, ref byte deleteFile, uint size);
}

/// <summary>
/// 인터넷 출처 표시 (설계 U4 4절 6): <c>Zone.Identifier</c> 대체 데이터 스트림, ZoneId=3. "인터넷에서 온 파일" 표시일 뿐이고
/// 브라우저와 같은 Attachment Manager 정책·SmartScreen 동작을 보장하지 않는다. 쓰지 못하면 예외 (부르는 쪽이 앱 안 실행을 멈춘다).
/// </summary>
public static class ZoneMark
{
    public static void Write(string file, Uri hostUrl)
    {
        // 서명 쿼리 없는 최초 GitHub 자산 주소만 (설계 U4 2라운드 3)
        var host = hostUrl.GetLeftPart(UriPartial.Path);
        var text = "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=" + host + "\r\n";
        using var s = new FileStream(file + ":Zone.Identifier", FileMode.Create, FileAccess.Write, FileShare.None);
        var bytes = System.Text.Encoding.ASCII.GetBytes(text);
        s.Write(bytes);
    }

    public static string? Read(string file)
    {
        try { return File.ReadAllText(file + ":Zone.Identifier"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }
}

public enum LaunchOutcome { Started, DryRun, HashMismatch, StateChanged, Cancelled, Failed }

/// <summary>
/// 설치기 시작 (설계 U4 4절 7·8). 쓰기·삭제 공유를 막은 핸들로 열어 해시를 다시 구하고, 그 핸들을 쥔 채 셸 호출 바로 앞에서
/// <paramref name="finalCheck"/>(측정 중·동의 꺼짐 확인과 "업데이트 실행 중" 표시)를 부른 뒤 절대 경로로 연다. 공유 충돌이면 풀고 다시 하지 않는다.
/// </summary>
public static class InstallerLauncher
{
    public static LaunchOutcome Launch(string file, string expectedSha256, Func<bool> finalCheck, bool dryRun, Action<string>? dryRunRecord = null,
        System.Diagnostics.ProcessWindowStyle windowStyle = System.Diagnostics.ProcessWindowStyle.Normal)
    {
        var path = Path.GetFullPath(file);
        using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(locked));
        if (!string.Equals(hash, expectedSha256, StringComparison.OrdinalIgnoreCase)) return LaunchOutcome.HashMismatch;
        if (!finalCheck()) return LaunchOutcome.StateChanged;
        if (dryRun)
        {
            dryRunRecord?.Invoke(path);
            return LaunchOutcome.DryRun;
        }
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true, WindowStyle = windowStyle });
            return p is null ? LaunchOutcome.Failed : LaunchOutcome.Started;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return LaunchOutcome.Cancelled; }   // 사용자가 Windows 실행 확인을 취소
        catch (Win32Exception) { return LaunchOutcome.Failed; }                                               // 스마트 앱 컨트롤 차단·공유 충돌 등
    }
}
