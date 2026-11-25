using Microsoft.UI.Xaml.Controls;
using NetPulse.App.Screens;

namespace NetPulse.App.Update;

/// <summary>
/// 새 판 알림 동의 (M13 설계 U4 2절). 사용 조건에 동의한 뒤 첫 화면(처음 측정 설정·홈)에서 초기 가이드보다 먼저 한 번 묻는다.
/// [알림 받기]·[받지 않기], Esc·닫기는 받지 않기와 같고 다시 묻지 않는다 (설정에서 켤 수 있음). <c>--update off</c>인 실행에서는 묻지 않는다.
/// </summary>
public static class UpdateConsent
{
    public const string Title = "새 판 알림을 받을까요?";

    public const string Message = "알림을 켜면 ClutchLink가 보통 하루에 한 번 GitHub에서 새 판이 있는지 확인합니다. "
        + "이때 GitHub에 이 PC의 IP 주소와 ClutchLink 판 번호가 전달됩니다. 측정 기록과 설정은 보내지 않습니다. 설정에서 언제든 끌 수 있습니다.";

    private static bool askedThisRun;

    /// <summary>물어야 하면 대화상자를 열고 true (닫힌 뒤 <paramref name="then"/>을 부른다). 묻지 않으면 false.</summary>
    public static bool AskIfNeeded(ScreenContext c, Control? opener, Action then)
    {
        if (askedThisRun || c.Updates is not { NeedsConsent: true } updates || c.Dialog.IsOpen) return false;
        askedThisRun = true;
        void Closed(bool confirmed)
        {
            c.Dialog.Closed -= Closed;
            updates.SetConsent(confirmed);
            then();
        }
        c.Dialog.Closed += Closed;
        c.Dialog.Open(opener, Title, Message, "알림 받기", "받지 않기");
        c.Log.Write("updateConsentAsked", null);
        return true;
    }
}
