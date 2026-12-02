// aion2-overlay fork: new file (see FORK_CHANGES.md).
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;

namespace AionDpsMeter.UI.Services.TimerWindow
{
    /// <summary>
    /// A Blazor window that was just closed can still get a render or an error report from Blazor; posting it to the
    /// disposed WebView2 throws on the UI thread and Windows ends the whole app. Only that exception is swallowed (and
    /// logged): the window is gone anyway. Everything else stays unhandled, as upstream has it.
    /// </summary>
    public static class DisposedWebViewGuard
    {
        private static bool installed;
        private static long ignored;

        public static void Install(ILogger logger)
        {
            if (installed || Application.Current is null) return;
            installed = true;
            Application.Current.DispatcherUnhandledException += (_, e) =>
            {
                if (!IsDisposedWebView(e.Exception))
                {
                    // this ends the app: into the meter's own log too, not only into the Windows event log
                    logger.LogCritical(e.Exception, "The meter closes because of an error");
                    return;
                }
                e.Handled = true;
                // aion2-overlay fork: the stack once, then a count now and then — logged in full every time it filled the
                // log with ~600 MB a day (Nov 2026)
                var n = ++ignored;
                if (n == 1) logger.LogWarning(e.Exception, "A closed window was still being drawn; ignored");
                else if (n % 1000 == 0) logger.LogWarning("A closed window was still being drawn; ignored {Count} times so far", n);
            };
        }

        public static bool IsDisposedWebView(Exception? ex)
        {
            for (; ex is not null; ex = ex.InnerException)
            {
                if (ex is InvalidOperationException && ex.Message.Contains("WebView2", StringComparison.Ordinal)
                    && ex.Message.Contains("disposed", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (ex is ObjectDisposedException && ex.Message.Contains("WebView2", StringComparison.Ordinal))
                    return true;
                if (ex is COMException { HResult: unchecked((int)0x8007139F) } && ex.StackTrace?.Contains("CoreWebView2", StringComparison.Ordinal) == true)
                    return true;
            }
            return false;
        }
    }
}
