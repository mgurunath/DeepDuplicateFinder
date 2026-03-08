using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace DeepDuplicateFinder
{
    /// <summary>
    /// Simple file logger for debugging. Set Enabled = false for production builds.
    /// </summary>
    public static class AppLogger
    {
        public static bool Enabled { get; set; } = true;

        private static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "app.log");
        private static readonly object Lock = new();

        public static void Info(string message, [CallerMemberName] string? caller = null)
        {
            Write("INFO", caller, message);
        }

        public static void Warn(string message, [CallerMemberName] string? caller = null)
        {
            Write("WARN", caller, message);
        }

        public static void Error(string message, Exception? ex = null, [CallerMemberName] string? caller = null)
        {
            Write("ERROR", caller, ex != null ? $"{message}: {ex}" : message);
        }

        public static void Fatal(string message, Exception ex, [CallerMemberName] string? caller = null)
        {
            Write("FATAL", caller, $"{message}: {ex}");
        }

        private static void Write(string level, string? caller, string message)
        {
            if (!Enabled) return;
            try
            {
                var line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {caller}: {message}\n";
                lock (Lock) { File.AppendAllText(LogPath, line); }
            }
            catch { }
        }

        public static void Clear()
        {
            try { if (File.Exists(LogPath)) File.Delete(LogPath); } catch { }
        }
    }
}
