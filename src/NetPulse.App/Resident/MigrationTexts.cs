using NetPulse.Design.Settings;

namespace NetPulse.App.Resident;

/// <summary>이전 이름의 데이터 이어받기(M13 설계 A1) 안내 글. 경로·값은 넣지 않는다.</summary>
public static class MigrationTexts
{
    private static string Legacy => NetPulse.Core.Product.LegacyName;
    private static string Name => NetPulse.Core.Product.Name;

    /// <summary>고른 저장 위치가 이전 이름 앱의 기록 위치(또는 그 안)일 때 (G4 M13 2·3라운드). 되돌림을 저장했는지에 따라</summary>
    public static string LegacyConflict(bool reset) => reset
        ? $"고른 저장 위치는 {Legacy}가 쓰던 폴더라 저장 위치를 기본 위치로 되돌렸습니다. 그 폴더의 기록은 읽기만 합니다. 다른 폴더를 쓰려면 [위치 바꾸기]를 누르세요."
        : $"고른 저장 위치는 {Legacy}가 쓰던 폴더라 이번 실행은 새 측정을 기본 위치에 저장합니다. 그 폴더의 기록은 읽기만 합니다. 끊긴 옮기기가 정리되고 설정을 저장할 수 있으면 다음 시작에서 저장 위치를 기본 위치로 되돌립니다.";

    /// <summary>기본·대체 위치까지 이전 이름 앱의 기록 위치에 걸릴 때 (사용자가 만든 링크, G4 M13 3라운드 차단 2)</summary>
    public static string WriteBlocked => $"기록 저장 위치가 {Legacy}가 쓰던 폴더와 같아 측정을 시작할 수 없습니다. 사용자 폴더의 링크를 확인하세요.";

    /// <summary>홈 안내 (이번 시작에서 이관을 시도했을 때만, A1-9). 없으면 null.</summary>
    public static string? HomeNotice(MigrationResult? r)
    {
        if (r is not { Ran: true }) return null;
        return r.State switch
        {
            MigrationState.Done => DoneText(r),
            MigrationState.Deferred => DeferredText(r.Reason),
            MigrationState.Failed => $"{Legacy}에서 쓰던 데이터를 이어받지 못했습니다. 새로 시작합니다. 설정 > 기록 저장 위치에서 다시 시도할 수 있습니다.",
            _ => null,
        };
    }

    /// <summary>홈 안내의 정도: 이어받음은 알림, 보류·실패는 주의.</summary>
    public static bool IsWarning(MigrationResult r) => r.State is MigrationState.Deferred or MigrationState.Failed;

    /// <summary>설정 화면의 상태 줄 (보류·실패일 때). 없으면 null.</summary>
    public static string? SettingsStatus(MigrationResult? r) => r?.State switch
    {
        MigrationState.Deferred => DeferredText(r.Reason),
        MigrationState.Failed => $"{Legacy}에서 쓰던 데이터를 이어받지 못했습니다.",
        _ => null,
    };

    /// <summary>[다시 시도]를 낼 상태인가 (A1-7).</summary>
    public static bool CanRetry(MigrationResult? r) => r?.State is MigrationState.Deferred or MigrationState.Failed;

    public static string RetryRequested => $"다음에 {Name}를 시작할 때 다시 이어받습니다. 앱을 다시 시작하세요.";

    public static string RetryFailed => "다시 시도를 예약하지 못했습니다. 앱을 다시 시작해 보세요.";

    /// <summary>읽기 전용 기록 위치 안내 (A1-8).</summary>
    public static string ReadOnlyFolders(int count) =>
        $"{Legacy}의 기록 (읽기 전용) {count}곳도 목록에 보입니다. 열기·비교·리포트 내보내기만 하고, 메모 고치기·옮기기는 하지 않습니다.";

    private static string DoneText(MigrationResult r)
    {
        var items = new List<string>();
        if (r.Copied.Contains("settings")) items.Add("설정");
        if (r.Copied.Contains("profiles")) items.Add("측정 설정");
        if (r.Copied.Contains("diagnoses")) items.Add($"진단 기록 {r.DiagnosesCopied}개");
        string text = items.Count > 0 ? $"{Legacy}에서 이어받았습니다: {string.Join(", ", items)}." : $"{Legacy}에서 이어받을 설정이 없었습니다.";
        if (r.Linked > 0) text += $" 옛 기록 {r.Linked}곳은 기록 화면에서 읽기 전용으로 볼 수 있습니다.";
        if (r.Skipped.Count > 0) text += " 형식이 맞지 않는 항목은 건너뛰었습니다.";
        return text;
    }

    private static string DeferredText(string? reason) => reason switch
    {
        MigrationReason.LegacyRunning => $"{Legacy}가 실행 중이라 이전 데이터를 아직 이어받지 못했습니다. {Legacy}를 종료한 뒤 {Name}를 다시 시작하세요.",
        MigrationReason.LegacyMoving => $"{Legacy}에서 기록 옮기기가 끝나지 않아 이전 데이터를 아직 이어받지 못했습니다. {Legacy}에서 기록 옮기기를 먼저 마치세요.",
        MigrationReason.TargetMoving => $"기록 옮기기가 끝나지 않아 {Legacy}의 기록 위치를 아직 연결하지 못했습니다. 옮기기를 마친 뒤 다시 시작하세요.",
        _ => $"이전 데이터를 아직 이어받지 못했습니다. {Name}를 다시 시작하면 다시 시도합니다.",
    };
}
