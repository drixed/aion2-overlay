using System;
using System.Windows.Threading;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.Wpf;

namespace AionDpsMeter.UI.Services.Windowing
{
    /// <summary>
    /// Reusable template for a chromeless window hosting one BlazorWebView.
    /// Identical shape/behavior to the original hand-written SettingsWindow.xaml —
    /// same init order (InitializeComponent, then RootComponents, then Services) —
    /// just parameterized so you don't need a new .xaml file per Blazor page.
    ///
    /// Usage (replaces `new SettingsWindow { DataContext = settingsViewModel }`):
    ///
    ///   var win = new BlazorWindow(App.AppHost.Services, typeof(SettingsPage))
    ///   {
    ///       Width = 500,
    ///       Height = 900,
    ///       DataContext = settingsViewModel,
    ///   };
    ///   windowManager.Open(WindowKey.Settings, win, isSingleton: true, owner: this);
    ///
    /// Non-Blazor windows (StatEfficiencyCalculator,
    /// WhatsNew) don't use this at all — they stay their own hand-authored
    /// Window/XAML classes, built the same way you already build them.
    /// </summary>
    public partial class BlazorWindow : System.Windows.Window
    {
        /// <param name="services">Usually App.AppHost.Services.</param>
        /// <param name="componentType">The Razor page/component to render at #app (e.g. typeof(SettingsPage)).</param>
        /// <param name="hostPage">Override if a page needs a different host HTML file. Defaults to "wwwroot/index.html" (set in XAML).</param>
        /// <param name="windowParameter">Optional component parameter receiving the host for activation and owned dialogs.</param>
        public BlazorWindow(IServiceProvider services, Type componentType, string? hostPage = null, string? windowParameter = null)
        {
            InitializeComponent();

            if (hostPage is not null)
                BlazorWebView.HostPage = hostPage;

            // Exact same order as the working SettingsWindow.xaml.cs:
            // RootComponents added first, then Services assigned.
            BlazorWebView.RootComponents.Add(new RootComponent
            {
                Selector = "#app",
                ComponentType = componentType,
                Parameters = windowParameter is null ? null : new Dictionary<string, object?> { [windowParameter] = this }
            });
            BlazorWebView.Services = services;

            BlazorWebView.BlazorWebViewInitialized += (_, e) =>
                e.WebView.DefaultBackgroundColor = System.Drawing.Color.Transparent;

            // aion2-overlay fork: closing a WPF window does not dispose its Blazor page — its timers went on for good (a closed
            // history window still copied the fight every second, drew into a dead WebView and kept its memory)
            Closed += async (_, _) =>
            {
                closed = true;
                if (!closing) await DisposePageAsync();
            };
        }

        // aion2-overlay fork: the page stops first, the WebView goes next, the window last (upstream closes its player details
        // so). The other way round a page still loading something wrote to a WebView that was gone, and that closed the meter.
        private bool closing, closed, pageGone;

        protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (pageGone || e.Cancel) return;
            e.Cancel = true; // ignored when the whole app closes: then Closed comes at once
            if (closing) return;
            closing = true;
            try
            {
                await Dispatcher.Yield(DispatcherPriority.Background); // the answer to the click on ✕ still gets out
                if (BlazorWebView.RootComponents.Count > 0) BlazorWebView.RootComponents.RemoveAt(0);
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
            catch (Exception) { /* closing goes on */ }
            await DisposePageAsync();
            pageGone = true;
            if (!closed) Close();
        }

        private async Task DisposePageAsync()
        {
            try { await BlazorWebView.DisposeAsync(); }
            catch (Exception) { /* the WebView may be gone already */ }
        }
    }
}
