using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using NetPulse.App.Design;
using NetPulse.App.Design.Controls;
using NetPulse.Design.Settings;
using NetPulse.Design.Tokens;

namespace NetPulse.App.Screens;

/// <summary>
/// 초기 가이드 "시작 전에 알아 두기" (M13 설계 E). 네 장: 지금 짧게 확인 / 게임하는 동안 기록 / 끊겼을 때 / 도움말과 알 수 없는 것.
/// <list type="bullet">
/// <item>보이는 때: 첫 실행 연결 확인 화면에서 [이대로 측정 시작]을 누르기 전 한 번, 또는(이관 사용자처럼 첫 실행 화면을 건너뛰면) 첫 홈에서 한 번.</item>
/// <item>건너뛰기·끝까지 보기 모두 <see cref="GuideState"/>에 남기고(본 시각·건너뜀), 설정 > 정보의 [초기 가이드 다시 보기]로 다시 연다.</item>
/// <item>대화상자 안 단추로 넘긴다 (키보드·화면 읽기 프로그램). 움직임은 대화상자 공통 등장만 (움직임 줄이기를 따른다).</item>
/// <item>실행 인수 <c>--guide on|off</c>가 있으면 그것이 이긴다 (UI 시험은 off로 기존 장면을 지킨다).</item>
/// </list>
/// </summary>
public static class FirstGuide
{
    private static readonly (string Title, string Body)[] Pages =
    [
        ("지금 인터넷이 이상하면: 짧게 확인",
            "왼쪽 막대 [진단] → [빠른 진단 시작]. 보통 1분 안에 내 PC·공유기·인터넷 쪽을 차례로 확인하고, 어디부터 볼지 알려 줍니다. 짧은 확인이라 가끔 생기는 끊김은 놓칠 수 있습니다."),
        ("게임 중에 가끔 렉이 오면: 켜 두고 기록",
            "[측정 시작]을 누르고 게임을 하세요. 렉을 느끼면 ClutchLink에서 [렉 순간 표시](Ctrl+M)를 누릅니다. "
            + "기본 10분 동안 재고, 중간에 멈춰도 그때까지의 기록이 남습니다. 측정 중에 창을 닫아도 알림 영역(트레이)에서 계속 잽니다. PC가 절전에 들어간 동안은 잴 수 없습니다."),
        ("끝나면: 요약을 보고 다음에 해 볼 것",
            "무엇이 응답했고 무엇이 응답하지 않았는지, 표시한 렉 순간에 무엇이 관측됐는지, 다음에 확인해 볼 것 한두 가지가 나옵니다. "
            + "무언가를 바꿔 봤다면 [같은 설정으로 다시 재기]로 전과 후를 나란히 봅니다. 통신사나 고객지원에 보낼 때는 [리포트]에서 주소를 가린 파일과 문의 요약을 만듭니다."),
        ("도움말과 이 앱이 알 수 없는 것",
            "왼쪽 막대 아래 [도움말]에서 인터넷 없이 사용 설명서를 볼 수 있습니다. "
            + "이 앱은 공유기와 인터넷 쪽 대상까지의 응답을 1초마다 잽니다. 게임 서버까지는 재지 않고, 화면 버벅임·입력 지연처럼 네트워크가 아닌 렉은 가릴 수 없습니다."),
    ];

    private static bool shownThisRun;
    private static int page;

    /// <summary>진단 값 (UI 시험): 열림 여부, 지금 장, 마지막 결과(finished·skipped).</summary>
    public static object Diag(ScreenContext c) => new { open = isOpen, page, last = lastResult, seen = c.Settings.Current.GuideOrDefault.Seen, skipped = c.Settings.Current.GuideOrDefault.Skipped };

    private static bool isOpen;
    private static string? lastResult;

    /// <summary>필요하면 한 번 연다 (본 적 없음, 이번 실행에서 아직 안 띄움, 다른 대화상자 없음, 실행 인수가 막지 않음).</summary>
    public static void ShowIfNeeded(ScreenContext c, Control? opener)
    {
        // 새 판 알림 동의를 먼저 묻는다 (M13 설계 U4 2절). 닫히면 가이드를 이어서 띄운다
        if (NetPulse.App.Update.UpdateConsent.AskIfNeeded(c, opener, () => ShowIfNeeded(c, opener))) return;
        if (shownThisRun || c.Dialog.IsOpen) return;
        bool want = c.Options.Guide ?? !c.Settings.Current.GuideOrDefault.Seen;
        if (!want) return;
        Show(c, opener);
    }

    /// <summary>연다 (설정의 [다시 보기]도 이것).</summary>
    public static void Show(ScreenContext c, Control? opener)
    {
        if (c.Dialog.IsOpen) return;
        shownThisRun = true;
        page = 0;
        var ui = c.Ui;
        var title = Fonts.Wrapped("", Typography.Headline, ui.Brushes.Ink);
        AutomationProperties.SetAutomationId(title, "guide.title");
        var body = Fonts.Wrapped("", Typography.Body, ui.Brushes.Ink);
        AutomationProperties.SetAutomationId(body, "guide.body");
        var step = Fonts.Text("", Typography.Caption, ui.Brushes.Muted);
        AutomationProperties.SetAutomationId(step, "guide.step");
        var prev = new GlassButton(ui, ButtonKind.Secondary, "guide.prev", "이전", Icons.Back);
        var next = new GlassButton(ui, ButtonKind.Primary, "guide.next", "다음", Icons.Chevron);
        void Render()
        {
            var (t, b) = Pages[page];
            title.Text = Fonts.KeepAll(t);
            AutomationProperties.SetName(title, t);
            body.Text = Fonts.KeepAll(b);
            AutomationProperties.SetName(body, b);
            step.Text = $"{page + 1} / {Pages.Length}";
            prev.IsEnabled = page > 0;
            next.SetLabel(page == Pages.Length - 1 ? "시작하기" : "다음");
            c.QueueDiag();
        }
        prev.Click += (_, _) => { if (page > 0) { page--; Render(); } };
        next.Click += (_, _) =>
        {
            if (page < Pages.Length - 1) { page++; Render(); return; }
            c.Dialog.Close(true);   // 끝까지 봄
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Space.S3 };
        buttons.Children.Add(prev);
        buttons.Children.Add(next);
        var stack = new StackPanel { Spacing = Space.S4 };
        stack.Children.Add(step);
        stack.Children.Add(title);
        stack.Children.Add(body);
        stack.Children.Add(buttons);
        Render();
        isOpen = true;
        void Closed(bool finished)
        {
            c.Dialog.Closed -= Closed;
            isOpen = false;
            lastResult = finished ? "finished" : "skipped";
            var state = new GuideState(DateTimeOffset.Now.ToString("o", System.Globalization.CultureInfo.InvariantCulture), Skipped: !finished);
            c.Settings.Update(f => f with { Guide = state });   // 저장하지 못해도 이번 실행에는 다시 띄우지 않는다
            c.Log.Write("guide", new { result = lastResult, page });
            c.QueueDiag();
        }
        c.Dialog.Closed += Closed;
        c.Dialog.OpenContent(opener, "시작 전에 알아 두기", stack, "건너뛰기", Size.GuideWidth, 420);
        next.Loaded += (_, _) => next.Focus(FocusState.Programmatic);
    }
}
