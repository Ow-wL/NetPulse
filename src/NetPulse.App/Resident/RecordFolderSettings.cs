using NetPulse.Core.Live;
using NetPulse.Design.Settings;

namespace NetPulse.App.Resident;

/// <summary>설정 저장 경계(<see cref="SettingsStore"/>)의 records 묶음을 Core 옮기기 서비스에 잇는다 (M9 설계 B1·B3).</summary>
public sealed class RecordFolderSettings(SettingsStore store) : IRecordFolderSettings
{
    public bool Writable => store.RecordsWritable;

    public RecordFolders Read()
    {
        var r = store.Current.Records;
        return new RecordFolders(r.Folder, r.ExtraFolders, r.Move is { } m ? new MoveLog(m.Kind, m.From, m.To, m.Ids, m.Hashes, m.Done, m.Step) : null, r.Legacy);
    }

    public bool Save(RecordFolders next)
    {
        if (!store.RecordsWritable) return false;
        var journal = next.Move is { } m ? new MoveJournal(m.Kind, m.From, m.To, m.Ids, m.Hashes, MoveJournal.StepMoving, m.Done) : null;
        // 읽기 전용 위치(M13 A1-8)는 옮기기가 바꾸지 않는다: 기존 값을 그대로 둔다
        var result = store.Update(f => f with { Records = f.Records with { Folder = next.Folder, ExtraFolders = next.Extra, Move = journal } });
        return result == SettingsSaveResult.Saved && store.Current.Records.Folder == next.Folder;
    }
}

/// <summary>시작 때 기록 위치 상태 (설정 카드가 보인다).</summary>
/// <param name="Interrupted">지난 실행의 옮기기가 중간에 끊겼다</param>
/// <param name="JournalProblem">일지를 확인하지 못했다 (자동 동작 없음, records 저장 금지)</param>
/// <param name="LegacyConflict">고른 저장 위치가 이전 이름 앱의 기록 위치(또는 그 안)라 기본 위치에 쓴다 (G4 M13 2·3라운드)</param>
/// <param name="LegacyReset">그래서 저장 위치 설정을 기본으로 되돌려 저장했다 (아니면 이번 실행만 우회)</param>
/// <param name="WriteBlocked">기본·대체 위치까지 옛 위치에 걸려 측정 시작을 막은 이유 (없으면 null)</param>
public sealed record RecordStartup(bool Interrupted, string? JournalProblem, bool LegacyConflict = false, bool LegacyReset = false, string? WriteBlocked = null);

/// <summary>설정 화면이 쓰는 상주·기록 위치 도구 (M9).</summary>
/// <param name="TermsNotSaved">사용 조건 동의를 기록하지 못했다 (이번 실행만 기억, 홈 상단 띠로 알림, M10 A2).</param>
/// <param name="Migration">이전 이름의 데이터 이어받기 결과 (M13 A1). 이관 대상이 아닌 실행(데모·<c>--user-data</c>)이면 null.</param>
public sealed record ResidentServices(RecordMoveService Moves, RecordWorkGate WorkGate, RecordStartup RecordStartup, bool TermsNotSaved = false,
    NetPulse.Design.Settings.MigrationResult? Migration = null);

/// <summary>
/// 시험 주입 <c>--move-fail</c> (M9 설계 7.2-11): cross(다른 볼륨처럼 복사 경로), copy:&lt;id&gt;(그 기록 복사 실패),
/// delete:&lt;id&gt;(원본 삭제 실패), kill-after:&lt;n&gt;(n개 옮긴 뒤 프로세스 강제 종료).
/// </summary>
public sealed class FaultMoveOps(string spec) : NetPulse.Core.Records.DiskMoveOps
{
    private string Arg => spec[(spec.IndexOf(':') + 1)..];
    public override bool SameVolume(string a, string b) => spec is not ("cross" or "hold" or "hold-long") && !spec.StartsWith("copy:", StringComparison.Ordinal) && !spec.StartsWith("delete:", StringComparison.Ordinal) && base.SameVolume(a, b);
    public override void CopyFile(string from, string to)
    {
        if (spec == "hold") Thread.Sleep(NetPulse.Design.Tokens.Waits.MoveHoldTest);
        if (spec == "hold-long")
        {
            // 지연 구간에 들어갔다는 신호 (G4 M9 4라운드 1: 시험이 .moving 폴더 대신 이것을 기다린다. 폴더는 지연보다 먼저 생긴다)
            Interlocked.Increment(ref holdEntered);
            HoldEnteredChanged?.Invoke();
            Thread.Sleep(NetPulse.Design.Tokens.Waits.MoveHoldLongTest);   // 옮기는 중 장면: 파일마다 멈춤 (멈추기로 풀린다)
        }
        if (spec.StartsWith("copy:", StringComparison.Ordinal) && from.Contains(Arg, StringComparison.Ordinal)) throw new IOException("시험: 복사 실패");
        base.CopyFile(from, to);
    }
    public override void DeleteDirectory(string path)
    {
        if (spec.StartsWith("delete:", StringComparison.Ordinal) && Path.GetFileName(path).StartsWith(Arg, StringComparison.Ordinal)) throw new IOException("시험: 삭제 실패");
        base.DeleteDirectory(path);
    }
    public override void RenameDirectory(string from, string to)
    {
        if (spec.StartsWith("delete:", StringComparison.Ordinal) && Path.GetFileName(from).StartsWith(Arg, StringComparison.Ordinal)
            && !Path.GetFileName(from).EndsWith(NetPulse.Core.Records.RecordMover.MovingSuffix, StringComparison.Ordinal)) throw new IOException("시험: 이름 바꾸기 실패");
        base.RenameDirectory(from, to);
    }

    private static int holdEntered;

    /// <summary>시험 전용: <c>hold-long</c> 지연에 들어간 횟수 (진단 값 <c>records.holdEntered</c>).</summary>
    public static int HoldEntered => Volatile.Read(ref holdEntered);

    /// <summary>지연에 들어갈 때 (작업자 스레드에서 부른다; 셸이 진단 값을 다시 쓰게).</summary>
    public static event Action? HoldEnteredChanged;

    public static void Configure(RecordMoveService moves, string spec)
    {
        moves.Ops = new FaultMoveOps(spec);
        if (spec.StartsWith("kill-after:", StringComparison.Ordinal) && int.TryParse(spec[11..], out var n))
            moves.AfterRecordForTest = done => { if (done >= n) System.Diagnostics.Process.GetCurrentProcess().Kill(); };
    }
}
