using Microsoft.UI.Xaml;
using System;
using System.IO;

namespace DeepDuplicateFinder
{
    public partial class App : Application
    {
        private MainWindow? _mainWindow;

        public App()
        {
            InitializeComponent();
            UnhandledException += OnUnhandledException;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            AppLogger.Clear();
            AppLogger.Info("=== App.OnLaunched ===");
            try
            {
                AppLogger.Info("Creating MainWindow...");
                _mainWindow = new MainWindow();
                AppLogger.Info("MainWindow created, calling Activate...");
                _mainWindow.Activate();
                AppLogger.Info("MainWindow.Activate() returned successfully");
            }
            catch (Exception ex)
            {
                AppLogger.Fatal("OnLaunched crash", ex);
                var crashLog = Path.Combine(AppContext.BaseDirectory, "crash.log");
                File.WriteAllText(crashLog, $"{DateTime.Now}: {ex}\n");
                throw;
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
