using AionDpsMeter.Services.Extensions;
using AionDpsMeter.Services.Models;
using AionDpsMeter.Services.PacketCapture;
using AionDpsMeter.Services.Services;
using AionDpsMeter.Services.Services.Entity;
using AionDpsMeter.Services.Services.Session;
using AionDpsMeter.Services.Services.Session.Persistence;
using AionDpsMeter.Services.Services.Settings;
using AionDpsMeter.Services.Services.Timed;
using AionDpsMeter.Services.Services.Update;
using AionDpsMeter.Core.Windowing;
using AionDpsMeter.UI.Services.Windowing;
using AionDpsMeter.UI.ViewModels;
using AionDpsMeter.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using System;
using System.Windows;

namespace AionDpsMeter.UI
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        public static IHost AppHost { get; private set; }

        public App()
        {
            ConfigureWebView2Arguments();


            AppHost = Host.CreateDefaultBuilder()
                .UseSerilog((context, services, loggerConfiguration) =>
                {
                    loggerConfiguration
                        .ReadFrom.Configuration(context.Configuration);
                })
                .ConfigureServices((context, services) =>
                {
                    services.AddCombatHistoryPersistence("combat-history.db");
                   
                    services.AddSingleton<IAppSettingsService, AppSettingsService>();
                    services.AddSingleton<UpdateCheckerService>();
                    services.AddSingleton<FilePacketWriter>();
                    services.AddSingleton<TcpStreamBuffer>();

                    //services.AddSingleton<IPacketCaptureDevice, FilePacketCaptureDevice>();
                    services.AddSingleton<IPacketCaptureDevice, CaptureDevice>();

                    services.AddSingleton<EntityTracker>();
                    services.AddKeyedSingleton<ITimedEventTracker, BuffTimedEventTracker>("Buffs");
                    services.AddKeyedSingleton<ITimedEventTracker, SkillCdTimedEventTracker>("SkillCdUpdate");
                    services.AddSingleton<IPlayerBuffStackTracker, PlayerBuffStackTracker>();
                    services.AddSingleton<CombatSessionManager>();
                    services.AddPacketProcessingRouting();
                    services.AddSingleton<IPacketService, PacketPipelineService>();

                    services.AddWindowManager();


                    services.AddSingleton<SettingsViewModel>();
                    services.AddSingleton<MainViewModel>();
                    services.AddSingleton<MainWindow>();
                    services.AddSingleton<SettingsWindow>();
                    services.AddWpfBlazorWebView();
                    AionDpsMeter.UI.Services.TimerWindow.TimersOverlayServices.AddTimersOverlay(services); // aion2-overlay fork

                })
                .Build();
        }

        private static void ConfigureWebView2Arguments()
        {
            const string requiredArguments = "--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --disable-background-timer-throttling";

            var existingArguments = Environment.GetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", EnvironmentVariableTarget.Process);
            var combinedArguments = string.IsNullOrWhiteSpace(existingArguments)
                ? requiredArguments
                : $"{existingArguments} {requiredArguments}";

            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", combinedArguments, EnvironmentVariableTarget.Process);
        }

        // aion2-overlay fork: one meter at a time (two copies read the same traffic and write the same files)
        private static AionDpsMeter.Timers.Runtime.SingleInstance? singleInstance;

        // aion2-overlay fork: a closed meter that is still running 10 s later is saved and ended (it once ran on for two days)
        private static readonly AionDpsMeter.Timers.Runtime.ExitWatchdog exitWatchdog = new(
            () =>
            {
                Log.Warning("The meter was closed but did not end by itself; ending it");
                AppHost.Services.GetRequiredService<CombatSessionManager>().CompleteAndPersistActiveSessions();
                AppHost.Services.GetRequiredService<ICombatHistoryStore>().FlushPendingSaves();
                AppHost.StopAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
                Log.CloseAndFlush();
            },
            () => System.Diagnostics.Process.GetCurrentProcess().Kill());

        public static void ExitSoon() => exitWatchdog.Arm(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(6));

        protected override async void OnStartup(StartupEventArgs e)
        {
            // a second copy: the running one comes to the front, this one quits (it waits a little when the old one is closing after an update)
            singleInstance = AionDpsMeter.Timers.Runtime.SingleInstance.TryStart(@"Local\aion2-overlay-meter", TimeSpan.FromSeconds(10),
                () => AppHost.Services.GetService<AionDpsMeter.UI.Services.TimerWindow.TrayService>()?.ShowMeter());
            if (singleInstance is null)
            {
                Shutdown();
                return;
            }
            await AppHost.StartAsync();

            _ = AppHost.Services.GetRequiredService<ICombatHistoryStore>();

            var mainWindow = AppHost.Services.GetRequiredService<MainWindow>();
            var windowManager = AppHost.Services.GetRequiredService<IWindowManagerService>();
            var windowHelper = AppHost.Services.GetRequiredService<WindowHelper>();
            windowManager.Open(WindowKey.Main, mainWindow, true);
            windowHelper.OpenRequiredWindows();
            AppHost.Services.GetRequiredService<AionDpsMeter.UI.Services.TimerWindow.TimersWindowController>().Open(); // aion2-overlay fork
            base.OnStartup(e);
        }

        protected override async void OnExit(ExitEventArgs e)
        {
            if (singleInstance is null) // the second copy that did not start: the running one owns the history and the files
            {
                base.OnExit(e);
                return;
            }
            ExitSoon(); // aion2-overlay fork
            try
            {
                var sessionManager = AppHost.Services.GetRequiredService<CombatSessionManager>();
                var historyStore = AppHost.Services.GetRequiredService<ICombatHistoryStore>();
                sessionManager.CompleteAndPersistActiveSessions();
                historyStore.FlushPendingSaves();
                await AppHost.StopAsync();
                await Log.CloseAndFlushAsync();
                singleInstance?.Dispose();
                base.OnExit(e);
            }
            catch (Exception ex)
            {
                base.OnExit(e);
            }
        }
    }

}
