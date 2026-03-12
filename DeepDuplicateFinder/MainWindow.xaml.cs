using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT;
using WinRT.Interop;

namespace DeepDuplicateFinder
{
    public sealed partial class MainWindow : Window
    {
        // ── P/Invoke for global hotkey (Ctrl+Shift+Space) ──
        [DllImport("user32.dll")]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const int HOTKEY_ID = 0x1001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint VK_SPACE = 0x20;

        // ── P/Invoke for system tray icon ──
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

        [DllImport("user32.dll")]
        private static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

        [DllImport("user32.dll")]
        private static extern bool DestroyMenu(IntPtr hMenu);

        [DllImport("user32.dll")]
        private static extern int TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("shell32.dll")]
        private static extern IntPtr ExtractIcon(IntPtr hInst, string lpszExeFileName, int nIconIndex);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uID;
            public int uFlags;
            public int uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szTip;
            public int dwState;
            public int dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szInfo;
            public int uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string szInfoTitle;
            public int dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        // Tray constants
        private const int WM_TRAYICON = 0x8001;
        private const uint NIM_ADD = 0x00;
        private const uint NIM_MODIFY = 0x01;
        private const uint NIM_DELETE = 0x02;
        private const uint NIF_MESSAGE = 0x01;
        private const uint NIF_ICON = 0x02;
        private const uint NIF_TIP = 0x04;
        private const uint WM_RBUTTONUP = 0x0205;
        private const uint WM_LBUTTONDBLCLK = 0x0203;
        private const uint MF_STRING = 0x00;
        private const uint MF_SEPARATOR = 0x0800;
        private const uint TPM_BOTTOMALIGN = 0x20;
        private const uint TPM_LEFTALIGN = 0x00;

        // Menu IDs
        private const int IDM_SHOW_OVERLAY = 1001;
        private const int IDM_OPEN_DASHBOARD = 1002;
        private const int IDM_PAUSE_INDEXING = 1003;
        private const int IDM_EXIT = 1004;

        private IntPtr _trayIcon;
        private bool _trayCreated;

        private SearchOverlayWindow? _overlayWindow;

        public ObservableCollection<FileResult> Results { get; } = new();
        public ObservableCollection<string> Folders { get; } = new();

        private readonly ServiceClient _service = new();
        private DispatcherTimer? _pollTimer;
        private bool _isConnected;
        private string _currentView = "home";

        private MicaController? _micaController;
        private SystemBackdropConfiguration? _backdropConfig;

        // Intelligence scoring state
        private long _peakDirs = 1;
        private long _totalFiles;
        private long _totalHashed;
        private long _dupeGroups;
        private long _totalSizeBytes;
        private bool _aiAvailable;
        private bool _scanComplete;
        private int _lastScore = -1;

        // AI model/mode state
        private bool _modelSelectionChanging;
        private bool _modeSelectionChanging;
        private List<LLMModelDto> _availableModels = new();

        // Gamification state
        private int _gamificationXp;
        private int _gamificationLevel;
        private string _gamificationTitle = "Explorer";

        // Privacy state
        private bool _profileSelectionChanging;
        private bool _privacyLocked;

        // File Type chart sort mode
        private string _typeChartSort = "count"; // "count", "size", "dupes"
        private List<FileTypeStatDto> _lastTypeStats = new();

        // Duplicate filtering/pagination state
        private List<ExactDupeGroupDto> _allDupeGroups = new();
        private List<NearDupeGroupDto> _nearDupeGroups = new();
        private List<FolderDupeGroupDto> _folderDupeGroups = new();
        private VideoOverlapResponseDto? _videoOverlaps;
        private string _dupeFilter = "all";
        private string _dupeSort = "count";
        private string _dupeSubTab = "exact"; // "exact", "near", "folder"
        private int _dupePage = 0;
        private const int DupesPerPage = 50;

        // Preview state
        private MediaPlayerElement? _activeMediaPlayer;

        // ---- UX Telemetry Collection ----
        private readonly List<TelemetryEventDto> _telemetryBuffer = new();
        private readonly object _telemetryLock = new();
        private DispatcherTimer? _telemetryFlushTimer;
        private string _currentViewForDwell = "home";
        private DateTimeOffset _viewEnteredAt = DateTimeOffset.UtcNow;
        private DateTimeOffset _lastClickTime = DateTimeOffset.MinValue;
        private string _lastClickTarget = "";
        private int _rapidClickCount = 0;
        private readonly List<AdaptiveInsightDto> _activeInsights = new();

        // AI Insights cache
        private List<DeepInsightDto>? _cachedInsights;
        private DateTime _insightsCacheTime = DateTime.MinValue;

        // Window lifecycle — prevents crashes from UI access after window closes
        private volatile bool _isClosing;
        private int _pollCount;
        private bool _autoScanTriggered; // Auto-start scan on first connection

        // Cached resource dictionary (resources are in Grid.Resources, NOT Application.Resources)
        private Microsoft.UI.Xaml.ResourceDictionary _res = null!;

        public MainWindow()
        {
            AppLogger.Info("MainWindow constructor entered");
            try { InitializeComponent(); }
            catch (Exception ex) { AppLogger.Fatal("InitializeComponent failed", ex); throw; }
            _res = ((FrameworkElement)Content).Resources;

            try
            {
                var hwnd = WindowNative.GetWindowHandle(this);
                var wndId = Win32Interop.GetWindowIdFromWindow(hwnd);
                var appWindow = AppWindow.GetFromWindowId(wndId);
                appWindow?.Resize(new SizeInt32(1440, 940));
                this.Title = "DeepSearch \u2014 File Intelligence Engine";
            }
            catch (Exception ex) { AppLogger.Error("Window sizing failed", ex); }

            try { ResultsList.ItemsSource = Results; }
            catch (Exception ex) { AppLogger.Fatal("ItemsSource failed", ex); throw; }

            try { CpuCapSlider.ValueChanged += CpuCapSlider_ValueChanged; }
            catch (Exception ex) { AppLogger.Error("Slider wiring failed", ex); }

            _service.OnError += msg => DispatcherQueue?.TryEnqueue(() =>
            {
                if (_isClosing) return;
                try { StatusText.Text = msg; } catch { }
            });

            try { TrySetMicaBackdrop(); }
            catch (Exception ex) { AppLogger.Error("Mica failed", ex); }

            ((FrameworkElement)this.Content).Loaded += Content_Loaded;
            AppLogger.Info("MainWindow constructor completed");
        }

        private void Content_Loaded(object sender, RoutedEventArgs e)
        {
            AppLogger.Info("Content_Loaded fired");
            try { StartServicePolling(); }
            catch (Exception ex) { AppLogger.Error("StartServicePolling failed", ex); }

            // ── Start UX Telemetry Collection ──
            try { InitTelemetry(); }
            catch (Exception ex) { AppLogger.Error("Telemetry init failed", ex); }

            // ── Register global hotkey (Ctrl+Shift+Space) ──
            try { RegisterGlobalHotkey(); }
            catch (Exception ex) { AppLogger.Error("Hotkey registration failed", ex); }

            // ── Create system tray icon ──
            try { CreateTrayIcon(); }
            catch (Exception ex) { AppLogger.Error("Tray icon creation failed", ex); }
        }

        // =============================================
        //  SERVICE POLLING
        // =============================================

        private void StartServicePolling()
        {
            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _pollTimer.Tick += async (_, __) =>
            {
                if (_isClosing) return;
                try { await PollServiceAsync(); }
                catch (Exception ex) { AppLogger.Error("PollTick", ex); }
            };
            _pollTimer.Start();

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(500);
                    DispatcherQueue.TryEnqueue(async () =>
                    {
                        try { await PollServiceAsync(); AppLogger.Info("First poll completed"); }
                        catch (Exception ex) { AppLogger.Error("FirstPoll", ex); }
                    });
                }
                catch (Exception ex) { AppLogger.Error("PollInit", ex); }
            });
        }

        private async Task PollServiceAsync()
        {
            if (_isClosing) return;
            try
            {
                var healthy = await _service.IsHealthyAsync();
                if (_isClosing) return; // window may have closed during await
                if (!healthy)
                {
                    _isConnected = false;
                    SetAiPanel(false, null, "Offline");
                    StatusText.Text = "Backend offline \u2014 start DeepSearch service";
                    return;
                }

                if (!_isConnected)
                {
                    _isConnected = true;
                    if (_isClosing) return;
                    await LoadFoldersFromBackend();
                    if (_isClosing) return;
                    await LoadSettingsFromBackend();
                    if (_isClosing) return;
                    await UpdateIntelligenceStatus();
                    if (_isClosing) return;
                    await LoadPrivacyStatus();
                    if (_isClosing) return;
                    await LoadProfiles();

                    // Preload heavy data in background so it's ready before user clicks
                    _ = Task.Run(async () =>
                    {
                        try { _allDupeGroups = await _service.GetExactDupesAsync(); } catch { }
                        try { _nearDupeGroups = await _service.GetNearDuplicatesAsync(); } catch { }
                        try { _folderDupeGroups = await _service.GetFolderDuplicatesAsync(); } catch { }
                        try { _videoOverlaps = await _service.GetVideoOverlapsAsync(); } catch { }
                        try
                        {
                            var insights = await _service.GetDeepInsightsAsync();
                            if (insights.Count > 0)
                            {
                                _cachedInsights = insights;
                                _insightsCacheTime = DateTime.UtcNow;
                            }
                        }
                        catch { }
                    });

                    // Auto-start scan on app launch (if not already running and folders exist)
                    if (!_autoScanTriggered && !_isClosing)
                    {
                        _autoScanTriggered = true;
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                await Task.Delay(2000); // Brief delay to let UI settle
                                if (_isClosing) return;
                                var currentProgress = await _service.GetProgressAsync();
                                if (currentProgress != null && !currentProgress.IsRunning)
                                {
                                    var folders = await _service.GetFoldersAsync();
                                    if (folders.Count > 0 && !_isClosing)
                                    {
                                        await _service.StartScanAsync();
                                        DispatcherQueue.TryEnqueue(() =>
                                        {
                                            if (!_isClosing)
                                            {
                                                StatusText.Text = "Auto-scan started...";
                                                AppLogger.Info("Auto-scan triggered on app launch");
                                            }
                                        });
                                    }
                                }
                            }
                            catch (Exception ex) { AppLogger.Error("AutoScanStart", ex); }
                        });
                    }
                }

                var progress = await _service.GetProgressAsync();
                if (_isClosing) return;
                if (progress != null)
                {
                    // KPI Cards
                    FilesIndexedText.Text = FormatNumber(progress.FilesScanned);

                    // Display effective CPU (courtesy-aware) or raw CPU
                    var courtesyInfo = progress.Courtesy;
                    if (courtesyInfo != null && courtesyInfo.CourtesyEnabled)
                    {
                        CpuUsageText.Text = $"{progress.CpuPercent}% ({courtesyInfo.State})";
                    }
                    else
                    {
                        CpuUsageText.Text = $"{progress.CpuPercent}%";
                    }
                    CpuBar.Value = progress.CpuPercent;

                    var hashPct = progress.FilesScanned > 0
                        ? Math.Min(100, progress.FilesHashed * 100.0 / Math.Max(1, progress.FilesScanned))
                        : 0;

                    // Scan Intelligence panel
                    HashedCountText.Text = FormatNumber(progress.FilesHashed);
                    HashedBar.Value = hashPct;

                    DirsCountText.Text = FormatNumber(progress.DirectoriesVisited);
                    if (progress.DirectoriesVisited > _peakDirs) _peakDirs = progress.DirectoriesVisited;
                    DirsBar.Value = Math.Min(100, progress.DirectoriesVisited * 100.0 / Math.Max(1, _peakDirs));

                    ErrorsCountText.Text = progress.Errors.ToString("N0");

                    _totalHashed = progress.FilesHashed;

                    // Compute scan uptime / duration
                    TimeSpan? scanElapsed = null;
                    if (progress.StartedAt.HasValue)
                    {
                        var endTime = progress.CompletedAt?.UtcDateTime ?? DateTime.UtcNow;
                        scanElapsed = endTime - progress.StartedAt.Value.UtcDateTime;
                    }

                    // Update Scan Intelligence panel uptime
                    if (scanElapsed.HasValue)
                    {
                        var e = scanElapsed.Value;
                        ScanUptimeText.Text = e.TotalHours >= 1
                            ? $"{(int)e.TotalHours}h {e.Minutes}m {e.Seconds}s"
                            : e.TotalMinutes >= 1
                                ? $"{(int)e.TotalMinutes}m {e.Seconds}s"
                                : $"{(int)e.TotalSeconds}s";

                        if (e.TotalSeconds > 5 && progress.FilesHashed > 0)
                            ScanHashSpeedText.Text = $"{progress.FilesHashed / e.TotalSeconds:F0} files/sec";
                        else
                            ScanHashSpeedText.Text = "--";
                    }
                    else
                    {
                        ScanUptimeText.Text = "--";
                        ScanHashSpeedText.Text = "--";
                    }

                    if (progress.IsRunning)
                    {
                        var phase = progress.CurrentPhase ?? "Indexing";
                        // Multi-pass progress: Pass 1=0-25%, Pass 2=25-60%, Pass 3=60-85%, Pass 4=85-100%
                        if (phase.Contains("Pass 1", StringComparison.OrdinalIgnoreCase) || phase.Contains("Catalog", StringComparison.OrdinalIgnoreCase))
                            Progress.Value = Math.Min(25, progress.FilesScanned > 0 ? progress.FilesScanned * 25.0 / Math.Max(1, progress.FilesScanned + 100) : 5);
                        else if (phase.Contains("Pass 2", StringComparison.OrdinalIgnoreCase) || phase.Contains("Hash", StringComparison.OrdinalIgnoreCase))
                            Progress.Value = 25 + Math.Min(35, hashPct * 0.35);
                        else if (phase.Contains("Pass 3", StringComparison.OrdinalIgnoreCase) || phase.Contains("Content", StringComparison.OrdinalIgnoreCase))
                            Progress.Value = 60 + Math.Min(25, 15);
                        else if (phase.Contains("Pass 4", StringComparison.OrdinalIgnoreCase) || phase.Contains("Near", StringComparison.OrdinalIgnoreCase))
                            Progress.Value = 85 + Math.Min(10, 8);
                        else
                            Progress.Value = Math.Min(50, hashPct / 2);

                        // Show courtesy mode status in scan progress
                        var courtesySuffix = courtesyInfo != null && courtesyInfo.CourtesyEnabled
                            ? $" | {courtesyInfo.State}"
                            : "";
                        var elapsedSuffix = scanElapsed.HasValue ? $" | {ScanUptimeText.Text}" : "";
                        StatusText.Text = $"{phase}: {progress.FilesScanned:N0} files | {progress.FilesHashed:N0} hashed | {progress.DirectoriesVisited:N0} dirs{elapsedSuffix}{courtesySuffix}";
                        CancelBtn.IsEnabled = true;
                        _scanComplete = false;
                    }
                    else
                    {
                        var wasRunning = !_scanComplete && progress.CompletedAt.HasValue;
                        Progress.Value = progress.CompletedAt.HasValue ? 100 : 0;
                        var durationSuffix = scanElapsed.HasValue ? $" | {ScanUptimeText.Text}" : "";
                        StatusText.Text = progress.CompletedAt.HasValue
                            ? $"Complete: {progress.FilesScanned:N0} files | {progress.FilesHashed:N0} hashed | {progress.Errors} errors{durationSuffix}"
                            : "Ready";
                        CancelBtn.IsEnabled = false;
                        _scanComplete = progress.CompletedAt.HasValue;

                        // Fire gamification event when scan just completed
                        if (wasRunning && !_isClosing)
                            await FireGamificationEventAsync("scan_complete", $"Scanned {progress.FilesScanned:N0} files");
                    }

                    IndexBar.Value = progress.IsRunning ? Math.Min(90, hashPct * 0.9) : (_scanComplete ? 100 : 0);

                    // Live update scan engine dashboard if visible
                    if (_currentView == "scan_engine" && !_isClosing)
                    {
                        UpdateScanEngineStatus(progress);
                        SeHashedCount.Text = FormatNumber(progress.FilesHashed);
                        // Refresh KPIs + history when scan just completed
                        if (!progress.IsRunning && _scanComplete && !_isClosing)
                            await PopulateScanEngineDashboard();
                    }
                }

                if (_isClosing) return;

                // Heavy stats/gamification — only every 5th poll (~15s) to reduce backend load
                _pollCount++;
                if (_pollCount % 5 == 0)
                {
                    await UpdateStatsAsync();
                    if (_isClosing) return;
                    await UpdateTypeStatsAsync();
                    if (_isClosing) return;
                    ComputeIntelligenceScore();
                    if (_isClosing) return;
                    UpdateRecommendations();
                    if (_isClosing) return;
                    await UpdateGamificationAsync();
                }
            }
            catch (Exception ex)
            {
                if (_isClosing) return;
                AppLogger.Error("PollServiceAsync", ex);
                try { StatusText.Text = $"Poll error: {ex.Message}"; } catch { }
            }
        }

        private async Task LoadFoldersFromBackend()
        {
            if (_isClosing) return;
            try
            {
                var folders = await _service.GetFoldersAsync();
                if (_isClosing) return;
                Folders.Clear();
                foreach (var f in folders) Folders.Add(f);
            }
            catch (Exception ex) { AppLogger.Error("LoadFolders", ex); }
        }

        private async Task LoadSettingsFromBackend()
        {
            if (_isClosing) return;
            try
            {
                var settings = await _service.GetSettingsAsync();
                if (_isClosing || settings == null) return;

                // Sync CPU cap slider
                CpuCapSlider.ValueChanged -= CpuCapSlider_ValueChanged;
                CpuCapSlider.Value = Math.Clamp(settings.CpuMaxPercent, 5, 95);
                CpuCapValue.Text = $"{settings.CpuMaxPercent}%";
                CpuCapSlider.ValueChanged += CpuCapSlider_ValueChanged;

                // Sync courtesy mode checkbox
                CourtesyModeCheck.Checked -= CourtesyModeCheck_Changed;
                CourtesyModeCheck.Unchecked -= CourtesyModeCheck_Changed;
                CourtesyModeCheck.IsChecked = settings.CourtesyMode;
                if (settings.Courtesy != null)
                {
                    CourtesyStatusText.Text = settings.Courtesy.State;
                }
                CourtesyModeCheck.Checked += CourtesyModeCheck_Changed;
                CourtesyModeCheck.Unchecked += CourtesyModeCheck_Changed;

                // Sync hidden files checkbox
                HiddenFilesCheck.Checked -= HiddenFilesCheck_Changed;
                HiddenFilesCheck.Unchecked -= HiddenFilesCheck_Changed;
                HiddenFilesCheck.IsChecked = settings.IncludeHiddenFiles;
                HiddenFilesCheck.Checked += HiddenFilesCheck_Changed;
                HiddenFilesCheck.Unchecked += HiddenFilesCheck_Changed;

                AppLogger.Info($"Settings loaded: CPU={settings.CpuMaxPercent}%, Mode={settings.IntelligenceMode}, Delete={settings.DeleteMode}, Courtesy={settings.CourtesyMode}, Hidden={settings.IncludeHiddenFiles}");
            }
            catch (Exception ex) { AppLogger.Error("LoadSettings", ex); }
        }

        private async Task UpdateIntelligenceStatus()
        {
            if (_isClosing) return;
            try
            {
                var status = await _service.GetIntelligenceStatusAsync();
                if (_isClosing) return;
                if (status == null)
                {
                    SetAiPanel(false, null, "Not available");
                    _aiAvailable = false;
                    ModelSelectorPanel.Visibility = Visibility.Collapsed;
                    ModeSelectorPanel.Visibility = Visibility.Collapsed;
                    return;
                }

                if (status.LocalAvailable)
                {
                    SetAiPanel(true, status.ActiveModel?.ToString(), $"Local | {status.Tier ?? "Standard"}");
                    _aiAvailable = true;
                }
                else
                {
                    SetAiPanel(false, "No LLM detected", "Install Ollama for AI features");
                    _aiAvailable = false;
                }

                // Populate model selector
                await PopulateModelSelector(status);

                // Populate mode selector
                PopulateModeSelector(status.Mode);

                // Show selectors when connected
                ModeSelectorPanel.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { AppLogger.Error("UpdateAI", ex); }
        }

        private async Task PopulateModelSelector(IntelligenceStatusDto status)
        {
            try
            {
                _modelSelectionChanging = true;

                // Use models from status first, fallback to dedicated endpoint
                _availableModels = status.Models?.Count > 0
                    ? status.Models
                    : await _service.GetModelsAsync();

                ModelComboBox.Items.Clear();

                if (_availableModels.Count == 0)
                {
                    ModelSelectorPanel.Visibility = Visibility.Collapsed;
                    return;
                }

                ModelSelectorPanel.Visibility = Visibility.Visible;
                int selectedIndex = -1;

                for (int i = 0; i < _availableModels.Count; i++)
                {
                    var m = _availableModels[i];
                    var sizeInfo = m.SizeBytes.HasValue ? $" ({FormatSize(m.SizeBytes.Value)})" : "";
                    var tierInfo = !string.IsNullOrEmpty(m.Tier) ? $" [{m.Tier}]" : "";
                    var displayName = $"{m.Name}{sizeInfo}{tierInfo}";

                    ModelComboBox.Items.Add(new ComboBoxItem
                    {
                        Content = displayName,
                        Tag = m.Name,
                        FontSize = 11
                    });

                    if (m.IsDefault || m.Name == status.ActiveModel)
                        selectedIndex = i;
                }

                if (selectedIndex >= 0)
                    ModelComboBox.SelectedIndex = selectedIndex;
                else if (ModelComboBox.Items.Count > 0)
                    ModelComboBox.SelectedIndex = 0;
            }
            catch (Exception ex) { AppLogger.Error("PopulateModels", ex); }
            finally { _modelSelectionChanging = false; }
        }

        private void PopulateModeSelector(string currentMode)
        {
            try
            {
                _modeSelectionChanging = true;

                for (int i = 0; i < ModeComboBox.Items.Count; i++)
                {
                    if (ModeComboBox.Items[i] is ComboBoxItem item && item.Tag is string tag)
                    {
                        if (tag.Equals(currentMode, StringComparison.OrdinalIgnoreCase))
                        {
                            ModeComboBox.SelectedIndex = i;
                            break;
                        }
                    }
                }
            }
            catch (Exception ex) { AppLogger.Error("PopulateMode", ex); }
            finally { _modeSelectionChanging = false; }
        }

        private async void ModelComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isClosing) return;
            if (_modelSelectionChanging || ModelComboBox.SelectedItem is not ComboBoxItem item) return;
            if (item.Tag is not string modelName || string.IsNullOrEmpty(modelName)) return;

            try
            {
                StatusText.Text = $"Switching model to {modelName}...";
                var success = await _service.SetDefaultModelAsync(modelName);
                if (success)
                {
                    AiModelText.Text = modelName;
                    StatusText.Text = $"AI model set to {modelName}";
                    AppLogger.Info($"Model switched to: {modelName}");
                }
                else
                {
                    StatusText.Text = "Failed to switch model";
                    AppLogger.Warn($"Model switch failed: {modelName}");
                }
            }
            catch (Exception ex) { AppLogger.Error("ModelSwitch", ex); StatusText.Text = $"Error: {ex.Message}"; }
        }

        private async void ModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isClosing) return;
            if (_modeSelectionChanging || ModeComboBox.SelectedItem is not ComboBoxItem item) return;
            if (item.Tag is not string mode || string.IsNullOrEmpty(mode)) return;

            try
            {
                StatusText.Text = $"Switching mode to {mode}...";
                var success = await _service.SetIntelligenceModeAsync(mode);
                if (success)
                {
                    AiModeText.Text = item.Content?.ToString() ?? mode;
                    StatusText.Text = $"Intelligence mode set to {item.Content}";
                    AppLogger.Info($"Mode switched to: {mode}");
                }
                else
                {
                    StatusText.Text = "Failed to switch mode";
                    AppLogger.Warn($"Mode switch failed: {mode}");
                }
            }
            catch (Exception ex) { AppLogger.Error("ModeSwitch", ex); StatusText.Text = $"Error: {ex.Message}"; }
        }

        private void SetAiPanel(bool online, string? model, string mode)
        {
            AiDot.Fill = new SolidColorBrush(online ? Colors.LimeGreen : Colors.Gray);
            AiModelText.Text = model ?? (online ? "Ready" : "Offline");
            AiModeText.Text = mode;
        }

        private async Task UpdateStatsAsync()
        {
            if (_isClosing) return;
            try
            {
                var stats = await _service.GetStatsAsync();
                if (_isClosing) return;
                if (stats != null)
                {
                    _totalFiles = stats.TotalFiles;
                    _dupeGroups = stats.ExactDuplicateGroups;
                    _totalSizeBytes = stats.TotalSizeBytes;
                    ClustersText.Text = _dupeGroups.ToString("N0");
                }
            }
            catch (Exception ex) { AppLogger.Error("UpdateStats", ex); }
        }

        private async Task UpdateTypeStatsAsync()
        {
            if (_isClosing) return;
            try
            {
                var types = await _service.GetFileTypeStatsAsync();
                if (_isClosing) return;
                if (types.Count == 0) { TypeChartPlaceholder.Text = "--"; return; }
                TypeChartPlaceholder.Text = $"{types.Count} types";
            }
            catch (Exception ex) { AppLogger.Error("UpdateTypeStats", ex); }
        }

        // =============================================
        //  INTELLIGENCE SCORE ENGINE
        // =============================================

        private void ComputeIntelligenceScore()
        {
            if (_isClosing) return;
            try
            {
                int score = 50; // Base

                // Penalty: duplicate ratio (0-25 points lost)
                if (_totalFiles > 0 && _dupeGroups > 0)
                {
                    var dupeRatio = _dupeGroups * 1.0 / _totalFiles;
                    score -= (int)Math.Min(25, dupeRatio * 500);
                }
                else if (_totalFiles > 0)
                    score += 15; // No dupes = clean

                // Bonus: files hashed (0-15 points)
                if (_totalFiles > 0 && _totalHashed > 0)
                {
                    var hashRatio = _totalHashed * 1.0 / _totalFiles;
                    score += (int)(hashRatio * 15);
                }

                // Bonus: AI available (+10)
                if (_aiAvailable) score += 10;

                // Bonus: scan completed (+10)
                if (_scanComplete) score += 10;

                // Bonus: folders being watched
                if (Folders.Count > 0) score += 5;

                score = Math.Clamp(score, 0, 100);

                // Update UI
                ScoreRing.Value = score;
                ScoreText.Text = score.ToString();

                // Score color
                var scoreColor = score >= 80 ? Colors.LimeGreen
                    : score >= 60 ? new Windows.UI.Color { A = 255, R = 0, G = 229, B = 160 }
                    : score >= 40 ? Colors.Orange
                    : new Windows.UI.Color { A = 255, R = 255, G = 71, B = 87 };
                ScoreRing.Foreground = new SolidColorBrush(scoreColor);

                // Summary text
                if (_totalFiles == 0)
                {
                    ScoreSummary.Text = "No files indexed yet";
                    ScoreSubtext.Text = "Add folders and start a scan to analyze your file system";
                }
                else
                {
                    var recoverable = _dupeGroups > 0 ? EstimateRecoverable() : "0 B";
                    ScoreSummary.Text = $"{recoverable} recoverable | {_dupeGroups:N0} clusters | {FormatNumber(_totalFiles)} files";
                    ScoreSubtext.Text = score >= 80 ? "Your file system is well-organized"
                        : score >= 60 ? "Some duplicate clusters detected - review recommended"
                        : score >= 40 ? "Significant redundancy detected - cleanup recommended"
                        : "High redundancy - immediate cleanup recommended";
                }

                // Recoverable card
                RecoverableText.Text = _dupeGroups > 0 ? EstimateRecoverable() : "--";
                RecoverableBar.Value = _totalFiles > 0 ? Math.Min(100, _dupeGroups * 100.0 / Math.Max(1, _totalFiles) * 10) : 0;

                // Level is now driven by XP-based gamification from backend
                // Only use score-based level as fallback if gamification isn't loaded yet
                if (_gamificationLevel <= 0)
                    UpdateLevel(score);

                _lastScore = score;
            }
            catch (Exception ex) { AppLogger.Error("ComputeScore", ex); }
        }

        private string EstimateRecoverable()
        {
            if (_dupeGroups == 0) return "0 B";

            // Use ACTUAL wasted bytes from loaded dupe groups (accurate, not estimated)
            if (_allDupeGroups.Count > 0)
            {
                var actualWasted = _allDupeGroups.Sum(g => g.WastedBytes);
                if (actualWasted > 0) return FormatSize(actualWasted);
            }

            // Fallback: rough estimate when groups not loaded yet
            if (_totalFiles == 0) return "0 B";
            var avgSize = _totalSizeBytes / Math.Max(1, _totalFiles);
            return FormatSize(_dupeGroups * avgSize);
        }

        private void UpdateLevel(int score)
        {
            string level, title;
            if (score >= 90) { level = "LEVEL 5"; title = "Intelligence Master"; }
            else if (score >= 75) { level = "LEVEL 4"; title = "Digital Minimalist"; }
            else if (score >= 60) { level = "LEVEL 3"; title = "Storage Optimizer"; }
            else if (score >= 40) { level = "LEVEL 2"; title = "Organized Operator"; }
            else { level = "LEVEL 1"; title = "Explorer"; }

            LevelLabel.Text = level;
            LevelTitle.Text = title;
        }

        private async void UpdateRecommendations()
        {
            if (_isClosing) return;
            try
            {
                // Try fetching AI-generated recommendations from backend
                if (_isConnected && _totalFiles > 0)
                {
                    var recs = await _service.GetRecommendationsAsync();
                    if (recs.Count > 0)
                    {
                        var icons = new[] { "\uE74D", "\uE945", "\uE9D9" };
                        var riskColors = new Dictionary<string, string>
                        {
                            ["low"] = "\u2705", ["medium"] = "\u26A0\uFE0F", ["high"] = "\uD83D\uDED1"
                        };

                        var texts = new[] { Recommendation1, Recommendation2, Recommendation3 };
                        for (int i = 0; i < 3; i++)
                        {
                            if (i < recs.Count)
                            {
                                var r = recs[i];
                                var risk = riskColors.GetValueOrDefault(r.RiskLevel, "");
                                texts[i].Text = $"{icons[i % icons.Length]}  {r.Title} \u2014 {r.Description} ({r.FileCount} files, ~{FormatSize(r.SpaceReclaimable)}) {risk}";
                            }
                            else
                                texts[i].Text = "";
                        }

                        var showReclaim = recs.Any(r => r.SpaceReclaimable > 0);
                        ReclaimBtn.Visibility = showReclaim ? Visibility.Visible : Visibility.Collapsed;
                        if (showReclaim)
                            ReclaimBtnText.Text = $"Reclaim {FormatSize(recs.Sum(r => r.SpaceReclaimable))} Now";
                        return;
                    }
                }

                // Fallback: local heuristic recommendations when backend returns empty
                var r1 = "";
                var r2 = "";
                var r3 = "";
                bool showReclaimFallback = false;

                if (_totalFiles == 0)
                {
                    r1 = "\uE8F4  Add folders to watch, then start a scan";
                    r2 = "\uE945  Enable Ollama for AI-powered file analysis";
                    r3 = "";
                }
                else if (_dupeGroups > 0)
                {
                    var recoverable = EstimateRecoverable();
                    r1 = $"\uE74D  Reclaim ~{recoverable} by removing {_dupeGroups:N0} duplicate clusters";
                    showReclaimFallback = true;

                    if (!_aiAvailable)
                        r2 = "\uE945  Install Ollama for AI-powered duplicate explanation";
                    else
                        r2 = "\uE9D9  Use AI Explain on duplicate groups for safe cleanup guidance";

                    if (_totalHashed < _totalFiles * 0.5)
                        r3 = "\uE8D7  Run a deep scan to hash all files for better accuracy";
                    else
                        r3 = "\uE8FB  Schedule regular scans to prevent duplicate buildup";
                }
                else if (_scanComplete)
                {
                    r1 = "\uE8FB  No duplicates found \u2014 your files are clean!";
                    r2 = "\uE8F4  Add more folders to expand coverage";
                    r3 = _aiAvailable ? "\uE945  AI is ready for semantic similarity analysis" : "";
                }
                else
                {
                    r1 = "\uE768  Start a scan to discover file intelligence";
                    r2 = _aiAvailable ? "\uE945  AI model detected \u2014 smart analysis available" : "\uE945  Install Ollama for AI features";
                    r3 = "";
                }

                Recommendation1.Text = r1;
                Recommendation2.Text = r2;
                Recommendation3.Text = r3;

                ReclaimBtn.Visibility = showReclaimFallback ? Visibility.Visible : Visibility.Collapsed;
                if (showReclaimFallback)
                    ReclaimBtnText.Text = $"Reclaim {EstimateRecoverable()} Now";
            }
            catch (Exception ex) { AppLogger.Error("UpdateRecommendations", ex); }
        }

        // =============================================
        //  GAMIFICATION
        // =============================================

        private async Task UpdateGamificationAsync()
        {
            if (_isClosing) return;
            try
            {
                var profile = await _service.GetGamificationProfileAsync();
                if (_isClosing) return;
                if (profile == null) return;

                _gamificationXp = profile.TotalXp;
                _gamificationLevel = profile.Level;
                _gamificationTitle = profile.Title;

                // Update XP bar in hero section
                XpText.Text = $"{profile.TotalXp:N0} XP";
                XpNextText.Text = $"→ {profile.NextLevelXp:N0}";
                XpBar.Value = profile.LevelProgressPct;

                // Update level (sync with gamification backend, not just score-based)
                LevelLabel.Text = $"LEVEL {profile.Level}";
                LevelTitle.Text = profile.Title;

                // Update streak
                StreakText.Text = profile.CurrentStreak > 0
                    ? $"{profile.CurrentStreak} day streak"
                    : "Start your streak!";
                StreakBestText.Text = $"Best: {profile.LongestStreak}";
                StreakFireText.Text = profile.CurrentStreak >= 7 ? "🔥🔥"
                    : profile.CurrentStreak >= 3 ? "🔥" : "";

                // Update missions
                await UpdateMissionsAsync();
            }
            catch (Exception ex) { AppLogger.Error("UpdateGamification", ex); }
        }

        private async Task UpdateMissionsAsync()
        {
            if (_isClosing) return;
            try
            {
                var missions = await _service.GetMissionsAsync();
                if (_isClosing) return;

                var missionTexts = new[] { Mission1Text, Mission2Text, Mission3Text };
                var missionBars = new[] { Mission1Bar, Mission2Bar, Mission3Bar };

                for (int i = 0; i < 3; i++)
                {
                    if (i < missions.Count)
                    {
                        var m = missions[i];
                        var status = m.Completed ? "\u2705 " : "";
                        missionTexts[i].Text = $"{status}{m.Name} — +{m.XpReward} XP";
                        missionTexts[i].Foreground = m.Completed
                            ? new SolidColorBrush(Microsoft.UI.Colors.LimeGreen)
                            : new SolidColorBrush(Windows.UI.Color.FromArgb(255, 168, 180, 208)); // T2
                        missionBars[i].Value = m.ProgressPct;
                        missionBars[i].Foreground = m.Completed
                            ? new SolidColorBrush(Microsoft.UI.Colors.LimeGreen)
                            : new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 217, 61)); // Gold
                    }
                    else
                    {
                        missionTexts[i].Text = "";
                        missionBars[i].Value = 0;
                    }
                }
            }
            catch (Exception ex) { AppLogger.Error("UpdateMissions", ex); }
        }

        /// <summary>Fire a gamification event and show reward toast in status bar.</summary>
        private async Task FireGamificationEventAsync(string action, string? reason = null, int? count = null, long? bytes = null)
        {
            if (_isClosing) return;
            try
            {
                var result = await _service.SendGamificationEventAsync(action, reason, count, bytes);
                if (_isClosing) return;
                if (result == null) return;

                if (result.XpEarned > 0)
                {
                    var msg = $"+{result.XpEarned} XP";
                    if (result.LeveledUp)
                        msg += $" \u2B50 Level Up! {result.Title}";
                    if (result.Rewards?.Count > 0)
                    {
                        var achNames = result.Rewards
                            .Where(r => r.Type == "achievement")
                            .Select(r => $"{r.Icon} {r.Name}");
                        var missionNames = result.Rewards
                            .Where(r => r.Type == "mission")
                            .Select(r => $"\u2705 {r.Name}");
                        var all = achNames.Concat(missionNames).ToList();
                        if (all.Count > 0)
                            msg += " | " + string.Join(" | ", all);
                    }
                    StatusText.Text = msg;
                }
            }
            catch (Exception ex) { AppLogger.Error("FireGamEvent", ex); }
        }

        // =============================================
        //  PRIVACY & PROFILES
        // =============================================

        private async Task LoadPrivacyStatus()
        {
            if (_isClosing) return;
            try
            {
                var status = await _service.GetPrivacyStatusAsync();
                if (_isClosing) return;
                if (status == null) return;

                _privacyLocked = status.IsLocked;
                PrivacyDot.Fill = new SolidColorBrush(status.IsLocked ? Microsoft.UI.Colors.Red : Microsoft.UI.Colors.LimeGreen);
                PrivacyStatusText.Text = status.IsLocked ? "Locked" : "Unlocked";
                PrivacyLockBtn.Content = status.IsLocked ? "\uE785" : "\uE72E"; // Lock open/closed icon
            }
            catch (Exception ex) { AppLogger.Error("LoadPrivacy", ex); }
        }

        private async Task LoadProfiles()
        {
            if (_isClosing) return;
            try
            {
                _profileSelectionChanging = true;
                var profiles = await _service.GetProfilesAsync();
                if (_isClosing) return;

                ProfileComboBox.Items.Clear();
                int selectedIdx = -1;
                for (int i = 0; i < profiles.Count; i++)
                {
                    var p = profiles[i];
                    var tag = p.IsPreset ? "" : " [Custom]";
                    ProfileComboBox.Items.Add(new ComboBoxItem
                    {
                        Content = $"{p.Name}{tag}",
                        Tag = p.Id,
                        FontSize = 10
                    });
                    if (p.IsActive) selectedIdx = i;
                }

                if (selectedIdx >= 0) ProfileComboBox.SelectedIndex = selectedIdx;
                else if (ProfileComboBox.Items.Count > 0) ProfileComboBox.SelectedIndex = 0;
            }
            catch (Exception ex) { AppLogger.Error("LoadProfiles", ex); }
            finally { _profileSelectionChanging = false; }
        }

        private async void PrivacyLockBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                if (_privacyLocked)
                {
                    // Show PIN dialog to unlock
                    var pinBox = new TextBox { PlaceholderText = "Enter PIN", MaxLength = 8 };
                    var dialog = new ContentDialog
                    {
                        Title = "Unlock Privacy",
                        Content = pinBox,
                        PrimaryButtonText = "Unlock",
                        CloseButtonText = "Cancel",
                        DefaultButton = ContentDialogButton.Primary,
                        XamlRoot = this.Content.XamlRoot
                    };

                    if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                    {
                        var pin = pinBox.Text?.Trim();
                        if (!string.IsNullOrEmpty(pin))
                        {
                            var unlocked = await _service.UnlockPrivacyAsync(pin);
                            if (unlocked)
                            {
                                _privacyLocked = false;
                                StatusText.Text = "Privacy unlocked";
                            }
                            else
                            {
                                StatusText.Text = "Invalid PIN";
                            }
                        }
                    }
                }
                else
                {
                    // Lock immediately
                    await _service.LockPrivacyAsync();
                    _privacyLocked = true;
                    StatusText.Text = "Privacy locked";
                }

                await LoadPrivacyStatus();
            }
            catch (Exception ex) { AppLogger.Error("PrivacyLock", ex); }
        }

        private async void ProfileComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isClosing) return;
            if (_profileSelectionChanging || ProfileComboBox.SelectedItem is not ComboBoxItem item) return;
            if (item.Tag is not string profileId || string.IsNullOrEmpty(profileId)) return;

            try
            {
                var success = await _service.SwitchProfileAsync(profileId);
                StatusText.Text = success ? $"Profile: {item.Content}" : "Failed to switch profile";
            }
            catch (Exception ex) { AppLogger.Error("ProfileSwitch", ex); }
        }

        // =============================================
        //  NAVIGATION
        // =============================================

        private void SetViewSections(bool hero, bool kpi, bool intel, bool filter, bool dupesSummary, bool pagination, bool scanEngine = false, bool settings = false, bool insights = false, bool achievements = false)
        {
            HeroSection.Visibility = hero ? Visibility.Visible : Visibility.Collapsed;
            KpiSection.Visibility = kpi ? Visibility.Visible : Visibility.Collapsed;
            IntelSection.Visibility = intel ? Visibility.Visible : Visibility.Collapsed;
            FilterBar.Visibility = filter ? Visibility.Visible : Visibility.Collapsed;
            DupesSummary.Visibility = dupesSummary ? Visibility.Visible : Visibility.Collapsed;
            PaginationBar.Visibility = pagination ? Visibility.Visible : Visibility.Collapsed;
            ScanEnginePanel.Visibility = scanEngine ? Visibility.Visible : Visibility.Collapsed;
            SettingsPanel.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
            InsightsPanel.Visibility = insights ? Visibility.Visible : Visibility.Collapsed;
            AchievementsPanel.Visibility = achievements ? Visibility.Visible : Visibility.Collapsed;
            // Hide dupe sub-tabs when not in dupes view
            if (!dupesSummary)
                DupeSubTabs.Visibility = Visibility.Collapsed;
        }

        /// <summary>Show the appropriate right sidebar panel for the current view.</summary>
        private void SetRightSidebarPanel(string panelName)
        {
            try
            {
                RightPanelHome.Visibility = panelName == "home" ? Visibility.Visible : Visibility.Collapsed;
                RightPanelScan.Visibility = panelName == "scan" ? Visibility.Visible : Visibility.Collapsed;
                RightPanelSettings.Visibility = panelName == "settings" ? Visibility.Visible : Visibility.Collapsed;
                RightPanelAchievements.Visibility = panelName == "achievements" ? Visibility.Visible : Visibility.Collapsed;
                RightPanelInsights.Visibility = panelName == "insights" ? Visibility.Visible : Visibility.Collapsed;
                RightPanelDupes.Visibility = panelName == "dupes" ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { AppLogger.Error("SetRightSidebarPanel", ex); }
        }

        /// <summary>Populate the right panel AI Insights Matrix (shown on Home view).</summary>
        private void PopulateRightPanelHome()
        {
            try
            {
                RightHomeInsightsList.Children.Clear();
                if (_cachedInsights == null || _cachedInsights.Count == 0)
                {
                    RightHomeInsightsList.Children.Add(new TextBlock
                    {
                        Text = "Run a scan to generate AI insights",
                        Foreground = (SolidColorBrush)_res["T3"], FontSize = 11, TextWrapping = TextWrapping.Wrap
                    });
                    return;
                }

                foreach (var insight in _cachedInsights.Take(8))
                {
                    var borderColor = insight.Severity switch
                    {
                        "critical" => "#FF4444",
                        "warning" => "#FF8C00",
                        "suggestion" => "#7B61FF",
                        _ => "#50E3C2"
                    };

                    var card = new Border
                    {
                        Background = (SolidColorBrush)_res["SurfaceUp"],
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(12, 8, 12, 8),
                        BorderBrush = new SolidColorBrush(ParseColor(borderColor)),
                        BorderThickness = new Thickness(2, 0, 0, 0)
                    };

                    var stack = new StackPanel { Spacing = 3 };
                    stack.Children.Add(new TextBlock
                    {
                        Text = insight.Title,
                        FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = (SolidColorBrush)_res["T1"], TextWrapping = TextWrapping.Wrap
                    });
                    stack.Children.Add(new TextBlock
                    {
                        Text = insight.Description,
                        FontSize = 10, Foreground = (SolidColorBrush)_res["T3"],
                        TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis
                    });

                    // Gain badge
                    if (!string.IsNullOrEmpty(insight.Impact))
                    {
                        var gainBadge = new Border
                        {
                            Background = new SolidColorBrush(ParseColor("#1A00E5A0")),
                            CornerRadius = new CornerRadius(6),
                            Padding = new Thickness(6, 2, 6, 2),
                            HorizontalAlignment = HorizontalAlignment.Left,
                            Margin = new Thickness(0, 2, 0, 0)
                        };
                        gainBadge.Child = new TextBlock
                        {
                            Text = $"+{insight.Impact} Gain",
                            FontSize = 9, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                            Foreground = (SolidColorBrush)_res["Teal"]
                        };
                        stack.Children.Add(gainBadge);
                    }

                    card.Child = stack;
                    RightHomeInsightsList.Children.Add(card);
                }
            }
            catch (Exception ex) { AppLogger.Error("PopulateRightPanelHome", ex); }
        }

        /// <summary>Populate the right panel scan history (shown on Scan Engine view).</summary>
        private void PopulateRightPanelScan(List<ScanRunDto> history)
        {
            try
            {
                RightScanHistoryList.Children.Clear();
                if (history.Count == 0)
                {
                    RightScanHistoryList.Children.Add(new TextBlock
                    {
                        Text = "No scan history yet", Foreground = (SolidColorBrush)_res["T3"], FontSize = 11
                    });
                    return;
                }

                foreach (var run in history.Take(6))
                {
                    var card = new Border
                    {
                        Background = (SolidColorBrush)_res["SurfaceUp"],
                        CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 2)
                    };
                    var stack = new StackPanel { Spacing = 2 };

                    var dateText = "Unknown";
                    if (run.StartedAt != null && DateTimeOffset.TryParse(run.StartedAt, out var started))
                        dateText = started.LocalDateTime.ToString("MMM d, h:mm tt");

                    stack.Children.Add(new TextBlock
                    {
                        Text = dateText, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = (SolidColorBrush)_res["T1"]
                    });
                    stack.Children.Add(new TextBlock
                    {
                        Text = $"{run.FilesScanned:N0} files \u2022 {run.FilesHashed:N0} hashed",
                        FontSize = 9, Foreground = (SolidColorBrush)_res["T3"]
                    });

                    card.Child = stack;
                    RightScanHistoryList.Children.Add(card);
                }
            }
            catch (Exception ex) { AppLogger.Error("PopulateRightPanelScan", ex); }
        }

        /// <summary>Populate right panel missions (shown on Achievements view).</summary>
        private async Task PopulateRightPanelAchievements()
        {
            try
            {
                var missions = await _service.GetMissionsAsync();
                if (_isClosing) return;

                RightMissionsList.Children.Clear();
                foreach (var m in missions)
                {
                    var card = new Border
                    {
                        Background = (SolidColorBrush)_res["SurfaceUp"],
                        CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 2)
                    };
                    var stack = new StackPanel { Spacing = 4 };
                    var check = m.Completed ? "\u2705 " : "\u2B1C ";
                    stack.Children.Add(new TextBlock
                    {
                        Text = $"{check}{m.Name}",
                        FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = m.Completed ? new SolidColorBrush(Microsoft.UI.Colors.LimeGreen) : (SolidColorBrush)_res["T1"],
                        TextWrapping = TextWrapping.Wrap
                    });
                    stack.Children.Add(new TextBlock
                    {
                        Text = $"{m.Description} (+{m.XpReward} XP)",
                        FontSize = 9, Foreground = (SolidColorBrush)_res["T3"], TextWrapping = TextWrapping.Wrap
                    });
                    stack.Children.Add(new ProgressBar
                    {
                        Value = m.ProgressPct, Maximum = 100, Height = 3,
                        Background = (SolidColorBrush)_res["BarTrack"],
                        Foreground = m.Completed ? new SolidColorBrush(Microsoft.UI.Colors.LimeGreen) : (SolidColorBrush)_res["Gold"],
                        CornerRadius = new CornerRadius(2)
                    });
                    card.Child = stack;
                    RightMissionsList.Children.Add(card);
                }

                if (missions.Count == 0)
                    RightMissionsList.Children.Add(new TextBlock
                    {
                        Text = "No missions available", Foreground = (SolidColorBrush)_res["T3"], FontSize = 11
                    });
            }
            catch (Exception ex) { AppLogger.Error("PopulateRightPanelAchievements", ex); }
        }

        // Settings tab state
        private string _settingsTab = "general";

        private void SettingsTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string tab) return;
            _settingsTab = tab;

            // Highlight active tab
            var activeStyle = (Brush)_res["GlassCard"];
            var activeFg = (SolidColorBrush)_res["Teal"];
            Brush dimBg = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
            var dimFg = (SolidColorBrush)_res["T3"];

            SettTabGeneral.Background = tab == "general" ? activeStyle : dimBg;
            SettTabGeneral.Foreground = tab == "general" ? activeFg : dimFg;
            SettTabScanEngine.Background = tab == "scan_engine" ? activeStyle : dimBg;
            SettTabScanEngine.Foreground = tab == "scan_engine" ? activeFg : dimFg;
            SettTabAiModels.Background = tab == "ai_models" ? activeStyle : dimBg;
            SettTabAiModels.Foreground = tab == "ai_models" ? activeFg : dimFg;
            SettTabPrivacy.Background = tab == "privacy" ? activeStyle : dimBg;
            SettTabPrivacy.Foreground = tab == "privacy" ? activeFg : dimFg;
            SettTabGamification.Background = tab == "gamification" ? activeStyle : dimBg;
            SettTabGamification.Foreground = tab == "gamification" ? activeFg : dimFg;

            // Show/hide settings sections based on active tab
            // General: Connection, Stats, Folders
            SettCardConnection.Visibility = tab is "general" ? Visibility.Visible : Visibility.Collapsed;
            SettCardStats.Visibility = tab is "general" ? Visibility.Visible : Visibility.Collapsed;
            SettCardFolders.Visibility = tab is "general" ? Visibility.Visible : Visibility.Collapsed;
            // Scan Engine: Scan Config
            SettCardScanConfig.Visibility = tab is "scan_engine" ? Visibility.Visible : Visibility.Collapsed;
            // AI & Models: AI Intelligence
            SettCardAi.Visibility = tab is "ai_models" ? Visibility.Visible : Visibility.Collapsed;
            // Privacy: Privacy & Security
            SettCardPrivacy.Visibility = tab is "privacy" ? Visibility.Visible : Visibility.Collapsed;

            StatusText.Text = $"Settings \u2014 {tab.Replace("_", " ")}";
        }

        private void NavHomeBtn_Click(object sender, RoutedEventArgs e)
        {
            TrackViewSwitch("home");
            _currentView = "home";
            SetViewSections(true, true, true, false, false, false);
            SetRightSidebarPanel("home");
            PopulateRightPanelHome();
            ClosePreview();
            Results.Clear();
            ResultsHeaderText.Text = "Command Center";
            Results.Add(new FileResult("Welcome to DeepSearch",
                "Your File Intelligence Engine is online. Metrics update in real-time above.\n\nAdd folders \u25B8 Start scan \u25B8 Review duplicates \u25B8 Reclaim storage.",
                icon: "\uE80F"));
            StatusText.Text = "Command Center";
        }

        private async void NavScanBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            TrackViewSwitch("scan_engine");
            _currentView = "scan_engine";
            SetViewSections(false, false, false, false, false, false, scanEngine: true);
            SetRightSidebarPanel("scan");
            ClosePreview();
            Results.Clear();
            ResultsHeaderText.Text = "Scan Engine Control Studio";
            StatusText.Text = "Scan Engine";
            await PopulateScanEngineDashboard();
        }

        private void NavSearchBtn_Click(object sender, RoutedEventArgs e)
        {
            TrackViewSwitch("search");
            _currentView = "search";
            SetViewSections(false, false, false, false, false, false);
            SetRightSidebarPanel("home");
            ClosePreview();
            Results.Clear();
            ResultsHeaderText.Text = "Search";
            Results.Add(new FileResult("\uE721 Search your files",
                "Start typing above — results update live. Press Enter for AI-powered analysis.\nTry: \"photos from last year\" or \"large PDF files\"",
                icon: "\uE721"));
            StatusText.Text = "Search — start typing to find files instantly";
            SearchBox.Focus(FocusState.Programmatic);
        }

        // ---- AI Insights ----

        private string _insightSeverityFilter = "all"; // Filter state for insights view

        private async void NavInsightsBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            TrackViewSwitch("insights");
            _currentView = "insights";
            _insightSeverityFilter = "all";
            SetViewSections(false, false, false, false, false, false, insights: true);
            SetRightSidebarPanel("insights");
            ClosePreview();
            Results.Clear();
            ResultsHeaderText.Text = "AI Intelligence Insights & Recommendations";
            StatusText.Text = "AI File Intelligence — analyzing your data...";
            await PopulateInsightsPanel(forceRefresh: false);

            // Update health score in both main panel and right sidebar
            if (_lastScore >= 0)
            {
                RightInsightsHealthPct.Text = $"{_lastScore}%";
                InsHealthPct.Text = $"{_lastScore}%";
                InsHealthSubtext.Text = $"Optimized: {FormatSize(_cachedInsights?.Sum(i => ParseImpactBytes(i.Impact)) ?? 0)} reclaimable";
            }
        }

        private void InsightFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string filter) return;
            _insightSeverityFilter = filter;

            // Update filter button styles
            var allFilters = new[] { InsFilterAll, InsFilterCritical, InsFilterWarning, InsFilterSuggestion, InsFilterInfo };
            var filterTags = new[] { "all", "critical", "warning", "suggestion", "info" };
            for (int i = 0; i < allFilters.Length; i++)
            {
                allFilters[i].Background = filterTags[i] == filter
                    ? (SolidColorBrush)_res["PurpleDim"]
                    : (SolidColorBrush)_res["SurfaceUp"];
            }

            // Re-render with filter
            if (_cachedInsights != null)
                RenderInsightCards(_cachedInsights);
        }

        private async void RefreshInsightsBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            _cachedInsights = null;
            await PopulateInsightsPanel(forceRefresh: true);
        }

        private async Task PopulateInsightsPanel(bool forceRefresh)
        {
            if (_isClosing) return;
            // Use cache if valid (5 minutes)
            if (!forceRefresh && _cachedInsights != null && (DateTime.UtcNow - _insightsCacheTime).TotalMinutes < 5)
            {
                RenderInsightCards(_cachedInsights);
                return;
            }

            InsightsLoading.Visibility = Visibility.Visible;
            InsightsKpiRow.Visibility = Visibility.Collapsed;
            InsightsCardContainer.Children.Clear();

            try
            {
                var insights = await _service.GetDeepInsightsAsync();
                _cachedInsights = insights;
                _insightsCacheTime = DateTime.UtcNow;

                InsightsLoading.Visibility = Visibility.Collapsed;

                if (insights.Count == 0)
                {
                    InsightsCardContainer.Children.Add(new TextBlock
                    {
                        Text = "No insights available yet. Run a scan first to build your file intelligence.",
                        Foreground = (SolidColorBrush)_res["T2"],
                        TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                        Margin = new Thickness(0, 20, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                    StatusText.Text = "AI Insights — no data yet, run a scan first";
                    return;
                }

                RenderInsightCards(insights);
                StatusText.Text = $"AI Insights — {insights.Count} intelligence findings";
            }
            catch (Exception ex)
            {
                AppLogger.Error("PopulateInsightsPanel", ex);
                InsightsLoading.Visibility = Visibility.Collapsed;
                InsightsCardContainer.Children.Add(new TextBlock
                {
                    Text = "Failed to load insights. Check backend connection.",
                    Foreground = (SolidColorBrush)_res["Orange"],
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                    Margin = new Thickness(0, 20, 0, 0)
                });
            }
        }

        private void RenderInsightCards(List<DeepInsightDto> insights)
        {
            InsightsCardContainer.Children.Clear();

            // KPI row (always shows totals, unfiltered)
            InsightsKpiRow.Visibility = Visibility.Visible;
            InsKpiTotal.Text = insights.Count.ToString();

            // Parse reclaimable from impact strings
            long totalReclaimable = 0;
            foreach (var ins in insights.Where(i => i.Category is "duplicate_intel" or "quick_win"))
            {
                totalReclaimable += ParseImpactBytes(ins.Impact);
            }
            InsKpiReclaimable.Text = FormatSize(totalReclaimable);
            InsKpiWarnings.Text = insights.Count(i => i.Severity is "warning" or "critical").ToString();
            InsKpiQuickWins.Text = insights.Count(i => i.Category == "quick_win").ToString();

            // Update health gauge in insights panel
            if (_lastScore >= 0)
            {
                InsHealthPct.Text = $"{_lastScore}%";
                InsHealthSubtext.Text = $"Reclaimable: {FormatSize(totalReclaimable)}";
            }

            // Apply severity filter
            var filtered = _insightSeverityFilter == "all"
                ? insights
                : insights.Where(i => i.Severity == _insightSeverityFilter).ToList();

            // Group by category, ordered by severity priority
            var categoryOrder = new[] { "risk_alert", "quick_win", "duplicate_intel", "storage_health", "staleness" };
            var categoryLabels = new Dictionary<string, string>
            {
                ["risk_alert"] = "\u26A0\uFE0F Risk Alerts",
                ["quick_win"] = "\u26A1 Quick Wins",
                ["duplicate_intel"] = "\uD83D\uDD0D Duplicate Intelligence",
                ["storage_health"] = "\uD83D\uDCBE Storage Health",
                ["staleness"] = "\uD83D\uDCC5 File Staleness"
            };

            foreach (var cat in categoryOrder)
            {
                var catInsights = filtered.Where(i => i.Category == cat).ToList();
                if (catInsights.Count == 0) continue;

                // Category header
                InsightsCardContainer.Children.Add(new TextBlock
                {
                    Text = categoryLabels.GetValueOrDefault(cat, cat),
                    FontSize = 15,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = (SolidColorBrush)_res["T1"],
                    Margin = new Thickness(0, 8, 0, 4)
                });

                foreach (var insight in catInsights)
                {
                    InsightsCardContainer.Children.Add(BuildInsightCard(insight));
                }
            }

            if (filtered.Count == 0)
            {
                InsightsCardContainer.Children.Add(new TextBlock
                {
                    Text = $"No {_insightSeverityFilter} insights found.",
                    Foreground = (SolidColorBrush)_res["T3"],
                    FontSize = 12,
                    Margin = new Thickness(0, 12, 0, 0)
                });
            }
        }

        private Border BuildInsightCard(DeepInsightDto insight)
        {
            var borderColor = insight.Severity switch
            {
                "critical" => "#FF4444",
                "warning" => "#FF8C00",
                "suggestion" => "#7B61FF",
                _ => "#50E3C2"
            };

            var card = new Border
            {
                Background = (Brush)_res["GlassCard"],
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16),
                BorderBrush = (SolidColorBrush)_res["GlassCardBorder"],
                BorderThickness = new Thickness(2, 1, 1, 1)
            };

            // Colored left accent via nested border
            var outerWrap = new Border
            {
                Background = (Brush)_res["GlassCard"],
                CornerRadius = new CornerRadius(14),
                BorderBrush = new SolidColorBrush(ParseColor(borderColor)),
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(16)
            };

            // Replace card with the outer wrapper
            card = outerWrap;

            var stack = new StackPanel { Spacing = 8 };

            // Top row: severity badge + title
            var topRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };

            // Severity badge
            var (badgeText, badgeColor) = insight.Severity switch
            {
                "critical" => ("CRITICAL", "#FF4444"),
                "warning" => ("WARNING", "#FF8C00"),
                "suggestion" => ("SUGGESTION", "#7B61FF"),
                _ => ("INFO", "#50E3C2")
            };

            topRow.Children.Add(new Border
            {
                Background = new SolidColorBrush(ParseColor(badgeColor)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 2, 8, 2),
                Child = new TextBlock
                {
                    Text = badgeText,
                    FontSize = 10,
                    FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255))
                }
            });

            topRow.Children.Add(new TextBlock
            {
                Text = insight.Title,
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = (SolidColorBrush)_res["T1"],
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            });

            stack.Children.Add(topRow);

            // Description
            stack.Children.Add(new TextBlock
            {
                Text = insight.Description,
                FontSize = 13,
                Foreground = (SolidColorBrush)_res["T2"],
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
            });

            // Impact badge
            if (!string.IsNullOrEmpty(insight.Impact))
            {
                stack.Children.Add(new Border
                {
                    Background = new SolidColorBrush(ParseColor("#1A50E3C2")),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 4, 10, 4),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock
                    {
                        Text = $"Impact: {insight.Impact}",
                        FontSize = 12,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = (SolidColorBrush)_res["Teal"]
                    }
                });
            }

            // Data points — split path-type entries to full-width rows, compact numeric to horizontal row
            if (insight.DataPoints?.Count > 0)
            {
                var pathPoints = insight.DataPoints.Where(dp =>
                    dp.Label is "Path" or "Folder A" or "Folder B" && dp.Value.Length > 30).ToList();
                var shortPoints = insight.DataPoints.Except(pathPoints).Take(4).ToList();

                // Full-width path entries
                foreach (var pp in pathPoints)
                {
                    var pathBlock = new TextBlock
                    {
                        Text = $"{pp.Label}: {pp.Value}",
                        FontSize = 11,
                        Foreground = (SolidColorBrush)_res["T3"],
                        TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                        Opacity = 0.85
                    };
                    stack.Children.Add(pathBlock);
                }

                // Compact numeric row
                if (shortPoints.Count > 0)
                {
                    var dpRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
                    foreach (var dp in shortPoints)
                    {
                        var dpStack = new StackPanel();
                        dpStack.Children.Add(new TextBlock
                        {
                            Text = dp.Value,
                            FontSize = 13,
                            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                            Foreground = (SolidColorBrush)_res["T1"]
                        });
                        dpStack.Children.Add(new TextBlock
                        {
                            Text = dp.Label,
                            FontSize = 11,
                            Foreground = (SolidColorBrush)_res["T3"]
                        });
                        dpRow.Children.Add(dpStack);
                    }
                    stack.Children.Add(dpRow);
                }
            }

            // Action button
            if (!string.IsNullOrEmpty(insight.ActionLabel))
            {
                var actionBtn = new Button
                {
                    Content = insight.ActionLabel,
                    Tag = $"{insight.ActionType}|{insight.ActionParam}",
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Style = (Style)_res["MicroBtn"],
                    Padding = new Thickness(12, 6, 12, 6)
                };
                actionBtn.Click += InsightActionBtn_Click;
                stack.Children.Add(actionBtn);
            }

            card.Child = stack;
            return card;
        }

        private void InsightActionBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string tag) return;
            var parts = tag.Split('|', 2);
            if (parts.Length < 2) return;

            var actionType = parts[0];
            var actionParam = parts[1];

            switch (actionType)
            {
                case "navigate_dupes":
                    _dupeFilter = string.IsNullOrEmpty(actionParam) ? "all" : actionParam;
                    ViewDupesBtn_Click(sender, e);
                    break;
                case "navigate_search":
                    NavSearchBtn_Click(sender, e);
                    if (!string.IsNullOrEmpty(actionParam))
                    {
                        SearchBox.Text = actionParam;
                    }
                    break;
                case "open_folder":
                    try
                    {
                        if (Directory.Exists(actionParam))
                            Process.Start(new ProcessStartInfo(actionParam) { UseShellExecute = true });
                    }
                    catch (Exception ex) { AppLogger.Error("OpenFolder", ex); }
                    break;
            }
        }

        private static Windows.UI.Color ParseColor(string hex)
        {
            hex = hex.TrimStart('#');
            return hex.Length switch
            {
                8 => Windows.UI.Color.FromArgb(
                    byte.Parse(hex[..2], System.Globalization.NumberStyles.HexNumber),
                    byte.Parse(hex[2..4], System.Globalization.NumberStyles.HexNumber),
                    byte.Parse(hex[4..6], System.Globalization.NumberStyles.HexNumber),
                    byte.Parse(hex[6..8], System.Globalization.NumberStyles.HexNumber)),
                6 => Windows.UI.Color.FromArgb(255,
                    byte.Parse(hex[..2], System.Globalization.NumberStyles.HexNumber),
                    byte.Parse(hex[2..4], System.Globalization.NumberStyles.HexNumber),
                    byte.Parse(hex[4..6], System.Globalization.NumberStyles.HexNumber)),
                _ => Windows.UI.Color.FromArgb(255, 80, 227, 194) // fallback teal
            };
        }

        private static long ParseImpactBytes(string impact)
        {
            if (string.IsNullOrEmpty(impact)) return 0;
            // Parse strings like "2.3 GB", "150.0 MB", "512.0 KB"
            var parts = impact.Split(' ');
            if (parts.Length < 2 || !double.TryParse(parts[0], out var val)) return 0;
            return parts[1].ToUpper() switch
            {
                "GB" => (long)(val * 1_073_741_824),
                "MB" => (long)(val * 1_048_576),
                "KB" => (long)(val * 1_024),
                "B" => (long)val,
                _ => 0
            };
        }

        private async void NavAchievementsBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            TrackViewSwitch("achievements");
            _currentView = "achievements";
            SetViewSections(false, false, false, false, false, false, achievements: true);
            SetRightSidebarPanel("achievements");
            _ = PopulateRightPanelAchievements();
            ClosePreview();
            Results.Clear();
            ResultsHeaderText.Text = "Achievements & User Progression";
            StatusText.Text = "Loading achievements...";
            try
            {
                // Fetch all data in parallel
                var profileTask = _service.GetGamificationProfileAsync();
                var achievementsTask = _service.GetAchievementsAsync();
                var missionsTask = _service.GetMissionsAsync();
                var feedTask = _service.GetGamificationFeedAsync();
                await Task.WhenAll(profileTask, achievementsTask, missionsTask, feedTask);

                var profile = profileTask.Result;
                var achievements = achievementsTask.Result;
                var missions = missionsTask.Result;
                var feed = feedTask.Result;

                // Populate hero banner
                if (profile != null)
                {
                    AchLevelTitle.Text = $"Level {profile.Level}: {profile.Title}";
                    AchLevelNumber.Text = profile.Level.ToString();
                    AchXpBar.Value = profile.LevelProgressPct;
                    AchXpText.Text = $"{profile.TotalXp:N0} / {profile.NextLevelXp:N0} XP";
                    AchTotalXp.Text = profile.TotalXp.ToString("N0");
                    AchStreak.Text = profile.CurrentStreak.ToString();
                }

                // Populate badge grid
                var unlocked = achievements.Where(a => a.Unlocked).ToList();
                var locked = achievements.Where(a => !a.Unlocked).ToList();
                AchTotalUnlocked.Text = unlocked.Count.ToString();

                AchBadgeGrid.Children.Clear();
                // Create a wrapping grid-like layout using rows of 3
                var allAch = unlocked.Concat(locked).ToList();
                for (int i = 0; i < allAch.Count; i += 3)
                {
                    var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    for (int j = 0; j < 3 && i + j < allAch.Count; j++)
                    {
                        var a = allAch[i + j];
                        var isUnlocked = a.Unlocked;
                        var pct = a.Target > 0 ? (double)a.Progress * 100 / a.Target : 0;

                        var badgeBorder = new Border
                        {
                            Background = (SolidColorBrush)_res[isUnlocked ? "GlassCard" : "SurfaceUp"],
                            CornerRadius = new CornerRadius(12),
                            Padding = new Thickness(10, 8, 10, 8),
                            Margin = new Thickness(j > 0 ? 3 : 0, 0, j < 2 ? 3 : 0, 0),
                            BorderBrush = isUnlocked ? (SolidColorBrush)_res["GlowCyan"] : (SolidColorBrush)_res["Divider"],
                            BorderThickness = new Thickness(1),
                            Opacity = isUnlocked ? 1.0 : 0.5
                        };

                        var badgeStack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
                        badgeStack.Children.Add(new TextBlock
                        {
                            Text = a.Icon ?? "\uE735",
                            FontSize = 22,
                            HorizontalAlignment = HorizontalAlignment.Center
                        });
                        badgeStack.Children.Add(new TextBlock
                        {
                            Text = a.Name,
                            FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                            Foreground = (SolidColorBrush)_res[isUnlocked ? "T1" : "T3"],
                            HorizontalAlignment = HorizontalAlignment.Center,
                            TextAlignment = TextAlignment.Center,
                            TextWrapping = TextWrapping.Wrap, MaxLines = 2
                        });
                        badgeStack.Children.Add(new ProgressBar
                        {
                            Value = isUnlocked ? 100 : pct,
                            Maximum = 100, Height = 3,
                            Background = (SolidColorBrush)_res["BarTrack"],
                            Foreground = isUnlocked
                                ? new SolidColorBrush(Microsoft.UI.Colors.LimeGreen)
                                : (SolidColorBrush)_res["Gold"],
                            CornerRadius = new CornerRadius(2)
                        });

                        badgeBorder.Child = badgeStack;
                        Grid.SetColumn(badgeBorder, j);
                        row.Children.Add(badgeBorder);
                    }
                    AchBadgeGrid.Children.Add(row);
                }

                if (allAch.Count == 0)
                    AchBadgeGrid.Children.Add(new TextBlock
                    {
                        Text = "Complete a scan to start earning achievements!",
                        Foreground = (SolidColorBrush)_res["T3"], FontSize = 11
                    });

                // Populate XP feed
                AchXpFeed.Children.Clear();
                foreach (var f in feed.Take(10))
                {
                    var feedItem = new Border
                    {
                        Background = (SolidColorBrush)_res["SurfaceUp"],
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 6, 10, 6)
                    };
                    var feedGrid = new Grid();
                    feedGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    feedGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var xpBadge = new Border
                    {
                        Background = new SolidColorBrush(ParseColor("#1A00E5A0")),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(6, 2, 6, 2),
                        Margin = new Thickness(0, 0, 8, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    xpBadge.Child = new TextBlock
                    {
                        Text = $"+{f.Xp} XP",
                        FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                        Foreground = (SolidColorBrush)_res["Teal"]
                    };
                    var feedText = new TextBlock
                    {
                        Text = $"{f.Action}{(f.Reason != null ? $": {f.Reason}" : "")}",
                        FontSize = 10, Foreground = (SolidColorBrush)_res["T2"],
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    Grid.SetColumn(feedText, 1);
                    feedGrid.Children.Add(xpBadge);
                    feedGrid.Children.Add(feedText);
                    feedItem.Child = feedGrid;
                    AchXpFeed.Children.Add(feedItem);
                }

                if (feed.Count == 0)
                    AchXpFeed.Children.Add(new TextBlock
                    {
                        Text = "No XP activity yet",
                        Foreground = (SolidColorBrush)_res["T3"], FontSize = 11
                    });

                StatusText.Text = $"Achievements: {unlocked.Count}/{achievements.Count} unlocked";
            }
            catch (Exception ex) { AppLogger.Error("NavAchievements", ex); StatusText.Text = $"Error: {ex.Message}"; }
        }

        private bool _settingsLoading; // prevent re-entrant event firing during populate

        private async void NavSettingsBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            TrackViewSwitch("settings");
            _currentView = "settings";
            SetViewSections(false, false, false, false, false, false, settings: true);
            SetRightSidebarPanel("settings");
            ClosePreview();
            Results.Clear();
            ResultsHeaderText.Text = "Control Studio: DeepSearch Configuration";
            StatusText.Text = "System Settings";

            // Populate right panel model info
            try
            {
                var aiStatus = await _service.GetIntelligenceStatusAsync();
                if (_isClosing) return;
                if (aiStatus?.ActiveModel != null)
                    RightSettingsModelDesc.Text = $"Active: {aiStatus.ActiveModel}\nTier: {aiStatus.Tier ?? "Standard"}\nMode: {aiStatus.Mode}";
                else
                    RightSettingsModelDesc.Text = "No AI model active. Install Ollama for AI features.";
            }
            catch { }

            await PopulateSettingsPanel();

            // Apply tab filter (default to "general" tab on entry)
            _settingsTab = "general";
            SettingsTab_Click(SettTabGeneral, new RoutedEventArgs());
        }

        private async Task PopulateSettingsPanel()
        {
            if (_isClosing) return;
            _settingsLoading = true;
            try
            {
                var statsTask = _service.GetStatsAsync();
                var settingsTask = _service.GetSettingsAsync();
                var aiTask = _service.GetIntelligenceStatusAsync();
                var privacyTask = _service.GetPrivacyStatusAsync();
                await Task.WhenAll(statsTask, settingsTask, aiTask, privacyTask);

                var stats = statsTask.Result;
                var settings = settingsTask.Result;
                var aiStatus = aiTask.Result;
                var privacyStatus = privacyTask.Result;

                // Connection
                SettConnStatus.Text = _isConnected ? "Connected \u2014 http://127.0.0.1:5178" : "Disconnected";
                SettConnDot.Color = _isConnected
                    ? Windows.UI.Color.FromArgb(255, 0, 229, 160)
                    : Windows.UI.Color.FromArgb(255, 255, 71, 87);

                // Index Stats
                if (stats != null)
                {
                    SettTotalFiles.Text = stats.TotalFiles.ToString("N0");
                    SettTotalSize.Text = FormatSize(stats.TotalSizeBytes);
                    SettDupeGroups.Text = stats.ExactDuplicateGroups.ToString("N0");
                    SettScanRuns.Text = stats.IndexRunsCompleted.ToString("N0");
                }

                // Scan Configuration — sync toggles with current state
                if (settings != null)
                {
                    SettHiddenToggle.IsOn = settings.IncludeHiddenFiles;
                    SettCourtesyToggle.IsOn = settings.CourtesyMode;

                    // Delete mode combo
                    for (int i = 0; i < SettDeleteModeCombo.Items.Count; i++)
                    {
                        if (SettDeleteModeCombo.Items[i] is ComboBoxItem item && item.Tag as string == settings.DeleteMode)
                        { SettDeleteModeCombo.SelectedIndex = i; break; }
                    }

                    // Courtesy status
                    var courtesy = settings.Courtesy;
                    if (courtesy != null && courtesy.CourtesyEnabled)
                        SettCourtesyStatus.Text = $"{courtesy.State} \u2022 Effective CPU: {courtesy.EffectiveCpuCap}% \u2022 User Idle: {(courtesy.IsUserIdle ? $"Yes ({courtesy.UserIdleSeconds}s)" : "No")}{(courtesy.FullscreenDetected ? " \u2022 Fullscreen: Yielding" : "")}";
                    else
                        SettCourtesyStatus.Text = "";
                }

                // Sync sidebar checkboxes → settings toggles
                SettDeepScanToggle.IsOn = DeepScanCheck.IsChecked == true;
                SettSkipSmallToggle.IsOn = SkipSmallCheck.IsChecked == true;
                SettCpuSlider.Value = CpuCapSlider.Value;
                SettCpuValue.Text = $"{(int)CpuCapSlider.Value}%";

                // AI Intelligence
                if (aiStatus != null)
                {
                    // Mode combo
                    for (int i = 0; i < SettAiModeCombo.Items.Count; i++)
                    {
                        if (SettAiModeCombo.Items[i] is ComboBoxItem item && item.Tag as string == aiStatus.Mode)
                        { SettAiModeCombo.SelectedIndex = i; break; }
                    }

                    SettAiTier.Text = aiStatus.Tier;
                    SettAiModel.Text = aiStatus.ActiveModel ?? "None";
                    SettAiLocal.Text = aiStatus.LocalAvailable ? "Available" : "Unavailable";

                    // Models list
                    SettModelsList.Children.Clear();
                    if (aiStatus.Models?.Count > 0)
                    {
                        foreach (var m in aiStatus.Models)
                        {
                            var isActive = m.IsDefault || m.Name == aiStatus.ActiveModel;
                            var row = new Grid();
                            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                            var dot = new Border
                            {
                                Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                                Background = new SolidColorBrush(isActive
                                    ? Windows.UI.Color.FromArgb(255, 0, 229, 160)
                                    : Windows.UI.Color.FromArgb(255, 58, 69, 96)),
                                VerticalAlignment = VerticalAlignment.Center,
                                Margin = new Thickness(0, 0, 8, 0)
                            };

                            var nameText = new TextBlock
                            {
                                Text = m.Name,
                                Foreground = isActive
                                    ? (SolidColorBrush)_res["Teal"]
                                    : (SolidColorBrush)_res["T2"],
                                FontSize = 11,
                                FontWeight = isActive ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
                                VerticalAlignment = VerticalAlignment.Center
                            };

                            var details = new TextBlock
                            {
                                Text = $"{m.Source} \u2022 ctx:{m.ContextLength}" + (m.SizeBytes.HasValue ? $" \u2022 {FormatSize(m.SizeBytes.Value)}" : ""),
                                Foreground = (SolidColorBrush)_res["T3"],
                                FontSize = 10,
                                VerticalAlignment = VerticalAlignment.Center
                            };

                            Grid.SetColumn(dot, 0);
                            Grid.SetColumn(nameText, 1);
                            Grid.SetColumn(details, 2);
                            row.Children.Add(dot);
                            row.Children.Add(nameText);
                            row.Children.Add(details);
                            SettModelsList.Children.Add(row);
                        }
                    }
                }

                // AI Usage stats
                if (aiStatus?.MonthlyUsage != null)
                {
                    var usage = aiStatus.MonthlyUsage;
                    SettAiCalls.Text = usage.TotalCalls.ToString("N0");
                    SettAiTokensIn.Text = FormatNumber(usage.TotalTokensIn);
                    SettAiTokensOut.Text = FormatNumber(usage.TotalTokensOut);
                    SettAiCost.Text = usage.TotalCost > 0 ? $"${usage.TotalCost:F2}" : "Free";
                }
                else
                {
                    SettAiCalls.Text = "0";
                    SettAiTokensIn.Text = "0";
                    SettAiTokensOut.Text = "0";
                    SettAiCost.Text = "Free";
                }

                // Privacy
                if (privacyStatus != null)
                {
                    SettStealthToggle.IsOn = privacyStatus.StealthMode;
                    SettAutoLockBox.Value = privacyStatus.AutoLockMinutes;
                }

                // Watched Folders
                PopulateSettingsFolders();
            }
            catch (Exception ex) { AppLogger.Error("PopulateSettings", ex); }
            finally { _settingsLoading = false; }
        }

        private void PopulateSettingsFolders()
        {
            SettFolderList.Children.Clear();
            SettFolderCount.Text = $"({Folders.Count})";

            if (Folders.Count == 0)
            {
                SettFolderList.Children.Add(new TextBlock
                {
                    Text = "No watched folders. Add one to start scanning.",
                    Foreground = (SolidColorBrush)_res["T3"],
                    FontSize = 11
                });
                return;
            }

            foreach (var folder in Folders)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var icon = new FontIcon
                {
                    Glyph = "\uE8B7", FontSize = 12,
                    Foreground = (SolidColorBrush)_res["Teal"],
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                };

                var pathText = new TextBlock
                {
                    Text = folder,
                    Foreground = (SolidColorBrush)_res["T2"],
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsTextSelectionEnabled = true,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                var removeBtn = new Button
                {
                    Content = "\uE74D",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Tag = folder,
                    Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
                    Foreground = (SolidColorBrush)_res["Red"],
                    Padding = new Thickness(6, 2, 6, 2),
                    MinWidth = 0, MinHeight = 0,
                    FontSize = 10,
                    CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                removeBtn.Click += SettRemoveFolder_Click;

                Grid.SetColumn(icon, 0);
                Grid.SetColumn(pathText, 1);
                Grid.SetColumn(removeBtn, 2);
                row.Children.Add(icon);
                row.Children.Add(pathText);
                row.Children.Add(removeBtn);

                SettFolderList.Children.Add(row);
            }
        }

        // ---- Settings event handlers ----

        private void SettDeepScanToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_settingsLoading) return;
            DeepScanCheck.IsChecked = SettDeepScanToggle.IsOn;
        }

        private void SettSkipSmallToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_settingsLoading) return;
            SkipSmallCheck.IsChecked = SettSkipSmallToggle.IsOn;
        }

        private async void SettHiddenToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            if (_settingsLoading) return;
            HiddenFilesCheck.IsChecked = SettHiddenToggle.IsOn;
            await _service.SetHiddenFilesPolicyAsync(SettHiddenToggle.IsOn);
        }

        private async void SettCpuSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_isClosing) return;
            if (_settingsLoading || SettCpuValue == null) return;
            var val = (int)SettCpuSlider.Value;
            SettCpuValue.Text = $"{val}%";
            CpuCapSlider.Value = val;
            CpuCapValue.Text = $"{val}%";
            await _service.UpdateCpuCapAsync(val);
        }

        private async void SettCourtesyToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            if (_settingsLoading) return;
            CourtesyModeCheck.IsChecked = SettCourtesyToggle.IsOn;
            await _service.SetCourtesyModeAsync(SettCourtesyToggle.IsOn);
        }

        private async void SettDeleteModeCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_isClosing) return;
            if (_settingsLoading || SettDeleteModeCombo.SelectedItem is not ComboBoxItem item) return;
            if (item.Tag is string mode)
                await _service.SetDeleteModeAsync(mode);
        }

        private async void SettAiModeCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_isClosing) return;
            if (_settingsLoading || SettAiModeCombo.SelectedItem is not ComboBoxItem item) return;
            if (item.Tag is string mode)
            {
                await _service.SetIntelligenceModeAsync(mode);
                await UpdateIntelligenceStatus();
            }
        }

        private async void SettStealthToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            if (_settingsLoading) return;
            await _service.UpdatePrivacySettingsAsync(stealthMode: SettStealthToggle.IsOn);
        }

        private async void SettAutoLockBox_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_isClosing) return;
            if (_settingsLoading) return;
            var minutes = (int)args.NewValue;
            if (minutes >= 1 && minutes <= 120)
                await _service.UpdatePrivacySettingsAsync(autoLockMinutes: minutes);
        }

        private async void SettSetPinBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                var pinBox = new PasswordBox { PlaceholderText = "Enter new PIN (4-8 digits)", MaxLength = 8 };
                var confirmBox = new PasswordBox { PlaceholderText = "Confirm PIN", MaxLength = 8, Margin = new Thickness(0, 8, 0, 0) };
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock
                {
                    Text = "Set a PIN to protect your privacy lock. Use 4\u20138 digits.",
                    Foreground = (SolidColorBrush)_res["T2"],
                    FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
                });
                panel.Children.Add(pinBox);
                panel.Children.Add(confirmBox);

                var dialog = new ContentDialog
                {
                    Title = "Set Privacy PIN",
                    Content = panel,
                    PrimaryButtonText = "Set PIN",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = this.Content.XamlRoot
                };

                if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                {
                    var pin = pinBox.Password?.Trim();
                    var confirm = confirmBox.Password?.Trim();

                    if (string.IsNullOrEmpty(pin) || pin.Length < 4)
                    {
                        StatusText.Text = "PIN must be at least 4 digits";
                        return;
                    }
                    if (pin != confirm)
                    {
                        StatusText.Text = "PINs do not match";
                        return;
                    }

                    var success = await _service.SetPrivacyPinAsync(pin);
                    StatusText.Text = success ? "Privacy PIN updated" : "Failed to set PIN";
                }
            }
            catch (Exception ex) { AppLogger.Error("SetPin", ex); }
        }

        private async void SettAddFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                var picker = new FolderPicker();
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                var folder = await picker.PickSingleFolderAsync();
                if (folder == null || Folders.Contains(folder.Path)) return;

                if (_isConnected && await _service.AddFolderAsync(folder.Path))
                {
                    Folders.Add(folder.Path);
                    PopulateSettingsFolders();
                    StatusText.Text = $"Added: {folder.Path}";
                }
            }
            catch (Exception ex) { AppLogger.Error("SettAddFolder", ex); }
        }

        private async void SettRemoveFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            if (sender is Button btn && btn.Tag is string folder)
            {
                try
                {
                    if (_isConnected && await _service.RemoveFolderAsync(folder))
                    {
                        Folders.Remove(folder);
                        PopulateSettingsFolders();
                        StatusText.Text = $"Removed: {folder}";
                    }
                }
                catch (Exception ex) { AppLogger.Error("SettRemoveFolder", ex); }
            }
        }

        // =============================================
        //  ACTIONS
        // =============================================

        private async void AddFolderBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                var picker = new FolderPicker();
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                var folder = await picker.PickSingleFolderAsync();
                if (folder == null || Folders.Contains(folder.Path)) return;

                if (_isConnected)
                {
                    if (await _service.AddFolderAsync(folder.Path))
                    {
                        Folders.Add(folder.Path);
                        if (_currentView == "settings") PopulateSettingsFolders();
                        if (_currentView == "scan_engine") PopulateWatchedFolders();
                        StatusText.Text = $"Added: {folder.Path}";
                    }
                }
                else Folders.Add(folder.Path);
            }
            catch (Exception ex) { AppLogger.Error("AddFolder", ex); }
        }

        private async void StartScanBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            TrackClick("start_scan");
            try
            {
                if (!_isConnected) { await ShowDialog("Offline", "Start the DeepSearch backend service first."); return; }
                var started = await _service.StartScanAsync(DeepScanCheck.IsChecked == true, SkipSmallCheck.IsChecked == true);
                if (started)
                {
                    CancelBtn.IsEnabled = true;
                    StatusText.Text = "Scan started...";
                    Progress.Value = 5;
                    _peakDirs = 1;
                    _scanComplete = false;
                    // Navigate to Scan Engine dashboard for live progress
                    NavScanBtn_Click(sender, e);
                }
                else StatusText.Text = "Scan already running";
            }
            catch (Exception ex) { AppLogger.Error("StartScan", ex); }
        }

        private async void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try { await _service.StopScanAsync(); CancelBtn.IsEnabled = false; StatusText.Text = "Cancelling..."; }
            catch (Exception ex) { AppLogger.Error("Cancel", ex); }
        }

        // =============================================
        //  SCAN ENGINE DASHBOARD
        // =============================================

        private async void ScanEngineStartBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                if (!_isConnected) { await ShowDialog("Offline", "Start the DeepSearch backend service first."); return; }
                var started = await _service.StartScanAsync(DeepScanCheck.IsChecked == true, SkipSmallCheck.IsChecked == true);
                if (started)
                {
                    ScanEngineStartBtn.IsEnabled = false;
                    ScanEngineStopBtn.IsEnabled = true;
                    CancelBtn.IsEnabled = true;
                    _peakDirs = 1;
                    _scanComplete = false;
                    Progress.Value = 5;
                    StatusText.Text = "Scan started...";
                }
                else StatusText.Text = "Scan already running";
            }
            catch (Exception ex) { AppLogger.Error("ScanEngineStart", ex); }
        }

        private async void ScanEngineStopBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                await _service.StopScanAsync();
                ScanEngineStopBtn.IsEnabled = false;
                CancelBtn.IsEnabled = false;
                StatusText.Text = "Cancelling...";
            }
            catch (Exception ex) { AppLogger.Error("ScanEngineStop", ex); }
        }

        private async void ScanEnginePruneBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                ScanEnginePruneBtn.IsEnabled = false;
                StatusText.Text = "Pruning stale entries...";
                var pruned = await _service.PruneStaleEntriesAsync();
                StatusText.Text = pruned > 0 ? $"Pruned {pruned:N0} stale entries" : "No stale entries found";
                await PopulateScanEngineDashboard();
            }
            catch (Exception ex) { AppLogger.Error("ScanEnginePrune", ex); StatusText.Text = $"Prune failed: {ex.Message}"; }
            finally { ScanEnginePruneBtn.IsEnabled = true; }
        }

        private async Task PopulateScanEngineDashboard()
        {
            if (_isClosing) return;
            try
            {
                // Fetch all data in parallel
                var statsTask = _service.GetStatsAsync();
                var typesTask = _service.GetFileTypeStatsAsync();
                var historyTask = _service.GetScanHistoryAsync(10);
                var progressTask = _service.GetProgressAsync();
                var tuneTask = _service.GetAutoTuneStateAsync();
                var diagTask = _service.GetDiagnosticsAsync();

                await Task.WhenAll(statsTask, typesTask, historyTask, progressTask, tuneTask, diagTask);

                var stats = statsTask.Result;
                var types = typesTask.Result;
                var history = historyTask.Result;
                var progress = progressTask.Result;
                var tuneState = tuneTask.Result;
                var diag = diagTask.Result;

                // Index Overview KPIs
                if (stats != null)
                {
                    SeIndexedCount.Text = FormatNumber(stats.TotalFiles);
                    SeTotalSize.Text = FormatSize(stats.TotalSizeBytes);
                    SeDupeGroups.Text = FormatNumber(stats.ExactDuplicateGroups);
                    SeScansCompleted.Text = FormatNumber(stats.IndexRunsCompleted);
                }

                // Hashed count from progress
                if (progress != null)
                    SeHashedCount.Text = FormatNumber(progress.FilesHashed);

                // Update scan status
                UpdateScanEngineStatus(progress);

                // File Type Distribution
                _lastTypeStats = types;
                PopulateFileTypeChart(types);

                // Scan History
                PopulateScanHistory(history);
                PopulateRightPanelScan(history);

                // Update right panel summary KPIs
                if (stats != null)
                {
                    try
                    {
                        RightScanIndexSize.Text = FormatSize(stats.TotalSizeBytes);
                        RightScanTotalReclaimed.Text = _allDupeGroups.Count > 0
                            ? FormatSize(_allDupeGroups.Sum(g => g.WastedBytes))
                            : "0 B";
                    }
                    catch { }
                }

                // Watched Folders
                PopulateWatchedFolders();

                // Auto-Tune State
                PopulateAutoTuneState(tuneState);

                // System Performance
                PopulateSystemPerformance(diag);
            }
            catch (Exception ex) { AppLogger.Error("PopulateScanEngine", ex); }
        }

        private void PopulateSystemPerformance(DiagnosticsDto? diag)
        {
            if (diag == null)
            {
                SePerfUptime.Text = "--";
                SePerfCores.Text = "--";
                SePerfMemory.Text = "--";
                SePerfDataProcessed.Text = "--";
                SePerfThroughput.Text = "--";
                SePerfDbSize.Text = "--";
                SePerfGcMemory.Text = "--";
                SePerfThreads.Text = "--";
                return;
            }

            // Service uptime
            var uptime = TimeSpan.FromSeconds(diag.ServiceUptime);
            SePerfUptime.Text = uptime.TotalHours >= 1
                ? $"{(int)uptime.TotalHours}h {uptime.Minutes}m"
                : uptime.TotalMinutes >= 1
                    ? $"{(int)uptime.TotalMinutes}m {uptime.Seconds}s"
                    : $"{(int)uptime.TotalSeconds}s";

            // CPU cores
            SePerfCores.Text = diag.ProcessorCount.ToString();

            // Working set memory
            SePerfMemory.Text = FormatSize(diag.WorkingSetBytes);

            // Data processed
            SePerfDataProcessed.Text = FormatSize(diag.TotalDataProcessedBytes);

            // Throughput
            if (diag.PeakFilesPerSec > 0)
                SePerfThroughput.Text = $"{diag.PeakFilesPerSec:F0} files/sec ({FormatSize((long)diag.PeakBytesPerSec)}/sec)";
            else
                SePerfThroughput.Text = "No scan data";

            // DB size
            SePerfDbSize.Text = FormatSize(diag.DbSizeBytes);

            // GC memory
            SePerfGcMemory.Text = FormatSize(diag.GcMemoryBytes);

            // Thread pool
            SePerfThreads.Text = $"{diag.ThreadPoolWorkers} workers / {diag.ThreadPoolIo} I/O";
        }

        private void PopulateAutoTuneState(AutoTuneStateDto? state)
        {
            if (state == null)
            {
                SeAutoTuneConcurrency.Text = "--";
                SeAutoTuneBatch.Text = "--";
                SeAutoTuneCount.Text = "--";
                SeAutoTunePriority.Children.Clear();
                SeAutoTuneInsights.Children.Clear();
                return;
            }

            SeAutoTuneConcurrency.Text = state.RecommendedConcurrency.ToString();
            SeAutoTuneBatch.Text = state.RecommendedBatchSize.ToString();
            SeAutoTuneCount.Text = state.AnalysisCount.ToString();

            // Priority folders
            SeAutoTunePriority.Children.Clear();
            if (state.PriorityFolders.Count > 0)
            {
                SeAutoTunePriority.Children.Add(new TextBlock
                {
                    Text = "PRIORITY FOLDERS",
                    Foreground = (SolidColorBrush)_res["T4"],
                    FontSize = 9, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    CharacterSpacing = 160, Margin = new Thickness(0, 4, 0, 2)
                });
                foreach (var f in state.PriorityFolders.Take(5))
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                    row.Children.Add(new FontIcon
                    {
                        Glyph = "\uE8B7", FontSize = 10,
                        Foreground = (SolidColorBrush)_res["Teal"],
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    row.Children.Add(new TextBlock
                    {
                        Text = f,
                        Foreground = (SolidColorBrush)_res["T2"],
                        FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    SeAutoTunePriority.Children.Add(row);
                }
            }

            // Active insights
            SeAutoTuneInsights.Children.Clear();
            if (state.ActiveInsights.Count > 0)
            {
                SeAutoTuneInsights.Children.Add(new TextBlock
                {
                    Text = "ACTIVE INSIGHTS",
                    Foreground = (SolidColorBrush)_res["T4"],
                    FontSize = 9, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    CharacterSpacing = 160, Margin = new Thickness(0, 4, 0, 2)
                });
                foreach (var insight in state.ActiveInsights.Take(5))
                {
                    SeAutoTuneInsights.Children.Add(new TextBlock
                    {
                        Text = $"\u2022 {insight}",
                        Foreground = (SolidColorBrush)_res["T2"],
                        FontSize = 10, TextWrapping = TextWrapping.Wrap
                    });
                }
            }
        }

        private void FileTypeRow_Click(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is Grid row && row.Tag is string ext)
            {
                // Navigate to duplicates view filtered by this file type
                _dupeFilter = ext.TrimStart('.');
                ViewDupesBtn_Click(sender, new RoutedEventArgs());
            }
        }

        private void UpdateScanEngineStatus(ProgressDto? progress)
        {
            if (progress == null || !progress.IsRunning)
            {
                // Idle state
                ScanStatusTitle.Text = "Scan Engine \u2014 Idle";
                ScanStatusIcon.Glyph = "\uE9D5";
                ScanPhasePanel.Visibility = Visibility.Collapsed;
                ScanEngineStartBtn.IsEnabled = true;
                ScanEngineStopBtn.IsEnabled = false;

                if (progress?.CompletedAt.HasValue == true)
                {
                    var completed = progress.CompletedAt.Value;
                    var ago = DateTime.UtcNow - completed.UtcDateTime;
                    var agoText = ago.TotalMinutes < 1 ? "just now"
                        : ago.TotalMinutes < 60 ? $"{(int)ago.TotalMinutes}m ago"
                        : ago.TotalHours < 24 ? $"{(int)ago.TotalHours}h ago"
                        : $"{(int)ago.TotalDays}d ago";

                    // Show total scan duration
                    var durationText = "";
                    if (progress.StartedAt.HasValue)
                    {
                        var dur = completed.UtcDateTime - progress.StartedAt.Value.UtcDateTime;
                        durationText = dur.TotalHours >= 1
                            ? $" in {(int)dur.TotalHours}h {dur.Minutes}m {dur.Seconds}s"
                            : dur.TotalMinutes >= 1
                                ? $" in {(int)dur.TotalMinutes}m {dur.Seconds}s"
                                : $" in {(int)dur.TotalSeconds}s";
                    }

                    ScanStatusDetail.Text = $"Last scan completed {agoText}{durationText} \u2014 {progress.FilesScanned:N0} files indexed, {progress.FilesHashed:N0} hashed, {progress.Errors} errors.";
                }
                else
                {
                    ScanStatusDetail.Text = "No scan running. Click Start to begin indexing your watched folders.";
                }
            }
            else
            {
                // Running state
                var phase = progress.CurrentPhase ?? "Indexing";
                ScanStatusTitle.Text = "Scan Engine \u2014 Running";
                ScanStatusIcon.Glyph = "\uEA18"; // sync icon
                ScanPhasePanel.Visibility = Visibility.Visible;
                ScanPhaseText.Text = phase;
                ScanEngineStartBtn.IsEnabled = false;
                ScanEngineStopBtn.IsEnabled = true;

                // Calculate phase progress
                double phasePct = 0;
                if (phase.Contains("Pass 1", StringComparison.OrdinalIgnoreCase) || phase.Contains("Catalog", StringComparison.OrdinalIgnoreCase))
                    phasePct = Math.Min(100, progress.FilesScanned > 0 ? 50 : 5);
                else if (phase.Contains("Pass 2", StringComparison.OrdinalIgnoreCase) || phase.Contains("Hash", StringComparison.OrdinalIgnoreCase))
                    phasePct = progress.FilesScanned > 0 ? Math.Min(100, progress.FilesHashed * 100.0 / Math.Max(1, progress.FilesScanned)) : 0;
                else if (phase.Contains("Pass 3", StringComparison.OrdinalIgnoreCase) || phase.Contains("Content", StringComparison.OrdinalIgnoreCase))
                    phasePct = 60;
                else if (phase.Contains("Pass 4", StringComparison.OrdinalIgnoreCase) || phase.Contains("Near", StringComparison.OrdinalIgnoreCase))
                    phasePct = 80;
                else if (phase.Contains("Pass 5", StringComparison.OrdinalIgnoreCase) || phase.Contains("Block", StringComparison.OrdinalIgnoreCase))
                    phasePct = 90;

                ScanPhaseBar.Value = phasePct;
                ScanPhasePct.Text = $"{phasePct:F0}%";

                ScanStatusDetail.Text = $"{progress.FilesScanned:N0} files cataloged \u2022 {progress.FilesHashed:N0} hashed \u2022 {progress.DirectoriesVisited:N0} dirs \u2022 {progress.Errors} errors";

                // Elapsed time
                if (progress.StartedAt.HasValue)
                {
                    var elapsed = DateTime.UtcNow - progress.StartedAt.Value.UtcDateTime;
                    ScanElapsedText.Text = elapsed.TotalHours >= 1
                        ? $"Elapsed: {(int)elapsed.TotalHours}h {elapsed.Minutes}m"
                        : $"Elapsed: {(int)elapsed.TotalMinutes}m {elapsed.Seconds}s";

                    // Speed
                    if (elapsed.TotalSeconds > 5 && progress.FilesHashed > 0)
                        ScanSpeedText.Text = $"Speed: {progress.FilesHashed / elapsed.TotalSeconds:F0} files/sec";
                    else
                        ScanSpeedText.Text = "";
                }

                // Courtesy mode
                var courtesy = progress.Courtesy;
                if (courtesy != null && courtesy.CourtesyEnabled)
                    ScanSpeedText.Text += $" \u2022 {courtesy.State}";
            }
        }

        private void TypeSort_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string mode) return;
            _typeChartSort = mode;

            // Highlight active toggle, dim others
            var activeBg = (SolidColorBrush)_res["TealDim"];
            var activeFg = (SolidColorBrush)_res["Teal"];
            var dimBg = new SolidColorBrush(Windows.UI.Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
            var dimFg = (SolidColorBrush)_res["T3"];

            TypeSortCount.Background = mode == "count" ? activeBg : dimBg;
            TypeSortCount.Foreground = mode == "count" ? activeFg : dimFg;
            TypeSortSize.Background = mode == "size" ? activeBg : dimBg;
            TypeSortSize.Foreground = mode == "size" ? activeFg : dimFg;
            TypeSortDupes.Background = mode == "dupes" ? activeBg : dimBg;
            TypeSortDupes.Foreground = mode == "dupes" ? activeFg : dimFg;

            PopulateFileTypeChart(_lastTypeStats);
        }

        private void PopulateFileTypeChart(List<FileTypeStatDto> types)
        {
            SeFileTypeList.Children.Clear();
            if (types.Count == 0)
            {
                SeFileTypeList.Children.Add(new TextBlock
                {
                    Text = "No files indexed yet. Run a scan to see file type distribution.",
                    Foreground = (SolidColorBrush)_res["T3"],
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            // Sort and pick metric based on current mode
            List<FileTypeStatDto> sorted = _typeChartSort switch
            {
                "size" => types.OrderByDescending(t => t.TotalSize).ToList(),
                "dupes" => types.OrderByDescending(t => t.Duplicates).ToList(),
                _ => types.OrderByDescending(t => t.Total).ToList(),
            };

            var top = sorted.Take(10).ToList();
            double maxVal = _typeChartSort switch
            {
                "size" => top.Max(t => (double)t.TotalSize),
                "dupes" => top.Max(t => (double)t.Duplicates),
                _ => top.Max(t => (double)t.Total),
            };
            if (maxVal == 0) maxVal = 1;

            foreach (var t in top)
            {
                double value = _typeChartSort switch
                {
                    "size" => t.TotalSize,
                    "dupes" => t.Duplicates,
                    _ => t.Total,
                };

                var row = new Grid { Margin = new Thickness(0, 0, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var extLabel = new TextBlock
                {
                    Text = t.Ext.Length > 8 ? t.Ext[..8] : t.Ext,
                    Foreground = (SolidColorBrush)_res["T2"],
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var barWidth = value * 100.0 / maxVal;
                var barContainer = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
                var barBg = new Border
                {
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = (SolidColorBrush)_res["BarTrack"]
                };

                SolidColorBrush barColor = _typeChartSort switch
                {
                    "dupes" => (SolidColorBrush)_res["Pink"],
                    "size" => (SolidColorBrush)_res["Gold"],
                    _ => t.Duplicates > 0 ? (SolidColorBrush)_res["Pink"] : (SolidColorBrush)_res["Cyan"],
                };
                var barFill = new Border
                {
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = barColor,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Width = Math.Max(4, barWidth * 1.6) // scale to ~160px max
                };
                barContainer.Children.Add(barBg);
                barContainer.Children.Add(barFill);

                string labelText = _typeChartSort switch
                {
                    "size" => FormatSize(t.TotalSize),
                    "dupes" => $"{t.Duplicates:N0}",
                    _ => $"{t.Total:N0}",
                };
                var countLabel = new TextBlock
                {
                    Text = labelText,
                    Foreground = (SolidColorBrush)_res["T3"],
                    FontSize = 10,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };

                Grid.SetColumn(extLabel, 0);
                Grid.SetColumn(barContainer, 1);
                Grid.SetColumn(countLabel, 2);
                row.Children.Add(extLabel);
                row.Children.Add(barContainer);
                row.Children.Add(countLabel);

                // Make row clickable to navigate to filtered duplicates
                if (t.Duplicates > 0)
                {
                    row.Tag = t.Ext;
                    row.PointerPressed += FileTypeRow_Click;
                    row.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)); // transparent hit target
                    extLabel.Foreground = (SolidColorBrush)_res["Teal"];
                    row.PointerEntered += (s, e) => row.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(20, 0, 229, 160));
                    row.PointerExited += (s, e) => row.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
                }

                SeFileTypeList.Children.Add(row);
            }
        }

        private void PopulateScanHistory(List<ScanRunDto> history)
        {
            SeScanHistoryList.Children.Clear();
            if (history.Count == 0)
            {
                SeScanHistoryList.Children.Add(new TextBlock
                {
                    Text = "No scan history yet. Complete a scan to see results here.",
                    Foreground = (SolidColorBrush)_res["T3"],
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            foreach (var run in history)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                // Parse date
                var dateText = "Unknown";
                var durationText = "";
                if (run.StartedAt != null && DateTimeOffset.TryParse(run.StartedAt, out var started))
                {
                    dateText = started.LocalDateTime.ToString("MMM d, h:mm tt");
                    if (run.CompletedAt != null && DateTimeOffset.TryParse(run.CompletedAt, out var completed))
                    {
                        var duration = completed - started;
                        durationText = duration.TotalMinutes >= 1 ? $"{(int)duration.TotalMinutes}m {duration.Seconds}s" : $"{(int)duration.TotalSeconds}s";
                    }
                    else
                    {
                        durationText = "incomplete";
                    }
                }

                var isComplete = run.CompletedAt != null;
                var statusColor = isComplete
                    ? (SolidColorBrush)_res["Teal"]
                    : (SolidColorBrush)_res["Orange"];

                var leftPanel = new StackPanel { Spacing = 1 };
                leftPanel.Children.Add(new TextBlock
                {
                    Text = dateText,
                    Foreground = (SolidColorBrush)_res["T1"],
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
                });
                leftPanel.Children.Add(new TextBlock
                {
                    Text = $"{run.FilesScanned:N0} files \u2022 {run.FilesHashed:N0} hashed" + (run.Errors > 0 ? $" \u2022 {run.Errors} errors" : ""),
                    Foreground = (SolidColorBrush)_res["T3"],
                    FontSize = 10
                });

                var rightPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
                rightPanel.Children.Add(new TextBlock
                {
                    Text = durationText,
                    Foreground = statusColor,
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Right
                });

                Grid.SetColumn(leftPanel, 0);
                Grid.SetColumn(rightPanel, 1);
                row.Children.Add(leftPanel);
                row.Children.Add(rightPanel);

                SeScanHistoryList.Children.Add(row);
            }
        }

        private void PopulateWatchedFolders()
        {
            SeWatchedFoldersList.Children.Clear();
            SeWatchedCount.Text = $"{Folders.Count} folder{(Folders.Count != 1 ? "s" : "")}";

            if (Folders.Count == 0)
            {
                SeWatchedFoldersList.Children.Add(new TextBlock
                {
                    Text = "No folders added. Use \u201cAdd Folder\u201d above to start watching directories.",
                    Foreground = (SolidColorBrush)_res["T3"],
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            foreach (var folder in Folders)
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var icon = new FontIcon
                {
                    Glyph = "\uE8B7",
                    FontSize = 12,
                    Foreground = (SolidColorBrush)_res["Teal"],
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                };

                var pathText = new TextBlock
                {
                    Text = folder,
                    Foreground = (SolidColorBrush)_res["T2"],
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsTextSelectionEnabled = true
                };

                Grid.SetColumn(icon, 0);
                Grid.SetColumn(pathText, 1);
                row.Children.Add(icon);
                row.Children.Add(pathText);

                SeWatchedFoldersList.Children.Add(row);
            }
        }

        private async void ViewDupesBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                _currentView = "dupes";
                SetViewSections(false, false, false, true, true, true);
                SetRightSidebarPanel("dupes");
                DupeSubTabs.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
                ClosePreview();
                ResultsHeaderText.Text = "Duplicate Clusters";
                StatusText.Text = "Loading exact, near-duplicate, and folder duplicates...";
                Progress.IsIndeterminate = true;
                Results.Clear();
                Results.Add(new FileResult("Loading Duplicates...", "Fetching exact matches, near-duplicates, and folder duplicates in parallel...", icon: "\uE895"));
                _dupePage = 0;
                _dupeFilter = "all";
                _dupeSubTab = "exact";
                UpdateDupeTabHighlights();

                // Load all four types in parallel
                var exactTask = LoadAllDupeGroupsAsync();
                var nearTask = LoadNearDupeGroupsAsync();
                var folderTask = LoadFolderDupeGroupsAsync();
                var videoTask = LoadVideoOverlapsAsync();
                await Task.WhenAll(exactTask, nearTask, folderTask, videoTask);

                ApplyDupeFiltersAndPagination();
                Progress.IsIndeterminate = false;
                _ = FireGamificationEventAsync("review_dupes", $"Reviewed {_allDupeGroups.Count} clusters");
            }
            catch (Exception ex) { AppLogger.Error("ViewDupes", ex); Progress.IsIndeterminate = false; }
        }

        private async void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            if (_isClosing) return;
            var q = args.QueryText?.Trim();
            if (string.IsNullOrWhiteSpace(q)) return;
            TrackClick("search_submit");
            _currentView = "search";
            SetViewSections(false, false, false, false, false, false);
            ResultsHeaderText.Text = $"Search: \"{q}\"";
            Results.Clear();
            var sw = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                StatusText.Text = "\uE721  Searching...";
                Progress.IsIndeterminate = true;

                // Launch text search immediately (always)
                var textTask = _service.SearchAsync(q);

                // Launch AI query in parallel when available
                Task<NLQueryResultDto?>? aiTask = null;
                if (_isConnected && _aiAvailable)
                    aiTask = _service.QueryFilesAsync(q);

                // Wait for text results first (fast, local DB)
                var textResults = await textTask;
                sw.Stop();
                var elapsed = sw.ElapsedMilliseconds;

                // Build a dedup set by path to merge AI + text results intelligently
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int textCount = 0, aiCount = 0;

                // Show text/content results immediately
                if (textResults.Count > 0)
                {
                    foreach (var r in textResults.Take(200))
                    {
                        if (!string.IsNullOrEmpty(r.Path) && !seen.Add(r.Path)) continue;
                        var subtitle = r.Path;
                        if (!string.IsNullOrWhiteSpace(r.ContentMatch))
                            subtitle = $"\uD83D\uDD0D {StripHtmlTags(r.ContentMatch)}\n{r.Path}";
                        Results.Add(new FileResult(r.Name, subtitle, r.Path,
                            r.SizeBytes.HasValue ? FormatSize(r.SizeBytes.Value) : null,
                            icon: GetFileTypeIcon(r.Ext)));
                        textCount++;
                    }
                    StatusText.Text = $"{textCount} results in {elapsed}ms";
                    TrackSearch(q, textCount);
                    Progress.IsIndeterminate = false;
                }

                // Now wait for AI results if applicable
                if (aiTask != null)
                {
                    if (textCount == 0)
                        StatusText.Text = "\uE9D9  AI analyzing query...";

                    var nlr = await aiTask;
                    if (nlr != null)
                    {
                        _ = FireGamificationEventAsync("ai_query", $"Query: {q}");

                        // Show AI insight banner at the top
                        if (!string.IsNullOrWhiteSpace(nlr.Answer) && nlr.Answer != "Performed text search")
                        {
                            var insightText = nlr.Answer;
                            if (nlr.TotalSize > 0)
                                insightText += $"\n\uD83D\uDCCA Total matching size: {FormatSize(nlr.TotalSize)}";
                            var aiResult = new FileResult("\uE9D9  AI Insight", insightText, icon: "\uE945");
                            Results.Insert(0, aiResult);
                        }

                        // Merge AI file results (deduped against text results)
                        if (nlr.Files.Count > 0)
                        {
                            foreach (var r in nlr.Files.Take(200))
                            {
                                if (!string.IsNullOrEmpty(r.Path) && !seen.Add(r.Path)) continue;
                                Results.Add(new FileResult(r.Name, r.Path, r.Path,
                                    r.SizeBytes.HasValue ? FormatSize(r.SizeBytes.Value) : null,
                                    icon: GetFileTypeIcon(r.Ext)));
                                aiCount++;
                            }
                        }
                    }
                }

                Progress.IsIndeterminate = false;
                var totalCount = textCount + aiCount;
                if (totalCount == 0 && Results.Count == 0)
                {
                    Results.Add(new FileResult("No results found",
                        $"Nothing matched \"{q}\". Try different keywords or check that folders have been scanned.",
                        icon: "\uE783"));
                    StatusText.Text = $"No results ({elapsed}ms)";
                }
                else
                {
                    var parts = new List<string>();
                    if (textCount > 0) parts.Add($"{textCount} files");
                    if (aiCount > 0) parts.Add($"{aiCount} via AI");
                    StatusText.Text = $"{string.Join(" + ", parts)} in {elapsed}ms";
                }
            }
            catch (Exception ex)
            {
                Progress.IsIndeterminate = false;
                AppLogger.Error("Search", ex);
                StatusText.Text = $"Search error: {ex.Message}";
            }
        }

        private static string GetFileTypeIcon(string? ext)
        {
            if (string.IsNullOrEmpty(ext)) return "\uE8A5"; // generic file
            return ext.ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".svg" or ".ico" or ".tiff" => "\uEB9F", // image
                ".mp4" or ".avi" or ".mkv" or ".mov" or ".wmv" or ".flv" or ".webm" => "\uE714",  // video
                ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".wma" or ".m4a" => "\uE8D6",  // music
                ".pdf" => "\uE8A1",                                                                // PDF
                ".doc" or ".docx" or ".rtf" or ".odt" => "\uE8A5",                                // document
                ".xls" or ".xlsx" or ".csv" => "\uE80A",                                           // spreadsheet
                ".ppt" or ".pptx" => "\uE8A1",                                                    // presentation
                ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "\uE8B7",                         // archive
                ".exe" or ".msi" or ".dll" => "\uE756",                                           // executable
                ".cs" or ".py" or ".js" or ".ts" or ".java" or ".cpp" or ".c" or ".rs" or ".go"
                    or ".html" or ".css" or ".json" or ".xml" or ".yaml" or ".yml" => "\uE943",   // code
                ".txt" or ".md" or ".log" => "\uE8A5",                                            // text
                ".sql" or ".db" or ".sqlite" => "\uE968",                                         // database
                _ => "\uE8A5"                                                                     // generic
            };
        }

        private static string StripHtmlTags(string input)
        {
            return System.Text.RegularExpressions.Regex.Replace(input, "<[^>]+>", "");
        }

        // Debounce timer for search-as-you-type suggestions
        private DispatcherTimer? _searchDebounce;
        private EventHandler<object>? _searchDebounceTick;
        private string _lastSuggestQuery = "";

        private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            var text = sender.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text) || text.Length < 2)
            {
                sender.ItemsSource = null;
                return;
            }

            if (_isClosing) return;
            // Reuse timer — stop and restart instead of creating new one each keystroke
            if (_searchDebounce == null)
            {
                _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            }
            else
            {
                _searchDebounce.Stop();
            }

            // Capture text for the closure
            var capturedText = text;
            var capturedSender = sender;
            _searchDebounce.Tick -= _searchDebounceTick!;
            _searchDebounceTick = async (s, e) =>
            {
                _searchDebounce?.Stop();
                if (_isClosing) return;
                var q = capturedText;
                if (q == _lastSuggestQuery) return;
                _lastSuggestQuery = q;
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var results = await _service.SearchAsync(q);
                    sw.Stop();
                    if (_isClosing) return;

                    var suggestions = results.Take(8)
                        .Select(r => $"{r.Name}  \u2014  {System.IO.Path.GetDirectoryName(r.Path)}")
                        .ToList();
                    capturedSender.ItemsSource = suggestions.Count > 0
                        ? suggestions
                        : (object)new[] { $"No matches — press Enter for AI search" };

                    if (_currentView != "search")
                    {
                        _currentView = "search";
                        SetViewSections(false, false, false, false, false, false);
                    }
                    ResultsHeaderText.Text = $"Search: \"{q}\"";
                    Results.Clear();
                    int count = 0;
                    foreach (var r in results.Take(100))
                    {
                        var subtitle = r.Path;
                        if (!string.IsNullOrWhiteSpace(r.ContentMatch))
                            subtitle = $"\uD83D\uDD0D {StripHtmlTags(r.ContentMatch)}\n{r.Path}";
                        Results.Add(new FileResult(r.Name, subtitle, r.Path,
                            r.SizeBytes.HasValue ? FormatSize(r.SizeBytes.Value) : null,
                            icon: GetFileTypeIcon(r.Ext)));
                        count++;
                    }
                    StatusText.Text = count > 0
                        ? $"{count} results in {sw.ElapsedMilliseconds}ms — press Enter for AI search"
                        : "No results — press Enter for AI-powered search";
                }
                catch { capturedSender.ItemsSource = null; }
            };
            _searchDebounce.Tick += _searchDebounceTick;
            _searchDebounce.Start();
        }

        private void SearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        {
            if (args.SelectedItem is string suggestion)
            {
                var dashIndex = suggestion.IndexOf("  \u2014  ");
                if (dashIndex > 0)
                    sender.Text = suggestion[..dashIndex];
            }
        }

        private async Task LoadAllDupeGroupsAsync()
        {
            try
            {
                var fresh = await _service.GetExactDupesAsync();
                if (fresh.Count > 0 || _allDupeGroups.Count == 0)
                    _allDupeGroups = fresh;
            }
            catch (Exception ex) { AppLogger.Error("LoadAllDupes", ex); }
        }

        private async Task LoadNearDupeGroupsAsync()
        {
            try
            {
                var fresh = await _service.GetNearDuplicatesAsync();
                if (fresh.Count > 0 || _nearDupeGroups.Count == 0)
                    _nearDupeGroups = fresh;
            }
            catch (Exception ex) { AppLogger.Error("LoadNearDupes", ex); }
        }

        private async Task LoadFolderDupeGroupsAsync()
        {
            try
            {
                var fresh = await _service.GetFolderDuplicatesAsync();
                if (fresh.Count > 0 || _folderDupeGroups.Count == 0)
                    _folderDupeGroups = fresh; // only overwrite if we got data or had nothing
            }
            catch (Exception ex) { AppLogger.Error("LoadFolderDupes", ex); /* keep existing data */ }
        }

        private async Task LoadVideoOverlapsAsync()
        {
            try { _videoOverlaps = await _service.GetVideoOverlapsAsync(); }
            catch (Exception ex) { AppLogger.Error("LoadVideoOverlaps", ex); _videoOverlaps = null; }
        }

        private void ApplyDupeFiltersAndPagination()
        {
            Results.Clear();

            // Dispatch to the appropriate sub-tab renderer
            switch (_dupeSubTab)
            {
                case "near":
                    RenderNearDuplicates();
                    return;
                case "folder":
                    RenderFolderDuplicates();
                    return;
                case "video":
                    RenderVideoOverlaps();
                    return;
                default:
                    RenderExactDuplicates();
                    return;
            }
        }

        private void RenderExactDuplicates()
        {
            // Filter by file type
            var filtered = _allDupeGroups.AsEnumerable();
            if (_dupeFilter != "all")
            {
                filtered = filtered.Where(g =>
                {
                    var ext = (g.Ext ?? System.IO.Path.GetExtension(g.Paths.FirstOrDefault() ?? "")).ToLowerInvariant();
                    return _dupeFilter switch
                    {
                        "image" => IsImageExt(ext),
                        "video" => IsVideoExt(ext),
                        "audio" => IsAudioExt(ext),
                        "document" => IsDocExt(ext),
                        "archive" => IsArchiveExt(ext),
                        _ => true,
                    };
                });
            }

            var filteredList = filtered.ToList();

            // Sort — now supports size, wasted, folder, type
            filteredList = _dupeSort switch
            {
                "count" => filteredList.OrderByDescending(g => g.Count).ToList(),
                "size" => filteredList.OrderByDescending(g => g.SizeBytes).ToList(),
                "wasted" => filteredList.OrderByDescending(g => g.WastedBytes).ToList(),
                "name" => filteredList.OrderBy(g => System.IO.Path.GetFileName(g.Paths.FirstOrDefault() ?? "")).ToList(),
                "folder" => filteredList.OrderBy(g => System.IO.Path.GetDirectoryName(g.Paths.FirstOrDefault() ?? "")).ToList(),
                "type" => filteredList.OrderBy(g => g.Ext ?? "").ThenByDescending(g => g.SizeBytes).ToList(),
                _ => filteredList
            };

            // Calculate totals for summary
            var totalFiles = filteredList.Sum(g => g.Count);
            var totalGroups = filteredList.Count;
            var totalWasted = filteredList.Sum(g => g.WastedBytes);
            DupesSummaryText.Text = $"{totalGroups:N0} duplicate groups \u2022 {totalFiles:N0} files \u2022 {FormatSize(totalWasted)} wasted";
            DupesSummarySubtext.Text = _dupeFilter == "all"
                ? $"Showing exact duplicates \u2022 {_nearDupeGroups.Count} near-matches \u2022 {_folderDupeGroups.Count} folder dupes"
                : $"Filtered: {_dupeFilter} files only";

            // Pagination
            int totalPages = Math.Max(1, (int)Math.Ceiling(filteredList.Count / (double)DupesPerPage));
            _dupePage = Math.Min(_dupePage, totalPages - 1);
            if (_dupePage < 0) _dupePage = 0;
            var pageItems = filteredList.Skip(_dupePage * DupesPerPage).Take(DupesPerPage);

            foreach (var g in pageItems)
            {
                var firstPath = g.Paths.FirstOrDefault() ?? "";
                var ext = System.IO.Path.GetExtension(firstPath);
                var fileName = System.IO.Path.GetFileName(firstPath);
                var sizeStr = g.SizeBytes > 0 ? FormatSize(g.SizeBytes) : "";
                var wastedStr = g.WastedBytes > 0 ? $" \u2022 {FormatSize(g.WastedBytes)} wasted" : "";

                // ── GROUPED DISPLAY: show each copy with location + metadata ──
                var pathLines = g.Paths.Select((p, i) =>
                {
                    var folder = System.IO.Path.GetDirectoryName(p) ?? "";
                    try
                    {
                        var fi = new FileInfo(p);
                        var size = fi.Exists ? FormatSize(fi.Length) : sizeStr;
                        var date = fi.Exists ? fi.LastWriteTime.ToString("yyyy-MM-dd") : "?";
                        return $"  \u2514 Copy {i + 1}: {folder}\n      {size} \u2022 {date}";
                    }
                    catch { return $"  \u2514 Copy {i + 1}: {p}"; }
                });
                var pathSummary = string.Join("\n", pathLines);

                Results.Add(new FileResult(
                    $"\uD83D\uDCC4 {fileName}  \u2014  {g.Count} copies  [{sizeStr}{wastedStr}]",
                    pathSummary,
                    filePath: firstPath, fileSize: sizeStr,
                    sha256: g.Sha256, dupePaths: g.Paths, icon: GetFileTypeIcon(ext)));
            }

            // Pagination UI
            PageInfoText.Text = $"Page {_dupePage + 1} of {totalPages} ({filteredList.Count} groups)";
            PrevPageBtn.IsEnabled = _dupePage > 0;
            NextPageBtn.IsEnabled = _dupePage < totalPages - 1;

            if (Results.Count == 0)
                Results.Add(new FileResult("No exact duplicates found",
                    _dupeFilter == "all" ? "Run a scan to detect duplicates." : "No duplicates match this filter. Try 'All'.",
                    icon: "\uE8FB"));

            StatusText.Text = $"Exact: {filteredList.Count} groups \u2022 Page {_dupePage + 1}/{totalPages}";
        }

        /// <summary>Render near-duplicate / partial match groups.</summary>
        private void RenderNearDuplicates()
        {
            if (_nearDupeGroups.Count == 0)
            {
                DupesSummaryText.Text = "No near-duplicates found";
                DupesSummarySubtext.Text = "Near-duplicates are detected during scan Pass 4 (perceptual hashing). Run a full scan first.";
                Results.Add(new FileResult("No near-duplicates found",
                    "Near-duplicates include similar images, similar documents, or similar code files.\nRun a full scan — Pass 4 detects these automatically.",
                    icon: "\uE71B"));
                PageInfoText.Text = "0 groups";
                return;
            }

            // Filter near dupes by content type if a type filter is active
            var filtered = _nearDupeGroups.AsEnumerable();
            if (_dupeFilter != "all")
            {
                filtered = filtered.Where(g =>
                {
                    var ct = g.ContentType?.ToLowerInvariant() ?? "";
                    return _dupeFilter switch
                    {
                        "image" => ct.Contains("image"),
                        "video" => ct.Contains("video"),
                        "audio" => ct.Contains("audio"),
                        "document" => ct.Contains("document") || ct.Contains("text"),
                        _ => true,
                    };
                });
            }

            var filteredList = filtered.ToList();

            DupesSummaryText.Text = $"{filteredList.Count} near-duplicate groups";
            DupesSummarySubtext.Text = "Files that are similar but not identical — images with different resolutions, documents with minor edits, etc.";

            // Pagination
            int totalPages = Math.Max(1, (int)Math.Ceiling(filteredList.Count / (double)DupesPerPage));
            _dupePage = Math.Min(_dupePage, totalPages - 1);
            if (_dupePage < 0) _dupePage = 0;
            var pageItems = filteredList.Skip(_dupePage * DupesPerPage).Take(DupesPerPage);

            foreach (var g in pageItems)
            {
                // Build grouped display showing similarity percentages
                var memberLines = g.Members.Select((m, i) =>
                {
                    var fname = System.IO.Path.GetFileName(m.Path);
                    var folder = System.IO.Path.GetDirectoryName(m.Path) ?? "";
                    var simPct = (m.Similarity * 100).ToString("F0");
                    return $"  \u2514 {fname}  ({simPct}% similar)\n      {folder}";
                });
                var memberSummary = string.Join("\n", memberLines);

                var firstMember = g.Members.FirstOrDefault();
                var firstPath = firstMember?.Path ?? "";
                var ext = System.IO.Path.GetExtension(firstPath);
                var avgSim = g.Members.Count > 0 ? g.Members.Average(m => m.Similarity) * 100 : 0;

                var allPaths = g.Members.Select(m => m.Path).ToList();

                Results.Add(new FileResult(
                    $"\uD83D\uDD0D Near Match: {g.ContentType}  \u2014  {g.Members.Count} files  [{avgSim:F0}% avg similarity]",
                    memberSummary,
                    filePath: firstPath, dupePaths: allPaths,
                    icon: GetFileTypeIcon(ext)));
            }

            PageInfoText.Text = $"Page {_dupePage + 1} of {totalPages} ({filteredList.Count} groups)";
            PrevPageBtn.IsEnabled = _dupePage > 0;
            NextPageBtn.IsEnabled = _dupePage < totalPages - 1;
            StatusText.Text = $"Near-matches: {filteredList.Count} groups \u2022 Page {_dupePage + 1}/{totalPages}";
        }

        /// <summary>Render folder-level duplicate groups.</summary>
        private void RenderFolderDuplicates()
        {
            if (_folderDupeGroups.Count == 0)
            {
                DupesSummaryText.Text = "No folder-level duplicates found";
                DupesSummarySubtext.Text = "Folder duplicates are detected when two folders contain identical sets of files.";
                Results.Add(new FileResult("No folder duplicates found",
                    "This checks if entire folders are copies of each other.\nRun a scan first to hash all files.",
                    icon: "\uE8B7"));
                PageInfoText.Text = "0 groups";
                return;
            }

            DupesSummaryText.Text = $"{_folderDupeGroups.Count} folder duplicate groups";
            DupesSummarySubtext.Text = "Folders where the entire content is duplicated in another folder.";

            // Pagination
            int totalPages = Math.Max(1, (int)Math.Ceiling(_folderDupeGroups.Count / (double)DupesPerPage));
            _dupePage = Math.Min(_dupePage, totalPages - 1);
            if (_dupePage < 0) _dupePage = 0;
            var pageItems = _folderDupeGroups.Skip(_dupePage * DupesPerPage).Take(DupesPerPage);

            foreach (var g in pageItems)
            {
                var folderLines = g.Folders.Select((f, i) =>
                {
                    var sizeStr = FormatSize(f.TotalSize);
                    return $"  \u2514 Folder {i + 1}: {f.Folder}\n      {f.FileCount} files \u2022 {sizeStr}";
                });
                var folderSummary = string.Join("\n", folderLines);
                var totalSizeStr = FormatSize(g.TotalSize);
                var firstFolder = g.Folders.FirstOrDefault()?.Folder ?? "";

                Results.Add(new FileResult(
                    $"\uD83D\uDCC1 Identical Folders  \u2014  {g.FolderCount} copies  [{totalSizeStr} each]",
                    folderSummary,
                    filePath: firstFolder, icon: "\uE8B7"));
            }

            PageInfoText.Text = $"Page {_dupePage + 1} of {totalPages} ({_folderDupeGroups.Count} groups)";
            PrevPageBtn.IsEnabled = _dupePage > 0;
            NextPageBtn.IsEnabled = _dupePage < totalPages - 1;
            StatusText.Text = $"Folder dupes: {_folderDupeGroups.Count} groups \u2022 Page {_dupePage + 1}/{totalPages}";
        }

        private void RenderVideoOverlaps()
        {
            var overlaps = _videoOverlaps?.Overlaps ?? new();
            var status = _videoOverlaps?.Status ?? "unknown";
            var message = _videoOverlaps?.Message ?? "";
            var fpCount = _videoOverlaps?.Fingerprinted ?? 0;

            if (status == "ffmpeg_missing")
            {
                DupesSummaryText.Text = "FFmpeg Required";
                DupesSummarySubtext.Text = "Install FFmpeg and add it to PATH to enable video overlap detection.";
                Results.Add(new FileResult("\uE714 FFmpeg Not Found",
                    "Video overlap detection requires FFmpeg for encoding-agnostic frame extraction.\n" +
                    "Install from https://ffmpeg.org and ensure 'ffmpeg' is on your system PATH.\n" +
                    "Then run a deep scan to fingerprint your video files.",
                    icon: "\uE783"));
                PageInfoText.Text = "";
                StatusText.Text = "Video Overlaps \u2014 FFmpeg not installed";
                return;
            }

            if (overlaps.Count == 0)
            {
                DupesSummaryText.Text = $"No video overlaps detected ({fpCount} videos fingerprinted)";
                DupesSummarySubtext.Text = fpCount == 0
                    ? "Run a deep scan to fingerprint video files for overlap detection."
                    : "No overlapping video content found. Videos are all unique.";
                Results.Add(new FileResult("\uE714 No Video Overlaps Found",
                    fpCount == 0
                        ? "No videos have been fingerprinted yet.\nRun a deep scan to analyze video files frame-by-frame."
                        : $"{fpCount} videos analyzed. All content appears unique.",
                    icon: "\uE8FB"));
                PageInfoText.Text = $"{fpCount} videos analyzed";
                StatusText.Text = $"Video Overlaps \u2014 {fpCount} videos, 0 overlaps";
                return;
            }

            DupesSummaryText.Text = $"{overlaps.Count} video overlap{(overlaps.Count > 1 ? "s" : "")} detected across {fpCount} fingerprinted videos";
            DupesSummarySubtext.Text = "Videos sharing identical visual frames, regardless of encoding, resolution, or container format.";

            foreach (var o in overlaps)
            {
                var folderA = System.IO.Path.GetDirectoryName(o.PathA) ?? "";
                var folderB = System.IO.Path.GetDirectoryName(o.PathB) ?? "";
                var nameA = System.IO.Path.GetFileName(o.PathA);
                var nameB = System.IO.Path.GetFileName(o.PathB);

                Results.Add(new FileResult(
                    $"\uD83C\uDFAC {o.OverlapPct:F0}% Visual Overlap \u2014 {o.MatchingFrames} matching frames",
                    $"  \u2514 Video A: {nameA}\n      {folderA}\n      {o.FramesA} frames ({o.DurationEstA})\n" +
                    $"  \u2514 Video B: {nameB}\n      {folderB}\n      {o.FramesB} frames ({o.DurationEstB})\n" +
                    $"  \u2514 Overlap: {o.MatchingFrames} frames match ({o.OverlapPct:F1}%)",
                    filePath: o.PathA, icon: "\uE714"));
            }

            PageInfoText.Text = $"{overlaps.Count} overlap pairs";
            StatusText.Text = $"Video Overlaps \u2014 {overlaps.Count} pairs, {fpCount} videos analyzed";
        }

        // Legacy compatibility
        private async Task LoadDuplicateResultsAsync()
        {
            await LoadAllDupeGroupsAsync();
            ApplyDupeFiltersAndPagination();
        }

        // =============================================
        //  PER-ITEM ACTIONS
        // =============================================

        private void OpenLocationBtn_Click(object sender, RoutedEventArgs e)
        {
            TrackClick("open_location");
            if (sender is Button btn && btn.Tag is string path && !string.IsNullOrEmpty(path))
            {
                try { var d = System.IO.Path.GetDirectoryName(path); if (d != null) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
                catch { StatusText.Text = "Could not open"; }
            }
        }

        private void CopyPathBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string path && !string.IsNullOrEmpty(path))
            {
                try { var dp = new DataPackage(); dp.SetText(path); Clipboard.SetContent(dp); StatusText.Text = $"Copied: {path}"; }
                catch (Exception ex) { AppLogger.Error("Copy", ex); }
            }
        }

        private async void DeleteFileBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            TrackClick("delete_file");
            if (sender is not Button btn || btn.Tag is not string path || string.IsNullOrEmpty(path)) return;
            try
            {
                var pf = await _service.GetDeletePreflightAsync(new List<string> { path });
                var msg = pf?.Summary ?? $"Delete {System.IO.Path.GetFileName(path)}?";
                if (pf?.Warnings.Count > 0) msg += "\n\nWarnings:\n" + string.Join("\n", pf.Warnings);
                var cd = new ContentDialog { Title = "Confirm Delete", Content = msg, PrimaryButtonText = "Delete", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close, XamlRoot = this.Content.XamlRoot };
                if (await cd.ShowAsync() == ContentDialogResult.Primary)
                {
                    var r = await _service.DeleteFileAsync(path);
                    StatusText.Text = r?.Deleted == true ? $"Deleted: {System.IO.Path.GetFileName(path)}" : $"Failed: {r?.Error ?? "unknown"}";
                    if (r?.Deleted == true)
                    {
                        _ = FireGamificationEventAsync("dupe_cleanup", $"Deleted {System.IO.Path.GetFileName(path)}", 1);
                        if (_currentView == "dupes") await LoadDuplicateResultsAsync();
                    }
                }
            }
            catch (Exception ex) { AppLogger.Error("Delete", ex); }
        }

        private async void ExplainAiBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            TrackClick("explain_ai");
            if (sender is not Button btn || btn.Tag is not string sha || string.IsNullOrEmpty(sha)) return;
            // Find inner TextBlock to update label without destroying Foreground binding
            var innerText = btn.Content is TextBlock tb ? tb : null;
            try
            {
                btn.IsEnabled = false;
                if (innerText != null) innerText.Text = "Analyzing...";
                StatusText.Text = "AI analyzing duplicate group...";

                var ex = await _service.ExplainDuplicatesAsync(sha);

                btn.IsEnabled = true;
                if (innerText != null) innerText.Text = "AI Explain";

                if (ex == null || string.IsNullOrWhiteSpace(ex.Explanation))
                {
                    StatusText.Text = "AI not available or no explanation returned";
                    return;
                }

                _ = FireGamificationEventAsync("ai_query", "AI Explain duplicates");

                // Build a rich analysis dialog
                var body = new System.Text.StringBuilder();
                body.AppendLine(ex.Explanation);
                body.AppendLine();
                body.AppendLine($"Recommended to Keep: {ex.RecommendedKeepPath ?? "(no recommendation)"}");
                body.AppendLine($"Reason: {(string.IsNullOrWhiteSpace(ex.Reason) ? "(not specified)" : ex.Reason)}");
                body.AppendLine($"Risk Level: {(string.IsNullOrWhiteSpace(ex.RiskLevel) ? "unknown" : ex.RiskLevel.ToUpperInvariant())}");
                await ShowDialog("AI Duplicate Analysis", body.ToString());
                StatusText.Text = $"Analysis complete (risk: {ex.RiskLevel})";
            }
            catch (Exception ex2)
            {
                AppLogger.Error("ExplainAI", ex2);
                btn.IsEnabled = true;
                if (innerText != null) innerText.Text = "AI Explain";
                StatusText.Text = $"AI Explain error: {ex2.Message}";
            }
        }

        private async void DeleteDupesBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            TrackClick("delete_dupes");
            if (sender is not Button btn || btn.DataContext is not FileResult fr || fr.DupePaths == null || fr.DupePaths.Count < 2) return;
            try
            {
                // Build choice dialog — let user pick which file to KEEP
                var panel = new StackPanel { Spacing = 10 };
                panel.Children.Add(new TextBlock
                {
                    Text = "Choose the file you want to KEEP.\nAll other copies will be moved to Recycle Bin.",
                    Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 168, 180, 208)),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12
                });

                var radioButtons = new List<RadioButton>();
                foreach (var path in fr.DupePaths)
                {
                    string details;
                    try
                    {
                        var fileInfo = new FileInfo(path);
                        details = fileInfo.Exists
                            ? $"{FormatSize(fileInfo.Length)} \u2022 Modified: {fileInfo.LastWriteTime:yyyy-MM-dd HH:mm}"
                            : "File not accessible";
                    }
                    catch { details = "Cannot read file info"; }

                    var contentStack = new StackPanel { Spacing = 2 };
                    contentStack.Children.Add(new TextBlock
                    {
                        Text = System.IO.Path.GetFileName(path),
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 225, 232, 248))
                    });
                    contentStack.Children.Add(new TextBlock
                    {
                        Text = System.IO.Path.GetDirectoryName(path) ?? path,
                        FontSize = 10,
                        Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 120, 135, 170)),
                        TextWrapping = TextWrapping.Wrap
                    });
                    contentStack.Children.Add(new TextBlock
                    {
                        Text = details,
                        FontSize = 10,
                        Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 90, 105, 140))
                    });

                    var rb = new RadioButton
                    {
                        Tag = path,
                        GroupName = "KeepFile",
                        Content = contentStack,
                        Margin = new Thickness(0, 4, 0, 4)
                    };
                    radioButtons.Add(rb);
                    panel.Children.Add(rb);
                }

                // Pre-select first file
                if (radioButtons.Count > 0)
                    radioButtons[0].IsChecked = true;

                var scrollViewer = new ScrollViewer { Content = panel, MaxHeight = 420 };

                var dialog = new ContentDialog
                {
                    Title = $"Choose File to Keep ({fr.DupePaths.Count} copies)",
                    Content = scrollViewer,
                    PrimaryButtonText = "Delete Others",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = this.Content.XamlRoot
                };

                if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                {
                    var keepPath = radioButtons.FirstOrDefault(rb => rb.IsChecked == true)?.Tag as string;
                    if (string.IsNullOrEmpty(keepPath)) return;

                    var deletePaths = fr.DupePaths.Where(p => !p.Equals(keepPath, StringComparison.OrdinalIgnoreCase)).ToList();

                    var pf = await _service.GetDeletePreflightAsync(deletePaths);
                    var confirmMsg = $"Keep:\n  {keepPath}\n\nDelete {deletePaths.Count} file(s):";
                    foreach (var dp in deletePaths.Take(5))
                        confirmMsg += $"\n  \u2022 {System.IO.Path.GetFileName(dp)}";
                    if (deletePaths.Count > 5)
                        confirmMsg += $"\n  (+{deletePaths.Count - 5} more)";
                    if (pf != null)
                    {
                        confirmMsg += $"\n\nSpace reclaimed: {FormatSize(pf.SpaceReclaimed)}";
                        if (pf.Warnings.Count > 0)
                            confirmMsg += "\n\n\u26A0 Warnings:\n" + string.Join("\n", pf.Warnings);
                    }

                    var confirmDialog = new ContentDialog
                    {
                        Title = "Confirm Deletion",
                        Content = confirmMsg,
                        PrimaryButtonText = "Delete",
                        CloseButtonText = "Cancel",
                        DefaultButton = ContentDialogButton.Close,
                        XamlRoot = this.Content.XamlRoot
                    };

                    if (await confirmDialog.ShowAsync() == ContentDialogResult.Primary)
                    {
                        var r = await _service.DeleteDuplicatesAsync(fr.Sha256, keepPath, deletePaths);
                        if (r != null)
                        {
                            StatusText.Text = $"Deleted {r.Deleted.Count} files" + (r.Failed.Count > 0 ? $", {r.Failed.Count} failed" : "");
                            if (r.Deleted.Count > 0)
                                _ = FireGamificationEventAsync("dupe_cleanup", $"Cleaned {r.Deleted.Count} duplicates", r.Deleted.Count);
                            if (_currentView == "dupes")
                            {
                                await LoadAllDupeGroupsAsync();
                                ApplyDupeFiltersAndPagination();
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { AppLogger.Error("DeleteDupes", ex); }
        }

        private async void RemoveFolderBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            if (sender is not Button btn || btn.Tag is not string path) return;
            try
            {
                var confirm = await ShowConfirmDialog("Remove Folder", $"Stop watching this folder?\n\n{path}\n\nExisting indexed files from this folder will remain in the database until your next scan.");
                if (!confirm) return;

                if (_isConnected)
                {
                    if (await _service.RemoveFolderAsync(path))
                    {
                        Folders.Remove(path);
                        if (_currentView == "settings") PopulateSettingsFolders();
                        StatusText.Text = $"Removed: {path}";
                    }
                    else
                    {
                        StatusText.Text = "Failed to remove folder";
                    }
                }
            }
            catch (Exception ex) { AppLogger.Error("RemoveFolder", ex); }
        }

        private async void CpuCapSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_isClosing) return;
            try { var v = (int)e.NewValue; if (CpuCapValue != null) CpuCapValue.Text = $"{v}%"; if (_isConnected) await _service.UpdateCpuCapAsync(v); }
            catch (Exception ex) { AppLogger.Error("CpuSlider", ex); }
        }

        private async void CourtesyModeCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                if (!_isConnected) return;
                var enabled = CourtesyModeCheck.IsChecked == true;
                await _service.SetCourtesyModeAsync(enabled);
                CourtesyStatusText.Text = enabled ? "Active — will yield to games/calls" : "Disabled — manual CPU control only";
                StatusText.Text = $"Courtesy Mode {(enabled ? "enabled" : "disabled")}";
            }
            catch (Exception ex) { AppLogger.Error("CourtesyMode", ex); }
        }

        private async void HiddenFilesCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                if (!_isConnected) return;
                var include = HiddenFilesCheck.IsChecked == true;
                await _service.SetHiddenFilesPolicyAsync(include);
                StatusText.Text = $"Hidden files: {(include ? "now included" : "excluded")} — rescan for changes to take effect";
            }
            catch (Exception ex) { AppLogger.Error("HiddenFiles", ex); }
        }

        // =============================================
        //  PREVIEW PANEL
        // =============================================

        private async void PreviewBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            if (sender is not Button btn || btn.Tag is not string path || string.IsNullOrEmpty(path)) return;
            try
            {
                var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                var fileName = System.IO.Path.GetFileName(path);

                // Cleanup previous preview
                ClosePreview();

                // Show the preview panel
                PreviewColumn.Width = new GridLength(380);
                PreviewPanel.Visibility = Visibility.Visible;
                PreviewTitle.Text = fileName;
                PreviewFileName.Text = fileName;
                PreviewFilePath.Text = path;

                try
                {
                    var fi = new FileInfo(path);
                    PreviewFileInfo.Text = fi.Exists
                        ? $"{FormatSize(fi.Length)} \u2022 Modified: {fi.LastWriteTime:yyyy-MM-dd HH:mm}"
                        : "File not accessible";
                }
                catch { PreviewFileInfo.Text = ""; }

                if (IsImageExt(ext))
                {
                    var bitmap = new BitmapImage();
                    var file = await StorageFile.GetFileFromPathAsync(path);
                    using var stream = await file.OpenReadAsync();
                    await bitmap.SetSourceAsync(stream);

                    var image = new Image
                    {
                        Source = bitmap,
                        MaxWidth = 350,
                        MaxHeight = 400,
                        Stretch = Stretch.Uniform
                    };
                    PreviewContent.Children.Add(image);
                }
                else if (IsVideoExt(ext) || IsAudioExt(ext))
                {
                    var file = await StorageFile.GetFileFromPathAsync(path);
                    var source = MediaSource.CreateFromStorageFile(file);
                    var mpe = new MediaPlayerElement
                    {
                        AutoPlay = false,
                        AreTransportControlsEnabled = true,
                        MaxWidth = 350,
                        MaxHeight = IsVideoExt(ext) ? 260 : 80,
                        Stretch = Stretch.Uniform
                    };
                    mpe.Source = source;
                    _activeMediaPlayer = mpe;
                    PreviewContent.Children.Add(mpe);

                    if (IsAudioExt(ext))
                    {
                        // Show a music icon for audio files
                        var audioIcon = new FontIcon
                        {
                            Glyph = "\uE8D6",
                            FontSize = 48,
                            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 212, 255)),
                            Margin = new Thickness(0, 20, 0, 10)
                        };
                        PreviewContent.Children.Insert(0, audioIcon);
                    }
                }
                else if (IsTextExt(ext))
                {
                    var content = await System.IO.File.ReadAllTextAsync(path);
                    if (content.Length > 8000) content = content[..8000] + "\n\n\u2026 (truncated at 8KB)";

                    var textBlock = new TextBlock
                    {
                        Text = content,
                        FontFamily = new FontFamily("Cascadia Code, Consolas, Courier New"),
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 200, 210, 230)),
                        IsTextSelectionEnabled = true,
                        LineHeight = 18
                    };
                    PreviewContent.Children.Add(textBlock);
                }
                else
                {
                    // Unsupported file type — show info and open button
                    var infoStack = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 30, 0, 0) };
                    infoStack.Children.Add(new FontIcon
                    {
                        Glyph = GetFileTypeIcon(ext),
                        FontSize = 48,
                        Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 94, 107, 138))
                    });
                    infoStack.Children.Add(new TextBlock
                    {
                        Text = $"Preview not available for {ext} files",
                        Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 94, 107, 138)),
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                    var openBtn = new Button
                    {
                        Tag = path,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Padding = new Thickness(16, 8, 16, 8),
                        CornerRadius = new CornerRadius(8),
                        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(26, 0, 229, 160))
                    };
                    var openBtnContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                    openBtnContent.Children.Add(new FontIcon { Glyph = "\uE8E5", FontSize = 12, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 229, 160)) });
                    openBtnContent.Children.Add(new TextBlock { Text = "Open with Default App", Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 229, 160)), FontSize = 12 });
                    openBtn.Content = openBtnContent;
                    openBtn.Click += (s, _) =>
                    {
                        if (s is Button b && b.Tag is string p)
                            Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
                    };
                    infoStack.Children.Add(openBtn);
                    PreviewContent.Children.Add(infoStack);
                }

                StatusText.Text = $"Preview: {fileName}";
            }
            catch (Exception ex)
            {
                AppLogger.Error("Preview", ex);
                PreviewContent.Children.Clear();
                PreviewContent.Children.Add(new TextBlock
                {
                    Text = $"Cannot preview: {ex.Message}",
                    Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 71, 87)),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12
                });
            }
        }

        private void ClosePreviewBtn_Click(object sender, RoutedEventArgs e) => ClosePreview();

        private void ClosePreview()
        {
            // Dispose media player if active
            if (_activeMediaPlayer != null)
            {
                try
                {
                    _activeMediaPlayer.MediaPlayer?.Pause();
                    _activeMediaPlayer.Source = null;
                    _activeMediaPlayer.MediaPlayer?.Dispose();
                }
                catch { }
                _activeMediaPlayer = null;
            }

            PreviewContent.Children.Clear();
            PreviewPanel.Visibility = Visibility.Collapsed;
            PreviewColumn.Width = new GridLength(0);
        }

        // =============================================
        //  FILTER, SORT & PAGINATION
        // =============================================

        private void DupeTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string tab) return;
            _dupeSubTab = tab;
            _dupePage = 0;
            UpdateDupeTabHighlights();
            ApplyDupeFiltersAndPagination();
        }

        private void UpdateDupeTabHighlights()
        {
            try
            {
                // Highlight active tab with teal, dim others with T2 grey
                var tealBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 212, 255));
                var dimBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 168, 180, 208));

                SetDupeTabColor(DupeTabExact, _dupeSubTab == "exact" ? tealBrush : dimBrush);
                SetDupeTabColor(DupeTabNear, _dupeSubTab == "near" ? tealBrush : dimBrush);
                SetDupeTabColor(DupeTabFolder, _dupeSubTab == "folder" ? tealBrush : dimBrush);
                SetDupeTabColor(DupeTabVideo, _dupeSubTab == "video" ? tealBrush : dimBrush);

                // Update tab text with counts
                SetDupeTabText(DupeTabExact, $"Exact Duplicates ({_allDupeGroups.Count})");
                SetDupeTabText(DupeTabNear, $"Near Matches ({_nearDupeGroups.Count})");
                SetDupeTabText(DupeTabFolder, $"Folder Duplicates ({_folderDupeGroups.Count})");
                SetDupeTabText(DupeTabVideo, $"Video Overlaps ({_videoOverlaps?.Overlaps?.Count ?? 0})");
            }
            catch { /* May fail during init */ }
        }

        private static void SetDupeTabColor(Button btn, SolidColorBrush brush)
        {
            if (btn.Content is StackPanel sp)
            {
                foreach (var child in sp.Children)
                {
                    if (child is FontIcon fi) fi.Foreground = brush;
                    if (child is TextBlock tb) tb.Foreground = brush;
                }
            }
        }

        private static void SetDupeTabText(Button btn, string text)
        {
            if (btn.Content is StackPanel sp)
            {
                foreach (var child in sp.Children)
                {
                    if (child is TextBlock tb) { tb.Text = text; break; }
                }
            }
        }

        /// <summary>
        /// Prune stale entries (files deleted outside the app) and refresh the duplicates view.
        /// </summary>
        private async void DupePruneBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            try
            {
                DupePruneBtnText.Text = "Pruning...";
                DupePruneBtn.IsEnabled = false;

                int pruned = await _service.PruneStaleEntriesAsync();

                if (pruned > 0)
                {
                    DupePruneBtnText.Text = $"Removed {pruned}";
                    // Reload the duplicates view with fresh data
                    await Task.Delay(800); // Brief pause to show the count
                    ViewDupesBtn_Click(sender, e); // Reload all dupe data
                }
                else
                {
                    DupePruneBtnText.Text = "All clean!";
                    await Task.Delay(1500);
                }
            }
            catch (Exception ex)
            {
                DupePruneBtnText.Text = "Error";
                System.Diagnostics.Debug.WriteLine($"Prune error: {ex.Message}");
                await Task.Delay(1500);
            }
            finally
            {
                DupePruneBtnText.Text = "Refresh";
                DupePruneBtn.IsEnabled = true;
            }
        }

        private void FilterChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string filter) return;
            _dupeFilter = filter;
            _dupePage = 0;
            if (_currentView == "dupes")
                ApplyDupeFiltersAndPagination();
        }

        private void SortCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (SortCombo.SelectedItem is ComboBoxItem item && item.Tag is string sort)
            {
                _dupeSort = sort;
                _dupePage = 0;
                if (_currentView == "dupes")
                    ApplyDupeFiltersAndPagination();
            }
        }

        private void PrevPage_Click(object sender, RoutedEventArgs e)
        {
            if (_dupePage > 0) { _dupePage--; ApplyDupeFiltersAndPagination(); }
        }

        private void NextPage_Click(object sender, RoutedEventArgs e)
        {
            _dupePage++;
            ApplyDupeFiltersAndPagination();
        }

        private async void SelectAllDupesBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosing) return;
            if (_allDupeGroups.Count == 0) return;
            var totalDupes = _allDupeGroups.Sum(g => g.Count - 1);
            var dialog = new ContentDialog
            {
                Title = "Bulk Clean Duplicates",
                Content = $"This will keep the FIRST file in each group and delete {totalDupes} duplicate files.\n\nAre you sure?",
                PrimaryButtonText = $"Delete {totalDupes} Duplicates",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = this.Content.XamlRoot
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                int deleted = 0, failed = 0;
                StatusText.Text = "Bulk deleting duplicates...";
                Progress.IsIndeterminate = true;

                foreach (var g in _allDupeGroups)
                {
                    if (g.Paths.Count < 2) continue;
                    var keep = g.Paths[0];
                    var del = g.Paths.Skip(1).ToList();
                    try
                    {
                        var r = await _service.DeleteDuplicatesAsync(g.Sha256, keep, del);
                        if (r != null) { deleted += r.Deleted.Count; failed += r.Failed.Count; }
                    }
                    catch { failed += del.Count; }
                }

                Progress.IsIndeterminate = false;
                StatusText.Text = $"Bulk clean: {deleted} deleted, {failed} failed";
                if (deleted > 0)
                    _ = FireGamificationEventAsync("dupe_cleanup", $"Bulk cleaned {deleted} duplicates", deleted);
                await LoadAllDupeGroupsAsync();
                ApplyDupeFiltersAndPagination();
            }
        }

        // =============================================
        //  FILE TYPE HELPERS
        // =============================================

        private static bool IsImageExt(string ext) => ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".svg" or ".ico" or ".tiff" or ".tif";
        private static bool IsVideoExt(string ext) => ext is ".mp4" or ".avi" or ".mkv" or ".mov" or ".wmv" or ".flv" or ".webm" or ".m4v";
        private static bool IsAudioExt(string ext) => ext is ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".wma" or ".m4a";
        private static bool IsDocExt(string ext) => ext is ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".rtf" or ".csv" or ".odt";
        private static bool IsArchiveExt(string ext) => ext is ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2";
        private static bool IsTextExt(string ext) => ext is ".txt" or ".md" or ".log" or ".cs" or ".py" or ".js" or ".ts" or ".json" or ".xml"
            or ".yaml" or ".yml" or ".html" or ".css" or ".csv" or ".ini" or ".cfg" or ".bat" or ".sh" or ".sql" or ".ps1" or ".java" or ".cpp"
            or ".c" or ".h" or ".rs" or ".go" or ".rb" or ".swift" or ".kt";

        // =============================================
        //  HELPERS
        // =============================================

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1048576) return $"{bytes / 1024.0:F1} KB";
            if (bytes < 1073741824) return $"{bytes / 1048576.0:F1} MB";
            return $"{bytes / 1073741824.0:F2} GB";
        }

        private static string FormatNumber(long n) =>
            n < 1000 ? n.ToString() : n < 1_000_000 ? $"{n / 1000.0:F1}K" : $"{n / 1_000_000.0:F2}M";

        private async Task ShowDialog(string title, string content)
        {
            if (_isClosing) return;
            try { await new ContentDialog { Title = title, Content = content, CloseButtonText = "OK", XamlRoot = this.Content.XamlRoot }.ShowAsync(); }
            catch (Exception ex) { if (!_isClosing) AppLogger.Error("Dialog", ex); }
        }

        private async Task<bool> ShowConfirmDialog(string title, string content, string confirmText = "Remove", string cancelText = "Cancel")
        {
            if (_isClosing) return false;
            try
            {
                var result = await new ContentDialog
                {
                    Title = title,
                    Content = content,
                    PrimaryButtonText = confirmText,
                    CloseButtonText = cancelText,
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = this.Content.XamlRoot
                }.ShowAsync();
                return result == ContentDialogResult.Primary;
            }
            catch (Exception ex) { if (!_isClosing) AppLogger.Error("ConfirmDialog", ex); return false; }
        }

        private bool TrySetMicaBackdrop()
        {
            if (!MicaController.IsSupported()) return false;
            var h = new WindowsSystemDispatcherQueueHelper(); h.EnsureWindowsSystemDispatcherQueueController();
            _backdropConfig = new SystemBackdropConfiguration { IsInputActive = true, Theme = SystemBackdropTheme.Dark };
            _micaController = new MicaController { Kind = MicaKind.BaseAlt };
            _micaController.AddSystemBackdropTarget(this.As<Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop>());
            _micaController.SetSystemBackdropConfiguration(_backdropConfig);
            return true;
        }

        // =============================================
        //  GLOBAL HOTKEY (Ctrl+Shift+Space) → Search Overlay
        // =============================================

        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        private const int GWLP_WNDPROC = -4;
        private const uint WM_HOTKEY = 0x0312;

        private IntPtr _prevWndProc;
        private WndProcDelegate? _wndProcDelegate; // prevent GC collection

        private void RegisterGlobalHotkey()
        {
            try
            {
                var hwnd = WindowNative.GetWindowHandle(this);

                // Subclass the window to receive WM_HOTKEY messages
                _wndProcDelegate = new WndProcDelegate(HotkeyWndProc);
                _prevWndProc = SetWindowLongPtr(hwnd, GWLP_WNDPROC,
                    Marshal.GetFunctionPointerForDelegate(_wndProcDelegate));

                if (!RegisterHotKey(hwnd, HOTKEY_ID, MOD_CONTROL | MOD_SHIFT, VK_SPACE))
                {
                    AppLogger.Info("Global hotkey Ctrl+Shift+Space could not be registered (may be in use by another app)");
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        HotkeyInfoBar.IsOpen = true;
                    });
                }
                else
                {
                    AppLogger.Info("Global hotkey Ctrl+Shift+Space registered successfully");
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("RegisterGlobalHotkey failed", ex);
            }
        }

        private IntPtr HotkeyWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                try
                {
                    DispatcherQueue?.TryEnqueue(() =>
                    {
                        if (_isClosing) return;
                        ToggleSearchOverlay();
                    });
                }
                catch (Exception ex)
                {
                    AppLogger.Error("HotkeyWndProc dispatch failed", ex);
                }
                return IntPtr.Zero;
            }

            // ── System tray icon messages ──
            if (msg == WM_TRAYICON)
            {
                var mouseMsg = (uint)(lParam.ToInt64() & 0xFFFF);
                if (mouseMsg == WM_RBUTTONUP)
                {
                    ShowTrayContextMenu();
                }
                else if (mouseMsg == WM_LBUTTONDBLCLK)
                {
                    // Double-click tray → show main window
                    DispatcherQueue?.TryEnqueue(() => this.Activate());
                }
                return IntPtr.Zero;
            }

            // ── Tray context menu commands ──
            const int WM_COMMAND = 0x0111;
            if (msg == WM_COMMAND)
            {
                var id = (int)(wParam.ToInt64() & 0xFFFF);
                switch (id)
                {
                    case IDM_SHOW_OVERLAY:
                        DispatcherQueue.TryEnqueue(() => ToggleSearchOverlay());
                        break;
                    case IDM_OPEN_DASHBOARD:
                        DispatcherQueue.TryEnqueue(() =>
                        {
                            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("http://localhost:5173") { UseShellExecute = true }); }
                            catch { }
                        });
                        break;
                    case IDM_PAUSE_INDEXING:
                        DispatcherQueue.TryEnqueue(async () =>
                        {
                            try
                            {
                                using var http = new HttpClient();
                                await http.PostAsync("http://127.0.0.1:5178/api/scan/stop", null);
                            }
                            catch { }
                        });
                        break;
                    case IDM_EXIT:
                        DispatcherQueue.TryEnqueue(() => this.Close());
                        break;
                }
                return IntPtr.Zero;
            }

            return CallWindowProc(_prevWndProc, hWnd, msg, wParam, lParam);
        }

        private void ToggleSearchOverlay()
        {
            try
            {
                if (_overlayWindow == null)
                {
                    _overlayWindow = new SearchOverlayWindow();
                }
                _overlayWindow.Toggle();
            }
            catch (Exception ex)
            {
                AppLogger.Error("ToggleSearchOverlay failed", ex);
            }
        }

        private void UnregisterGlobalHotkey()
        {
            try
            {
                var hwnd = WindowNative.GetWindowHandle(this);
                UnregisterHotKey(hwnd, HOTKEY_ID);
            }
            catch { /* Window may already be disposed */ }
        }

        // =============================================
        //  SYSTEM TRAY ICON
        // =============================================

        private void CreateTrayIcon()
        {
            if (_trayCreated) return;
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

            // Extract icon from exe
            var exePath = Environment.ProcessPath ?? "";
            _trayIcon = ExtractIcon(IntPtr.Zero, exePath, 0);

            var nid = new NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = hwnd,
                uID = 1,
                uFlags = (int)(NIF_MESSAGE | NIF_ICON | NIF_TIP),
                uCallbackMessage = WM_TRAYICON,
                hIcon = _trayIcon,
                szTip = "DeepSearch \u2014 Monitoring folders",
                szInfo = "",
                szInfoTitle = ""
            };

            Shell_NotifyIcon(NIM_ADD, ref nid);
            _trayCreated = true;
        }

        private void RemoveTrayIcon()
        {
            if (!_trayCreated) return;
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

            var nid = new NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = hwnd,
                uID = 1,
                szTip = "",
                szInfo = "",
                szInfoTitle = ""
            };

            Shell_NotifyIcon(NIM_DELETE, ref nid);
            _trayCreated = false;

            if (_trayIcon != IntPtr.Zero)
            {
                DestroyIcon(_trayIcon);
                _trayIcon = IntPtr.Zero;
            }
        }

        private void ShowTrayContextMenu()
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var menu = CreatePopupMenu();

            AppendMenu(menu, MF_STRING, (nuint)IDM_SHOW_OVERLAY, "Show Search Overlay");
            AppendMenu(menu, MF_STRING, (nuint)IDM_OPEN_DASHBOARD, "Open Dashboard");
            AppendMenu(menu, MF_SEPARATOR, 0, null);
            AppendMenu(menu, MF_STRING, (nuint)IDM_PAUSE_INDEXING, "Pause Indexing");
            AppendMenu(menu, MF_SEPARATOR, 0, null);
            AppendMenu(menu, MF_STRING, (nuint)IDM_EXIT, "Exit");

            GetCursorPos(out var pt);
            SetForegroundWindow(hwnd);
            TrackPopupMenu(menu, TPM_LEFTALIGN | TPM_BOTTOMALIGN, pt.X, pt.Y, 0, hwnd, IntPtr.Zero);
            DestroyMenu(menu);
        }

        private void Window_Closed(object sender, WindowEventArgs args)
        {
            _isClosing = true; // MUST be first — stops all timer callbacks from touching UI
            try
            {
                RemoveTrayIcon();
                UnregisterGlobalHotkey();
                _pollTimer?.Stop();
                _telemetryFlushTimer?.Stop();
                _searchDebounce?.Stop();
                _service.Dispose();
                _micaController?.Dispose();
            }
            catch { }
        }

        // =============================================
        //  UX TELEMETRY COLLECTION
        //  Tracks: clicks, dwell time, rage clicks,
        //  view switches, searches, scroll patterns.
        //  Feeds AdaptiveIntelligence for self-optimization.
        // =============================================

        private void InitTelemetry()
        {
            // Flush telemetry to backend every 15 seconds
            _telemetryFlushTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _telemetryFlushTimer.Tick += async (_, __) =>
            {
                if (_isClosing) return;
                await FlushTelemetryAsync();
                await FetchAdaptiveInsightsAsync();
            };
            _telemetryFlushTimer.Start();
        }

        /// <summary>Track a click with rage-click detection.</summary>
        private void TrackClick(string target)
        {
            var now = DateTimeOffset.UtcNow;
            var timeSinceLast = (now - _lastClickTime).TotalMilliseconds;

            // Rage click detection: 3+ clicks on same target within 2 seconds
            if (timeSinceLast < 2000 && target == _lastClickTarget)
            {
                _rapidClickCount++;
                if (_rapidClickCount >= 3)
                {
                    RecordTelemetry("rage_click", target, count: _rapidClickCount);
                    _rapidClickCount = 0;
                }
            }
            else
            {
                _rapidClickCount = 1;
            }

            _lastClickTime = now;
            _lastClickTarget = target;
            RecordTelemetry("click", target);
        }

        /// <summary>Track time spent on a view before switching away.</summary>
        private void TrackViewSwitch(string newView)
        {
            var dwellMs = (DateTimeOffset.UtcNow - _viewEnteredAt).TotalMilliseconds;
            if (dwellMs > 500) // Only track meaningful dwell (>500ms)
            {
                RecordTelemetry("dwell", _currentViewForDwell, durationMs: dwellMs);
            }

            RecordTelemetry("view_switch", newView);
            _currentViewForDwell = newView;
            _viewEnteredAt = DateTimeOffset.UtcNow;
        }

        /// <summary>Track a search query.</summary>
        private void TrackSearch(string query, int resultCount)
        {
            RecordTelemetry("search", "search_box", count: resultCount, detail: query);
        }

        /// <summary>Track scan wait time (user waiting for results).</summary>
        private void TrackScanWait(double waitMs)
        {
            RecordTelemetry("scan_wait", "scan_progress", durationMs: waitMs);
        }

        /// <summary>Record a telemetry event to the buffer.</summary>
        private void RecordTelemetry(string kind, string target,
            double? durationMs = null, int? count = null, string? detail = null)
        {
            var evt = new TelemetryEventDto
            {
                Kind = kind,
                Target = target,
                DurationMs = durationMs,
                Count = count,
                Detail = detail,
                Timestamp = DateTimeOffset.UtcNow
            };

            lock (_telemetryLock)
            {
                _telemetryBuffer.Add(evt);
            }
        }

        /// <summary>Flush buffered telemetry events to the backend.</summary>
        private async Task FlushTelemetryAsync()
        {
            List<TelemetryEventDto> batch;
            lock (_telemetryLock)
            {
                if (_telemetryBuffer.Count == 0) return;
                batch = new List<TelemetryEventDto>(_telemetryBuffer);
                _telemetryBuffer.Clear();
            }

            try
            {
                await _service.SendTelemetryAsync(batch);
            }
            catch { /* silently drop if backend unavailable */ }
        }

        /// <summary>Fetch and display adaptive insights from the AI engine.</summary>
        private async Task FetchAdaptiveInsightsAsync()
        {
            if (_isClosing) return;
            try
            {
                var insights = await _service.GetAdaptiveInsightsAsync();
                if (_isClosing || insights.Count == 0) return;
                if (insights.Count > 0)
                {
                    _activeInsights.Clear();
                    _activeInsights.AddRange(insights);

                    // Show the most important insight in the recommendations area
                    var critical = insights.FirstOrDefault(i => i.Severity == "critical");
                    var warning = insights.FirstOrDefault(i => i.Severity == "warning");
                    var top = critical ?? warning ?? insights.First();

                    DispatcherQueue?.TryEnqueue(() =>
                    {
                        if (_isClosing) return;
                        try
                        {
                            Recommendation1.Text = $"\uD83E\uDDE0 AI: {top.Title} — {top.Description}";

                            if (insights.Count > 1)
                                Recommendation2.Text = $"\uD83D\uDCA1 {insights[1].Title} — {insights[1].Description}";

                            if (insights.Count > 2)
                                Recommendation3.Text = $"\uD83D\uDCCA {insights[2].Title} — {insights[2].Description}";
                        }
                        catch { }
                    });
                }
            }
            catch { }
        }
    }

    // =============================================
    //  FILE RESULT MODEL
    // =============================================

    public class FileResult
    {
        public string DisplayName { get; set; }
        public string Details { get; set; }
        public string? FilePath { get; set; }
        public string? FileSize { get; set; }
        public string? Sha256 { get; set; }
        public List<string>? DupePaths { get; set; }
        public string IconGlyph { get; set; }

        public Visibility FilePathVisibility => string.IsNullOrEmpty(FilePath) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility FileSizeVisibility => string.IsNullOrEmpty(FileSize) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility Sha256Visibility => string.IsNullOrEmpty(Sha256) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility DupePathsVisibility => (DupePaths != null && DupePaths.Count > 1) ? Visibility.Visible : Visibility.Collapsed;

        public FileResult(string name, string details, string? filePath = null, string? fileSize = null,
            string? sha256 = null, List<string>? dupePaths = null, string? icon = null)
        {
            DisplayName = name; Details = details; FilePath = filePath; FileSize = fileSize;
            Sha256 = sha256; DupePaths = dupePaths; IconGlyph = icon ?? "\uE8A5";
        }
    }

    internal class WindowsSystemDispatcherQueueHelper
    {
        [System.Runtime.InteropServices.DllImport("CoreMessaging.dll")]
        private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr dispatcherQueueController);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct DispatcherQueueOptions { public int dwSize; public int threadType; public int apartmentType; }
        private IntPtr _controller;
        public void EnsureWindowsSystemDispatcherQueueController()
        {
            if (Windows.System.DispatcherQueue.GetForCurrentThread() != null) return;
            DispatcherQueueOptions o; o.dwSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(DispatcherQueueOptions)); o.threadType = 2; o.apartmentType = 2;
            _ = CreateDispatcherQueueController(o, out _controller);
        }
    }
}
