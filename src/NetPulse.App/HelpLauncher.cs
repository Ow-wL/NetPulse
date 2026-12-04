using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using NetPulse.App.Design;
using NetPulse.Design.Tokens;

namespace NetPulse.App;

/// <summary>
/// 도움말 단추 (M13 설계 F): 실제 실행 파일 위치(<see cref="Environment.ProcessPath"/>) 옆의 <c>도움말.html</c>을 기본 브라우저로 연다.
/// <see cref="AppContext.BaseDirectory"/>는 단일 파일 추출 위치라 쓰지 않는다. 파일이 없거나 열지 못하면(exe만 옮긴 경우) 앱 안의 짧은 안내와 설명서 주소.
/// </summary>
public static class HelpLauncher
{
    public const string FileName = "도움말.html";
    public const string GuideUrl = "https://github.com/Ow-wL/NetPulse/tree/main/docs/guide";

    /// <summary>실행 파일 옆의 도움말 파일 (없으면 null).</summary>
    public static string? HelpFile()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || Path.GetDirectoryName(exe) is not { } folder) return null;
        var path = Path.Combine(folder, FileName);
        return File.Exists(path) ? path : null;
    }

    /// <summary>기본 브라우저로 연다 (탐색기에 파일 경로 하나만 넘긴다: 명령 해석 없음). 시작하지 못하면 false.</summary>
    public static bool Open(string path)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false };
        info.ArgumentList.Add(Path.GetFullPath(path));
        try
        {
            using var _ = Process.Start(info);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    /// <summary>앱 안 짧은 도움말 (파일이 없을 때). 상황별 고르기와 이 앱이 알 수 없는 것, 설명서 주소.</summary>
    public static UIElement FallbackContent(Ui ui, bool fileMissing)
    {
        var stack = new StackPanel { Spacing = Space.S3 };
        void Line(string id, string text, TypeStyle style, Microsoft.UI.Xaml.Media.Brush brush)
        {
            var t = Fonts.Wrapped(text, style, brush);
            AutomationProperties.SetAutomationId(t, id);
            stack.Children.Add(t);
        }
        Line("help.fallback.why", fileMissing
            ? "도움말 파일(도움말.html)을 찾지 못했습니다. exe 하나만 옮겨 쓰면 이 파일이 없습니다. zip이나 설치판에는 들어 있습니다."
            : "도움말 파일을 열지 못했습니다.", Typography.Caption, ui.Brushes.Muted);
        Line("help.fallback.quick", "지금 인터넷이 이상하면: 진단 → [빠른 진단 시작] (보통 1분 안).", Typography.Body, ui.Brushes.Ink);
        Line("help.fallback.record", "게임 중에 가끔 렉·끊김이 오면: 측정 → [측정 시작], 렉을 느낄 때 [렉 순간 표시].", Typography.Body, ui.Brushes.Ink);
        Line("help.fallback.report", "끊긴 기록을 보내려면: 리포트 → 측정 고르기 → [내보내기] (기본으로 주소를 가림).", Typography.Body, ui.Brushes.Ink);
        Line("help.fallback.limit", "게임별 점검은 아직 없습니다. 공유기와 인터넷 쪽 대상까지의 응답을 1초마다 잽니다 (게임 서버는 재지 않음).", Typography.Body, ui.Brushes.Ink);
        var url = Fonts.Wrapped("설명서: " + GuideUrl, Typography.Caption, ui.Brushes.Muted);
        url.IsTextSelectionEnabled = true;   // 주소를 골라 복사할 수 있게 (앱이 클립보드를 건드리지 않는다)
        AutomationProperties.SetAutomationId(url, "help.fallback.url");
        stack.Children.Add(url);
        return stack;
    }
}
