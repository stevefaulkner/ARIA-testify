using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AriaTestify.Core.Models;
using AriaTestify.LiveMonitor.Services;
using AriaTestify.LiveMonitor.ViewModels;
using Microsoft.Win32;

namespace AriaTestify.LiveMonitor;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();
    private readonly InputHookService _inputHooks = new();
    private readonly UiaMonitorService _uiaMonitor;
    private readonly BrowserPipeServer _pipeServer = new();
    private readonly BrowserCorrelationService _correlation = new();
    private readonly UserPreferences _preferences;
    private GridLength _detailsWidth = new(2, GridUnitType.Star);
    private bool _closing;
    private bool _updatingMonitoringToggle;
    private bool _startInProgress;
    private bool _applyingViewState;
    private bool _preferredDetailsPaneVisible = true;
    private BrowserObservation? _lastCompanionStatus;
    private BrowserObservation? _lastBrowserActivity;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;

        _preferences = UserPreferencesService.Load();
        ApplySavedViewPreferences();

        _uiaMonitor = new UiaMonitorService(_inputHooks);
        _uiaMonitor.AnnouncementCaptured += UiaMonitor_AnnouncementCaptured;
        _uiaMonitor.StatusChanged += UiaMonitor_StatusChanged;
        _pipeServer.ObservationReceived += BrowserPipeServer_ObservationReceived;
        _pipeServer.Start();

        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += async (_, _) => await StartMonitoringAsync();
        Closed += OnClosed;
        SystemParameters.StaticPropertyChanged += SystemParameters_StaticPropertyChanged;
    }


    private void BrowserPipeServer_ObservationReceived(object? sender, BrowserObservation observation)
    {
        if (string.Equals(observation.Type, "companion-status", StringComparison.OrdinalIgnoreCase))
        {
            _lastCompanionStatus = observation;
            DiagnosticLogService.Write(
                "Browser companion",
                $"{observation.Status}: {observation.Message} | {observation.Url} | extension {observation.ExtensionVersion}");

            if (!_closing)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var stage = FriendlyCompanionStage(observation.Status, observation.Message);
                    _viewModel.CompanionStatusText = $"Browser companion: {stage}{PageSuffix(observation.Url)}";
                }));
            }
            return;
        }

        _lastBrowserActivity = observation;
        _correlation.Add(observation);
        if (!_closing)
        {
            Dispatcher.BeginInvoke(new Action(() =>
                _viewModel.CompanionStatusText =
                    $"Browser companion: activity received ({observation.Type}){PageSuffix(observation.Url)}"));
        }
    }

    private static string FriendlyCompanionStage(string status, string message) => status switch
    {
        "content-script-ready" => "content script ready",
        "page-observer-ready" => "page observer ready",
        _ => !string.IsNullOrWhiteSpace(message) ? message : !string.IsNullOrWhiteSpace(status) ? status : "connected"
    };

    private static string PageSuffix(string? url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var page = uri.IsFile ? "local file" : uri.Host;
            if (!string.IsNullOrWhiteSpace(page)) return $" — {page}";
        }
        return "";
    }

    private async void UiaMonitor_AnnouncementCaptured(object? sender, AnnouncementRecord record)
    {
        try
        {
            await _correlation.EnrichAsync(record);
            if (!_closing)
            {
                await Dispatcher.InvokeAsync(() => _viewModel.Add(record));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!_closing)
            {
                await Dispatcher.InvokeAsync(() => _viewModel.Add(record));
            }
        }
    }

    private async void Start_Click(object sender, RoutedEventArgs e) => await StartMonitoringAsync();

    private async void MonitoringToggle_Checked(object sender, RoutedEventArgs e)
    {
        if (!_updatingMonitoringToggle)
        {
            await StartMonitoringAsync();
        }
    }

    private void MonitoringToggle_Unchecked(object sender, RoutedEventArgs e)
    {
        if (!_updatingMonitoringToggle)
        {
            StopMonitoring();
        }
    }

    private async Task StartMonitoringAsync()
    {
        if (_startInProgress)
        {
            return;
        }

        if (_uiaMonitor.IsRunning)
        {
            SetMonitoringToggleState(true);
            _viewModel.StatusText = _uiaMonitor.StatusSummary;
            return;
        }

        _startInProgress = true;
        SetMonitoringToggleState(true);
        _viewModel.StatusText = "Starting isolated UI Automation listeners";

        try
        {
            await _uiaMonitor.StartAsync();
            SetMonitoringToggleState(_uiaMonitor.IsRunning);
            _viewModel.StatusText = _uiaMonitor.StatusSummary;
        }
        catch (Exception ex)
        {
            SetMonitoringToggleState(false);
            _viewModel.StatusText = "Unable to start UI Automation monitoring";
            DiagnosticLogService.Write("Startup failure", ex);
            MessageBox.Show(this,
                $"UI Automation monitoring could not start.\n\n{GetExceptionMessages(ex)}\n\nDiagnostic log:\n{DiagnosticLogService.LogPath}",
                "Unable to start monitoring",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _startInProgress = false;
            SetMonitoringToggleState(_uiaMonitor.IsRunning);
        }
    }

    private void UiaMonitor_StatusChanged(object? sender, EventArgs e)
    {
        if (_closing)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            _viewModel.StatusText = _uiaMonitor.StatusSummary;
            if (!_uiaMonitor.IsStarting)
            {
                SetMonitoringToggleState(_uiaMonitor.IsRunning);
            }
        }));
    }

    private static string GetExceptionMessages(Exception exception)
    {
        var messages = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(current.Message) &&
                !messages.Contains(current.Message, StringComparer.OrdinalIgnoreCase))
            {
                messages.Add(current.Message.Trim());
            }
        }

        return messages.Count == 0 ? exception.GetType().Name : string.Join("\n", messages);
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopMonitoring();

    private void StopMonitoring()
    {
        _uiaMonitor.Stop();
        SetMonitoringToggleState(false);
        _viewModel.StatusText = "Stopped";
    }

    private void SetMonitoringToggleState(bool isChecked)
    {
        if (MonitoringToggle.IsChecked == isChecked)
        {
            return;
        }

        _updatingMonitoringToggle = true;
        try
        {
            MonitoringToggle.IsChecked = isChecked;
        }
        finally
        {
            _updatingMonitoringToggle = false;
        }
    }

    private void ApplySavedViewPreferences()
    {
        _applyingViewState = true;
        try
        {
            CompactModeMenuItem.IsChecked = _preferences.CompactMode;
            AlwaysOnTopMenuItem.IsChecked = _preferences.AlwaysOnTop;
            _preferredDetailsPaneVisible = _preferences.ShowDetailsPane;
            DetailsPaneMenuItem.IsChecked = _preferences.CompactMode
                ? false
                : _preferredDetailsPaneVisible;

            Topmost = _preferences.AlwaysOnTop;
            ApplyCompactVisuals(_preferences.CompactMode, resizeWindow: false);
            ApplyDetailsPaneVisibility(DetailsPaneMenuItem.IsChecked);
        }
        finally
        {
            _applyingViewState = false;
        }
    }

    private void CompactMode_Click(object sender, RoutedEventArgs e)
    {
        if (_applyingViewState)
        {
            return;
        }

        _applyingViewState = true;
        try
        {
            if (CompactModeMenuItem.IsChecked)
            {
                _preferredDetailsPaneVisible = DetailsPaneMenuItem.IsChecked;
                DetailsPaneMenuItem.IsChecked = false;
            }
            else
            {
                DetailsPaneMenuItem.IsChecked = _preferredDetailsPaneVisible;
            }

            ApplyCompactVisuals(CompactModeMenuItem.IsChecked, resizeWindow: true);
            ApplyDetailsPaneVisibility(DetailsPaneMenuItem.IsChecked);
            SaveViewPreferences();
        }
        finally
        {
            _applyingViewState = false;
        }
    }

    private void DetailsPane_Click(object sender, RoutedEventArgs e)
    {
        if (_applyingViewState)
        {
            return;
        }

        _preferredDetailsPaneVisible = DetailsPaneMenuItem.IsChecked;
        ApplyDetailsPaneVisibility(DetailsPaneMenuItem.IsChecked);
        SaveViewPreferences();
    }

    private void AlwaysOnTop_Click(object sender, RoutedEventArgs e)
    {
        if (_applyingViewState)
        {
            return;
        }

        Topmost = AlwaysOnTopMenuItem.IsChecked;
        SaveViewPreferences();
    }

    private void ApplyCompactVisuals(bool compact, bool resizeWindow)
    {
        MainContentGrid.Margin = compact ? new Thickness(6) : new Thickness(10);
        ToolbarSpacerRow.Height = new GridLength(compact ? 4 : 8);

        MonitoringToggle.MinHeight = compact ? 26 : 30;
        MonitoringToggle.Margin = compact ? new Thickness(0, 0, 6, 4) : new Thickness(0, 0, 10, 0);

        ClearButton.MinHeight = compact ? 26 : 30;
        ClearButton.Padding = compact ? new Thickness(8, 3, 8, 3) : new Thickness(10, 5, 10, 5);
        ClearButton.Margin = compact ? new Thickness(0, 0, 4, 4) : new Thickness(0, 0, 6, 0);

        MethodFilterGroup.Margin = compact ? new Thickness(4, 0, 0, 4) : new Thickness(8, 0, 0, 0);
        SearchFilterGroup.Margin = compact ? new Thickness(4, 0, 0, 4) : new Thickness(8, 0, 0, 0);
        MethodFilterCombo.Width = compact ? 140 : 180;
        SearchTextBox.Width = compact ? 230 : 340;
        MethodFilterCombo.MinHeight = compact ? 26 : 28;
        SearchTextBox.MinHeight = compact ? 26 : 0;

        AnnouncementsDataGrid.RowHeight = compact ? 24 : double.NaN;
        AnnouncementsDataGrid.ColumnHeaderHeight = compact ? 26 : double.NaN;
        DetailsStackPanel.Margin = compact ? new Thickness(5, 0, 0, 0) : new Thickness(8, 0, 0, 0);

        CompanionStatusItem.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompanionStatusSeparator.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;

        MinWidth = compact ? 560 : 820;
        MinHeight = compact ? 360 : 520;

        if (DetailsPane.Visibility == Visibility.Visible)
        {
            AnnouncementListColumn.MinWidth = compact ? 320 : 500;
            DetailsColumn.MinWidth = compact ? 220 : 270;
        }
        else
        {
            AnnouncementListColumn.MinWidth = 0;
        }

        if (compact && resizeWindow && WindowState == WindowState.Normal)
        {
            Width = Math.Max(MinWidth, Math.Min(Width, 880));
            Height = Math.Max(MinHeight, Math.Min(Height, 500));
        }
    }

    private void ApplyDetailsPaneVisibility(bool visible)
    {
        if (!visible)
        {
            if (DetailsColumn.Width.Value > 0)
            {
                _detailsWidth = DetailsColumn.Width;
            }

            if (Keyboard.FocusedElement is DependencyObject focusedElement &&
                DetailsPane.IsAncestorOf(focusedElement))
            {
                AnnouncementsDataGrid.Focus();
            }

            DetailsPane.Visibility = Visibility.Collapsed;
            DetailsSplitter.Visibility = Visibility.Collapsed;
            DetailsSplitterColumn.Width = new GridLength(0);
            DetailsColumn.Width = new GridLength(0);
            DetailsColumn.MinWidth = 0;
            AnnouncementListColumn.Width = new GridLength(1, GridUnitType.Star);
            AnnouncementListColumn.MinWidth = 0;
            return;
        }

        DetailsPane.Visibility = Visibility.Visible;
        DetailsSplitter.Visibility = Visibility.Visible;
        DetailsSplitterColumn.Width = new GridLength(8);
        DetailsColumn.Width = _detailsWidth.Value > 0
            ? _detailsWidth
            : new GridLength(2, GridUnitType.Star);
        DetailsColumn.MinWidth = CompactModeMenuItem.IsChecked ? 220 : 270;
        AnnouncementListColumn.Width = new GridLength(3, GridUnitType.Star);
        AnnouncementListColumn.MinWidth = CompactModeMenuItem.IsChecked ? 320 : 500;
    }

    private void SaveViewPreferences()
    {
        _preferences.CompactMode = CompactModeMenuItem.IsChecked;
        _preferences.AlwaysOnTop = AlwaysOnTopMenuItem.IsChecked;
        _preferences.ShowDetailsPane = _preferredDetailsPaneVisible;
        UserPreferencesService.Save(_preferences);
    }

    private void SystemParameters_StaticPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_closing)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            InvalidateMeasure();
            InvalidateVisual();
        }));
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => _viewModel.Clear();

    private async void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "CSV file (*.csv)|*.csv",
            FileName = $"aria-testify-{DateTime.Now:yyyyMMdd-HHmmss}.csv"
        };
        if (dialog.ShowDialog(this) == true)
        {
            await ExportService.WriteCsvAsync(dialog.FileName, _viewModel.Announcements.ToArray());
        }
    }

    private async void ExportJson_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "JSON file (*.json)|*.json",
            FileName = $"aria-testify-{DateTime.Now:yyyyMMdd-HHmmss}.json"
        };
        if (dialog.ShowDialog(this) == true)
        {
            await ExportService.WriteJsonAsync(dialog.FileName, _viewModel.Announcements.ToArray());
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void About_Click(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        "ARIA Testify Live Monitor\n\nCaptures Windows UI Automation live-region and notification events. The optional Chrome/Edge companion adds exact DOM method, source element, page event and trigger element information when it can correlate them.",
        "About", MessageBoxButton.OK, MessageBoxImage.Information);

    private void BrowserDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        var status = _lastCompanionStatus is null
            ? "No browser-companion startup handshake has reached the desktop app."
            : $"Last handshake: {FriendlyCompanionStage(_lastCompanionStatus.Status, _lastCompanionStatus.Message)}\n" +
              $"Page: {_lastCompanionStatus.Url}\n" +
              $"Extension: {_lastCompanionStatus.ExtensionVersion}\n" +
              $"Received: {_lastCompanionStatus.Timestamp.LocalDateTime:G}";

        var activity = _lastBrowserActivity is null
            ? "No live-region or ariaNotify browser observation has reached the desktop app."
            : $"Last observation: {_lastBrowserActivity.Type}\n" +
              $"Message: {_lastBrowserActivity.Message}\n" +
              $"Page: {_lastBrowserActivity.Url}\n" +
              $"Received: {_lastBrowserActivity.Timestamp.LocalDateTime:G}";

        MessageBox.Show(this,
            $"Desktop browser pipe: {(_pipeServer.IsRunning ? "listening" : "not running")}\n\n" +
            $"{status}\n\n{activity}\n\n" +
            "Checks:\n" +
            "1. Serve TestPages with Start-TestServer.ps1 and open http://localhost:8765/live-regions.html.\n" +
            "2. Reload the test tab after loading or reloading the extension.\n" +
            "3. For file: pages, enable Allow access to file URLs on the extension details page.\n" +
            "4. Click the extension toolbar button. Its popup reports native-host and desktop-delivery errors.\n\n" +
            $"Desktop diagnostic log:\n{DiagnosticLogService.LogPath}\n\n" +
            $"Native bridge log:\n{DiagnosticLogService.BrowserBridgeLogPath}",
            "Browser companion diagnostics",
            MessageBoxButton.OK,
            _lastCompanionStatus is null ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    private void Diagnostics_Click(object sender, RoutedEventArgs e)
    {
        var warnings = _uiaMonitor.StartupWarnings.Count == 0
            ? "No startup warnings were recorded."
            : string.Join("\n\n", _uiaMonitor.StartupWarnings);

        MessageBox.Show(this,
            $"{_uiaMonitor.StatusSummary}\n\n" +
            $"Live-region listener: {_uiaMonitor.LiveRegionListenerStatus}\n" +
            $"Notification listener: {_uiaMonitor.NotificationListenerStatus}\n" +
            $"Windows input correlation: {(_uiaMonitor.InputCorrelationAvailable ? "available" : "unavailable")}\n\n" +
            $"{warnings}\n\nDiagnostic log:\n{DiagnosticLogService.LogPath}\n\nSettings:\n{UserPreferencesService.SettingsPath}",
            "Monitoring diagnostics",
            MessageBoxButton.OK,
            _uiaMonitor.IsRunning ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None)
        {
            _ = StartMonitoringAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.F5 && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            Stop_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.L && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Clear_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.C && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ExportCsv_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.J && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ExportJson_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.M && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            CompactModeMenuItem.IsChecked = !CompactModeMenuItem.IsChecked;
            CompactMode_Click(CompactModeMenuItem, e);
            e.Handled = true;
        }
        else if (e.Key == Key.T && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            AlwaysOnTopMenuItem.IsChecked = !AlwaysOnTopMenuItem.IsChecked;
            AlwaysOnTop_Click(AlwaysOnTopMenuItem, e);
            e.Handled = true;
        }
        else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
        {
            DetailsPaneMenuItem.IsChecked = !DetailsPaneMenuItem.IsChecked;
            DetailsPane_Click(DetailsPaneMenuItem, e);
            e.Handled = true;
        }
    }

    private async void OnClosed(object? sender, EventArgs e)
    {
        _closing = true;
        SaveViewPreferences();
        SystemParameters.StaticPropertyChanged -= SystemParameters_StaticPropertyChanged;
        _pipeServer.ObservationReceived -= BrowserPipeServer_ObservationReceived;
        _uiaMonitor.Dispose();
        _inputHooks.Dispose();
        await _pipeServer.DisposeAsync();
    }
}
