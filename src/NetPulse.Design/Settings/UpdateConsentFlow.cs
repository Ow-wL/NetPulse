namespace NetPulse.Design.Settings;

/// <summary>
/// 업데이트 알림 동의의 저장 경계 (M13 설계 U4 2절). 설정 저장소는 메모리 값을 먼저 바꾸고, 파일을 바꾼 뒤 다시 읽어 검증하므로
/// <see cref="SettingsSaveResult.Failed"/>여도 디스크에 새 값이 있을 수 있다. 그래서 끄기는 사용자 폴더의 표식 파일로도 지킨다.
/// </summary>
public interface IUpdateConsentStore
{
    /// <summary>지금 메모리의 동의 값 (null = 아직 답하지 않음)</summary>
    bool? Check { get; }

    /// <summary>동의 값을 저장한다 (메모리는 결과와 무관하게 바뀐다)</summary>
    SettingsSaveResult Save(bool? check);

    /// <summary>끄기 표식이 있는가. 있는지 알 수 없으면(접근 실패) 있다고 본다</summary>
    bool MarkerPresent();

    bool TryWriteMarker();

    /// <summary>표식을 지운다. 지웠거나 원래 없으면 true</summary>
    bool TryDeleteMarker();
}

/// <summary>사용자에게 알릴 것</summary>
public enum ConsentNotice
{
    None,
    /// <summary>끄기를 저장하지 못했지만 표식으로 다음 실행도 꺼진다</summary>
    OffMarked,
    /// <summary>끄기를 저장하지도 표식으로 남기지도 못했다: 다음 실행에서 켜질 수 있다</summary>
    OffAtRisk,
    /// <summary>켜기를 저장하지 못했다</summary>
    OnNotSaved,
    /// <summary>켜기는 저장했지만 끄기 표식을 지우지 못했다</summary>
    OnMarkerLeft,
}

/// <param name="ForcedOff">저장된 값과 무관하게 이번 실행은 꺼진 것으로 본다</param>
/// <param name="AtRisk">다음 실행에서 사용자가 고르지 않은 켜짐이 될 수 있다 (설정 카드가 계속 알린다)</param>
public sealed record ConsentOutcome(bool ForcedOff, bool AtRisk, ConsentNotice Notice, SettingsSaveResult Saved);

/// <summary>
/// 동의 바꾸기와 시작 때 정리 (G4 M13 2~4라운드). 규칙: 사용자가 끈 것·켜지 못한 것은 다음 실행에서도 꺼져 있어야 하고,
/// 그렇게 남기지 못하면 <see cref="ConsentOutcome.AtRisk"/>로 알린다. 판단은 저장 결과와 표식만 근거로 한다 (메모리 값을 믿지 않음).
/// </summary>
public static class UpdateConsentFlow
{
    /// <summary>시작: 표식이 있으면 이번 실행은 꺼진 채. 끄기 저장을 다시 해 보고 되면 표식을 지운다. 꺼진 채인지 돌려준다.</summary>
    public static bool Start(IUpdateConsentStore s)
    {
        if (!s.MarkerPresent()) return false;
        if (s.Save(false) == SettingsSaveResult.Saved) s.TryDeleteMarker();
        return true;
    }

    public static ConsentOutcome TurnOff(IUpdateConsentStore s)
    {
        var saved = s.Save(false);
        if (saved == SettingsSaveResult.Saved)
            return new(!s.TryDeleteMarker(), false, ConsentNotice.None, saved);   // 표식이 남아도 끄기와 같은 뜻
        bool marked = s.MarkerPresent() || s.TryWriteMarker();
        return new(true, !marked, marked ? ConsentNotice.OffMarked : ConsentNotice.OffAtRisk, saved);
    }

    public static ConsentOutcome TurnOn(IUpdateConsentStore s)
    {
        bool? before = s.Check;
        var saved = s.Save(true);
        if (saved == SettingsSaveResult.Saved && s.TryDeleteMarker()) return new(false, false, ConsentNotice.None, saved);
        // 켜지 못함: 디스크에는 켜짐이 있을 수 있다 → 표식으로 다음 실행을 막고, 저장 값도 되돌린다
        bool marked = s.MarkerPresent() || s.TryWriteMarker();
        bool? back = saved == SettingsSaveResult.Saved ? false : before;
        var rollback = s.Save(back);
        // 표식이 없으면 되돌림 저장이 확인되고 그 값이 켜짐이 아닐 때만 안전하다
        bool atRisk = !marked && (rollback != SettingsSaveResult.Saved || back == true);
        return new(true, atRisk, saved == SettingsSaveResult.Saved ? ConsentNotice.OnMarkerLeft : ConsentNotice.OnNotSaved, saved);
    }
}
