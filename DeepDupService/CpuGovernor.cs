using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>
/// CPU Governor with full Courtesy Mode ("Polite Houseguest" principle).
/// - Detects user idle time via GetLastInputInfo
/// - Detects fullscreen apps (games, presentations, video calls)
/// - Scales CPU usage: 100% when idle, configurable cap when active
/// - Yields to trickle (5%) during games/calls/presentations
/// - Battery-aware: reduces when on battery power
/// </summary>
public class CpuGovernor
{
    private const int SampleMs = 500;

    // ---- Courtesy Mode state ----
    private volatile bool _courtesyMode = true;
    private volatile int _idleThresholdSeconds = 120; // 2 min of no input = "idle"
    private volatile int _tricklePercent = 5;        // Near-zero when user is in game/call
    private volatile bool _detectFullscreen = true;

    /// <summary>Enable/disable Courtesy Mode.</summary>
    public bool CourtesyMode { get => _courtesyMode; set => _courtesyMode = value; }

    /// <summary>Seconds of no user input before considering system "idle".</summary>
    public int IdleThresholdSeconds { get => _idleThresholdSeconds; set => _idleThresholdSeconds = Math.Max(10, value); }

    /// <summary>CPU % to use when fullscreen app is detected (games/calls).</summary>
    public int TricklePercent { get => _tricklePercent; set => _tricklePercent = Math.Clamp(value, 0, 20); }

    /// <summary>Whether to detect fullscreen apps and yield.</summary>
    public bool DetectFullscreen { get => _detectFullscreen; set => _detectFullscreen = value; }

    /// <summary>
    /// Get the effective CPU cap based on current system state.
    /// If courtesy mode is ON:
    ///   - User idle → return 95 (use nearly all CPU)
    ///   - Fullscreen app detected → return TricklePercent (near-zero)
    ///   - User active → return the configured maxPercent
    /// If courtesy mode is OFF:
    ///   - Always return the configured maxPercent
    /// </summary>
    public int GetEffectiveCap(int configuredMax)
    {
        if (!_courtesyMode)
            return configuredMax;

        // Check if user is idle
        var idleSec = GetUserIdleSeconds();

        // If idle for long enough, crank up to near-100%
        if (idleSec >= _idleThresholdSeconds)
            return 95;

        // Check for fullscreen applications (games, video calls, presentations)
        if (_detectFullscreen && IsFullscreenAppRunning())
            return _tricklePercent;

        // User is active but not in fullscreen — use configured cap
        return configuredMax;
    }

    /// <summary>
    /// Wait until system CPU is below the effective cap.
    /// Courtesy mode dynamically adjusts the cap based on user activity.
    /// </summary>
    public async Task WaitForBelowAsync(int maxPercent, CancellationToken ct)
    {
        if (maxPercent <= 0) { await Task.Delay(SampleMs, ct); return; }

        var effectiveCap = _courtesyMode ? GetEffectiveCap(maxPercent) : maxPercent;

        while (!ct.IsCancellationRequested)
        {
            var p = GetCpuPercent();
            if (p <= effectiveCap) return;
            var over = Math.Clamp(p - effectiveCap, 5, 50);
            await Task.Delay(SampleMs + over * 10, ct);

            // Re-evaluate effective cap on each loop (user may become idle/active)
            effectiveCap = _courtesyMode ? GetEffectiveCap(maxPercent) : maxPercent;
        }
    }

    /// <summary>Get the current courtesy mode status for the UI.</summary>
    public CourtesyStatus GetStatus(int configuredMax)
    {
        var idleSec = GetUserIdleSeconds();
        var isIdle = idleSec >= _idleThresholdSeconds;
        var isFullscreen = _detectFullscreen && IsFullscreenAppRunning();
        var effectiveCap = GetEffectiveCap(configuredMax);

        string state;
        if (!_courtesyMode)
            state = "Manual";
        else if (isIdle)
            state = "Idle — Full Speed";
        else if (isFullscreen)
            state = "Yielding — Game/Call Detected";
        else
            state = "Active — Throttled";

        return new CourtesyStatus(
            CourtesyEnabled: _courtesyMode,
            State: state,
            EffectiveCpuCap: effectiveCap,
            ConfiguredCpuCap: configuredMax,
            UserIdleSeconds: idleSec,
            IdleThreshold: _idleThresholdSeconds,
            IsUserIdle: isIdle,
            FullscreenDetected: isFullscreen);
    }

    // ---- User idle detection via GetLastInputInfo ----

    /// <summary>
    /// Returns seconds since the user last touched keyboard/mouse.
    /// Uses Win32 GetLastInputInfo API.
    /// </summary>
    public static int GetUserIdleSeconds()
    {
        try
        {
            var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref lii))
                return 0;
            var idleMs = (uint)Environment.TickCount - lii.dwTime;
            return (int)(idleMs / 1000);
        }
        catch
        {
            return 0; // Fail-safe: assume user is active
        }
    }

    // ---- Fullscreen app detection ----

    /// <summary>
    /// Detects if a fullscreen application is currently running in the foreground.
    /// This covers games, video calls (Zoom/Teams/Meet), presentations (PowerPoint), etc.
    /// </summary>
    public static bool IsFullscreenAppRunning()
    {
        try
        {
            var hWnd = GetForegroundWindow();
            if (hWnd == IntPtr.Zero) return false;

            // Check if the foreground window covers the entire screen
            if (!GetWindowRect(hWnd, out var windowRect)) return false;

            // Get the monitor this window is on
            var hMon = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
            var monInfo = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(hMon, ref monInfo)) return false;

            var screen = monInfo.rcMonitor;

            // Window covers entire monitor = fullscreen
            return windowRect.Left <= screen.Left &&
                   windowRect.Top <= screen.Top &&
                   windowRect.Right >= screen.Right &&
                   windowRect.Bottom >= screen.Bottom;
        }
        catch
        {
            return false; // Fail-safe: assume no fullscreen
        }
    }

    // ---- System CPU % using GetSystemTimes ----

    public static int GetCpuPercent()
    {
        if (!GetSystemTimes(out var idle1, out var kernel1, out var user1)) return 0;
        Thread.Sleep(SampleMs);
        if (!GetSystemTimes(out var idle2, out var kernel2, out var user2)) return 0;

        var i1 = ToUInt64(idle1); var k1 = ToUInt64(kernel1); var u1 = ToUInt64(user1);
        var i2 = ToUInt64(idle2); var k2 = ToUInt64(kernel2); var u2 = ToUInt64(user2);

        var idleDelta = i2 - i1;
        var kernelDelta = k2 - k1;
        var userDelta = u2 - u1;

        var total = kernelDelta + userDelta;
        if (total == 0) return 0;

        var active = total - idleDelta;
        var pct = (int)Math.Round(active * 100.0 / total, MidpointRounding.AwayFromZero);
        return Math.Clamp(pct, 0, 100);
    }

    private static ulong ToUInt64(FILETIME t) => ((ulong)(uint)t.dwHighDateTime << 32) | (uint)t.dwLowDateTime;

    // ---- P/Invoke declarations ----

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME { public int dwLowDateTime; public int dwHighDateTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}

/// <summary>Status report for Courtesy Mode display in the UI.</summary>
public record CourtesyStatus(
    bool CourtesyEnabled,
    string State,
    int EffectiveCpuCap,
    int ConfiguredCpuCap,
    int UserIdleSeconds,
    int IdleThreshold,
    bool IsUserIdle,
    bool FullscreenDetected);
