using Microsoft.UI.Xaml;
using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;

namespace DeepDuplicateFinder
{
    public partial class App : Application
    {
        private MainWindow? _mainWindow;
        private static Mutex? _singleInstanceMutex;

        /// <summary>
        /// True when the app was launched with --background (e.g. from Windows startup).
        /// In this mode the MainWindow is not shown on launch.
        /// </summary>
        public static bool IsBackgroundMode { get; private set; }

        /// <summary>
        /// True when this is the very first time the application has been launched on this machine.
        /// MainWindow can check this to show a welcome/trust notification.
        /// </summary>
        public static bool IsFirstRun { get; private set; }

        public App()
        {
            InitializeComponent();
            UnhandledException += OnUnhandledException;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            AppLogger.Clear();
            AppLogger.Info("=== App.OnLaunched ===");

            // ── Single-instance check ──
            try
            {
                _singleInstanceMutex = new Mutex(true, "Global\\DeepSearch_SingleInstance", out bool createdNew);
                if (!createdNew)
                {
                    AppLogger.Info("Another instance is already running — exiting.");
                    _singleInstanceMutex.Dispose();
                    _singleInstanceMutex = null;
                    Environment.Exit(0);
                    return;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Single-instance mutex failed", ex);
                // Continue anyway — better to run than to fail silently
            }

            // ── Parse --background flag ──
            try
            {
                var cmdArgs = Environment.GetCommandLineArgs();
                IsBackgroundMode = cmdArgs.Any(a =>
                    a.Equals("--background", StringComparison.OrdinalIgnoreCase));
                if (IsBackgroundMode)
                    AppLogger.Info("Launched in background mode (--background)");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Command-line parse failed", ex);
            }

            // ── First-run detection ──
            try
            {
                using var appKey = Registry.CurrentUser.CreateSubKey(@"SOFTWARE\DeepSearch");
                if (appKey?.GetValue("FirstRunComplete") == null)
                {
                    IsFirstRun = true;
                    appKey?.SetValue("FirstRunComplete", "true");
                    AppLogger.Info("First run detected");
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("First-run detection failed", ex);
            }

            // ── Register for Windows startup (conditional) ──
            ConfigureStartup();

            try
            {
                AppLogger.Info("Creating MainWindow...");
                _mainWindow = new MainWindow();
                AppLogger.Info("MainWindow created");

                if (IsBackgroundMode)
                {
                    AppLogger.Info("Background mode — MainWindow not activated on launch");
                    // Window is created but not shown; hotkey or tray can activate it later
                }
                else
                {
                    AppLogger.Info("Calling Activate...");
                    _mainWindow.Activate();
                    AppLogger.Info("MainWindow.Activate() returned successfully");
                }
            }
            catch (Exception ex)
            {
                AppLogger.Fatal("OnLaunched crash", ex);
                var crashLog = Path.Combine(AppContext.BaseDirectory, "crash.log");
                File.WriteAllText(crashLog, $"{DateTime.Now}: {ex}\n");
                throw;
            }
        }

        /// <summary>
        /// Conditionally registers/unregisters the app for Windows startup based on
        /// the backend service setting. Falls back to enabling startup on first run.
        /// </summary>
        private void ConfigureStartup()
        {
            try
            {
                // Try to read the startup setting from the backend service
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
                var task = http.GetStringAsync("http://127.0.0.1:5178/api/settings/startup");
                task.Wait(2000);

                if (task.IsCompletedSuccessfully)
                {
                    var doc = JsonDocument.Parse(task.Result);
                    var enabled = doc.RootElement.GetProperty("enabled").GetBoolean();

                    using var key = Registry.CurrentUser.OpenSubKey(
                        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);

                    if (enabled)
                    {
                        var exePath = Environment.ProcessPath ?? "";
                        key?.SetValue("DeepSearch", $"\"{exePath}\" --background");
                        AppLogger.Info("Startup registry entry written (enabled via settings)");
                    }
                    else
                    {
                        key?.DeleteValue("DeepSearch", throwOnMissingValue: false);
                        AppLogger.Info("Startup registry entry removed (disabled via settings)");
                    }
                    return;
                }
            }
            catch { }

            // Fallback: on first run, enable startup; otherwise leave as-is
            if (IsFirstRun)
            {
                try
                {
                    var exePath = Environment.ProcessPath ?? "";
                    using var key = Registry.CurrentUser.OpenSubKey(
                        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
                    key?.SetValue("DeepSearch", $"\"{exePath}\" --background");
                    AppLogger.Info("Startup registry entry written (first-run default)");
                }
                catch (Exception ex)
                {
                    AppLogger.Error("Startup registration failed on first run", ex);
                }
            }
        }

        private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            AppLogger.Fatal("UNHANDLED EXCEPTION", e.Exception);
            var crashLog = Path.Combine(AppContext.BaseDirectory, "crash.log");
            File.AppendAllText(crashLog, $"{DateTime.Now} [Unhandled]: {e.Exception}\n");
            e.Handled = true;
        }
    }
}
