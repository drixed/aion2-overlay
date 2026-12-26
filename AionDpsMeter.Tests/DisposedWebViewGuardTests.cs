// aion2-overlay fork: new file (see FORK_CHANGES.md).
using AionDpsMeter.UI.Services.TimerWindow;

namespace AionDpsMeter.Tests;

public sealed class DisposedWebViewGuardTests
{
    // 07.12 15:14, the meter's log: a closed window's page is disposed now (v217), and Blazor's late error report hit its manager
    private const string ClosedPageStack =
        "   at Microsoft.AspNetCore.Components.WebView.WebView2.WebView2WebViewManager.SendMessage(String message)\n" +
        "   at Microsoft.AspNetCore.Components.WebView.IpcSender.<>c__DisplayClass13_0.<DispatchMessageWithErrorHandling>b__0()\n" +
        "   at System.Windows.Threading.DispatcherOperation.InvokeDelegateCore()";

    [Fact]
    public void A_late_message_to_a_closed_windows_page_is_ignored()
    {
        Assert.True(DisposedWebViewGuard.IsDisposedWebViewError(typeof(ObjectDisposedException), "Cannot access a disposed object.", 0, ClosedPageStack));
    }

    // 03.12, 19.12, 23.12 and 26.12 19:46: a window closed with its own ✕ — the page's answer to that very click found no WebView
    private const string ClosedControlStack =
        "   at Microsoft.Web.WebView2.Wpf.WebView2Base.get_CoreWebView2()\n" +
        "   at Microsoft.AspNetCore.Components.WebView.IpcSender.<>c__DisplayClass13_0.<DispatchMessageWithErrorHandling>b__0()\n" +
        "   at System.Windows.Threading.DispatcherOperation.InvokeDelegateCore()";

    [Fact]
    public void A_late_message_to_a_closed_windows_control_is_ignored()
    {
        Assert.True(DisposedWebViewGuard.IsDisposedWebViewError(typeof(ObjectDisposedException), "Cannot access a disposed object.", 0, ClosedControlStack));
    }

    [Fact]
    public void The_known_cases_still_count()
    {
        Assert.True(DisposedWebViewGuard.IsDisposedWebViewError(typeof(InvalidOperationException),
            "CoreWebView2 members cannot be accessed after the WebView2 control is disposed.", 0, null));
        Assert.True(DisposedWebViewGuard.IsDisposedWebViewError(typeof(System.Runtime.InteropServices.COMException), "Группа или ресурс",
            unchecked((int)0x8007139F), "   at Microsoft.Web.WebView2.Core.CoreWebView2.PostWebMessageAsString(String webMessageAsString)"));
    }

    [Fact]
    public void A_disposed_object_in_the_meters_own_code_is_a_real_error()
    {
        Assert.False(DisposedWebViewGuard.IsDisposedWebViewError(typeof(ObjectDisposedException), "Cannot access a disposed object.", 0,
            "   at AionDpsMeter.UI.Pages.HistoryBrowserPage.RefreshCurrent()\n   at System.Windows.Threading.DispatcherOperation.InvokeDelegateCore()"));
        Assert.False(DisposedWebViewGuard.IsDisposedWebViewError(typeof(NullReferenceException), "Object reference not set", 0, ClosedPageStack));
    }
}
