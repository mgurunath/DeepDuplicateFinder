using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Windowing;
using Microsoft.UI.Dispatching;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinRT.Interop;

namespace DeepDuplicateFinder
{
    public sealed partial class SearchOverlayWindow : Window
    {
        private readonly ServiceClient _svc = new();
        private readonly ObservableCollection<OverlaySearchResult> _results = new();
        private CancellationTokenSource? _debounce;
        private AppWindow? _appWindow;
        private DispatcherTimer? _statusTimer;
        private string _schedulerLabel = "\u25cf Idle";

        public SearchOverlayWindow()
        {
            InitializeComponent();

            ResultsList.ItemsSource = _results;

            // Configure overlay appearance
            ConfigureOverlay();

            // Keyboard handling: Escape, Arrow keys, Enter, Ctrl+Enter
            Content.KeyDown += (s, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Escape)
                {
                    Hide();
                }
                else if (e.Key == Windows.System.VirtualKey.Down)
                {
                    if (ResultsList.Items.Count > 0)
                    {
                        var idx = ResultsList.SelectedIndex;
                        ResultsList.SelectedIndex = Math.Min(idx + 1, ResultsList.Items.Count - 1);
                        e.Handled = true;
                    }
                }
                else if (e.Key == Windows.System.VirtualKey.Up)
                {
                    if (ResultsList.Items.Count > 0)
                    {
                        var idx = ResultsList.SelectedIndex;
                        ResultsList.SelectedIndex = Math.Max(idx - 1, 0);
                        e.Handled = true;
                    }
                }
                else if (e.Key == Windows.System.VirtualKey.Enter)
                {
                    var selected = ResultsList.SelectedItem as OverlaySearchResult;
                    if (selected != null && !string.IsNullOrEmpty(selected.FullPath))
                    {
                        var isCtrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

                        try
                        {
                            if (isCtrl)
                            {
                                // Reveal in Explorer
                                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{selected.FullPath}\"");
                            }
                            else
                            {
                                // Open file
                                var psi = new System.Diagnostics.ProcessStartInfo(selected.FullPath) { UseShellExecute = true };
                                System.Diagnostics.Process.Start(psi);
                            }
                            Hide();
                        }
                        catch { }
                    }
                    e.Handled = true;
                }
            };

            // Focus on activation; hide on deactivation (click outside)
            this.Activated += (s, e) =>
            {
                if (e.WindowActivationState == WindowActivationState.Deactivated)
                {
                    Hide();
                }
                else
                {
                    SearchBox.Focus(FocusState.Programmatic);
                }
            };

            // Scheduler status polling timer
            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _statusTimer.Tick += async (s, e) => await UpdateSchedulerStatus();
        }

        private void ConfigureOverlay()
        {
            try
            {
                var hwnd = WindowNative.GetWindowHandle(this);
                var wid = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
                _appWindow = AppWindow.GetFromWindowId(wid);

                if (_appWindow?.Presenter is OverlappedPresenter presenter)
                {
                    presenter.IsAlwaysOnTop = true;
                    presenter.IsResizable = false;
                    presenter.IsMinimizable = false;
                    presenter.IsMaximizable = false;
                    presenter.SetBorderAndTitleBar(false, false);
                }

                // Size: 700 x 500, centered horizontally, 20% from top
                _appWindow?.Resize(new Windows.Graphics.SizeInt32(700, 500));

                var displayArea = DisplayArea.GetFromWindowId(wid, DisplayAreaFallback.Primary);
                if (displayArea != null)
                {
                    var workArea = displayArea.WorkArea;
                    int x = (workArea.Width - 700) / 2 + workArea.X;
                    int y = (int)(workArea.Height * 0.2) + workArea.Y;
                    _appWindow?.Move(new Windows.Graphics.PointInt32(x, y));
                }

                Title = "DeepSearch";

                // Apply Mica backdrop for modern translucent look
                this.SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
            }
            catch (Exception ex)
            {
                AppLogger.Info($"Overlay config warning: {ex.Message}");
            }
        }

        public async void Show()
        {
            Activate();
            SearchBox.Text = "";
            _results.Clear();
            SearchBox.IsEnabled = true;
            SearchBox.Focus(FocusState.Programmatic);

            // Proactive service health check
            await CheckServiceHealth();

            // Start scheduler status polling
            _statusTimer?.Start();
            _ = UpdateSchedulerStatus();
        }

        public void Hide()
        {
            _statusTimer?.Stop();
            try
            {
                _appWindow?.Hide();
            }
            catch { /* already hidden */ }
        }

        public void Toggle()
        {
            if (_appWindow?.IsVisible == true)
                Hide();
            else
                Show();
        }

        private async void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;

            // Cancel previous debounce
            _debounce?.Cancel();
            _debounce = new CancellationTokenSource();
            var token = _debounce.Token;

            try
            {
                await Task.Delay(300, token);
                if (token.IsCancellationRequested) return;

                var query = sender.Text?.Trim();
                if (string.IsNullOrEmpty(query) || query.Length < 2)
                {
                    _results.Clear();
                    StatusText.Text = "Type to search...";
                    return;
                }

                StatusText.Text = "Searching...";
                var results = await _svc.SearchAsync(query);

                _results.Clear();
                foreach (var r in results.Take(8))
                {
                    _results.Add(new OverlaySearchResult
                    {
                        Name = r.Name,
                        Path = r.Path,
                        SizeDisplay = FormatBytes(r.SizeBytes ?? 0),
                        ExtBadge = r.Ext != null ? $".{r.Ext.TrimStart('.')}" : "",
                        FullPath = r.Path,
                    });
                }

                StatusText.Text = $"{results.Count} results \u2022 Escape to dismiss";
            }
            catch (TaskCanceledException) { /* debounce cancelled */ }
            catch (Exception ex)
            {
                StatusText.Text = $"Search error: {ex.Message}";
            }
        }

        private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            // Already handled by TextChanged with debounce
        }

        private void ResultsList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is OverlaySearchResult result)
            {
                // Open file in Explorer
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"/select,\"{result.FullPath}\"",
                        UseShellExecute = false,
                    };
                    System.Diagnostics.Process.Start(psi);
                    Hide();
                }
                catch { /* couldn't open explorer */ }
            }
        }

        private void OpenDashboard_Click(object sender, RoutedEventArgs e)
        {
            // Open web dashboard in browser
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "http://127.0.0.1:5178",
                    UseShellExecute = true,
                });
                Hide();
            }
            catch { /* couldn't open browser */ }
        }

        private async Task UpdateSchedulerStatus()
        {
            try
            {
                var progress = await _svc.GetProgressAsync();
                if (progress != null)
                {
                    var state = progress.SchedulerState ?? "Idle";
                    var prefix = state switch
                    {
                        "Running" => "\u26a1 Indexing",
                        "LowImpact" => "\ud83d\udd05 Low-impact indexing",
                        "CourtesyPaused" => "\u23f8 Paused (fullscreen)",
                        "BatteryProtected" => "\ud83d\udd0b Paused (battery)",
                        "Monitoring" => "\u2713 Monitoring",
                        "Paused" => "\u23f8 Paused",
                        "Deferred" => "\u23f0 Deferred",
                        "Error" => "\u26a0 Error",
                        _ => "\u25cf Idle"
                    };
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        _schedulerLabel = prefix;
                        UpdateStatusText();
                    });
                }
            }
            catch { }
        }

        private void UpdateStatusText()
        {
            var count = ResultsList.Items.Count;
            StatusText.Text = count > 0
                ? $"{count} results \u2014 {_schedulerLabel} \u2014 Escape to dismiss"
                : $"{_schedulerLabel} \u2014 Escape to dismiss";
        }

        private async Task CheckServiceHealth()
        {
            try
            {
                var healthy = await _svc.IsHealthyAsync();
                if (!healthy)
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        StatusText.Text = "\u26a0 DeepSearch service is not responding";
                        SearchBox.IsEnabled = false;
                    });
                }
                else
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        SearchBox.IsEnabled = true;
                    });
                }
            }
            catch
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    StatusText.Text = "\u26a0 DeepSearch service is not running";
                    SearchBox.IsEnabled = false;
                });
            }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes == 0) return "0 B";
            string[] sizes = { "B", "KB", "MB", "GB", "TB" };
            int i = (int)Math.Floor(Math.Log(bytes, 1024));
            return $"{bytes / Math.Pow(1024, i):F1} {sizes[i]}";
        }
    }

    public class OverlaySearchResult
    {
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";
        public string SizeDisplay { get; set; } = "";
        public string ExtBadge { get; set; } = "";
        public string FullPath { get; set; } = "";
    }
}
