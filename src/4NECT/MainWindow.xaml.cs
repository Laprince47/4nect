using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using FourNect.Automation;
using FourNect.Controls;
using FourNect.Core.Localization;
using FourNect.Core.Models;
using FourNect.Core.Protocols;
using FourNect.Services;
using FourNect.Views;

namespace FourNect;

public partial class MainWindow : Window
{
    private readonly ConfigStore _configStore = new();
    private readonly WasapiAudioService _audioService = new();
    private readonly BleStripTransport _bleTransport = new();
    private readonly StripNetworkManager _manager;

    private readonly Dictionary<string, LedStripPreviewControl> _stripPreviews = new();
    private readonly Dictionary<string, TextBlock> _stripStatusLabels = new();
    private readonly Dictionary<string, System.Windows.Shapes.Ellipse> _stripStatusDots = new();
    private readonly Dictionary<string, Button> _stripConnectButtons = new();
    private readonly Dictionary<IcEffectType, Border> _icPreviewBars = new();
    private readonly Dictionary<StrobeMode, Border> _strobePreviewBars = new();
    private readonly Dictionary<MusicSyncMode, Border> _musicPreviewBars = new();
    private readonly Dictionary<IcEffectType, ToggleButton> _icEffectButtons = new();
    private readonly Dictionary<StrobeMode, ToggleButton> _strobeModeButtons = new();
    private readonly Dictionary<MusicSyncMode, ToggleButton> _musicModeButtons = new();
    private readonly Dictionary<MusicFeelPreset, ToggleButton> _feelPresetButtons = new();
    private readonly Dictionary<ScreenSyncMode, ToggleButton> _screenModeButtons = new();

    private readonly SystemTrayService _trayService = new();
    private readonly WindowsThemeService _windowsThemeService = new();
    private readonly WindowsStartupService _startupService = new();
    private readonly GlobalHotkeyService _hotkeyService = new();
    private readonly WindowsAutomationService _automationService;
    private readonly LocalHttpApiServer _httpApiServer;
    private readonly NotificationFlashService _notificationService;
    private bool _shutdownCleanedUp;
    private bool _suppressUiEvents = true;
    private bool _isSettingsOpen;
    private volatile bool _isWindowRenderingActive = true;
    private bool _wasAudioDrivenMode;
    private bool _hasInitializedMonitorContext;
    private long _lastAudioPopupClosedTickMs;
    private IReadOnlyList<AudioSourceItem> _lastAudioSources = Array.Empty<AudioSourceItem>();
    private ControlMode _lastLightModeBeforeDdp = ControlMode.StaticColor;
    private bool _btAvailable = true;
    private bool _btEnabled;
    private bool _btBusy;
    private string _btStatusMessage = "Проверяем Bluetooth...";
    private RgbColor _hexLabColor = new(255, 0, 128);
    private string _newNotifColorHex = "#5865F2";
    private string _selectedSymphonyCategory = "Все";
    private string _selectedSymphonyDiyPreset = "Киберпанк";
    private bool _isLightTheme;
    private bool _isThemeAnimating;
    private bool _isExplicitExit;
    private bool _isSidebarCollapsed;
    private double _desiredSidebarWidth = 365.0;
    private double _currentUiScale = 1.0;
    private bool _isApplyingResponsiveLayout;
    private bool _headerCompactState;
    private bool _innerCompactState;
    private long _lastUiFrameTickMs;
    private int _uiFramePending;
    private RgbColor? _lastMasterSwatchColor;
    private long _lastCompactPreviewHash;
    private bool _hasCompactPreviewHash;
    private string _lastBeatUiSignature = string.Empty;
    private int _lastDisplayedBpm = -1;
    private string _lastDdpStatsText = string.Empty;
    private string _lastEqBrushKey = string.Empty;
    private bool _eqBarsWereIdle;
    private long _lastBeatLogoPulseTickMs;
    private long _lastScanListRefreshTickMs;

    private static readonly Uri DarkThemeUri = new("pack://application:,,,/Themes/Material3DarkTheme.xaml", UriKind.Absolute);
    private static readonly Uri LightThemeUri = new("pack://application:,,,/Themes/Material3LightTheme.xaml", UriKind.Absolute);
    private static readonly Uri DarkIconUri = new("pack://application:,,,/Assets/app_dark.ico", UriKind.Absolute);
    private static readonly Uri LightIconUri = new("pack://application:,,,/Assets/app_light.ico", UriKind.Absolute);

    private static string L(string ru, string en) => AppLocalizer.Pick(ru, en);

    public MainWindow(CliCommandOptions? startupCli = null)
    {
        InitializeComponent();

        _manager = new StripNetworkManager(_configStore, _audioService, _bleTransport);
        AppLocalizer.SetLanguage(_manager.Config.Language);
        _automationService = new WindowsAutomationService(_manager);
        _httpApiServer = new LocalHttpApiServer(_manager);
        _notificationService = new NotificationFlashService(_manager);

        if (startupCli != null)
            ApplyStartupCliOptions(startupCli);

        _manager.FrameUpdated += OnFrameUpdated;
        _manager.ConfigChanged += () => Dispatcher.BeginInvoke(RefreshNetworkUi);
        _manager.ExternalStateChanged += () => Dispatcher.BeginInvoke(() =>
        {
            SyncControlsFromConfig();
            UpdateAudioStatusBadges();
            UpdateScreenStatusBadges();
            UpdateDdpStatusUi();
        });
        _manager.StripStateChanged += OnStripStateChanged;
        _bleTransport.DeviceDiscovered += OnBleDeviceDiscovered;
        _audioService.StatusChanged += _ => Dispatcher.BeginInvoke(UpdateAudioStatusBadges);
        _manager.ScreenService.StatusChanged += _ => Dispatcher.BeginInvoke(UpdateScreenStatusBadges);
        _manager.DdpService.StatusChanged += _ => Dispatcher.BeginInvoke(UpdateDdpStatusUi);
        _automationService.StatusChanged += msg => Dispatcher.BeginInvoke(() =>
        {
            if (AutomationStatusText != null) AutomationStatusText.Text = msg;
        });
        _notificationService.StatusChanged += msg => Dispatcher.BeginInvoke(() =>
        {
            if (NotifFlashStatusText != null) NotifFlashStatusText.Text = msg;
        });
        _httpApiServer.StatusChanged += msg => Dispatcher.BeginInvoke(() => UpdateLocalApiStatusUi(msg));

        MainColorPicker.ColorChanged += OnColorPickerChanged;

        BuildIcEffectButtons();
        BuildStrobeModeButtons();
        BuildMusicFeelPresets();
        BuildMusicModeButtons();
        BuildScreenModeButtons();
        BuildHardwareModeButtons();
        InitializeAutomationControls();
        InitializeToolsAndNotificationControls();
        _ = RefreshAudioSourcesAsync(forceRefresh: false);
        _ = RefreshMonitorsAsync(forceRefresh: false);
        SyncControlsFromConfig();
        RestoreWindowAndSidebarLayout();
        ApplyTheme(_manager.Config.Theme, animate: false, saveConfig: false);
        ApplyLanguage(_manager.Config.Language, saveConfig: false);
        RebuildInteractiveColorRows();
        RefreshNetworkUi();
        UpdateAudioStatusBadges();
        UpdateScreenStatusBadges();
        UpdateDdpStatusUi();
        UpdateResponsiveLayout();

        _hotkeyService.TogglePowerRequested += () => _ = Dispatcher.BeginInvoke(async () =>
        {
            bool nextPower = !_manager.Config.MasterPower;
            await _manager.SetMasterPowerAsync(nextPower);
        });
        _hotkeyService.CycleModeRequested += () => _ = Dispatcher.BeginInvoke(() =>
        {
            if (_isSettingsOpen)
                SetSettingsOpen(false);
            _manager.CyclePrimaryControlMode();
        });
        _hotkeyService.BrightnessUpRequested += () => _ = Dispatcher.BeginInvoke(() =>
        {
            _manager.AdjustMasterBrightness(+0.10);
        });
        _hotkeyService.BrightnessDownRequested += () => _ = Dispatcher.BeginInvoke(() =>
        {
            _manager.AdjustMasterBrightness(-0.10);
        });
        _hotkeyService.Initialize(_manager.Config.Automation.Hotkeys);
        if (HotkeysStatusText != null)
            HotkeysStatusText.Text = _hotkeyService.StatusSummary;

        _automationService.Start();
        _httpApiServer.ApplySettings(_manager.Config.Automation.LocalApi);
        _ = _notificationService.ApplySettingsAsync(_manager.Config.Automation.Notifications);

        _trayService.OpenRequested += () => Dispatcher.BeginInvoke(RestoreFromTray);
        _trayService.TogglePowerRequested += () => Dispatcher.BeginInvoke(async () =>
        {
            bool nextPower = !_manager.Config.MasterPower;
            await _manager.SetMasterPowerAsync(nextPower);
            _suppressUiEvents = true;
            MasterPowerToggle.IsChecked = nextPower;
            _suppressUiEvents = false;
            _trayService.UpdatePowerState(nextPower);
        });
        _trayService.ExitRequested += () => Dispatcher.BeginInvoke(() =>
        {
            _isExplicitExit = true;
            if (IsLoaded)
            {
                Close();
            }
            else
            {
                PerformExplicitShutdownCleanup();
                Application.Current.Shutdown();
            }
        });
        _trayService.Initialize(_isLightTheme, _manager.Config.MasterPower);
        _windowsThemeService.SystemAppearanceChanged += OnWindowsSystemAppearanceChanged;

        InitializeAboutVersion();
        SyncStartupControlsFromRegistry();
        UpdateWindowsAccentPreviewDot();
        AudioSourcePopup.CustomPopupPlacementCallback = PlaceAudioSourcePopup;
        UpdateWindowChromeState();
        UpdateWindowRenderingActive();
        HeaderBorder.SizeChanged += (_, _) => UpdateWindowChromeCaptionHeight();
        _hasInitializedMonitorContext = true;

        _ = CheckBluetoothBannerAsync();
        _manager.Start();
    }

    private void InitializeAboutVersion()
    {
        if (AboutVersionText == null) return;
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        if (ver != null)
            AboutVersionText.Text = $"v{ver.Major}.{ver.Minor}.{ver.Build}";
    }

    // --- Custom WindowChrome & Caption Controls ---

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        UpdateWindowChromeState();
        UpdateWindowRenderingActive();
        UpdateResponsiveLayout();
    }

    private void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateWindowRenderingActive();
    }

    private void UpdateWindowRenderingActive()
    {
        _isWindowRenderingActive = IsVisible && WindowState != WindowState.Minimized;
        if (_isWindowRenderingActive)
        {
            ResetLiveMonitorRenderCache();
        }
        else
        {
            StopAudioPillWakeAnimation();
            if (AudioSourcePopup != null && AudioSourcePopup.IsOpen)
                AudioSourcePopup.IsOpen = false;
        }
    }

    private void ResetLiveMonitorRenderCache()
    {
        _lastMasterSwatchColor = null;
        _hasCompactPreviewHash = false;
        _lastBeatUiSignature = string.Empty;
        _lastDisplayedBpm = -1;
        _lastDdpStatsText = string.Empty;
        _lastEqBrushKey = string.Empty;
        _eqBarsWereIdle = false;
    }

    private void UpdateWindowChromeState()
    {
        bool isMaximized = WindowState == WindowState.Maximized;
        if (WindowChromeContainer != null)
        {
            if (isMaximized)
            {
                double padX = Math.Max(6, SystemParameters.WindowResizeBorderThickness.Left + SystemParameters.FixedFrameVerticalBorderWidth);
                double padY = Math.Max(6, SystemParameters.WindowResizeBorderThickness.Top + SystemParameters.FixedFrameHorizontalBorderHeight);
                WindowChromeContainer.Margin = new Thickness(padX, padY, padX, padY);
            }
            else
            {
                WindowChromeContainer.Margin = new Thickness(0);
            }
        }

        if (MaximizeIconPath != null)
            MaximizeIconPath.Visibility = isMaximized ? Visibility.Collapsed : Visibility.Visible;
        if (RestoreIconPath != null)
            RestoreIconPath.Visibility = isMaximized ? Visibility.Visible : Visibility.Collapsed;
        if (MaximizeRestoreWindowBtn != null)
            MaximizeRestoreWindowBtn.ToolTip = isMaximized ? "Восстановить" : "Развернуть";

        UpdateWindowChromeCaptionHeight();
    }

    private void UpdateWindowChromeCaptionHeight()
    {
        if (MainWindowChrome == null || HeaderBorder == null) return;
        double h = HeaderBorder.ActualHeight > 0 ? HeaderBorder.ActualHeight : (_headerCompactState ? 90.0 : 50.0);
        MainWindowChrome.CaptionHeight = Math.Max(36.0, Math.Round(h * _currentUiScale));
    }

    private void MinimizeWindowBtn_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeRestoreWindowBtn_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void CloseWindowBtn_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isSettingsOpen)
        {
            SetSettingsOpen(false);
            e.Handled = true;
        }
    }

    // --- App Settings View (Telegram Desktop Two-Column Style) ---

    private void SetSettingsOpen(bool open, RadioButton? targetCategory = null)
    {
        _isSettingsOpen = open;
        if (WorkspaceGrid != null)
            WorkspaceGrid.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        if (SettingsViewOverlay != null)
            SettingsViewOverlay.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (SettingsNavBtn != null)
            SettingsNavBtn.IsChecked = open;

        SyncHeaderModeTabsHighlight();

        if (open)
        {
            if (AudioSourcePopup != null && AudioSourcePopup.IsOpen)
                AudioSourcePopup.IsOpen = false;
            if (targetCategory != null)
                targetCategory.IsChecked = true;
            UpdateSettingsCategoryPanel();
            SettingsContentScroll?.ScrollToTop();
        }
        else
        {
            UpdateActiveModePanel(allowWakeAnimation: false);
        }
    }

    private void SyncHeaderModeTabsHighlight()
    {
        if (_manager == null || ModeColorTab == null) return;
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;

        if (_isSettingsOpen || _manager.Config.ControlMode == ControlMode.DdpNetwork)
        {
            ModeColorTab.IsChecked = false;
            ModeEffectsTab.IsChecked = false;
            ModeStrobeTab.IsChecked = false;
            ModeMusicTab.IsChecked = false;
            ModeScreenTab.IsChecked = false;
        }
        else
        {
            var m = _manager.Config.ControlMode;
            ModeColorTab.IsChecked = m == ControlMode.StaticColor;
            ModeEffectsTab.IsChecked = m == ControlMode.IcEffect;
            ModeStrobeTab.IsChecked = m == ControlMode.Strobe;
            ModeMusicTab.IsChecked = m == ControlMode.MusicSync;
            ModeScreenTab.IsChecked = m is ControlMode.ScreenSync or ControlMode.ScreenMusicSync;
        }

        _suppressUiEvents = prev;
    }

    private void SettingsNavBtn_Click(object sender, RoutedEventArgs e)
    {
        SetSettingsOpen(!_isSettingsOpen);
    }

    private void BackFromSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        SetSettingsOpen(false);
    }

    private void SettingsNav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateSettingsCategoryPanel();
        SettingsContentScroll?.ScrollToTop();
    }

    private void UpdateSettingsCategoryPanel()
    {
        if (SettingsGeneralPanel == null) return;

        bool isGeneral = SettingsNavGeneral?.IsChecked == true;
        bool isAuto = SettingsNavAutomation?.IsChecked == true;
        bool isNetwork = SettingsNavNetwork?.IsChecked == true;
        bool isTools = SettingsNavTools?.IsChecked == true;
        bool isAbout = SettingsNavAbout?.IsChecked == true;

        SettingsGeneralPanel.Visibility = isGeneral ? Visibility.Visible : Visibility.Collapsed;
        if (AutomationModePanel != null)
            AutomationModePanel.Visibility = isAuto ? Visibility.Visible : Visibility.Collapsed;
        if (DdpModePanel != null)
            DdpModePanel.Visibility = isNetwork ? Visibility.Visible : Visibility.Collapsed;
        if (ToolsModePanel != null)
            ToolsModePanel.Visibility = isTools ? Visibility.Visible : Visibility.Collapsed;
        if (SettingsAboutPanel != null)
            SettingsAboutPanel.Visibility = isAbout ? Visibility.Visible : Visibility.Collapsed;

        if (isGeneral)
        {
            SyncStartupControlsFromRegistry();
            UpdateWindowsAccentPreviewDot();
        }
        else if (isTools)
        {
            RefreshHexLabTargets();
            RebuildCustomProtocolsList();
        }
        else if (isNetwork)
        {
            UpdateDdpStatusUi();
        }
    }

    private void SyncStartupControlsFromRegistry()
    {
        if (StartWithWindowsToggle == null || StartMinimizedToggle == null || _manager == null)
            return;

        var reg = _startupService.GetCurrentState();

        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        StartWithWindowsToggle.IsChecked = reg.IsEnabled;
        StartMinimizedToggle.IsChecked = reg.IsEnabled ? reg.IsMinimized : _manager.Config.StartMinimizedToTray;
        _suppressUiEvents = prev;

        _manager.Config.StartWithWindows = reg.IsEnabled;
        if (reg.IsEnabled)
            _manager.Config.StartMinimizedToTray = reg.IsMinimized;

        UpdateStartMinimizedRowVisual(reg.IsEnabled, reg.IsEnabled && !reg.PathMatchesCurrentExe);
    }

    private void UpdateStartMinimizedRowVisual(bool autostartEnabled, bool pathNeedsUpdate = false)
    {
        if (StartMinimizedRow != null)
        {
            StartMinimizedRow.IsEnabled = autostartEnabled;
            StartMinimizedRow.Opacity = autostartEnabled ? 1.0 : 0.48;
        }
        if (StartWithWindowsHintText != null)
        {
            StartWithWindowsHintText.Text = pathNeedsUpdate
                ? L("В реестре указан другой путь к 4NECT.exe — переключите тумблер, чтобы обновить путь",
                    "Registry points to a different executable path — toggle to update it")
                : L("Автоматически запускает 4NECT при входе в систему без прав администратора",
                    "Automatically starts 4NECT at Windows sign-in without administrator rights");
        }
    }

    private void StartupSettingsToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null || StartWithWindowsToggle == null || StartMinimizedToggle == null)
            return;

        bool enable = StartWithWindowsToggle.IsChecked == true;
        bool minimized = StartMinimizedToggle.IsChecked == true;

        var (ok, message) = _startupService.Apply(enable, minimized);
        if (!ok)
        {
            SyncStartupControlsFromRegistry();
            if (StartWithWindowsHintText != null)
                StartWithWindowsHintText.Text = message;
            return;
        }

        _manager.Config.StartWithWindows = enable;
        _manager.Config.StartMinimizedToTray = minimized;
        _manager.SaveConfig(immediate: false);
        UpdateStartMinimizedRowVisual(enable, pathNeedsUpdate: false);
    }

    private void SettingsShowSidebarCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        SetSidebarCollapsed(SettingsShowSidebarCheck.IsChecked != true, save: true);
    }

    private void OpenDdpSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        SetSettingsOpen(true, SettingsNavNetwork);
    }

    private void ReturnToColorModeBtn_Click(object sender, RoutedEventArgs e)
    {
        _manager.SetControlMode(ControlMode.StaticColor);
        SyncHeaderModeTabsHighlight();
        UpdateActiveModePanel(allowWakeAnimation: false);
    }

    private void ExternalLinkBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string url && !string.IsNullOrWhiteSpace(url))
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Не удалось открыть ссылку:\n{ex.Message}", "4NECT", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void OpenConfigFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "4NECT");
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось открыть папку конфигурации:\n{ex.Message}", "4NECT", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void UpdateCombinedStatusBadge()
    {
        if (CombinedStatusText == null || BtStatusDot == null || _manager == null) return;

        int totalStrips = _manager.Config.Strips.Count;
        int totalConnected = _manager.Config.Strips.Count(s =>
            s.IsVirtual || _manager.GetStripState(s.Id) == StripConnectionState.Connected);

        string btShort = _btBusy
            ? "BT…"
            : (_btEnabled ? "BT" : (_btAvailable ? L("BT выкл", "BT off") : L("нет BT", "no BT")));

        CombinedStatusText.Text = $"{totalConnected}/{totalStrips} • {btShort}";
        BtStatusDot.Fill = _btBusy
            ? (Brush)FindResource("WarningBrush")
            : (_btEnabled
                ? (Brush)FindResource("SuccessBrush")
                : (_btAvailable ? (Brush)FindResource("WarningBrush") : (Brush)FindResource("DangerBrush")));

        if (CombinedStatusBadge != null)
        {
            CombinedStatusBadge.ToolTip = L(
                $"Активных лент: {totalConnected} из {totalStrips}\nBluetooth: {_btStatusMessage}",
                $"Active strips: {totalConnected} of {totalStrips}\nBluetooth: {_btStatusMessage}");
        }
    }

    private void ApplyStartupCliOptions(CliCommandOptions cli)
    {
        var cfg = _manager.Config;
        if (cli.Power != null)
        {
            cfg.MasterPower = cli.Power == "toggle"
                ? !cfg.MasterPower
                : cli.Power is "on" or "true" or "1";
        }
        if (cli.ColorHex != null && RgbColor.TryParseHex(cli.ColorHex, out var parsedColor))
            cfg.StaticColorHex = parsedColor.ToHex();
        if (cli.Mode.HasValue)
            cfg.ControlMode = cli.Mode.Value;
        if (cli.BrightnessPercent.HasValue)
            cfg.MasterBrightness = Math.Clamp(cli.BrightnessPercent.Value, 1, 100) / 100.0;
        _manager.SaveConfig(immediate: false);
    }

    private void RestoreWindowAndSidebarLayout()
    {
        var cfg = _manager.Config;
        var workArea = SystemParameters.WorkArea;
        Width = Math.Clamp(cfg.WindowWidth < 480 ? 1360 : cfg.WindowWidth, MinWidth, Math.Max(MinWidth, workArea.Width));
        Height = Math.Clamp(cfg.WindowHeight < 380 ? 870 : cfg.WindowHeight, MinHeight, Math.Max(MinHeight, workArea.Height));

        _desiredSidebarWidth = Math.Clamp(cfg.SidebarWidth <= 0 ? 365 : cfg.SidebarWidth, 230, 620);
        SetSidebarCollapsed(cfg.IsSidebarCollapsed, save: false);
    }

    private void SidebarTogglePill_Click(object sender, RoutedEventArgs e)
    {
        SetSidebarCollapsed(!_isSidebarCollapsed, save: true);
    }

    private void CollapseSidebarBtn_Click(object sender, RoutedEventArgs e)
    {
        SetSidebarCollapsed(true, save: true);
    }

    private void SetSidebarCollapsed(bool collapsed, bool save)
    {
        if (!_isSidebarCollapsed && collapsed && SidebarColumn != null && SidebarColumn.ActualWidth >= 220)
        {
            _desiredSidebarWidth = Math.Clamp(SidebarColumn.ActualWidth, 230, 620);
        }

        _isSidebarCollapsed = collapsed;

        if (SidebarBorder != null && SidebarSplitter != null && SidebarColumn != null && SplitterColumn != null)
        {
            if (collapsed)
            {
                SidebarBorder.Visibility = Visibility.Collapsed;
                SidebarSplitter.Visibility = Visibility.Collapsed;
                SidebarColumn.MinWidth = 0;
                SidebarColumn.MaxWidth = 0;
                SidebarColumn.Width = new GridLength(0);
                SplitterColumn.Width = new GridLength(0);
            }
            else
            {
                SidebarBorder.Visibility = Visibility.Visible;
                SidebarSplitter.Visibility = Visibility.Visible;
                SplitterColumn.Width = new GridLength(8);
                SidebarColumn.MinWidth = 230;
                SidebarColumn.MaxWidth = 620;
                SidebarColumn.Width = new GridLength(Math.Clamp(_desiredSidebarWidth, 230, 620));
            }
        }

        if (SidebarTogglePill != null)
            SidebarTogglePill.IsChecked = !collapsed;
        if (SidebarToggleLabel != null)
            SidebarToggleLabel.Text = L("Ленты", "Strips");
        if (SettingsShowSidebarCheck != null)
        {
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;
            SettingsShowSidebarCheck.IsChecked = !collapsed;
            _suppressUiEvents = prev;
        }

        if (save && _manager != null)
        {
            _manager.Config.IsSidebarCollapsed = collapsed;
            _manager.Config.SidebarWidth = _desiredSidebarWidth;
            _manager.SaveConfig(immediate: false);
        }

        UpdateResponsiveLayout();
    }

    private void SidebarSplitter_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_isSidebarCollapsed || RootLayoutGrid == null) return;

        // Snap-collapse smoothly if user drags splitter near the left edge
        var pos = System.Windows.Input.Mouse.GetPosition(RootLayoutGrid);
        if (pos.X < 115)
        {
            SetSidebarCollapsed(true, save: true);
            return;
        }

        if (SidebarColumn != null && SidebarColumn.ActualWidth >= 220)
        {
            _desiredSidebarWidth = Math.Clamp(SidebarColumn.ActualWidth, 230, 620);
            UpdateResponsiveLayout(skipScaleUpdate: true);
        }
    }

    private void SidebarSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_isSidebarCollapsed || SidebarColumn == null) return;

        if (SidebarColumn.ActualWidth >= 220)
            _desiredSidebarWidth = Math.Clamp(SidebarColumn.ActualWidth, 230, 620);

        if (_manager != null)
        {
            _manager.Config.SidebarWidth = _desiredSidebarWidth;
            _manager.SaveConfig(immediate: false);
        }
        UpdateResponsiveLayout(skipScaleUpdate: true);
    }

    private void SidebarSplitter_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        SetSidebarCollapsed(true, save: true);
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout();
        if (IsLoaded && WindowState == WindowState.Normal && _manager != null && ActualWidth >= 480 && ActualHeight >= 380)
        {
            _manager.Config.WindowWidth = Math.Round(ActualWidth);
            _manager.Config.WindowHeight = Math.Round(ActualHeight);
            _manager.SaveConfig(immediate: false);
        }
    }

    private void UpdateResponsiveLayout(bool skipScaleUpdate = false)
    {
        if (_isApplyingResponsiveLayout || RootLayoutGrid == null || UiScaleTransform == null)
            return;

        _isApplyingResponsiveLayout = true;
        try
        {
            double winW = ActualWidth > 0 ? ActualWidth : Width;
            double winH = ActualHeight > 0 ? ActualHeight : Height;
            if (winW <= 0 || winH <= 0) return;

            if (!skipScaleUpdate)
            {
                double refW = _isSidebarCollapsed ? 960.0 : 1280.0;
                double refH = 820.0;

                double targetScale = 1.0;
                if (winW < refW || winH < refH)
                {
                    targetScale = Math.Min(winW / refW, winH / refH);
                    targetScale = Math.Clamp(targetScale, 0.72, 1.0);
                }
                else if (winW > 1520 && winH > 940)
                {
                    double grow = Math.Min((winW - 1520.0) / 2400.0, (winH - 940.0) / 1400.0);
                    targetScale = Math.Clamp(1.0 + grow, 1.0, 1.16);
                }

                targetScale = Math.Round(targetScale, 2);
                if (Math.Abs(targetScale - _currentUiScale) >= 0.015)
                {
                    _currentUiScale = targetScale;
                    UiScaleTransform.ScaleX = targetScale;
                    UiScaleTransform.ScaleY = targetScale;
                }
            }

            double logicalW = winW / _currentUiScale;
            double logicalH = winH / _currentUiScale;

            // Keep left sidebar safely bounded relative to current logical window width
            double effectiveSidebarW = 0;
            if (!_isSidebarCollapsed && SidebarColumn != null)
            {
                double maxSide = Math.Clamp(logicalW * 0.50, 230.0, 620.0);
                SidebarColumn.MaxWidth = maxSide;
                effectiveSidebarW = Math.Clamp(_desiredSidebarWidth, 230.0, maxSide);
                SidebarColumn.Width = new GridLength(effectiveSidebarW);
            }

            double contentW = _isSidebarCollapsed
                ? logicalW
                : Math.Max(260.0, logicalW - effectiveSidebarW - 8.0);

            // Header bar adaptive 1-row vs 2-row reflow
            bool compactHeader = logicalW < 980.0;
            if (compactHeader != _headerCompactState && HeaderNavPill != null && HeaderRightPanel != null)
            {
                _headerCompactState = compactHeader;
                if (compactHeader)
                {
                    Grid.SetRow(HeaderNavPill, 1);
                    Grid.SetColumn(HeaderNavPill, 0);
                    Grid.SetColumnSpan(HeaderNavPill, 3);
                    HeaderNavPill.Margin = new Thickness(0, 7, 0, 0);

                    Grid.SetRow(HeaderRightPanel, 0);
                    Grid.SetColumn(HeaderRightPanel, 1);
                    Grid.SetColumnSpan(HeaderRightPanel, 2);
                }
                else
                {
                    Grid.SetRow(HeaderNavPill, 0);
                    Grid.SetColumn(HeaderNavPill, 1);
                    Grid.SetColumnSpan(HeaderNavPill, 1);
                    HeaderNavPill.Margin = new Thickness(10, 0, 10, 0);

                    Grid.SetRow(HeaderRightPanel, 0);
                    Grid.SetColumn(HeaderRightPanel, 2);
                    Grid.SetColumnSpan(HeaderRightPanel, 1);
                }
            }

            if (SidebarToggleLabel != null)
                SidebarToggleLabel.Visibility = logicalW < 680.0 ? Visibility.Collapsed : Visibility.Visible;
            if (CombinedStatusBadge != null)
                CombinedStatusBadge.Visibility = logicalW < 620.0 ? Visibility.Collapsed : Visibility.Visible;
            if (BrightnessIcon != null)
                BrightnessIcon.Visibility = logicalW < 760.0 ? Visibility.Collapsed : Visibility.Visible;
            if (SettingsNavColumn != null)
                SettingsNavColumn.Width = new GridLength(logicalW < 680.0 ? 178.0 : 228.0);

            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(UpdateWindowChromeCaptionHeight));

            // Live monitor adaptive height
            if (SpectrumVisualizer != null)
                SpectrumVisualizer.Height = logicalH < 640 ? 46 : (logicalH > 960 ? 76 : 64);
            if (AudioSourcePillText != null)
                AudioSourcePillText.MaxWidth = contentW < 520 ? 92 : 152;
            if (ContentScrollViewer != null)
                ContentScrollViewer.Padding = contentW < 560 ? new Thickness(10) : new Thickness(18);

            // Responsive UniformGrid column counts
            int modeCols = contentW < 520 ? 1 : (contentW >= 1020 ? 3 : 2);
            if (IcEffectsButtonsPanel != null) IcEffectsButtonsPanel.Columns = modeCols;
            if (StrobeNormalModesPanel != null) StrobeNormalModesPanel.Columns = contentW < 520 ? 1 : (contentW >= 880 ? 4 : 2);
            if (StrobeMusicModesPanel != null) StrobeMusicModesPanel.Columns = contentW < 520 ? 1 : 2;
            if (MusicFeelPresetsPanel != null) MusicFeelPresetsPanel.Columns = contentW < 560 ? 2 : (contentW >= 820 ? 5 : 3);
            if (SmoothMusicModesPanel != null) SmoothMusicModesPanel.Columns = modeCols;
            if (BeatMusicModesPanel != null) BeatMusicModesPanel.Columns = modeCols;
            if (ScreenModesButtonsPanel != null) ScreenModesButtonsPanel.Columns = modeCols;
            if (HotkeysGrid != null) HotkeysGrid.Columns = contentW < 560 ? 1 : 2;

            // Inner 2-column & 3-column grids stack cleanly on narrow windows
            bool innerCompact = contentW < 620.0;
            if (innerCompact != _innerCompactState)
            {
                _innerCompactState = innerCompact;
                SetTwoColumnOrStacked(ColorMainGrid, ColorLeftColumn, RightColorSwatchesPanel, innerCompact, new GridLength(1.15, GridUnitType.Star), new GridLength(1, GridUnitType.Star), 24);
                SetTwoColumnOrStacked(EffectsTuningGrid, EffectsSpeedStack, EffectsPhaseColorStack, innerCompact, new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), 26);
                SetTwoColumnOrStacked(StrobeTuningGrid, StrobeSpeedStack, StrobeDutyStack, innerCompact, new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), 26);
                SetThreeColumnOrStacked(MusicSlidersGrid, MusicSmoothStack, MusicBeatStack, MusicIdleStack, innerCompact, 22);
                SetThreeColumnOrStacked(ScreenSlidersGrid, ScreenSmoothStack, ScreenSatStack, ScreenMinStack, innerCompact, 22);
                SetThreeColumnOrStacked(ScreenMusicSlidersGrid, ScreenMusicDepthStack, ScreenMusicBeatStack, ScreenMusicFloorStack, innerCompact, 22);
            }
        }
        finally
        {
            _isApplyingResponsiveLayout = false;
        }
    }

    private static void SetTwoColumnOrStacked(
        Grid? grid,
        FrameworkElement? first,
        FrameworkElement? second,
        bool stacked,
        GridLength firstWidth,
        GridLength secondWidth,
        double gap)
    {
        if (grid == null || first == null || second == null) return;
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();

        if (stacked)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetColumn(first, 0); Grid.SetRow(first, 0);
            Grid.SetColumn(second, 0); Grid.SetRow(second, 2);
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = firstWidth });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = secondWidth });

            Grid.SetColumn(first, 0); Grid.SetRow(first, 0);
            Grid.SetColumn(second, 2); Grid.SetRow(second, 0);
        }
    }

    private static void SetThreeColumnOrStacked(
        Grid? grid,
        FrameworkElement? first,
        FrameworkElement? second,
        FrameworkElement? third,
        bool stacked,
        double gap)
    {
        if (grid == null || first == null || second == null || third == null) return;
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();

        if (stacked)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetColumn(first, 0); Grid.SetRow(first, 0);
            Grid.SetColumn(second, 0); Grid.SetRow(second, 2);
            Grid.SetColumn(third, 0); Grid.SetRow(third, 4);
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Grid.SetColumn(first, 0); Grid.SetRow(first, 0);
            Grid.SetColumn(second, 2); Grid.SetRow(second, 0);
            Grid.SetColumn(third, 4); Grid.SetRow(third, 0);
        }
    }

    private void RestoreFromTray()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        UpdateWindowRenderingActive();
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void OnBleDeviceDiscovered(DiscoveredBleDevice _, bool isStructuralChange)
    {
        long now = Environment.TickCount64;
        if (!isStructuralChange && now - _lastScanListRefreshTickMs < 850)
            return;
        _lastScanListRefreshTickMs = now;

        Dispatcher.BeginInvoke(() =>
        {
            if (!isStructuralChange && DiscoveredDevicesPanel.IsMouseOver)
                return;
            RefreshDiscoveredDevicesList();
        });
    }

    private void BrandEmblemButton_Click(object sender, RoutedEventArgs e)
    {
        var next = _isLightTheme ? AppTheme.Dark : AppTheme.Light;
        ApplyTheme(next, animate: true, saveConfig: true);
    }

    private void SystemThemeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        ApplyTheme(AppTheme.System, animate: true, saveConfig: true);
    }

    private void DarkThemeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        ApplyTheme(AppTheme.Dark, animate: true, saveConfig: true);
    }

    private void LightThemeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        ApplyTheme(AppTheme.Light, animate: true, saveConfig: true);
    }

    private void UseWindowsAccentToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null || UseWindowsAccentToggle == null) return;
        _manager.Config.UseWindowsAccent = UseWindowsAccentToggle.IsChecked == true;
        _manager.SaveConfig(immediate: false);
        ApplyTheme(_manager.Config.Theme, animate: false, saveConfig: false);
    }

    private void OnWindowsSystemAppearanceChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_manager == null) return;
            UpdateWindowsAccentPreviewDot();
            if (_manager.Config.Theme == AppTheme.System || _manager.Config.UseWindowsAccent)
            {
                ApplyTheme(_manager.Config.Theme, animate: false, saveConfig: false);
            }
        });
    }

    private void LangSystemBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        ApplyLanguage(AppLanguage.System, saveConfig: true);
    }

    private void LangRuBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        ApplyLanguage(AppLanguage.Russian, saveConfig: true);
    }

    private void LangEnBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        ApplyLanguage(AppLanguage.English, saveConfig: true);
    }

    private void ApplyLanguage(AppLanguage language, bool saveConfig)
    {
        AppLocalizer.SetLanguage(language);
        if (saveConfig && _manager != null)
        {
            _manager.Config.Language = language;
            _manager.SaveConfig(immediate: false);
        }

        WpfUiLocalizer.Apply(this);
        Application.Current.Resources["PowerOnLabel"] = L("Вкл", "On");
        Application.Current.Resources["PowerOffLabel"] = L("Выкл", "Off");

        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        if (LangSystemBtn != null) LangSystemBtn.IsChecked = language == AppLanguage.System;
        if (LangRuBtn != null) LangRuBtn.IsChecked = language == AppLanguage.Russian;
        if (LangEnBtn != null) LangEnBtn.IsChecked = language == AppLanguage.English;
        _suppressUiEvents = prev;

        if (LangSystemSubText != null)
        {
            string detected = AppLocalizer.GetDetectedSystemLanguageDisplayName();
            LangSystemSubText.Text = L($"Как в Windows • {detected}", $"Follow Windows • {detected}");
        }

        if (SidebarToggleLabel != null)
            SidebarToggleLabel.Text = L("Ленты", "Strips");
        if (ScanBleBtnText != null && !_bleTransport.IsScanning)
            ScanBleBtnText.Text = L("Найти ленты", "Find strips");
        if (ResetBtBtnText != null && !_btBusy)
            ResetBtBtnText.Text = L("Сброс BT", "Reset BT");
        if (CopyHexBtnText != null)
            CopyHexBtnText.Text = L("Копировать", "Copy");

        _trayService.RefreshLocalization();
        UpdateWindowsAccentPreviewDot();
        UpdateCombinedStatusBadge();
        SyncStartupControlsFromRegistry();

        BuildIcEffectButtons();
        BuildStrobeModeButtons();
        BuildMusicFeelPresets();
        BuildMusicModeButtons();
        BuildScreenModeButtons();
        SyncControlsFromConfig();
        RebuildInteractiveColorRows();
        RefreshNetworkUi();
        RefreshDiscoveredDevicesList();
        UpdateAudioStatusBadges();
        UpdateScreenStatusBadges();
        UpdateDdpStatusUi();
        ResetLiveMonitorRenderCache();
    }

    private void UpdateWindowsAccentPreviewDot()
    {
        if (WindowsAccentPreviewDot == null) return;
        var accent = WindowsThemeService.GetWindowsAccentColor();
        var brush = new SolidColorBrush(Color.FromRgb(accent.R, accent.G, accent.B));
        brush.Freeze();
        WindowsAccentPreviewDot.Background = brush;
        WindowsAccentPreviewDot.ToolTip = L(
            $"Текущий акцентный цвет Windows: {accent.ToHex()}",
            $"Current Windows accent color: {accent.ToHex()}");
    }

    private void ApplyTheme(AppTheme theme, bool animate, bool saveConfig)
    {
        bool toLight = WindowsThemeService.ResolveEffectiveIsLightTheme(theme);
        bool useWinAccent = _manager?.Config.UseWindowsAccent == true;
        _isLightTheme = toLight;

        if (saveConfig && _manager != null)
        {
            _manager.Config.Theme = theme;
            _manager.SaveConfig();
        }

        // Swap merged resource dictionary dynamically and overlay Windows accent if enabled
        var dicts = Application.Current.Resources.MergedDictionaries;
        var nextUri = toLight ? LightThemeUri : DarkThemeUri;
        var nextDict = new ResourceDictionary { Source = nextUri };
        if (useWinAccent)
        {
            var winAccent = WindowsThemeService.GetWindowsAccentColor();
            WindowsThemeService.ApplyAccentOverrides(nextDict, winAccent, toLight);
        }

        if (dicts.Count > 0)
            dicts[0] = nextDict;
        else
            dicts.Add(nextDict);

        // Update theme radio buttons & Windows accent toggle
        bool prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;
        if (SystemThemeBtn != null) SystemThemeBtn.IsChecked = theme == AppTheme.System;
        if (DarkThemeBtn != null) DarkThemeBtn.IsChecked = theme == AppTheme.Dark;
        if (LightThemeBtn != null) LightThemeBtn.IsChecked = theme == AppTheme.Light;
        if (UseWindowsAccentToggle != null) UseWindowsAccentToggle.IsChecked = useWinAccent;
        _suppressUiEvents = prevSuppress;
        UpdateWindowsAccentPreviewDot();

        // Swap live window icon between dark and light ICO variants
        try
        {
            Icon = BitmapFrame.Create(toLight ? LightIconUri : DarkIconUri);
        }
        catch { }

        // Update custom-rendered controls & tray icon
        SpectrumVisualizer?.SetLightTheme(toLight);
        ScreenPreviewBar?.SetLightTheme(toLight);
        DdpPreviewBar?.SetLightTheme(toLight);
        foreach (var preview in _stripPreviews.Values)
            preview.SetLightTheme(toLight);
        _trayService.UpdateTheme(toLight);

        // Animate the 4NECT emblem mark cleanly (rotation + scale morph + cross-fade + ripple ring)
        AnimateBrandIconForTheme(toLight, animate);
        ResetLiveMonitorRenderCache();
        if (AboutLogoWhite != null) AboutLogoWhite.Opacity = toLight ? 0.0 : 1.0;
        if (AboutLogoBlack != null) AboutLogoBlack.Opacity = toLight ? 1.0 : 0.0;
        UpdateCombinedStatusBadge();

        // Re-render dynamic UI panels so newly created cards pick up exact theme brushes
        BuildIcEffectButtons();
        BuildStrobeModeButtons();
        BuildMusicFeelPresets();
        BuildMusicModeButtons();
        BuildScreenModeButtons();
        SyncControlsFromConfig();
        RebuildInteractiveColorRows();
        RefreshNetworkUi();
        RefreshDiscoveredDevicesList();
    }

    private void AnimateBrandIconForTheme(bool toLight, bool animate)
    {
        if (BrandEmblemButton == null) return;
        BrandEmblemButton.ApplyTemplate();

        var whiteImg = BrandEmblemButton.Template.FindName("BrandLogoWhite", BrandEmblemButton) as Image;
        var blackImg = BrandEmblemButton.Template.FindName("BrandLogoBlack", BrandEmblemButton) as Image;
        var logoScale = BrandEmblemButton.Template.FindName("BrandLogoScale", BrandEmblemButton) as ScaleTransform;
        var logoRotate = BrandEmblemButton.Template.FindName("BrandLogoRotate", BrandEmblemButton) as RotateTransform;
        var ripple = BrandEmblemButton.Template.FindName("BrandRippleRing", BrandEmblemButton) as Ellipse;
        var rippleScale = BrandEmblemButton.Template.FindName("BrandRippleScale", BrandEmblemButton) as ScaleTransform;

        if (!animate || whiteImg == null || blackImg == null || logoScale == null || logoRotate == null)
        {
            if (whiteImg != null) whiteImg.Opacity = toLight ? 0.0 : 1.0;
            if (blackImg != null) blackImg.Opacity = toLight ? 1.0 : 0.0;
            if (logoRotate != null) logoRotate.Angle = toLight ? 360.0 : 0.0;
            return;
        }

        _isThemeAnimating = true;

        var fadeDuration = TimeSpan.FromMilliseconds(240);
        var whiteFade = new DoubleAnimation(toLight ? 0.0 : 1.0, fadeDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        var blackFade = new DoubleAnimation(toLight ? 1.0 : 0.0, fadeDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        whiteImg.BeginAnimation(OpacityProperty, whiteFade);
        blackImg.BeginAnimation(OpacityProperty, blackFade);

        var rotAnim = new DoubleAnimation(toLight ? 360.0 : 0.0, TimeSpan.FromMilliseconds(460))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        rotAnim.Completed += (_, _) => _isThemeAnimating = false;
        logoRotate.BeginAnimation(RotateTransform.AngleProperty, rotAnim);

        var scaleX = new DoubleAnimationUsingKeyFrames();
        scaleX.KeyFrames.Add(new EasingDoubleKeyFrame(0.70, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160)), new CubicEase { EasingMode = EasingMode.EaseIn }));
        scaleX.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(460)), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 }));
        var scaleY = scaleX.Clone();
        logoScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
        logoScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);

        if (ripple != null && rippleScale != null)
        {
            var ripOpacity = new DoubleAnimationUsingKeyFrames();
            ripOpacity.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.85, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            ripOpacity.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            ripple.BeginAnimation(OpacityProperty, ripOpacity);

            var ripScaleX = new DoubleAnimation(0.72, 1.55, TimeSpan.FromMilliseconds(520)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            var ripScaleY = new DoubleAnimation(0.72, 1.55, TimeSpan.FromMilliseconds(520)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            rippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, ripScaleX);
            rippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, ripScaleY);
        }
    }

    private void PulseLogoOnBeat()
    {
        if (_isThemeAnimating || BrandEmblemButton == null) return;
        long now = Environment.TickCount64;
        if (now - _lastBeatLogoPulseTickMs < 240) return;
        _lastBeatLogoPulseTickMs = now;

        if (BrandEmblemButton.Template.FindName("BrandLogoScale", BrandEmblemButton) is not ScaleTransform logoScale)
            return;

        var pulse = new DoubleAnimationUsingKeyFrames();
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(65)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220)), new CubicEase { EasingMode = EasingMode.EaseInOut }));
        logoScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        logoScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse.Clone());
    }

    private async Task CheckBluetoothBannerAsync()
    {
        try
        {
            var status = await _bleTransport.CheckBluetoothStatusAsync();
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (!IsLoaded && !IsVisible) return;
                _btAvailable = status.IsAvailable;
                _btEnabled = status.IsEnabled;
                _btBusy = false;
                _btStatusMessage = status.Message;
                UpdateCombinedStatusBadge();
            });
        }
        catch { }
    }

    private void SyncControlsFromConfig()
    {
        _suppressUiEvents = true;
        var cfg = _manager.Config;

        MasterPowerToggle.IsChecked = cfg.MasterPower;

        int brightPct = (int)Math.Clamp(Math.Round(cfg.MasterBrightness * 100.0), 1, 100);
        MasterBrightnessSlider.Value = brightPct;
        MasterBrightnessText.Text = $"{brightPct}%";

        var staticColor = RgbColor.FromHexOrDefault(cfg.StaticColorHex, new RgbColor(124, 58, 237));
        ApplyColorToInputs(staticColor);

        EffectSpeedSlider.Value = Math.Clamp(cfg.EffectSpeed * 100.0, 10, 300);
        EffectSpeedText.Text = $"{cfg.EffectSpeed:0.0}x";
        NetworkPhaseSpreadCheck.IsChecked = cfg.NetworkPhaseSpread;

        StrobeSpeedSlider.Value = Math.Clamp(cfg.StrobeSpeed * 10.0, 10, 150);
        StrobeDutySlider.Value = Math.Clamp(cfg.StrobeDuty * 100.0, 10, 70);
        UpdateStrobeSliderLabels();

        TransitionSmoothSlider.Value = Math.Clamp(cfg.AudioSettings.TransitionSmoothness * 100.0, 0, 95);
        BeatSensitivitySlider.Value = Math.Clamp(cfg.AudioSettings.BeatSensitivity * 100.0, 10, 100);
        IdleBrightnessSlider.Value = Math.Clamp(cfg.AudioSettings.MinIdleBrightness * 100.0, 0, 50);
        UpdateAudioSliderLabels();
        _trayService.UpdatePowerState(cfg.MasterPower);

        ScreenSmoothSlider.Value = Math.Clamp(cfg.ScreenSettings.Smoothing * 100.0, 0, 95);
        ScreenSaturationSlider.Value = Math.Clamp(cfg.ScreenSettings.SaturationBoost * 100.0, 80, 200);
        ScreenMinBrightSlider.Value = Math.Clamp(cfg.ScreenSettings.MinBrightness * 100.0, 0, 40);
        UpdateScreenSliderLabels();

        if (ScreenMusicDepthSlider != null)
        {
            ScreenMusicDepthSlider.Value = Math.Clamp(cfg.ScreenSettings.MusicModulationDepth * 100.0, 0, 100);
            ScreenMusicBeatSlider.Value = Math.Clamp(cfg.ScreenSettings.BeatFlashBoost * 100.0, 0, 100);
            ScreenMusicFloorSlider.Value = Math.Clamp(cfg.ScreenSettings.MusicFloorBrightness * 100.0, 5, 70);
            UpdateScreenMusicSliderLabels();
        }
        if (ScreenMusicModeCard != null)
            ScreenMusicModeCard.IsChecked = cfg.ControlMode == ControlMode.ScreenMusicSync;
        if (AmbilightSingleZoneBtn != null && AmbilightZonalRgbicBtn != null)
        {
            bool isZonal = cfg.ScreenSettings.MappingMode == AmbilightMappingMode.ZonalRgbic;
            AmbilightSingleZoneBtn.IsChecked = !isZonal;
            AmbilightZonalRgbicBtn.IsChecked = isZonal;
            if (ZonalRgbicEditorCard != null)
                ZonalRgbicEditorCard.Visibility = isZonal ? Visibility.Visible : Visibility.Collapsed;
            RebuildZonalSegmentsEditor();
        }
        if (DdpPortBox != null)
            DdpPortBox.Text = cfg.DdpSettings.Port.ToString();

        SyncAutomationControlsFromConfig();
        RefreshHexLabTargets();
        RebuildCustomProtocolsList();

        foreach (var kv in _icEffectButtons)
            kv.Value.IsChecked = kv.Key == cfg.IcEffect;

        foreach (var kv in _strobeModeButtons)
            kv.Value.IsChecked = kv.Key == cfg.StrobeMode;

        foreach (var kv in _feelPresetButtons)
            kv.Value.IsChecked = kv.Key == cfg.AudioSettings.FeelPreset;

        foreach (var kv in _musicModeButtons)
            kv.Value.IsChecked = kv.Key == cfg.AudioSettings.Mode;

        foreach (var kv in _screenModeButtons)
            kv.Value.IsChecked = kv.Key == cfg.ScreenSettings.Mode;

        SyncHeaderModeTabsHighlight();
        UpdateActiveModePanel(allowWakeAnimation: _hasInitializedMonitorContext);
        UpdateAudioStatusBadges();
        RebuildPresetsPanel();
        _suppressUiEvents = false;
    }

    private bool IsCurrentModeAudioDriven()
    {
        if (_manager == null) return false;
        var cfg = _manager.Config;
        return cfg.ControlMode is ControlMode.MusicSync or ControlMode.ScreenMusicSync
            || (cfg.ControlMode == ControlMode.Strobe && cfg.StrobeMode.IsMusicStrobe());
    }

    private void UpdateActiveModePanel(bool allowWakeAnimation = false)
    {
        var mode = _manager.Config.ControlMode;

        ColorModePanel.Visibility = mode == ControlMode.StaticColor ? Visibility.Visible : Visibility.Collapsed;
        EffectsModePanel.Visibility = mode == ControlMode.IcEffect ? Visibility.Visible : Visibility.Collapsed;
        StrobeModePanel.Visibility = mode == ControlMode.Strobe ? Visibility.Visible : Visibility.Collapsed;
        MusicModePanel.Visibility = mode == ControlMode.MusicSync ? Visibility.Visible : Visibility.Collapsed;
        ScreenModePanel.Visibility = mode is ControlMode.ScreenSync or ControlMode.ScreenMusicSync
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (DdpActiveWorkspaceNotice != null)
            DdpActiveWorkspaceNotice.Visibility = mode == ControlMode.DdpNetwork ? Visibility.Visible : Visibility.Collapsed;

        if (ScreenMusicModulationBlock != null)
        {
            bool shouldShowHybrid = mode == ControlMode.ScreenMusicSync;
            bool wasVisible = ScreenMusicModulationBlock.Visibility == Visibility.Visible;
            ScreenMusicModulationBlock.Visibility = shouldShowHybrid ? Visibility.Visible : Visibility.Collapsed;
            if (shouldShowHybrid && !wasVisible)
            {
                var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                ScreenMusicModulationBlock.BeginAnimation(OpacityProperty, fade);
            }
        }
        if (ScreenMusicModeCard != null)
            ScreenMusicModeCard.IsChecked = mode == ControlMode.ScreenMusicSync;

        if (mode is ControlMode.IcEffect or ControlMode.Strobe or ControlMode.MusicSync)
            RefreshDynamicEffectPreviews();

        UpdateMonitorContext(allowWakeAnimation);
    }

    private void UpdateMonitorContext(bool allowWakeAnimation)
    {
        bool isAudio = IsCurrentModeAudioDriven();
        bool enteredAudio = !_wasAudioDrivenMode && isAudio;
        _wasAudioDrivenMode = isAudio;

        if (SpectrumVisualizer != null)
            SpectrumVisualizer.Visibility = isAudio ? Visibility.Visible : Visibility.Collapsed;
        if (CompactLightPreviewHost != null)
            CompactLightPreviewHost.Visibility = isAudio ? Visibility.Collapsed : Visibility.Visible;
        if (MonitorRowGap != null)
            MonitorRowGap.Height = new GridLength(isAudio ? 8 : 6);

        if (AudioSourcePillBtn != null)
            AudioSourcePillBtn.Tag = isAudio ? "Active" : "Calm";
        if (AudioPillNoteIcon != null)
            AudioPillNoteIcon.Visibility = isAudio ? Visibility.Collapsed : Visibility.Visible;
        if (AudioEqIndicator != null)
            AudioEqIndicator.Visibility = isAudio ? Visibility.Visible : Visibility.Collapsed;
        if (AudioPauseMiniBtn != null)
            AudioPauseMiniBtn.Visibility = isAudio ? Visibility.Visible : Visibility.Collapsed;

        if (!isAudio)
        {
            StopAudioPillWakeAnimation();
            if (BpmBadge != null)
                BpmBadge.Visibility = Visibility.Collapsed;
            if (BeatIndicatorPill != null && _manager.Config.ControlMode is ControlMode.StaticColor or ControlMode.IcEffect)
                BeatIndicatorPill.Visibility = Visibility.Collapsed;
        }
        else if (allowWakeAnimation && enteredAudio && _hasInitializedMonitorContext && _isWindowRenderingActive)
        {
            PlayAudioPillWakeAnimation();
        }
    }

    private void PlayAudioPillWakeAnimation()
    {
        if (AudioPillScale == null || AudioPillGlow == null || AudioPillSheenRect == null || AudioPillSheenTransform == null)
            return;

        StopAudioPillWakeAnimation();

        AudioPillGlow.Color = _isLightTheme
            ? Color.FromRgb(103, 80, 164)
            : Color.FromRgb(182, 157, 248);

        double travelX = Math.Max(165.0, (AudioSourcePillBtn?.ActualWidth ?? 130.0) + 60.0);

        // 1. Subtle micro-pulse scale (1.0 -> 1.04 -> 1.0)
        var scaleX = new DoubleAnimationUsingKeyFrames();
        scaleX.KeyFrames.Add(new EasingDoubleKeyFrame(1.042, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        scaleX.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(760)), new CubicEase { EasingMode = EasingMode.EaseInOut }));
        AudioPillScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
        AudioPillScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleX.Clone());

        // 2. Soft accent outer glow wake-up (one-shot fade in & out)
        var glowOpacity = new DoubleAnimationUsingKeyFrames();
        glowOpacity.KeyFrames.Add(new EasingDoubleKeyFrame(0.68, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        glowOpacity.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(900)), new CubicEase { EasingMode = EasingMode.EaseInOut }));
        AudioPillGlow.BeginAnimation(DropShadowEffect.OpacityProperty, glowOpacity);

        var glowBlur = new DoubleAnimationUsingKeyFrames();
        glowBlur.KeyFrames.Add(new EasingDoubleKeyFrame(15.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        glowBlur.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(900)), new CubicEase { EasingMode = EasingMode.EaseInOut }));
        AudioPillGlow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, glowBlur);

        // 3. One-shot light sheen sweeping left -> right across the pill
        var sheenOpacity = new DoubleAnimationUsingKeyFrames();
        sheenOpacity.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        sheenOpacity.KeyFrames.Add(new EasingDoubleKeyFrame(0.92, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        sheenOpacity.KeyFrames.Add(new EasingDoubleKeyFrame(0.85, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(600)), new CubicEase { EasingMode = EasingMode.EaseInOut }));
        sheenOpacity.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(840)), new CubicEase { EasingMode = EasingMode.EaseIn }));
        AudioPillSheenRect.BeginAnimation(OpacityProperty, sheenOpacity);

        var sheenSlide = new DoubleAnimation(-70.0, travelX, TimeSpan.FromMilliseconds(840))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        AudioPillSheenTransform.BeginAnimation(TranslateTransform.XProperty, sheenSlide);
    }

    private void StopAudioPillWakeAnimation()
    {
        AudioPillScale?.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        AudioPillScale?.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        AudioPillGlow?.BeginAnimation(DropShadowEffect.OpacityProperty, null);
        AudioPillGlow?.BeginAnimation(DropShadowEffect.BlurRadiusProperty, null);
        AudioPillSheenRect?.BeginAnimation(OpacityProperty, null);
        AudioPillSheenTransform?.BeginAnimation(TranslateTransform.XProperty, null);
        ResetAudioPillWakeTransforms();
    }

    private void ResetAudioPillWakeTransforms()
    {
        if (AudioPillScale != null)
        {
            AudioPillScale.ScaleX = 1.0;
            AudioPillScale.ScaleY = 1.0;
        }
        if (AudioPillGlow != null)
        {
            AudioPillGlow.Opacity = 0.0;
            AudioPillGlow.BlurRadius = 0.0;
        }
        if (AudioPillSheenRect != null)
            AudioPillSheenRect.Opacity = 0.0;
        if (AudioPillSheenTransform != null)
            AudioPillSheenTransform.X = -70.0;
    }

    private static string StripLeadingEmoji(string text)
    {
        int idx = 0;
        while (idx < text.Length && !char.IsLetterOrDigit(text[idx]))
            idx++;
        return idx < text.Length ? text[idx..].Trim() : text;
    }

    private static Color ParseMediaColor(string hex, byte alpha = 255)
    {
        var c = RgbColor.FromHexOrDefault(hex, new RgbColor(124, 58, 237));
        return Color.FromArgb(alpha, c.R, c.G, c.B);
    }

    private static LinearGradientBrush MakePreviewGradient(params (double Offset, Color Color)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        foreach (var (offset, color) in stops)
            brush.GradientStops.Add(new GradientStop(color, offset));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush MakeHexGradient(params string[] hexes)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        if (hexes.Length == 1)
        {
            var col = ParseMediaColor(hexes[0]);
            brush.GradientStops.Add(new GradientStop(col, 0));
            brush.GradientStops.Add(new GradientStop(col, 1));
        }
        else
        {
            for (int i = 0; i < hexes.Length; i++)
                brush.GradientStops.Add(new GradientStop(ParseMediaColor(hexes[i]), i / (double)(hexes.Length - 1)));
        }
        brush.Freeze();
        return brush;
    }

    private Brush GetIcEffectPreviewBrush(IcEffectType effect)
    {
        var cfg = _manager.Config;
        var primary = ParseMediaColor(cfg.StaticColorHex);
        var secondary = ParseMediaColor(cfg.SecondaryColorHex);
        var darkTrack = _isLightTheme ? Color.FromRgb(42, 39, 54) : Color.FromRgb(22, 20, 30);

        return effect switch
        {
            IcEffectType.Rainbow => MakeHexGradient("#FF2E63", "#FF9F1C", "#FACC15", "#22C55E", "#06B6D4", "#6366F1", "#EC4899"),
            IcEffectType.NetworkWave => MakePreviewGradient((0.0, primary), (0.5, secondary), (1.0, primary)),
            IcEffectType.Breathing => MakePreviewGradient((0.0, Color.FromArgb(45, primary.R, primary.G, primary.B)), (0.5, primary), (1.0, Color.FromArgb(45, primary.R, primary.G, primary.B))),
            IcEffectType.DualGradient => MakePreviewGradient((0.0, primary), (1.0, secondary)),
            IcEffectType.Sunset => MakeHexGradient("#FF6B35", "#FF2E93", "#FFD166"),
            IcEffectType.Aurora => MakeHexGradient("#00F5A0", "#00D9F5", "#4D6BFF"),
            IcEffectType.Cyberpunk => MakeHexGradient("#FF2A85", "#8B5CF6", "#00E5FF"),
            IcEffectType.Fire => MakeHexGradient("#FF3D00", "#FF9100", "#FFD600"),
            IcEffectType.Ocean => MakeHexGradient("#0F4C81", "#00B4D8", "#48CAE4"),
            IcEffectType.Sakura => MakeHexGradient("#FF9EBB", "#FFF0F5", "#C4B5FD"),
            IcEffectType.Forest => MakeHexGradient("#10B981", "#34D399", "#A3E635"),
            IcEffectType.Pastel => MakeHexGradient("#FBCFE8", "#DDD6FE", "#BAE6FD"),
            IcEffectType.Comet => MakePreviewGradient((0.0, darkTrack), (0.45, darkTrack), (0.76, primary), (0.93, Colors.White), (1.0, darkTrack)),
            IcEffectType.Starlight => MakePreviewGradient((0.0, ParseMediaColor("#141936")), (0.28, ParseMediaColor("#6366F1")), (0.34, ParseMediaColor("#EEF2FF")), (0.44, ParseMediaColor("#141936")), (0.72, ParseMediaColor("#C7D2FE")), (1.0, ParseMediaColor("#141936"))),
            IcEffectType.Lava => MakeHexGradient("#E11D48", "#F97316", "#BE123C"),
            IcEffectType.Kaleidoscope => MakeHexGradient("#FF007A", "#00E5FF", "#A855F7", "#FACC15", "#00FF94"),
            IcEffectType.Plasma => MakeHexGradient("#7320FF", "#FF1894", "#00F0FF", "#6366F1"),
            IcEffectType.WarmEmbers => MakeHexGradient("#731404", "#E13408", "#FF8A12", "#FFD660"),
            IcEffectType.AuroraPulse => MakeHexGradient("#181E70", "#10F5A5", "#00C6FF", "#9448FF"),
            _ => MakePreviewGradient((0.0, primary), (1.0, secondary))
        };
    }

    private Brush GetStrobePreviewBrush(StrobeMode mode)
    {
        var cfg = _manager.Config;
        var c1 = ParseMediaColor(cfg.StrobeColor1Hex);
        var c2 = ParseMediaColor(cfg.StrobeColor2Hex);
        var darkTrack = _isLightTheme ? Color.FromRgb(48, 45, 60) : Color.FromRgb(26, 24, 34);

        return mode switch
        {
            StrobeMode.ClassicWhite => MakePreviewGradient((0.0, darkTrack), (0.24, Colors.White), (0.34, darkTrack), (0.68, Colors.White), (0.78, darkTrack), (1.0, darkTrack)),
            StrobeMode.SingleColor => MakePreviewGradient((0.0, darkTrack), (0.26, c1), (0.38, darkTrack), (0.72, c1), (0.84, darkTrack)),
            StrobeMode.Police => MakePreviewGradient((0.0, ParseMediaColor("#EF4444")), (0.44, ParseMediaColor("#EF4444")), (0.50, darkTrack), (0.56, ParseMediaColor("#2563EB")), (1.0, ParseMediaColor("#3B82F6"))),
            StrobeMode.RainbowStrobe => MakeHexGradient("#FF2E63", "#FACC15", "#22C55E", "#06B6D4", "#A855F7"),
            StrobeMode.DualNeon => MakePreviewGradient((0.0, c1), (0.46, c1), (0.54, c2), (1.0, c2)),
            StrobeMode.Lightning => MakePreviewGradient((0.0, ParseMediaColor("#0F172A")), (0.42, ParseMediaColor("#1E3A5F")), (0.54, ParseMediaColor("#E0F2FE")), (0.58, Colors.White), (0.68, ParseMediaColor("#38BDF8")), (1.0, ParseMediaColor("#0F172A"))),
            StrobeMode.NetworkChase => MakePreviewGradient((0.0, darkTrack), (0.18, c1), (0.32, darkTrack), (0.64, c2), (0.78, darkTrack)),
            StrobeMode.DoublePulse => MakePreviewGradient((0.0, darkTrack), (0.18, c1), (0.28, darkTrack), (0.40, c1), (0.52, darkTrack), (1.0, darkTrack)),
            StrobeMode.MusicRainbow => MakeHexGradient("#FF2E63", "#FF9F1C", "#00E5FF", "#8B5CF6", "#EC4899"),
            StrobeMode.MusicCustomColor => MakePreviewGradient((0.0, Color.FromArgb(70, c1.R, c1.G, c1.B)), (0.5, c1), (1.0, c2)),
            _ => MakePreviewGradient((0.0, c1), (1.0, c2))
        };
    }

    private Brush GetMusicModePreviewBrush(MusicSyncMode mode)
    {
        var a = _manager.Config.AudioSettings;
        var baseCol = ParseMediaColor(a.BaseColorHex);
        var peakCol = ParseMediaColor(a.PeakColorHex);
        var darkTrack = _isLightTheme ? Color.FromRgb(48, 45, 60) : Color.FromRgb(26, 24, 34);

        return mode switch
        {
            MusicSyncMode.SmoothWave => MakeHexGradient("#3B82F6", "#8B5CF6", "#EC4899", "#06B6D4"),
            MusicSyncMode.WarmLounge => MakeHexGradient("#B45309", "#F59E0B", "#FB923C", "#FDE68A"),
            MusicSyncMode.MusicAurora => MakeHexGradient("#10B981", "#06B6D4", "#8B5CF6"),
            MusicSyncMode.VelvetSpectrum => MakeHexGradient("#7C3AED", "#EC4899", "#38BDF8"),
            MusicSyncMode.NeonLounge => MakeHexGradient("#FF2A85", "#A855F7", "#00E5FF"),
            MusicSyncMode.TrackBreathing => MakePreviewGradient((0.0, Color.FromArgb(55, baseCol.R, baseCol.G, baseCol.B)), (0.5, baseCol), (1.0, Color.FromArgb(55, baseCol.R, baseCol.G, baseCol.B))),
            MusicSyncMode.SmoothBeatColorGlide => MakeHexGradient("#F43F5E", "#F59E0B", "#10B981", "#3B82F6", "#A855F7"),
            MusicSyncMode.SoftBeatAccent => MakePreviewGradient((0.0, baseCol), (0.65, baseCol), (1.0, peakCol)),
            MusicSyncMode.SpectrumRgb => MakePreviewGradient((0.0, baseCol), (0.46, baseCol), (0.54, peakCol), (1.0, peakCol)),
            MusicSyncMode.NetworkBands => MakePreviewGradient((0.0, baseCol), (0.5, ParseMediaColor("#A855F7")), (1.0, peakCol)),
            MusicSyncMode.BeatRainbow => MakeHexGradient("#FF2E63", "#FACC15", "#22C55E", "#00E5FF", "#A855F7"),
            MusicSyncMode.BassPulse => MakePreviewGradient((0.0, darkTrack), (0.35, baseCol), (0.65, peakCol), (1.0, darkTrack)),
            MusicSyncMode.DeepBassPump => MakeHexGradient("#450A0A", "#DC2626", "#9333EA", "#1E1B4B"),
            MusicSyncMode.BeatStrobe => MakePreviewGradient((0.0, darkTrack), (0.40, Colors.White), (0.62, peakCol), (1.0, darkTrack)),
            _ => MakePreviewGradient((0.0, baseCol), (1.0, peakCol))
        };
    }

    private static Brush GetMusicFeelPreviewBrush(MusicFeelPreset preset) => preset switch
    {
        MusicFeelPreset.CozySmooth => MakeHexGradient("#F59E0B", "#FBBF24", "#FB923C"),
        MusicFeelPreset.BalancedPretty => MakeHexGradient("#38BDF8", "#8B5CF6", "#EC4899"),
        MusicFeelPreset.EnergeticParty => MakeHexGradient("#FF2E63", "#FF9F1C", "#00E5FF"),
        MusicFeelPreset.BassHeavy => MakeHexGradient("#DC2626", "#7C3AED"),
        MusicFeelPreset.SharpClub => MakeHexGradient("#E2E8F0", "#A855F7", "#06B6D4"),
        _ => MakeHexGradient("#8B5CF6", "#06B6D4")
    };

    private void RefreshDynamicEffectPreviews()
    {
        foreach (var kv in _icPreviewBars)
            kv.Value.Background = GetIcEffectPreviewBrush(kv.Key);
        foreach (var kv in _strobePreviewBars)
            kv.Value.Background = GetStrobePreviewBrush(kv.Key);
        foreach (var kv in _musicPreviewBars)
            kv.Value.Background = GetMusicModePreviewBrush(kv.Key);
        if (SymphonyDiyCard?.Visibility == Visibility.Visible)
            RebuildSymphonyDiyPresetsPanel();
    }

    private ToggleButton CreateModeCardButton(
        string title,
        string description,
        Thickness? padding = null,
        string? badgeText = null,
        Brush? previewBrush = null,
        Action<Border>? onPreviewBarCreated = null,
        bool compact = false)
    {
        string cleanTitle = StripLeadingEmoji(title);
        var content = new StackPanel();

        if (previewBrush != null)
        {
            var previewBar = new Border
            {
                Height = compact ? 3 : 4,
                CornerRadius = new CornerRadius(compact ? 1.5 : 2),
                Background = previewBrush,
                Margin = new Thickness(0, 0, 0, compact ? 6 : 8),
                Opacity = 0.94
            };
            content.Children.Add(previewBar);
            onPreviewBarCreated?.Invoke(previewBar);
        }

        if (!string.IsNullOrWhiteSpace(badgeText))
        {
            var titleRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = cleanTitle,
                FontWeight = FontWeights.SemiBold,
                FontSize = compact ? 11.5 : 12.2,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            var badge = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.SetResourceReference(Border.BackgroundProperty, "AudioPillActiveBgBrush");
            badge.SetResourceReference(Border.BorderBrushProperty, "AudioPillActiveBorderBrush");
            badge.BorderThickness = new Thickness(0.8);
            var badgeLabel = new TextBlock
            {
                Text = badgeText,
                FontSize = 9.8,
                FontWeight = FontWeights.SemiBold
            };
            badgeLabel.SetResourceReference(TextBlock.ForegroundProperty, "AccentBlueBrush");
            badge.Child = badgeLabel;
            titleRow.Children.Add(badge);
            content.Children.Add(titleRow);
        }
        else
        {
            content.Children.Add(new TextBlock
            {
                Text = cleanTitle,
                FontWeight = FontWeights.SemiBold,
                FontSize = compact ? 11.5 : 12.2,
                TextWrapping = TextWrapping.Wrap
            });
        }

        var descBlock = new TextBlock
        {
            Text = description,
            FontSize = compact ? 10.2 : 10.8,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, compact ? 2 : 3, 0, 0)
        };
        descBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        content.Children.Add(descBlock);

        var toggle = new ToggleButton
        {
            Content = content,
            Padding = padding ?? (compact ? new Thickness(10, 7, 10, 7) : new Thickness(13, 10, 13, 10)),
            Margin = new Thickness(0)
        };
        toggle.SetResourceReference(FrameworkElement.StyleProperty, "SwissModeCardToggle");
        return toggle;
    }

    private void BuildIcEffectButtons()
    {
        IcEffectsButtonsPanel.Children.Clear();
        _icEffectButtons.Clear();
        _icPreviewBars.Clear();

        foreach (var effect in Enum.GetValues<IcEffectType>())
        {
            var capturedEffect = effect;
            var btn = CreateModeCardButton(
                effect.ToDisplayName(),
                effect.ToDescription(),
                previewBrush: GetIcEffectPreviewBrush(effect),
                onPreviewBarCreated: bar => _icPreviewBars[capturedEffect] = bar);
            btn.Click += (_, _) =>
            {
                _manager.Config.IcEffect = capturedEffect;
                _manager.SetControlMode(ControlMode.IcEffect);
                _suppressUiEvents = true;
                foreach (var kv in _icEffectButtons)
                    kv.Value.IsChecked = kv.Key == capturedEffect;
                _suppressUiEvents = false;
                SyncHeaderModeTabsHighlight();
                UpdateActiveModePanel();
            };
            _icEffectButtons[effect] = btn;
            IcEffectsButtonsPanel.Children.Add(btn);
        }
    }

    private void BuildStrobeModeButtons()
    {
        StrobeNormalModesPanel.Children.Clear();
        StrobeMusicModesPanel.Children.Clear();
        _strobeModeButtons.Clear();
        _strobePreviewBars.Clear();

        foreach (var mode in Enum.GetValues<StrobeMode>())
        {
            var capturedMode = mode;
            bool isMusic = mode.IsMusicStrobe();
            string rawTitle = StripLeadingEmoji(mode.ToDisplayName());
            if (isMusic)
            {
                if (rawTitle.StartsWith("Под музыку:", StringComparison.OrdinalIgnoreCase))
                    rawTitle = rawTitle["Под музыку:".Length..].Trim();
                else if (rawTitle.StartsWith("Music:", StringComparison.OrdinalIgnoreCase))
                    rawTitle = rawTitle["Music:".Length..].Trim();

                if (rawTitle.Length > 0)
                    rawTitle = char.ToUpper(rawTitle[0]) + rawTitle[1..];
            }

            string? musicBadge = isMusic ? L("♫ Под музыку", "♫ Music") : null;
            var btn = CreateModeCardButton(
                rawTitle,
                mode.ToDescription(),
                badgeText: musicBadge,
                previewBrush: GetStrobePreviewBrush(mode),
                onPreviewBarCreated: bar => _strobePreviewBars[capturedMode] = bar);
            btn.Click += (_, _) => SelectStrobeMode(capturedMode);
            _strobeModeButtons[mode] = btn;

            if (isMusic)
                StrobeMusicModesPanel.Children.Add(btn);
            else
                StrobeNormalModesPanel.Children.Add(btn);
        }
    }

    private void SelectStrobeMode(StrobeMode mode)
    {
        _manager.Config.StrobeMode = mode;
        _manager.SetControlMode(ControlMode.Strobe);
        _suppressUiEvents = true;
        foreach (var kv in _strobeModeButtons)
            kv.Value.IsChecked = kv.Key == mode;
        _suppressUiEvents = false;
        SyncHeaderModeTabsHighlight();
        UpdateActiveModePanel(allowWakeAnimation: true);
        UpdateAudioStatusBadges();
    }

    private void BuildMusicFeelPresets()
    {
        MusicFeelPresetsPanel.Children.Clear();
        _feelPresetButtons.Clear();

        foreach (var preset in Enum.GetValues<MusicFeelPreset>())
        {
            var capturedPreset = preset;
            string shortDesc = preset switch
            {
                MusicFeelPreset.CozySmooth => L("Плавно, без вспышек", "Smooth, no flashes"),
                MusicFeelPreset.BalancedPretty => L("Волны и мягкий ритм", "Waves & gentle rhythm"),
                MusicFeelPreset.EnergeticParty => L("Бодрый бит и цвет", "Lively beat & color"),
                MusicFeelPreset.BassHeavy => L("От низкого баса", "Deep sub-bass only"),
                MusicFeelPreset.SharpClub => L("Чётко под удары", "Crisp beat flashes"),
                _ => preset.ToDescription()
            };
            var btn = CreateModeCardButton(
                preset.ToDisplayName(),
                shortDesc,
                previewBrush: GetMusicFeelPreviewBrush(preset),
                compact: true);
            btn.ToolTip = preset.ToDescription();
            btn.Click += (_, _) => ApplyMusicFeelPreset(capturedPreset);
            _feelPresetButtons[preset] = btn;
            MusicFeelPresetsPanel.Children.Add(btn);
        }
    }

    private void ApplyMusicFeelPreset(MusicFeelPreset preset)
    {
        var a = _manager.Config.AudioSettings;
        a.FeelPreset = preset;

        switch (preset)
        {
            case MusicFeelPreset.CozySmooth:
                a.TransitionSmoothness = 0.88;
                a.BeatSensitivity = 0.35;
                a.BeatDecay = 0.85;
                a.MinIdleBrightness = 0.35;
                if (!a.Mode.IsSmoothMode())
                    a.Mode = MusicSyncMode.WarmLounge;
                break;

            case MusicFeelPreset.BalancedPretty:
                a.TransitionSmoothness = 0.68;
                a.BeatSensitivity = 0.58;
                a.BeatDecay = 0.65;
                a.MinIdleBrightness = 0.22;
                break;

            case MusicFeelPreset.EnergeticParty:
                a.TransitionSmoothness = 0.40;
                a.BeatSensitivity = 0.72;
                a.BeatDecay = 0.45;
                a.MinIdleBrightness = 0.14;
                break;

            case MusicFeelPreset.BassHeavy:
                a.TransitionSmoothness = 0.24;
                a.BeatSensitivity = 0.76;
                a.BeatDecay = 0.44;
                a.MinIdleBrightness = 0.06;
                if (a.Mode.IsSmoothMode())
                    a.Mode = MusicSyncMode.DeepBassPump;
                break;

            case MusicFeelPreset.SharpClub:
                a.TransitionSmoothness = 0.08;
                a.BeatSensitivity = 0.80;
                a.BeatDecay = 0.20;
                a.MinIdleBrightness = 0.04;
                break;
        }

        _suppressUiEvents = true;
        TransitionSmoothSlider.Value = Math.Clamp(a.TransitionSmoothness * 100.0, 0, 95);
        BeatSensitivitySlider.Value = Math.Clamp(a.BeatSensitivity * 100.0, 10, 100);
        IdleBrightnessSlider.Value = Math.Clamp(a.MinIdleBrightness * 100.0, 0, 50);
        UpdateAudioSliderLabels();
        foreach (var kv in _feelPresetButtons)
            kv.Value.IsChecked = kv.Key == preset;
        foreach (var kv in _musicModeButtons)
            kv.Value.IsChecked = kv.Key == a.Mode;
        _suppressUiEvents = false;

        _manager.NotifyInteractiveChange(resetSmoothing: true, saveDebounced: true);
    }

    private void BuildMusicModeButtons()
    {
        SmoothMusicModesPanel.Children.Clear();
        BeatMusicModesPanel.Children.Clear();
        _musicModeButtons.Clear();
        _musicPreviewBars.Clear();

        foreach (var mode in Enum.GetValues<MusicSyncMode>())
        {
            var capturedMode = mode;
            string description = mode == MusicSyncMode.NetworkBands
                ? "Каждый удар по очереди перебегает с одной ленты на следующую"
                : mode.ToDescription();

            var btn = CreateModeCardButton(
                mode.ToDisplayName(),
                description,
                new Thickness(12, 9, 12, 9),
                previewBrush: GetMusicModePreviewBrush(mode),
                onPreviewBarCreated: bar => _musicPreviewBars[capturedMode] = bar);
            btn.Click += (_, _) =>
            {
                _manager.Config.AudioSettings.Mode = capturedMode;
                _manager.SetControlMode(ControlMode.MusicSync);
                _suppressUiEvents = true;
                foreach (var kv in _musicModeButtons)
                    kv.Value.IsChecked = kv.Key == capturedMode;
                _suppressUiEvents = false;
                SyncHeaderModeTabsHighlight();
                UpdateActiveModePanel(allowWakeAnimation: true);
            };
            _musicModeButtons[mode] = btn;

            if (mode.IsSmoothMode())
                SmoothMusicModesPanel.Children.Add(btn);
            else
                BeatMusicModesPanel.Children.Add(btn);
        }
    }

    private static readonly (string Name, string[] Hexes)[] SymphonyDiyPresets =
    {
        ("Киберпанк", new[] { "#FF0080", "#8B5CF6", "#00E5FF", "#FF1E8E", "#7C3AED", "#00F0FF" }),
        ("Закат", new[] { "#FF3D00", "#FF6B35", "#FF2E93", "#FFD166", "#FF7849", "#D946EF" }),
        ("Радуга", new[] { "#FF0000", "#FF8800", "#FFEE00", "#00E676", "#00B4FF", "#8B5CF6" }),
        ("Северное сияние", new[] { "#10F5A5", "#00C6FF", "#4D6BFF", "#9448FF", "#00E5C4", "#2563EB" }),
        ("Мои цвета", Array.Empty<string>())
    };

    private void BuildHardwareModeButtons()
    {
        HardwareModesPanel.Children.Clear();

        var realStrips = _manager.Config.Strips
            .Where(s => !s.IsVirtual)
            .Select(s => (Strip: s, Caps: StripDriverRegistry.Resolve(s), Connected: _bleTransport.IsConnected(s.Id)))
            .ToList();

        var symphonyStrips = realStrips.Where(x => x.Caps.SupportsSceneDiyFlow).ToList();
        var banlanStrips = realStrips.Where(x => x.Caps.ProtocolId == StripProtocol.BanlanX).ToList();
        var primary = symphonyStrips.FirstOrDefault(x => x.Connected) is { Strip: not null } symConn
            ? symConn
            : (symphonyStrips.FirstOrDefault() is { Strip: not null } symAny
                ? symAny
                : (realStrips.FirstOrDefault(x => x.Connected) is { Strip: not null } anyConn
                    ? anyConn
                    : realStrips.FirstOrDefault()));

        bool hasHardwareCaps = realStrips.Any(x => x.Caps.SupportsHardwareModes);
        if (HardwareExpander != null)
            HardwareExpander.Visibility = hasHardwareCaps || realStrips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool isSymphony = symphonyStrips.Count > 0;
        bool supportsSpeed = realStrips.Count == 0 || realStrips.Any(x => x.Caps.SupportsHardwareSpeed);

        if (HardwareSpeedRow != null)
            HardwareSpeedRow.Visibility = supportsSpeed ? Visibility.Visible : Visibility.Collapsed;
        if (SymphonyRoadPresetsSection != null)
            SymphonyRoadPresetsSection.Visibility = isSymphony ? Visibility.Visible : Visibility.Collapsed;
        if (SymphonyCategoryPanel != null)
            SymphonyCategoryPanel.Visibility = isSymphony ? Visibility.Visible : Visibility.Collapsed;
        if (SymphonyTuningPanel != null)
            SymphonyTuningPanel.Visibility = isSymphony ? Visibility.Visible : Visibility.Collapsed;
        if (SymphonyDiyCard != null)
            SymphonyDiyCard.Visibility = isSymphony ? Visibility.Visible : Visibility.Collapsed;
        if (HardwareLengthRow != null)
            HardwareLengthRow.Visibility = banlanStrips.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (isSymphony)
        {
            string symNames = string.Join(", ", symphonyStrips.Select(x => x.Strip.Name));
            var otherBasic = realStrips.Where(x => !x.Caps.SupportsSceneDiyFlow).Select(x => x.Strip.Name).ToList();
            string otherNote = otherBasic.Count > 0
                ? L($"  •  Остальные ленты ({string.Join(", ", otherBasic)}) продолжают синхронную работу сети",
                    $"  •  Other strips ({string.Join(", ", otherBasic)}) stay synced with PC modes")
                : string.Empty;
            HardwareModesHintText.Text = L(
                $"Применяется к чипу {symNames} (Symphony RGBIC • 234 эффекта){otherNote}",
                $"Targets chip {symNames} (Symphony RGBIC • 234 effects){otherNote}");

            if (SymphonyTargetsBadgeText != null)
                SymphonyTargetsBadgeText.Text = $"{symNames} • RGBIC";

            RebuildSymphonyRoadPresetsPanel();
            RebuildSymphonyCategoryChips();
            RebuildSymphonyDiyPresetsPanel();

            var effects = MelkSymphonyProtocol.GetEffectsByCategory(_selectedSymphonyCategory);
            foreach (var fx in effects)
            {
                byte modeIndex = fx.ModeIndex;
                var btn = new Button
                {
                    Content = $"#{modeIndex} {fx.Name}",
                    Style = (Style)FindResource("DarkButton"),
                    Padding = new Thickness(10, 5, 10, 5),
                    FontSize = 11.2,
                    Margin = new Thickness(0, 0, 6, 6),
                    ToolTip = $"{fx.Category} • Symphony режим #{modeIndex} ({symNames})"
                };
                btn.Click += async (_, _) =>
                {
                    if (SymphonyDirectModeSlider != null)
                        SymphonyDirectModeSlider.Value = modeIndex;
                    byte spd = (byte)Math.Clamp(Math.Round(HardwareSpeedSlider?.Value ?? 60.0), 0, 100);
                    await _manager.SendHardwareEffectAsync(modeIndex, symphonyOnly: true, speed0To100: spd);
                };
                HardwareModesPanel.Children.Add(btn);
            }
            return;
        }

        StripProtocol proto = primary.Strip != null ? primary.Caps.ProtocolId : StripProtocol.ElkBledom;
        string targetLabel = realStrips.Count > 0
            ? string.Join(", ", realStrips.Where(x => x.Caps.SupportsHardwareModes).Select(x => x.Strip.Name))
            : proto.ToShortName();
        HardwareModesHintText.Text = $"Встроенные режимы ({(primary.Strip != null ? primary.Caps.DriverName : proto.ToShortName())}) • Применяется к: {targetLabel}";

        var modes = BleProtocolEncoder.GetHardwareModes(proto);
        foreach (var mode in modes)
        {
            var btn = new Button
            {
                Content = mode.Name,
                Style = (Style)FindResource(mode.IsMusicMode ? "AccentButton" : "DarkButton"),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 11.2,
                Margin = new Thickness(0, 0, 6, 6)
            };
            byte modeByte = mode.ModeByte;
            btn.Click += async (_, _) => await _manager.SendHardwareEffectAsync(modeByte);
            HardwareModesPanel.Children.Add(btn);
        }
    }

    private void RebuildSymphonyRoadPresetsPanel()
    {
        if (SymphonyRoadPresetsPanel == null) return;
        SymphonyRoadPresetsPanel.Children.Clear();

        foreach (var preset in MelkSymphonyProtocol.CuratedRoadPresets)
        {
            var captured = preset;
            var btn = new Button
            {
                Content = captured.DisplayName,
                Style = (Style)FindResource(captured.IsSceneDiyFlow ? "AccentButton" : "DarkButton"),
                Padding = new Thickness(11, 5, 11, 5),
                FontSize = 11.2,
                Margin = new Thickness(0, 0, 6, 6),
                ToolTip = captured.DisplayDescription
            };
            btn.Click += async (_, _) =>
            {
                byte spd = (byte)Math.Clamp(Math.Round(HardwareSpeedSlider?.Value ?? captured.RecommendedSpeed), 10, 100);
                if (captured.IsSceneDiyFlow)
                {
                    var palette = ResolveSelectedSymphonyDiyPalette();
                    var (sent, pkts) = await _manager.SendSymphonySceneDiyAsync(
                        palette,
                        MelkSymphonyProtocol.SceneDiyModeFlow,
                        gradient: SymphonyDiyGradientToggle?.IsChecked != false,
                        speed: spd);
                    if (SymphonyDiyStatusText != null)
                        SymphonyDiyStatusText.Text = sent > 0
                            ? $"Дорога запущена ({pkts} пакетов • {sent} лент.)"
                            : "Нет подключённой MELK-OA10 в активной сети";
                }
                else
                {
                    if (SymphonyDirectModeSlider != null)
                        SymphonyDirectModeSlider.Value = captured.ModeIndex;
                    await _manager.SendHardwareEffectAsync(captured.ModeIndex, symphonyOnly: true, speed0To100: spd);
                }
            };
            SymphonyRoadPresetsPanel.Children.Add(btn);
        }
    }

    private void RebuildSymphonyCategoryChips()
    {
        if (SymphonyCategoryPanel == null) return;
        SymphonyCategoryPanel.Children.Clear();

        foreach (string cat in MelkSymphonyProtocol.Categories)
        {
            string capturedCat = cat;
            var chip = new ToggleButton
            {
                Content = MelkSymphonyProtocol.GetLocalizedCategoryName(cat),
                Style = (Style)FindResource("SidebarGroupChipToggle"),
                IsChecked = string.Equals(_selectedSymphonyCategory, cat, StringComparison.OrdinalIgnoreCase),
                Margin = new Thickness(0, 0, 5, 5)
            };
            chip.Click += (_, _) =>
            {
                _selectedSymphonyCategory = capturedCat;
                BuildHardwareModeButtons();
            };
            SymphonyCategoryPanel.Children.Add(chip);
        }
    }

    private void RebuildSymphonyDiyPresetsPanel()
    {
        if (SymphonyDiyPresetsPanel == null) return;
        SymphonyDiyPresetsPanel.Children.Clear();

        var cfg = _manager.Config;
        foreach (var (name, hexes) in SymphonyDiyPresets)
        {
            string capturedName = name;
            Brush swatchBrush = hexes.Length > 0
                ? MakeHexGradient(hexes)
                : MakeHexGradient(cfg.StaticColorHex, cfg.SecondaryColorHex, cfg.StaticColorHex);

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new Border
            {
                Width = 22,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = swatchBrush,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            row.Children.Add(new TextBlock
            {
                Text = name switch
                {
                    "Киберпанк" => L("Киберпанк", "Cyberpunk"),
                    "Закат" => L("Закат", "Sunset"),
                    "Радуга" => L("Радуга", "Rainbow"),
                    "Северное сияние" => L("Северное сияние", "Aurora"),
                    "Мои цвета" => L("Мои цвета", "My Colors"),
                    _ => name
                },
                VerticalAlignment = VerticalAlignment.Center
            });

            var chip = new ToggleButton
            {
                Content = row,
                Style = (Style)FindResource("SidebarGroupChipToggle"),
                IsChecked = string.Equals(_selectedSymphonyDiyPreset, name, StringComparison.OrdinalIgnoreCase),
                Margin = new Thickness(0, 0, 6, 6)
            };
            chip.Click += (_, _) =>
            {
                _selectedSymphonyDiyPreset = capturedName;
                RebuildSymphonyDiyPresetsPanel();
            };
            SymphonyDiyPresetsPanel.Children.Add(chip);
        }
    }

    private IReadOnlyList<RgbColor> ResolveSelectedSymphonyDiyPalette()
    {
        var found = SymphonyDiyPresets.FirstOrDefault(p =>
            string.Equals(p.Name, _selectedSymphonyDiyPreset, StringComparison.OrdinalIgnoreCase));

        if (found.Hexes != null && found.Hexes.Length > 0)
        {
            return found.Hexes
                .Select(h => RgbColor.FromHexOrDefault(h, RgbColor.White))
                .ToArray();
        }

        // "Мои цвета": smooth 6-point blend between current Primary and Secondary colors
        var c1 = RgbColor.FromHexOrDefault(_manager.Config.StaticColorHex, new RgbColor(124, 58, 237));
        var c2 = RgbColor.FromHexOrDefault(_manager.Config.SecondaryColorHex, new RgbColor(6, 182, 212));
        return new[]
        {
            c1,
            RgbColor.Lerp(c1, c2, 0.35),
            RgbColor.Lerp(c1, c2, 0.70),
            c2,
            RgbColor.Lerp(c2, c1, 0.45),
            c1
        };
    }

    private void RefreshNetworkUi()
    {
        RebuildGroupsPanel();
        RebuildStripsListPanel();
        RebuildPresetsPanel();
        BuildHardwareModeButtons();
        RefreshHexLabTargets();

        var activeStrips = _manager.GetStripsInActiveGroup();
        int syncCount = activeStrips.Count(s => s.IsEnabledInSync);

        UpdateCombinedStatusBadge();
        UpdateSyncCountBadge(activeStrips.Count, syncCount);
    }

    private void UpdateSyncCountBadge(int groupTotal, int syncEnabledCount)
    {
        if (SyncCountText != null)
            SyncCountText.Text = groupTotal.ToString();
        if (SyncCountBadge != null)
            SyncCountBadge.ToolTip = $"В группе: {groupTotal} • Участвуют в синхронной сети: {syncEnabledCount}";
    }

    private static string GetShortStripStateLabel(StripConnectionState state) => state switch
    {
        StripConnectionState.Connected => L("Подключена", "Connected"),
        StripConnectionState.Connecting => L("Подключение…", "Connecting…"),
        StripConnectionState.VirtualReady => L("Виртуальная", "Virtual"),
        StripConnectionState.Error => L("Ошибка связи", "Connection error"),
        _ => L("Отключена", "Disconnected")
    };

    private static void ApplyStripConnectButtonVisual(Button btn, bool isConnected)
    {
        btn.Tag = isConnected ? "Connected" : "Disconnected";
        btn.ToolTip = isConnected ? L("Отключить Bluetooth", "Disconnect Bluetooth") : L("Подключить по Bluetooth", "Connect via Bluetooth");

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = new System.Windows.Shapes.Path
        {
            // Power/Link clean vector glyph
            Data = Geometry.Parse(isConnected
                ? "M12,3 V11 M7.05,6.05 A7,7 0 1 0 16.95,6.05"
                : "M12,3 V11 M7.05,6.05 A7,7 0 1 0 16.95,6.05"),
            Width = 13,
            Height = 13,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.85,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            VerticalAlignment = VerticalAlignment.Center
        };
        icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1)
        });
        row.Children.Add(icon);

        if (!isConnected)
        {
            row.Children.Add(new TextBlock
            {
                Text = L("Подключить", "Connect"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 0, 0)
            });
        }

        btn.Content = row;
    }

    private void RebuildGroupsPanel()
    {
        GroupsPanel.Children.Clear();

        void AddChip(string name, string displayLabel, bool canDelete)
        {
            int count = string.Equals(name, StripNetworkManager.AllGroupsName, StringComparison.OrdinalIgnoreCase)
                ? _manager.Config.Strips.Count
                : _manager.Config.Strips.Count(s => string.Equals(s.GroupName, name, StringComparison.OrdinalIgnoreCase));

            var chip = new ToggleButton
            {
                Content = $"{displayLabel} · {count}",
                Style = (Style)FindResource("SidebarGroupChipToggle"),
                Margin = new Thickness(0, 0, 6, 6),
                ToolTip = canDelete
                    ? L("Клик — выбрать группу. Правый клик — удалить группу.", "Click to filter group. Right-click to delete.")
                    : L("Показать все ленты", "Show all strips"),
                IsChecked = string.Equals(_manager.Config.ActiveGroup, name, StringComparison.OrdinalIgnoreCase)
            };
            chip.Click += (_, _) => _manager.SetActiveGroup(name);
            if (canDelete && _manager.Config.Groups.Count > 1)
            {
                var menu = new ContextMenu { Style = (Style)FindResource("M3ContextMenu") };
                var delItem = new MenuItem { Header = L($"Удалить группу «{name}»", $"Delete group «{name}»"), Style = (Style)FindResource("M3MenuItem") };
                delItem.Click += (_, _) => _manager.RemoveGroup(name);
                menu.Items.Add(delItem);
                chip.ContextMenu = menu;
            }
            GroupsPanel.Children.Add(chip);
        }

        AddChip(StripNetworkManager.AllGroupsName, L("Все", "All"), canDelete: false);
        foreach (var group in _manager.Config.Groups)
            AddChip(group, group, canDelete: true);

        var addBtn = new Button
        {
            Content = L("+ Группа", "+ Group"),
            Style = (Style)FindResource("SidebarAddGroupButton"),
            Margin = new Thickness(0, 0, 0, 6),
            ToolTip = L("Создать новую группу лент", "Create a new strip group")
        };
        addBtn.Click += AddGroupBtn_Click;
        GroupsPanel.Children.Add(addBtn);
    }

    private void RebuildStripsListPanel()
    {
        StripsListPanel.Children.Clear();
        _stripPreviews.Clear();
        _stripStatusLabels.Clear();
        _stripStatusDots.Clear();
        _stripConnectButtons.Clear();

        var strips = _manager.GetStripsInActiveGroup();
        if (strips.Count == 0)
        {
            StripsListPanel.Children.Add(new TextBlock
            {
                Text = "В этой группе пока нет лент.\nНажмите «Найти ленты» или добавьте виртуальную ленту внизу.",
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 18, 6, 0),
                TextAlignment = TextAlignment.Center
            });
            return;
        }

        foreach (var strip in strips)
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(13, 11, 13, 9),
                Margin = new Thickness(0, 0, 0, 8)
            };
            card.SetResourceReference(Border.BackgroundProperty, "M3SurfaceContainerBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "M3OutlineVariantBrush");

            var stack = new StackPanel();

            // TOP: Name + Status/Group on left, Compact ToggleSwitch on right
            var headerDock = new DockPanel();

            var syncToggle = new ToggleButton
            {
                Style = (Style)FindResource("CompactToggleSwitch"),
                IsChecked = strip.IsEnabledInSync,
                ToolTip = "Участвует в синхронной сети (отмеченные ленты работают синхронно)",
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(10, 2, 0, 0)
            };
            DockPanel.SetDock(syncToggle, Dock.Right);
            string toggleStripId = strip.Id;
            int toggleLedCount = Math.Clamp(strip.LedCount, 4, 60);
            syncToggle.Checked += async (_, _) =>
            {
                await _manager.SetStripEnabledInSyncAsync(toggleStripId, true);
                var cur = _manager.GetStripsInActiveGroup();
                UpdateSyncCountBadge(cur.Count, cur.Count(s => s.IsEnabledInSync));
            };
            syncToggle.Unchecked += async (_, _) =>
            {
                if (_stripPreviews.TryGetValue(toggleStripId, out var stripPreview))
                    stripPreview.UpdateSegments(new RgbColor[toggleLedCount]);
                var cur = _manager.GetStripsInActiveGroup();
                UpdateSyncCountBadge(cur.Count, cur.Count(s => s.IsEnabledInSync && s.Id != toggleStripId));
                await _manager.SetStripEnabledInSyncAsync(toggleStripId, false);
                var after = _manager.GetStripsInActiveGroup();
                UpdateSyncCountBadge(after.Count, after.Count(s => s.IsEnabledInSync));
            };
            headerDock.Children.Add(syncToggle);

            var stripCaps = StripDriverRegistry.Resolve(strip);
            var titleStack = new StackPanel();
            var nameRow = new DockPanel();
            if (stripCaps.IsAddressableRgbic)
            {
                var rgbicBadge = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(5.5, 1, 5.5, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    BorderThickness = new Thickness(0.8),
                    ToolTip = $"{stripCaps.DriverName}\n{stripCaps.BuildCapabilitySummary()}"
                };
                rgbicBadge.SetResourceReference(Border.BackgroundProperty, "AudioPillActiveBgBrush");
                rgbicBadge.SetResourceReference(Border.BorderBrushProperty, "AudioPillActiveBorderBrush");
                var badgeTxt = new TextBlock
                {
                    Text = "RGBIC",
                    FontSize = 8.8,
                    FontWeight = FontWeights.Bold
                };
                badgeTxt.SetResourceReference(TextBlock.ForegroundProperty, "AccentBlueBrush");
                rgbicBadge.Child = badgeTxt;
                DockPanel.SetDock(rgbicBadge, Dock.Right);
                nameRow.Children.Add(rgbicBadge);
            }
            nameRow.Children.Add(new TextBlock
            {
                Text = strip.Name,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            titleStack.Children.Add(nameRow);

            var state = _manager.GetStripState(strip.Id);
            var statusRow = new WrapPanel { Margin = new Thickness(0, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center };

            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Margin = new Thickness(0, 0, 5, 0),
                Fill = GetStateBrush(state),
                VerticalAlignment = VerticalAlignment.Center
            };
            var statusLbl = new TextBlock
            {
                Text = GetShortStripStateLabel(state),
                FontSize = 11,
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var sep = new TextBlock
            {
                Text = " • ",
                FontSize = 11,
                Opacity = 0.55,
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };

            string capturedStripId = strip.Id;
            string currentStripGroup = strip.GroupName;
            var groupBtn = new Button
            {
                Content = $"{strip.GroupName} ▾",
                Style = (Style)FindResource("StripGroupTagButton"),
                ToolTip = "Сменить группу ленты",
                VerticalAlignment = VerticalAlignment.Center
            };
            groupBtn.Click += (_, _) =>
            {
                var groups = _manager.Config.Groups;
                if (groups.Count == 0) return;

                var menu = new ContextMenu
                {
                    Style = (Style)FindResource("M3ContextMenu"),
                    PlacementTarget = groupBtn,
                    Placement = PlacementMode.Bottom
                };
                foreach (var grp in groups)
                {
                    bool isCurrent = string.Equals(grp, currentStripGroup, StringComparison.OrdinalIgnoreCase);
                    var item = new MenuItem
                    {
                        Header = isCurrent ? $"✓  {grp}" : grp,
                        Style = (Style)FindResource("M3MenuItem"),
                        FontWeight = isCurrent ? FontWeights.Bold : FontWeights.Normal
                    };
                    string targetGrp = grp;
                    item.Click += (_, _) => _manager.SetStripGroup(capturedStripId, targetGrp);
                    menu.Items.Add(item);
                }
                menu.IsOpen = true;
            };

            statusRow.Children.Add(dot);
            statusRow.Children.Add(statusLbl);
            statusRow.Children.Add(sep);
            statusRow.Children.Add(groupBtn);
            titleStack.Children.Add(statusRow);

            headerDock.Children.Add(titleStack);
            stack.Children.Add(headerDock);

            // MIDDLE: Sleek borderless LED strip preview track
            var preview = new LedStripPreviewControl
            {
                Height = 14,
                ShowBorder = false,
                Margin = new Thickness(0, 9, 0, 7)
            };
            preview.SetLightTheme(_isLightTheme);
            stack.Children.Add(preview);

            // BOTTOM: Minimalist vector action icon bar
            var actions = new DockPanel();

            var quickRemoveBtn = new Button
            {
                Style = (Style)FindResource("StripCardDeleteButton"),
                ToolTip = "Удалить ленту"
            };
            var trashIcon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M3,6 H21 M8,6 V4 C8,3.4 8.4,3 9,3 H15 C15.6,3 16,3.4 16,4 V6 M19,6 L18,20 C18,20.6 17.5,21 17,21 H7 C6.5,21 6,20.6 6,20 L5,6 M10,11 V17 M14,11 V17"),
                Width = 13.5,
                Height = 13.5,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.65,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            trashIcon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1)
            });
            quickRemoveBtn.Content = trashIcon;
            DockPanel.SetDock(quickRemoveBtn, Dock.Right);
            quickRemoveBtn.Click += async (_, _) =>
            {
                var answer = MessageBox.Show(
                    $"Удалить ленту «{strip.Name}»?",
                    "Удалить ленту",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (answer == MessageBoxResult.Yes)
                    await _manager.RemoveStripAsync(strip.Id);
            };

            var leftActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!strip.IsVirtual)
            {
                bool isConnected = state == StripConnectionState.Connected;
                var connectBtn = new Button
                {
                    Style = (Style)FindResource("StripCardConnectButton"),
                    Margin = new Thickness(0, 0, 4, 0)
                };
                ApplyStripConnectButtonVisual(connectBtn, isConnected);
                connectBtn.Click += async (_, _) =>
                {
                    if (_bleTransport.IsConnected(strip.Id))
                        _manager.DisconnectStrip(strip.Id);
                    else
                        await _manager.ConnectStripAsync(strip.Id);
                };
                _stripConnectButtons[strip.Id] = connectBtn;
                leftActions.Children.Add(connectBtn);

                var flashBtn = new Button
                {
                    Style = (Style)FindResource("StripCardIconButton"),
                    Margin = new Thickness(0, 0, 4, 0),
                    ToolTip = "Мигнуть лентой для проверки"
                };
                var flashIcon = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M13,2 L4,14 H11 L10,22 L20,10 H13 Z"),
                    Width = 13.5,
                    Height = 13.5,
                    Stretch = Stretch.Uniform,
                    StrokeThickness = 1.7,
                    StrokeLineJoin = PenLineJoin.Round,
                    Fill = Brushes.Transparent
                };
                flashIcon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1)
                });
                flashBtn.Content = flashIcon;
                flashBtn.Click += async (_, _) => await _manager.FlashIdentifyStripAsync(strip.Id);
                leftActions.Children.Add(flashBtn);
            }

            var settingsBtn = new Button
            {
                Style = (Style)FindResource("StripCardIconButton"),
                ToolTip = "Настройки ленты (протокол, каналы, калибровка)"
            };
            var gearIcon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M4,6 H20 M4,12 H20 M4,18 H20 M9,4 V8 M15,10 V14 M11,16 V20"),
                Width = 14,
                Height = 14,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.75,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            gearIcon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1)
            });
            settingsBtn.Content = gearIcon;
            settingsBtn.Click += (_, _) =>
            {
                var dlg = new StripSettingsDialog(strip, _manager) { Owner = this, Icon = this.Icon };
                if (dlg.ShowDialog() == true)
                    RefreshNetworkUi();
            };
            leftActions.Children.Add(settingsBtn);

            actions.Children.Add(quickRemoveBtn);
            actions.Children.Add(leftActions);
            stack.Children.Add(actions);

            card.Child = stack;
            StripsListPanel.Children.Add(card);

            _stripPreviews[strip.Id] = preview;
            _stripStatusDots[strip.Id] = dot;
            _stripStatusLabels[strip.Id] = statusLbl;
        }
    }

    private void RebuildPresetsPanel()
    {
        PresetsPanel.Children.Clear();
        foreach (var preset in _manager.Config.Presets)
        {
            var c = RgbColor.FromHexOrDefault(preset.HexColor, new RgbColor(124, 58, 237));
            var chip = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(15),
                Padding = new Thickness(9, 4, 7, 4),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            chip.SetResourceReference(Border.BackgroundProperty, "BgElevatedBrush");
            chip.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 12,
                Height = 12,
                Fill = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            row.Children.Add(new TextBlock
            {
                Text = preset.Name,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            });

            var removeBtn = new TextBlock
            {
                Text = "×",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(3, 0, 2, 0),
                Opacity = 0.0,
                IsHitTestVisible = false,
                ToolTip = "Удалить цвет"
            };
            removeBtn.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _manager.RemoveColorPreset(preset);
            };
            row.Children.Add(removeBtn);

            chip.Child = row;
            chip.MouseEnter += (_, _) =>
            {
                removeBtn.IsHitTestVisible = true;
                removeBtn.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(120)));
            };
            chip.MouseLeave += (_, _) =>
            {
                removeBtn.IsHitTestVisible = false;
                removeBtn.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(120)));
            };
            chip.MouseLeftButtonUp += (_, _) => SetStaticColor(c, updatePicker: true);
            PresetsPanel.Children.Add(chip);
        }
    }

    private void OnStripStateChanged(string stripId, StripConnectionState state, string note)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_stripStatusDots.TryGetValue(stripId, out var dot))
                dot.Fill = GetStateBrush(state);

            if (_stripStatusLabels.TryGetValue(stripId, out var lbl))
                lbl.Text = GetShortStripStateLabel(state);

            if (_stripConnectButtons.TryGetValue(stripId, out var btn))
                ApplyStripConnectButtonVisual(btn, state == StripConnectionState.Connected);

            UpdateCombinedStatusBadge();

            if (state == StripConnectionState.Connected)
                BuildHardwareModeButtons();
            RefreshHexLabTargets();
        });
    }

    private Brush GetStateBrush(StripConnectionState state) => state switch
    {
        StripConnectionState.Connected => (Brush)FindResource("SuccessBrush"),
        StripConnectionState.VirtualReady => (Brush)FindResource("AccentCyanBrush"),
        StripConnectionState.Connecting => (Brush)FindResource("WarningBrush"),
        StripConnectionState.Error => (Brush)FindResource("DangerBrush"),
        _ => (Brush)FindResource("TextSecondaryBrush")
    };

    private void OnFrameUpdated(NetworkFrameSnapshot snapshot)
    {
        if (!_isWindowRenderingActive)
            return;

        long nowTick = Environment.TickCount64;
        // 30 FPS UI preview cadence keeps live animations crisp while halving WPF render-thread load (BLE stays 60 FPS)
        if (nowTick - _lastUiFrameTickMs < 33)
            return;

        // Single-flight guard prevents Dispatcher queue backlog if WPF is busy resizing/rendering
        if (Interlocked.CompareExchange(ref _uiFramePending, 1, 0) != 0)
            return;

        _lastUiFrameTickMs = nowTick;

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
        {
            try
            {
                if (!_isWindowRenderingActive)
                    return;

                var cfg = _manager.Config;
                bool isAudioMode = IsCurrentModeAudioDriven();

                if (isAudioMode)
                {
                    SpectrumVisualizer.UpdateFrame(snapshot.Audio);
                    UpdateMiniEqualizerBars(snapshot.Audio);
                }
                else
                {
                    UpdateCompactLightPreviewBar(snapshot);
                }

                UpdateBeatIndicatorCached(cfg, snapshot);

                int nextBpm = (snapshot.Audio.EstimatedBpm > 0 && isAudioMode) ? snapshot.Audio.EstimatedBpm : 0;
                if (nextBpm != _lastDisplayedBpm)
                {
                    _lastDisplayedBpm = nextBpm;
                    if (nextBpm > 0)
                    {
                        BpmBadge.Visibility = Visibility.Visible;
                        BpmText.Text = $"~{nextBpm} BPM";
                    }
                    else
                    {
                        BpmBadge.Visibility = Visibility.Collapsed;
                    }
                }

                var mc = snapshot.MasterPreviewColor;
                if (!_lastMasterSwatchColor.HasValue || _lastMasterSwatchColor.Value != mc)
                {
                    _lastMasterSwatchColor = mc;
                    var swatchBrush = new SolidColorBrush(Color.FromRgb(mc.R, mc.G, mc.B));
                    swatchBrush.Freeze();
                    MasterColorSwatch.Background = swatchBrush;
                }

                if (cfg.ControlMode is ControlMode.ScreenSync or ControlMode.ScreenMusicSync && ScreenPreviewBar != null)
                {
                    ScreenPreviewBar.UpdateSegments(snapshot.Screen.HorizontalPreview16);
                }

                if (cfg.ControlMode == ControlMode.DdpNetwork)
                {
                    if (DdpPreviewBar != null)
                    {
                        var ddpPixels = snapshot.Ddp.IsActive && snapshot.Ddp.Pixels.Length > 0
                            ? snapshot.Ddp.Pixels
                            : Array.Empty<RgbColor>();
                        if (ddpPixels.Length > 0)
                            DdpPreviewBar.UpdateSegments(ddpPixels);
                        else
                            DdpPreviewBar.UpdateSolid(RgbColor.Black, 16);
                    }
                    if (DdpStatsText != null)
                    {
                        string senderPart = string.IsNullOrWhiteSpace(_manager.DdpService.LastSender)
                            ? string.Empty
                            : $" • Источник: {_manager.DdpService.LastSender}";
                        string statsText = $"Пакетов: {_manager.DdpService.PacketsReceived} • Входной поток: {_manager.DdpService.IncomingFps} FPS • Пикселей: {snapshot.Ddp.Pixels.Length}{senderPart}";
                        if (!string.Equals(statsText, _lastDdpStatsText, StringComparison.Ordinal))
                        {
                            _lastDdpStatsText = statsText;
                            DdpStatsText.Text = statsText;
                        }
                    }
                }

                foreach (var kv in snapshot.StripFrames)
                {
                    if (_stripPreviews.TryGetValue(kv.Key, out var preview))
                        preview.UpdateSegments(kv.Value.SegmentColors);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _uiFramePending, 0);
            }
        });
    }

    private void UpdateBeatIndicatorCached(AppConfig cfg, NetworkFrameSnapshot snapshot)
    {
        bool visible = true;
        string bgKey = "BadgeBgBrush";
        string borderKey = "BorderSubtleBrush";
        string dotKey = "TextSecondaryBrush";
        string fgKey = "TextSecondaryBrush";
        string text = string.Empty;
        bool pulseLogo = false;

        if (cfg.ControlMode is ControlMode.StaticColor or ControlMode.IcEffect)
        {
            visible = false;
        }
        else if (cfg.ControlMode == ControlMode.Strobe)
        {
            if (cfg.StrobeMode.IsMusicStrobe())
            {
                bool beatHit = snapshot.Audio.BeatPulse > 0.35f;
                bgKey = beatHit ? "BeatActiveBgBrush" : "BadgeBgBrush";
                borderKey = beatHit ? "BeatActiveBorderBrush" : "BorderSubtleBrush";
                dotKey = beatHit ? "CtaFgBrush" : (snapshot.Audio.IsActiveAudio ? "WarningBrush" : "TextSecondaryBrush");
                fgKey = beatHit ? "CtaFgBrush" : "TextSecondaryBrush";
                text = beatHit ? L("Стробоскоп · удар", "Strobe · beat") : (snapshot.Audio.IsActiveAudio ? L("Стробоскоп под музыку", "Music strobe") : L("Ждём звук", "Waiting for audio"));
                pulseLogo = beatHit;
            }
            else
            {
                bgKey = "BeatActiveBgBrush";
                borderKey = "BeatActiveBorderBrush";
                dotKey = "CtaFgBrush";
                fgKey = "CtaFgBrush";
                text = L("Стробоскоп", "Strobe");
            }
        }
        else if (cfg.ControlMode == ControlMode.ScreenSync)
        {
            bgKey = "BeatActiveBgBrush";
            borderKey = "BeatActiveBorderBrush";
            dotKey = "CtaFgBrush";
            fgKey = "CtaFgBrush";
            text = _manager.ScreenService.IsCapturing ? L("Захват экрана", "Screen capture") : L("Экран на паузе", "Screen paused");
        }
        else if (cfg.ControlMode == ControlMode.ScreenMusicSync)
        {
            bool beatHit = snapshot.Audio.BeatPulse > 0.35f;
            bgKey = "BeatActiveBgBrush";
            borderKey = "BeatActiveBorderBrush";
            dotKey = "CtaFgBrush";
            fgKey = "CtaFgBrush";
            text = beatHit ? L("Экран + звук · удар", "Screen + Audio · beat") : L("Экран + звук", "Screen + Audio");
            pulseLogo = beatHit;
        }
        else if (cfg.ControlMode == ControlMode.DdpNetwork)
        {
            bool activeDdp = snapshot.Ddp.IsActive;
            bgKey = activeDdp ? "BeatActiveBgBrush" : "BadgeBgBrush";
            borderKey = activeDdp ? "BeatActiveBorderBrush" : "BorderSubtleBrush";
            dotKey = activeDdp ? "CtaFgBrush" : "WarningBrush";
            fgKey = activeDdp ? "CtaFgBrush" : "TextSecondaryBrush";
            text = activeDdp ? $"DDP · {_manager.DdpService.IncomingFps} fps" : L("Ждём DDP", "Waiting for DDP");
        }
        else if (snapshot.Audio.BeatPulse > 0.35f)
        {
            bgKey = "BeatActiveBgBrush";
            borderKey = "BeatActiveBorderBrush";
            dotKey = "CtaFgBrush";
            fgKey = "CtaFgBrush";
            text = L("Удар", "Beat");
            pulseLogo = true;
        }
        else
        {
            text = snapshot.Audio.IsActiveAudio ? L("Слушаем музыку", "Listening") : L("Ждём звук", "Waiting for audio");
        }

        if (pulseLogo)
            PulseLogoOnBeat();

        string sig = visible ? $"1|{bgKey}|{borderKey}|{dotKey}|{fgKey}|{text}" : "0";
        if (string.Equals(sig, _lastBeatUiSignature, StringComparison.Ordinal))
            return;
        _lastBeatUiSignature = sig;

        if (!visible)
        {
            BeatIndicatorPill.Visibility = Visibility.Collapsed;
            return;
        }

        BeatIndicatorPill.Visibility = Visibility.Visible;
        BeatIndicatorPill.Background = (Brush)FindResource(bgKey);
        BeatIndicatorPill.BorderBrush = (Brush)FindResource(borderKey);
        BeatDot.Fill = (Brush)FindResource(dotKey);
        BeatText.Text = text;
        BeatText.Foreground = (Brush)FindResource(fgKey);
    }

    private void UpdateCompactLightPreviewBar(NetworkFrameSnapshot snapshot)
    {
        if (CompactLightPreviewBar == null) return;

        RgbColor[]? segs = null;
        foreach (var frame in snapshot.StripFrames.Values)
        {
            if (frame.SegmentColors != null && frame.SegmentColors.Length > 0)
            {
                segs = frame.SegmentColors;
                break;
            }
        }

        var mc = snapshot.MasterPreviewColor;

        // Compute deterministic hash of rendered stops + master color so static/unchanged frames skip brush & DropShadowEffect redraws
        long hash = (mc.R << 16) | (mc.G << 8) | mc.B;
        if (segs != null && segs.Length >= 4)
        {
            const int stops = 6;
            for (int i = 0; i < stops; i++)
            {
                int idx = (int)Math.Round(i * (segs.Length - 1) / (double)(stops - 1));
                var c = segs[Math.Clamp(idx, 0, segs.Length - 1)];
                hash = unchecked(hash * 397L ^ ((c.R << 16) | (c.G << 8) | c.B));
            }
        }

        if (_hasCompactPreviewHash && hash == _lastCompactPreviewHash)
            return;

        _hasCompactPreviewHash = true;
        _lastCompactPreviewHash = hash;

        Color masterCol = Color.FromRgb(mc.R, mc.G, mc.B);

        if (segs != null && segs.Length >= 4)
        {
            bool allSame = true;
            var firstC = segs[0];
            const int stops = 6;
            for (int i = 1; i < stops; i++)
            {
                int idx = (int)Math.Round(i * (segs.Length - 1) / (double)(stops - 1));
                if (segs[Math.Clamp(idx, 0, segs.Length - 1)] != firstC)
                {
                    allSame = false;
                    break;
                }
            }

            if (allSame)
            {
                var solid = new SolidColorBrush(Color.FromRgb(firstC.R, firstC.G, firstC.B));
                solid.Freeze();
                CompactLightPreviewBar.Background = solid;
            }
            else
            {
                var grad = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
                for (int i = 0; i < stops; i++)
                {
                    int idx = (int)Math.Round(i * (segs.Length - 1) / (double)(stops - 1));
                    var c = segs[Math.Clamp(idx, 0, segs.Length - 1)];
                    grad.GradientStops.Add(new GradientStop(Color.FromRgb(c.R, c.G, c.B), i / (double)(stops - 1)));
                }
                grad.Freeze();
                CompactLightPreviewBar.Background = grad;
            }
        }
        else
        {
            var solid = new SolidColorBrush(masterCol);
            solid.Freeze();
            CompactLightPreviewBar.Background = solid;
        }

        if (CompactPreviewGlow != null)
        {
            CompactPreviewGlow.Color = masterCol;
            double lum = (mc.R + mc.G + mc.B) / (3.0 * 255.0);
            CompactPreviewGlow.Opacity = lum < 0.04 ? 0.0 : Math.Clamp(0.18 + lum * 0.42, 0.18, 0.58);
        }
    }

    private void UpdateMiniEqualizerBars(Core.Audio.AudioAnalysisFrame audio)
    {
        if (AudioEqBar1 == null || AudioEqBar2 == null || AudioEqBar3 == null) return;

        if (_audioService.IsCapturing && audio.IsActiveAudio && audio.Spectrum32.Length >= 24)
        {
            _eqBarsWereIdle = false;
            float b1 = Math.Clamp((audio.Spectrum32[1] + audio.Spectrum32[2] + audio.Spectrum32[3]) / 3f, 0f, 1f);
            float b2 = Math.Clamp((audio.Spectrum32[9] + audio.Spectrum32[11] + audio.Spectrum32[13]) / 3f, 0f, 1f);
            float b3 = Math.Clamp((audio.Spectrum32[19] + audio.Spectrum32[21] + audio.Spectrum32[23]) / 3f, 0f, 1f);

            AudioEqBar1.Height = 3.0 + b1 * 8.0;
            AudioEqBar2.Height = 3.0 + Math.Max(b2, audio.BeatPulse * 0.8f) * 8.0;
            AudioEqBar3.Height = 3.0 + b3 * 8.0;

            if (!string.Equals(_lastEqBrushKey, "SuccessBrush", StringComparison.Ordinal))
            {
                _lastEqBrushKey = "SuccessBrush";
                var activeBrush = (Brush)FindResource("SuccessBrush");
                AudioEqBar1.Background = activeBrush;
                AudioEqBar2.Background = activeBrush;
                AudioEqBar3.Background = activeBrush;
                AudioEqIndicator.Opacity = 1.0;
            }
        }
        else
        {
            string idleKey = _audioService.IsWaitingForApp ? "WarningBrush" : "TextSecondaryBrush";
            if (_eqBarsWereIdle && string.Equals(_lastEqBrushKey, idleKey, StringComparison.Ordinal))
                return;

            _eqBarsWereIdle = true;
            _lastEqBrushKey = idleKey;
            AudioEqBar1.Height = 3.0;
            AudioEqBar2.Height = 3.0;
            AudioEqBar3.Height = 3.0;

            var idleBrush = (Brush)FindResource(idleKey);
            AudioEqBar1.Background = idleBrush;
            AudioEqBar2.Background = idleBrush;
            AudioEqBar3.Background = idleBrush;
            AudioEqIndicator.Opacity = 0.65;
        }
    }

    // --- Header & Mode Handlers ---

    private async void MasterPowerToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        bool on = MasterPowerToggle.IsChecked == true;
        _trayService.UpdatePowerState(on);
        await _manager.SetMasterPowerAsync(on);
    }

    private void ModeTab_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        ApplySelectedHeaderModeTab(sender as RadioButton);
    }

    private void ModeTab_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        if (_isSettingsOpen)
            SetSettingsOpen(false);
        if (_manager.Config.ControlMode == ControlMode.DdpNetwork)
            ApplySelectedHeaderModeTab(sender as RadioButton);
    }

    private void ApplySelectedHeaderModeTab(RadioButton? clickedTab)
    {
        if (_isSettingsOpen)
            SetSettingsOpen(false);

        if (clickedTab == ModeColorTab || ModeColorTab.IsChecked == true)
        {
            _lastLightModeBeforeDdp = ControlMode.StaticColor;
            _manager.SetControlMode(ControlMode.StaticColor);
        }
        else if (clickedTab == ModeEffectsTab || ModeEffectsTab.IsChecked == true)
        {
            _lastLightModeBeforeDdp = ControlMode.IcEffect;
            _manager.SetControlMode(ControlMode.IcEffect);
        }
        else if (clickedTab == ModeStrobeTab || ModeStrobeTab.IsChecked == true)
        {
            _lastLightModeBeforeDdp = ControlMode.Strobe;
            _manager.SetControlMode(ControlMode.Strobe);
        }
        else if (clickedTab == ModeMusicTab || ModeMusicTab.IsChecked == true)
        {
            _lastLightModeBeforeDdp = ControlMode.MusicSync;
            _manager.SetControlMode(ControlMode.MusicSync);
        }
        else if (clickedTab == ModeScreenTab || ModeScreenTab.IsChecked == true)
        {
            ControlMode nextScreenMode = _manager.Config.ControlMode == ControlMode.ScreenMusicSync
                ? ControlMode.ScreenMusicSync
                : ControlMode.ScreenSync;
            _lastLightModeBeforeDdp = nextScreenMode;
            _manager.SetControlMode(nextScreenMode);
        }

        UpdateActiveModePanel(allowWakeAnimation: true);
        UpdateAudioStatusBadges();
        UpdateScreenStatusBadges();
        UpdateDdpStatusUi();
        ResetLiveMonitorRenderCache();
    }

    // --- Bluetooth Scanner ---

    private async void ScanBleBtn_Click(object sender, RoutedEventArgs e)
    {
        BleScannerDrawer.Visibility = Visibility.Visible;

        if (_bleTransport.IsScanning)
        {
            _bleTransport.StopScan();
            ScanBleBtnText.Text = L("Найти ленты", "Find strips");
            RefreshDiscoveredDevicesList();
            ScanStatusText.Text = L(
                $"Поиск остановлен. Найдено: {_bleTransport.GetDiscoveredDevices().Count}",
                $"Scan stopped. Found: {_bleTransport.GetDiscoveredDevices().Count}");
            return;
        }

        ScanBleBtn.IsEnabled = false;
        try
        {
            ScanStatusText.Text = L("Запускаем поиск BLE-устройств...", "Starting BLE scan...");
            var status = await _bleTransport.StartScanAsync();
            _btAvailable = status.IsAvailable;
            _btEnabled = status.IsEnabled;
            _btBusy = false;
            _btStatusMessage = status.Message;
            UpdateCombinedStatusBadge();

            if (!status.IsAvailable || !status.IsEnabled)
            {
                ScanStatusText.Text = L(
                    $"{status.Message}. Включите Bluetooth в настройках Windows.",
                    $"{status.Message}. Enable Bluetooth in Windows Settings.");
                return;
            }

            ScanBleBtnText.Text = L("Остановить поиск", "Stop scan");
            ScanStatusText.Text = L("Идёт поиск Bluetooth-лент по BLE Advertisement...", "Scanning for nearby Bluetooth LED strips...");
            RefreshDiscoveredDevicesList();
        }
        finally
        {
            ScanBleBtn.IsEnabled = true;
        }
    }

    private void CloseScannerBtn_Click(object sender, RoutedEventArgs e)
    {
        _bleTransport.StopScan();
        ScanBleBtnText.Text = L("Найти ленты", "Find strips");
        BleScannerDrawer.Visibility = Visibility.Collapsed;
    }

    private async void ResetBtBtn_Click(object sender, RoutedEventArgs e)
    {
        ResetBtBtn.IsEnabled = false;
        ScanBleBtn.IsEnabled = false;
        if (ResetBtBtnText != null)
            ResetBtBtnText.Text = L("Сброс…", "Resetting…");
        if (BtResetStatusBanner != null)
            BtResetStatusBanner.Visibility = Visibility.Visible;
        if (BtResetStatusDot != null)
            BtResetStatusDot.Fill = (Brush)FindResource("WarningBrush");
        if (BtResetStatusText != null)
            BtResetStatusText.Text = L("Перезагружаем Bluetooth-адаптер...", "Resetting Bluetooth adapter...");

        try
        {
            _btBusy = true;
            _btStatusMessage = L("Перезапуск Bluetooth-адаптера...", "Resetting Bluetooth adapter...");
            UpdateCombinedStatusBadge();

            var (ok, msg) = await _manager.ResetBluetoothAndReconnectAsync(progress =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _btStatusMessage = progress;
                    if (BtResetStatusText != null)
                        BtResetStatusText.Text = progress;
                    UpdateCombinedStatusBadge();
                });
            });

            _btBusy = false;
            _btEnabled = ok;
            _btAvailable = true;
            _btStatusMessage = msg;
            UpdateCombinedStatusBadge();

            if (BtResetStatusDot != null)
                BtResetStatusDot.Fill = (Brush)FindResource(ok ? "SuccessBrush" : "DangerBrush");
            if (BtResetStatusText != null)
                BtResetStatusText.Text = msg;

            _ = Task.Run(async () =>
            {
                await Task.Delay(7000);
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (!_btBusy && BtResetStatusBanner != null)
                        BtResetStatusBanner.Visibility = Visibility.Collapsed;
                });
            });
        }
        finally
        {
            if (ResetBtBtnText != null)
                ResetBtBtnText.Text = L("Сброс BT", "Reset BT");
            ResetBtBtn.IsEnabled = true;
            ScanBleBtn.IsEnabled = true;
        }
    }

    private void OnlyLedFilterCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_manager != null)
            RefreshDiscoveredDevicesList();
    }

    private void RefreshDiscoveredDevicesList()
    {
        DiscoveredDevicesPanel.Children.Clear();
        bool onlyLed = OnlyLedFilterCheck.IsChecked == true;
        var all = _bleTransport.GetDiscoveredDevices();
        var list = onlyLed
            ? all.Where(d => d.IsLikelyLedStrip).ToList()
            : all.ToList();

        ScanStatusText.Text = $"Видно: {list.Count} • LED-лент: {all.Count(d => d.IsLikelyLedStrip)}";

        if (list.Count == 0)
        {
            var emptyText = new TextBlock
            {
                Text = all.Count > 0
                    ? "Распознанных LED-лент пока нет (снимите фильтр, чтобы увидеть все BLE-устройства)."
                    : "Идёт поиск Bluetooth-лент рядом...",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 4)
            };
            emptyText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            DiscoveredDevicesPanel.Children.Add(emptyText);
            return;
        }

        foreach (var dev in list)
        {
            bool highlightLed = dev.IsLikelyLedStrip;
            var row = new Border
            {
                BorderThickness = new Thickness(highlightLed ? 1.5 : 1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            row.SetResourceReference(Border.BackgroundProperty, highlightLed ? "M3SecondaryContainerBrush" : "M3SurfaceContainerLowBrush");
            row.SetResourceReference(Border.BorderBrushProperty, highlightLed ? "CtaBgBrush" : "M3OutlineVariantBrush");

            var dock = new DockPanel();
            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightBtns, Dock.Right);

            var connectBtn = new Button
            {
                Content = "Подключить",
                Style = (Style)FindResource("AccentButton"),
                Padding = new Thickness(11, 4, 11, 4),
                FontSize = 10.8,
                VerticalAlignment = VerticalAlignment.Center
            };
            connectBtn.Click += async (_, _) =>
            {
                connectBtn.IsEnabled = false;
                connectBtn.Content = "...";
                _bleTransport.StopScan();
                ScanBleBtnText.Text = "Найти ленты";
                await _manager.AddBleStripAsync(dev);
                connectBtn.Content = "Добавлена";
            };
            rightBtns.Children.Add(connectBtn);
            dock.Children.Add(rightBtns);

            var info = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            info.Children.Add(new TextBlock
            {
                Text = dev.DisplayName.ToUpperInvariant(),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            string badge = dev.IsLikelyLedStrip
                ? $"LED • {dev.LikelyProtocol.ToShortName()}"
                : "BLE";
            info.Children.Add(new TextBlock
            {
                Text = $"{badge} • {dev.MacFormatted} • {dev.Rssi} дБм",
                FontSize = 9.8,
                FontWeight = highlightLed ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = highlightLed ? (Brush)FindResource("AccentBlueBrush") : (Brush)FindResource("TextSecondaryBrush")
            });

            info.Children.Add(new TextBlock
            {
                Text = $"UUID: {dev.FormatShortUuids()}",
                FontSize = 9.3,
                FontFamily = new FontFamily("Consolas"),
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            dock.Children.Add(info);

            row.Child = dock;
            DiscoveredDevicesPanel.Children.Add(row);
        }
    }

    private async void ConnectMacBtn_Click(object sender, RoutedEventArgs e)
    {
        string macText = ManualMacBox.Text.Trim();
        if (!BleStripTransport.TryParseMacAddress(macText, out _))
        {
            ManualMacHintText.Text = "Введите корректный MAC-адрес из 12 символов (например, A1:B2:C3:D4:E5:F6).";
            return;
        }

        ManualMacHintText.Text = "Подключаемся по адресу...";
        ConnectMacBtn.IsEnabled = false;
        try
        {
            var added = await _manager.AddBleStripByMacAsync(macText);
            ManualMacHintText.Text = added != null
                ? $"Добавлена «{added.Name}» — проверьте статус в списке лент."
                : "Не удалось распознать адрес.";
        }
        finally
        {
            ConnectMacBtn.IsEnabled = true;
        }
    }

    private void AddVirtualBtn_Click(object sender, RoutedEventArgs e)
    {
        _manager.AddVirtualStrip();
    }

    private void AddGroupBtn_Click(object sender, RoutedEventArgs e)
    {
        var inputWin = new Window
        {
            Title = "Новая зона",
            Width = 340,
            Height = 165,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Icon = this.Icon,
            ResizeMode = ResizeMode.NoResize,
            Background = (Brush)FindResource("BgWindowBrush"),
            Foreground = (Brush)FindResource("TextPrimaryBrush")
        };

        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock { Text = "Название зоны (например: Потолок, Кухня, Кровать)", FontSize = 12, Margin = new Thickness(0, 0, 0, 8) });
        var tb = new TextBox { Style = (Style)FindResource("DarkTextBox"), Margin = new Thickness(0, 0, 0, 12) };
        stack.Children.Add(tb);
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "Создать", Style = (Style)FindResource("AccentButton"), Padding = new Thickness(16, 6, 16, 6) };
        ok.Click += (_, _) => { inputWin.DialogResult = true; inputWin.Close(); };
        btnRow.Children.Add(ok);
        stack.Children.Add(btnRow);
        inputWin.Content = stack;
        tb.Focus();

        if (inputWin.ShowDialog() == true && !string.IsNullOrWhiteSpace(tb.Text))
            _manager.AddGroup(tb.Text);
    }

    // --- One Color Mode Handlers ---

    private void OnColorPickerChanged(RgbColor color)
    {
        if (_suppressUiEvents) return;
        SetStaticColor(color, updatePicker: false);
    }

    private void SetStaticColor(RgbColor color, bool updatePicker)
    {
        _suppressUiEvents = true;
        _manager.Config.StaticColorHex = color.ToHex();
        ApplyColorToInputs(color, updatePicker);
        _suppressUiEvents = false;
        _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
    }

    private void ApplyColorToInputs(RgbColor color, bool updatePicker = true)
    {
        if (updatePicker)
            MainColorPicker.SelectedColor = color;

        HexInputBox.Text = color.ToHex();
        RedSlider.Value = color.R;
        GreenSlider.Value = color.G;
        BlueSlider.Value = color.B;
        RedValText.Text = color.R.ToString();
        GreenValText.Text = color.G.ToString();
        BlueValText.Text = color.B.ToString();
        SelectedColorPreviewBox.Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
    }

    private void HexInputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null || RedSlider == null || GreenSlider == null || BlueSlider == null) return;
        if (RgbColor.TryParseHex(HexInputBox.Text, out var parsed))
        {
            _suppressUiEvents = true;
            _manager.Config.StaticColorHex = parsed.ToHex();
            MainColorPicker.SelectedColor = parsed;
            RedSlider.Value = parsed.R;
            GreenSlider.Value = parsed.G;
            BlueSlider.Value = parsed.B;
            RedValText.Text = parsed.R.ToString();
            GreenValText.Text = parsed.G.ToString();
            BlueValText.Text = parsed.B.ToString();
            SelectedColorPreviewBox.Background = new SolidColorBrush(Color.FromRgb(parsed.R, parsed.G, parsed.B));
            _suppressUiEvents = false;
            _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
        }
    }

    private void RgbSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _manager == null) return;
        var c = new RgbColor(
            (byte)Math.Round(RedSlider.Value),
            (byte)Math.Round(GreenSlider.Value),
            (byte)Math.Round(BlueSlider.Value));
        SetStaticColor(c, updatePicker: true);
    }

    private void QuickColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex && RgbColor.TryParseHex(hex, out var c))
        {
            SetStaticColor(c, updatePicker: true);
        }
    }

    private void SavePresetBtn_Click(object sender, RoutedEventArgs e)
    {
        string hex = _manager.Config.StaticColorHex;
        _manager.AddColorPreset(hex, hex);
    }

    private void CopyHexBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string hex = string.IsNullOrWhiteSpace(HexInputBox?.Text)
                ? _manager.Config.StaticColorHex
                : HexInputBox.Text.Trim();
            Clipboard.SetText(hex);
            if (CopyHexBtnText != null)
            {
                CopyHexBtnText.Text = L("Скопировано", "Copied");
                _ = Task.Run(async () =>
                {
                    await Task.Delay(1300);
                    _ = Dispatcher.BeginInvoke(() =>
                    {
                        if (CopyHexBtnText != null)
                            CopyHexBtnText.Text = L("Копировать", "Copy");
                    });
                });
            }
        }
        catch { }
    }

    private void MasterBrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _manager == null) return;
        int pct = (int)Math.Clamp(Math.Round(e.NewValue), 1, 100);
        _manager.Config.MasterBrightness = pct / 100.0;
        MasterBrightnessText.Text = $"{pct}%";
        _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
    }

    // --- Smooth Effects Handlers ---

    private void EffectSpeedSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _manager == null) return;
        double speed = Math.Round(e.NewValue / 100.0, 2);
        _manager.Config.EffectSpeed = speed;
        EffectSpeedText.Text = $"{speed:0.0}x";
        _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
    }

    private void NetworkPhaseSpreadCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        _manager.Config.NetworkPhaseSpread = NetworkPhaseSpreadCheck.IsChecked == true;
        _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
    }

    private void SecondaryColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            _manager.Config.SecondaryColorHex = hex;
            _manager.SaveConfig();
        }
    }

    private void ReturnSoftwareMode_Click(object sender, RoutedEventArgs e)
    {
        _manager.ReturnAllStripsToNetwork();
        _manager.SetControlMode(ControlMode.IcEffect);
    }

    private async void ApplyHardwareSpeed_Click(object sender, RoutedEventArgs e)
    {
        await _manager.SendHardwareSpeedAsync((byte)Math.Round(HardwareSpeedSlider.Value));
    }

    private void HardwareLengthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (HardwareLengthText != null)
            HardwareLengthText.Text = $"{(int)Math.Round(e.NewValue)} LED";
    }

    private async void ApplyHardwareLength_Click(object sender, RoutedEventArgs e)
    {
        await _manager.SendHardwareEffectLengthAsync((ushort)Math.Clamp(Math.Round(HardwareLengthSlider.Value), 10, 600));
    }

    private void HardwareBrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (HardwareBrightnessText != null)
            HardwareBrightnessText.Text = $"{(int)Math.Round(e.NewValue)}%";
    }

    private async void ApplyHardwareBrightness_Click(object sender, RoutedEventArgs e)
    {
        if (HardwareBrightnessSlider == null) return;
        byte pct = (byte)Math.Clamp(Math.Round(HardwareBrightnessSlider.Value), 0, 100);
        await _manager.SendHardwareBrightnessAsync(pct, symphonyOnly: true);
    }

    private void SymphonyDirectModeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SymphonyDirectModeText != null)
            SymphonyDirectModeText.Text = $"#{(int)Math.Round(e.NewValue)}";
    }

    private async void ApplySymphonyDirectMode_Click(object sender, RoutedEventArgs e)
    {
        if (SymphonyDirectModeSlider == null) return;
        byte mode = (byte)Math.Clamp(Math.Round(SymphonyDirectModeSlider.Value), 0, MelkSymphonyProtocol.MaxSymphonyMode);
        byte spd = (byte)Math.Clamp(Math.Round(HardwareSpeedSlider?.Value ?? 60.0), 0, 100);
        await _manager.SendHardwareEffectAsync(mode, symphonyOnly: true, speed0To100: spd);
    }

    private async void ApplySymphonyDiy_Click(object sender, RoutedEventArgs e)
    {
        if (ApplySymphonyDiyBtn != null)
            ApplySymphonyDiyBtn.IsEnabled = false;
        if (SymphonyDiyStatusText != null)
            SymphonyDiyStatusText.Text = "Отправляем градиент…";

        try
        {
            var palette = ResolveSelectedSymphonyDiyPalette();
            byte mode = SymphonyDiyFlowRadio?.IsChecked == true ? (byte)0x03 : (byte)0x00;
            bool gradient = SymphonyDiyGradientToggle?.IsChecked == true;
            byte speed = (byte)Math.Clamp(Math.Round(HardwareSpeedSlider?.Value ?? 50.0), 0, 100);

            var (sentStrips, packetCount) = await _manager.SendSymphonySceneDiyAsync(palette, mode, gradient, speed);
            if (SymphonyDiyStatusText != null)
            {
                SymphonyDiyStatusText.Text = sentStrips > 0
                    ? $"Отправлено ({packetCount} пакетов • {sentStrips} лент.)"
                    : "Нет подключённой MELK-OA10 в активной сети";
            }
        }
        finally
        {
            if (ApplySymphonyDiyBtn != null)
                ApplySymphonyDiyBtn.IsEnabled = true;
        }
    }

    // --- Strobe Mode Handlers ---

    private void StrobeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _manager == null) return;
        _manager.Config.StrobeSpeed = Math.Round(StrobeSpeedSlider.Value / 10.0, 1);
        _manager.Config.StrobeDuty = Math.Round(StrobeDutySlider.Value / 100.0, 2);
        UpdateStrobeSliderLabels();
        _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
    }

    private void UpdateStrobeSliderLabels()
    {
        StrobeSpeedText.Text = $"{StrobeSpeedSlider.Value / 10.0:0.0} {L("всп/с", "fl/s")}";
        StrobeDutyText.Text = $"{(int)Math.Round(StrobeDutySlider.Value)}%";
    }

    private void StrobeColor1_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            _manager.Config.StrobeColor1Hex = hex;
            _manager.SaveConfig();
        }
    }

    private void StrobeColor2_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            _manager.Config.StrobeColor2Hex = hex;
            _manager.SaveConfig();
        }
    }

    private void UseStaticColorForStrobe_Click(object sender, RoutedEventArgs e)
    {
        _manager.Config.StrobeColor1Hex = _manager.Config.StaticColorHex;
        _manager.SaveConfig();
    }

    // --- Universal Clickable Color Circles & Custom Color Picker ---

    private static readonly (string Hex, string Label)[] QuickMainPalette =
    {
        ("#FF0000", "Красный"), ("#FF5500", "Оранжевый"), ("#FF9900", "Янтарный"), ("#FFD500", "Жёлтый"),
        ("#A3E635", "Лайм"), ("#00E676", "Изумруд"), ("#2DD4BF", "Мята"), ("#00E5FF", "Голубой"),
        ("#38BDF8", "Небесный"), ("#0055FF", "Синий"), ("#6366F1", "Индиго"), ("#8B00FF", "Фиолетовый"),
        ("#C084FC", "Лаванда"), ("#FF0088", "Розовый"), ("#FB7185", "Персик")
    };

    private static readonly (string Hex, string Label)[] QuickWhitePalette =
    {
        ("#FFB46B", "Свеча 2000K"), ("#FFD296", "Тёплый 2700K"), ("#FFE6C2", "Уютный 3500K"),
        ("#FFF4E0", "Дневной 4500K"), ("#EAF4FF", "Холодный 6500K")
    };

    private static readonly string[] RowPalette =
    {
        "#FFFFFF", "#FF0044", "#FF4500", "#FACC15", "#00E676", "#00E5FF", "#2563EB", "#8B5CF6"
    };

    private void RebuildInteractiveColorRows()
    {
        var cfg = _manager.Config;

        BuildQuickCirclesPanel(QuickColorCirclesPanel, QuickMainPalette);
        BuildQuickCirclesPanel(WhiteColorCirclesPanel, QuickWhitePalette);

        BuildSwatchRow(
            EffectPrimaryColorRow,
            L("Основной цвет", "Primary color"),
            cfg.StaticColorHex,
            c => { cfg.StaticColorHex = c.ToHex(); ApplyColorToInputs(c, true); _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true); RebuildInteractiveColorRows(); });

        BuildSwatchRow(
            EffectSecondaryColorRow,
            L("Второй цвет", "Secondary color"),
            cfg.SecondaryColorHex,
            c => { cfg.SecondaryColorHex = c.ToHex(); _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true); RebuildInteractiveColorRows(); });

        BuildSwatchRow(
            StrobeColor1Row,
            L("Основной цвет строба", "Primary strobe color"),
            cfg.StrobeColor1Hex,
            c => { cfg.StrobeColor1Hex = c.ToHex(); _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true); RebuildInteractiveColorRows(); });

        BuildSwatchRow(
            StrobeColor2Row,
            L("Второй цвет строба", "Secondary strobe color"),
            cfg.StrobeColor2Hex,
            c => { cfg.StrobeColor2Hex = c.ToHex(); _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true); RebuildInteractiveColorRows(); });

        BuildSwatchRow(
            MusicBaseColorRow,
            L("Основной цвет (бас)", "Base color (bass)"),
            cfg.AudioSettings.BaseColorHex,
            c => { cfg.AudioSettings.BaseColorHex = c.ToHex(); _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true); RebuildInteractiveColorRows(); });

        BuildSwatchRow(
            MusicPeakColorRow,
            L("Второй цвет (акцент)", "Accent color (peak)"),
            cfg.AudioSettings.PeakColorHex,
            c => { cfg.AudioSettings.PeakColorHex = c.ToHex(); _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true); RebuildInteractiveColorRows(); });

        RefreshDynamicEffectPreviews();
    }

    private void BuildQuickCirclesPanel(WrapPanel? panel, (string Hex, string Label)[] palette)
    {
        if (panel == null) return;
        panel.Children.Clear();
        string activeHex = _manager.Config.StaticColorHex;

        foreach (var (hex, label) in palette)
        {
            var c = RgbColor.FromHexOrDefault(hex, RgbColor.White);
            bool isSelected = string.Equals(activeHex, hex, StringComparison.OrdinalIgnoreCase);

            var circle = CreateClickableColorCircle(c, isSelected, 28, $"{label} ({hex})", () =>
            {
                SetStaticColor(c, updatePicker: true);
                RebuildInteractiveColorRows();
            });
            panel.Children.Add(circle);
        }
    }

    private void BuildSwatchRow(Panel? target, string label, string currentHex, Action<RgbColor> onSelected)
    {
        if (target == null) return;
        target.Children.Clear();

        var lbl = new TextBlock
        {
            Text = label,
            FontSize = 11.2,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 5)
        };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        target.Children.Add(lbl);

        var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        foreach (string hex in RowPalette)
        {
            var c = RgbColor.FromHexOrDefault(hex, RgbColor.White);
            bool isSelected = string.Equals(currentHex, hex, StringComparison.OrdinalIgnoreCase);
            row.Children.Add(CreateClickableColorCircle(c, isSelected, 24, hex, () => onSelected(c)));
        }

        var currentColor = RgbColor.FromHexOrDefault(currentHex, RgbColor.White);
        Action openCustomPicker = () =>
        {
            string prevHex = currentColor.ToHex();
            var dlg = new ColorPickerDialog(label, currentColor, previewColor =>
            {
                // Live preview while dragging on the palette
                ApplyTemporaryColorPreview(label, previewColor);
            })
            {
                Owner = this,
                Icon = this.Icon
            };

            if (dlg.ShowDialog() == true)
            {
                onSelected(dlg.SelectedColor);
            }
            else
            {
                ApplyTemporaryColorPreview(label, RgbColor.FromHexOrDefault(prevHex, currentColor));
            }
        };

        var currentDot = CreateClickableColorCircle(currentColor, isSelected: true, size: 26, tooltip: L($"Текущий цвет {currentHex} — нажмите для выбора своего", $"Current color {currentHex} — click to customize"), openCustomPicker);
        currentDot.Margin = new Thickness(8, 0, 6, 4);
        row.Children.Add(currentDot);

        var customBtn = new Button
        {
            Content = L("Свой цвет…", "Custom…"),
            Padding = new Thickness(11, 4, 11, 4),
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 4)
        };
        customBtn.SetResourceReference(FrameworkElement.StyleProperty, "DarkButton");
        customBtn.Click += (_, _) => openCustomPicker();
        row.Children.Add(customBtn);

        target.Children.Add(row);
    }

    private void ApplyTemporaryColorPreview(string label, RgbColor c)
    {
        var cfg = _manager.Config;
        string hex = c.ToHex();
        if (label.Contains("строба", StringComparison.OrdinalIgnoreCase) || label.Contains("strobe", StringComparison.OrdinalIgnoreCase))
        {
            if (label.Contains("второй", StringComparison.OrdinalIgnoreCase) || label.Contains("secondary", StringComparison.OrdinalIgnoreCase))
                cfg.StrobeColor2Hex = hex;
            else
                cfg.StrobeColor1Hex = hex;
        }
        else if (label.Contains("бас", StringComparison.OrdinalIgnoreCase) || label.Contains("bass", StringComparison.OrdinalIgnoreCase))
        {
            cfg.AudioSettings.BaseColorHex = hex;
        }
        else if (label.Contains("акцент", StringComparison.OrdinalIgnoreCase) || label.Contains("accent", StringComparison.OrdinalIgnoreCase))
        {
            cfg.AudioSettings.PeakColorHex = hex;
        }
        else if (label.Contains("второй", StringComparison.OrdinalIgnoreCase) || label.Contains("secondary", StringComparison.OrdinalIgnoreCase))
        {
            cfg.SecondaryColorHex = hex;
        }
        else
        {
            cfg.StaticColorHex = hex;
        }
        RefreshDynamicEffectPreviews();
    }

    private Border CreateClickableColorCircle(RgbColor c, bool isSelected, double size, string tooltip, Action onClick)
    {
        var outer = new Border
        {
            Width = size + 6,
            Height = size + 6,
            CornerRadius = new CornerRadius((size + 6) * 0.5),
            BorderThickness = new Thickness(isSelected ? 2 : 1),
            Padding = new Thickness(2),
            Margin = new Thickness(0, 0, 5, 4),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = tooltip,
            Background = Brushes.Transparent
        };
        outer.SetResourceReference(Border.BorderBrushProperty, isSelected ? "BorderStrongBrush" : "BorderSubtleBrush");

        var inner = new Border
        {
            CornerRadius = new CornerRadius(size * 0.5),
            Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B))
        };

        if (isSelected)
        {
            double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            inner.Child = new System.Windows.Shapes.Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = lum > 150 ? Brushes.Black : Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        outer.Child = inner;
        outer.MouseLeftButtonUp += (_, _) => onClick();
        return outer;
    }

    private void MasterColorSwatch_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var init = RgbColor.FromHexOrDefault(_manager.Config.StaticColorHex, new RgbColor(124, 58, 237));
        var dlg = new ColorPickerDialog("Основной цвет ленты", init, c =>
        {
            SetStaticColor(c, updatePicker: true);
        })
        {
            Owner = this,
            Icon = this.Icon
        };
        if (dlg.ShowDialog() == true)
        {
            SetStaticColor(dlg.SelectedColor, updatePicker: true);
            RebuildInteractiveColorRows();
        }
        else
        {
            SetStaticColor(init, updatePicker: true);
            RebuildInteractiveColorRows();
        }
    }

    // --- Unified Top Audio Source Pill & Popup Handlers ---

    private CustomPopupPlacement[] PlaceAudioSourcePopup(Size popupSize, Size targetSize, Point offset)
    {
        // Right-align popup card flush with the right edge of the pill (+10px for drop-shadow margin)
        double x = targetSize.Width - popupSize.Width + 10.0;
        double yBelow = targetSize.Height + 2.0;
        double yAbove = -popupSize.Height + 6.0;
        return new[]
        {
            new CustomPopupPlacement(new Point(x, yBelow), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(x, yAbove), PopupPrimaryAxis.Horizontal)
        };
    }

    private void AudioSourcePillBtn_Click(object sender, RoutedEventArgs e)
    {
        if (AudioSourcePopup == null) return;
        if (AudioSourcePopup.IsOpen || Environment.TickCount64 - _lastAudioPopupClosedTickMs < 200)
        {
            AudioSourcePopup.IsOpen = false;
            return;
        }

        RebuildAudioSourcePopupItems(_lastAudioSources);
        AudioSourcePopup.IsOpen = true;
    }

    private void AudioSourcePopup_Opened(object? sender, EventArgs e)
    {
        UpdateAudioStatusBadges();
        _ = RefreshAudioSourcesAsync(forceRefresh: true);
    }

    private void AudioSourcePopup_Closed(object? sender, EventArgs e)
    {
        _lastAudioPopupClosedTickMs = Environment.TickCount64;
    }

    private async Task RefreshAudioSourcesAsync(bool forceRefresh = false)
    {
        IReadOnlyList<AudioSourceItem> sources;
        try
        {
            sources = await Task.Run(() => AudioAppDiscovery.GetAvailableAudioSources(forceRefresh));
        }
        catch
        {
            sources = new[] { AudioAppDiscovery.AllSystemItem };
        }

        await Dispatcher.InvokeAsync(() =>
        {
            _lastAudioSources = sources;
            RebuildAudioSourcePopupItems(sources);
            UpdateAudioStatusBadges();
        });
    }

    private void RebuildAudioSourcePopupItems(IReadOnlyList<AudioSourceItem> sources)
    {
        if (AudioPopupAppsList == null || _manager == null) return;

        var a = _manager.Config.AudioSettings;
        bool isAllSelected = !string.Equals(a.CaptureTargetMode, "Process", StringComparison.OrdinalIgnoreCase)
                             || string.IsNullOrWhiteSpace(a.TargetProcessName);
        string savedProc = a.TargetProcessName;

        if (AudioPopupAllSystemBtn != null)
            AudioPopupAllSystemBtn.Tag = isAllSelected ? "Selected" : null;
        if (AudioPopupAllSystemCheck != null)
            AudioPopupAllSystemCheck.Visibility = isAllSelected ? Visibility.Visible : Visibility.Collapsed;

        AudioPopupAppsList.Children.Clear();

        var appItems = sources.Where(s => !s.IsAllSystem).ToList();
        bool foundSavedInRunning = false;

        foreach (var src in appItems)
        {
            bool isSelected = !isAllSelected &&
                              string.Equals(src.ProcessName, savedProc, StringComparison.OrdinalIgnoreCase);
            if (isSelected)
                foundSavedInRunning = true;

            AudioPopupAppsList.Children.Add(CreateAudioPopupItemRow(src, isSelected));
        }

        if (!isAllSelected && !foundSavedInRunning && !string.IsNullOrWhiteSpace(savedProc))
        {
            var offlineItem = new AudioSourceItem(
                IsAllSystem: false,
                ProcessId: 0,
                ProcessName: savedProc,
                FriendlyName: $"{AudioAppDiscovery.GetFriendlyNameForProcess(savedProc)} (не запущено)",
                IsCurrentlyPlayingSound: false,
                Subtitle: "Откройте программу для автоматического захвата");
            AudioPopupAppsList.Children.Add(CreateAudioPopupItemRow(offlineItem, isSelected: true));
        }

        if (AudioPopupAppsList.Children.Count == 0)
        {
            var emptyText = new TextBlock
            {
                Text = "Запущенных приложений со звуком пока не найдено",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(10, 8, 10, 8)
            };
            emptyText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            AudioPopupAppsList.Children.Add(emptyText);
        }
    }

    private Button CreateAudioPopupItemRow(AudioSourceItem src, bool isSelected)
    {
        var btn = new Button
        {
            Tag = isSelected ? "Selected" : null,
            Margin = new Thickness(0, 0, 0, 2)
        };
        btn.SetResourceReference(FrameworkElement.StyleProperty, "AudioPopupItemButton");

        var dock = new DockPanel();

        if (isSelected)
        {
            var check = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M3,8.5 L6.8,12.2 L13.5,4.8"),
                Width = 14,
                Height = 14,
                Stretch = Stretch.Uniform,
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 2, 0)
            };
            check.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "CtaBgBrush");
            DockPanel.SetDock(check, Dock.Right);
            dock.Children.Add(check);
        }

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new TextBlock
        {
            Text = StripLeadingEmoji(src.FriendlyName),
            FontSize = 12,
            FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var subRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1.5, 0, 0) };
        if (src.IsCurrentlyPlayingSound)
        {
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 6,
                Height = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "SuccessBrush");
            subRow.Children.Add(dot);
        }

        var subText = new TextBlock
        {
            Text = src.IsCurrentlyPlayingSound ? L("Играет звук", "Playing audio") : StripLeadingEmoji(src.Subtitle),
            FontSize = 10.3,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        subText.SetResourceReference(TextBlock.ForegroundProperty, src.IsCurrentlyPlayingSound ? "SuccessBrush" : "TextSecondaryBrush");
        subRow.Children.Add(subText);
        stack.Children.Add(subRow);

        dock.Children.Add(stack);
        btn.Content = dock;

        btn.Click += (_, _) =>
        {
            if (AudioSourcePopup != null)
                AudioSourcePopup.IsOpen = false;
            SetAudioTargetAndRestart(allSystem: false, src.ProcessName, src.ProcessId);
        };

        return btn;
    }

    private string GetShortAudioSourceLabel()
    {
        if (_manager == null) return L("Весь ПК", "All PC");
        var a = _manager.Config.AudioSettings;
        if (!string.Equals(a.CaptureTargetMode, "Process", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(a.TargetProcessName))
        {
            return L("Весь ПК", "All PC");
        }

        string friendly = AudioAppDiscovery.GetFriendlyNameForProcess(a.TargetProcessName);
        string clean = StripLeadingEmoji(friendly);
        return string.IsNullOrWhiteSpace(clean) ? a.TargetProcessName : clean;
    }

    private async void SetAudioTargetAndRestart(bool allSystem, string processName = "", int processId = 0)
    {
        var a = _manager.Config.AudioSettings;
        if (allSystem)
        {
            a.CaptureTargetMode = "AllSystem";
            a.TargetProcessName = string.Empty;
            a.TargetProcessId = 0;
        }
        else
        {
            a.CaptureTargetMode = "Process";
            a.TargetProcessName = processName;
            a.TargetProcessId = processId;
        }

        _manager.SaveConfig(immediate: false);
        UpdateAudioStatusBadges();
        await _audioService.StartFromSettingsAsync(a);
        UpdateAudioStatusBadges();
        _ = RefreshAudioSourcesAsync(forceRefresh: false);
    }

    private void QuickAudioAll_Click(object sender, RoutedEventArgs e)
    {
        if (AudioSourcePopup != null)
            AudioSourcePopup.IsOpen = false;
        SetAudioTargetAndRestart(allSystem: true);
    }

    private void RefreshAudioSourcesBtn_Click(object sender, RoutedEventArgs e)
    {
        _ = RefreshAudioSourcesAsync(forceRefresh: true);
    }

    private async void ToggleAudioCaptureBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_audioService.IsCapturing || _audioService.IsWaitingForApp)
        {
            await _audioService.StopAsync();
            UpdateAudioStatusBadges();
        }
        else
        {
            await _audioService.StartFromSettingsAsync(_manager.Config.AudioSettings);
            UpdateAudioStatusBadges();
        }
    }

    private void UpdateAudioStatusBadges()
    {
        bool isRunning = _audioService.IsCapturing || _audioService.IsWaitingForApp;
        string shortSource = GetShortAudioSourceLabel();

        if (AudioSourcePillText != null)
            AudioSourcePillText.Text = shortSource;
        if (AudioSourcePillBtn != null)
            AudioSourcePillBtn.ToolTip = L(
                $"Выбрать источник звука: весь ПК или конкретное окно\nСейчас: {_audioService.StatusMessage}",
                $"Choose audio source: all PC audio or a specific app\nStatus: {_audioService.StatusMessage}");

        if (AudioPauseMiniIcon != null)
            AudioPauseMiniIcon.Visibility = isRunning ? Visibility.Visible : Visibility.Collapsed;
        if (AudioResumeMiniIcon != null)
            AudioResumeMiniIcon.Visibility = isRunning ? Visibility.Collapsed : Visibility.Visible;
        if (AudioPauseMiniBtn != null)
            AudioPauseMiniBtn.ToolTip = isRunning ? L("Пауза прослушивания звука", "Pause audio capture") : L("Продолжить прослушивание звука", "Resume audio capture");

        if (AudioPopupPauseTitle != null)
            AudioPopupPauseTitle.Text = isRunning ? "Пауза прослушивания" : "Продолжить прослушивание";
        if (AudioPopupStatusSub != null)
            AudioPopupStatusSub.Text = _audioService.StatusMessage;
        if (AudioPopupStatusDot != null)
        {
            AudioPopupStatusDot.SetResourceReference(
                System.Windows.Shapes.Shape.FillProperty,
                _audioService.IsCapturing
                    ? "SuccessBrush"
                    : (_audioService.IsWaitingForApp ? "WarningBrush" : "TextSecondaryBrush"));
        }
    }

    // --- Screen Sync (Room Ambilight & Screen+Music Hybrid) Handlers ---

    private void BuildScreenModeButtons()
    {
        ScreenModesButtonsPanel.Children.Clear();
        _screenModeButtons.Clear();

        foreach (var mode in Enum.GetValues<ScreenSyncMode>())
        {
            var btn = CreateModeCardButton(mode.ToDisplayName(), mode.ToDescription(), new Thickness(12, 9, 12, 9));
            btn.Click += (_, _) =>
            {
                _manager.Config.ScreenSettings.Mode = mode;
                ControlMode target = _manager.Config.ControlMode == ControlMode.ScreenMusicSync
                    ? ControlMode.ScreenMusicSync
                    : ControlMode.ScreenSync;
                _lastLightModeBeforeDdp = target;
                _manager.SetControlMode(target);
                _suppressUiEvents = true;
                foreach (var kv in _screenModeButtons)
                    kv.Value.IsChecked = kv.Key == mode;
                ModeScreenTab.IsChecked = true;
                _suppressUiEvents = false;
                UpdateActiveModePanel();
                UpdateScreenStatusBadges();
            };
            _screenModeButtons[mode] = btn;
            ScreenModesButtonsPanel.Children.Add(btn);
        }
    }

    private void ScreenMusicModeCard_Click(object sender, RoutedEventArgs e)
    {
        bool enableHybrid = ScreenMusicModeCard.IsChecked == true;
        ControlMode target = enableHybrid ? ControlMode.ScreenMusicSync : ControlMode.ScreenSync;
        _lastLightModeBeforeDdp = target;
        _manager.SetControlMode(target);
        SyncHeaderModeTabsHighlight();
        UpdateActiveModePanel(allowWakeAnimation: true);
        UpdateAudioStatusBadges();
        UpdateScreenStatusBadges();
    }

    private void ScreenMusicSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _manager == null) return;
        var s = _manager.Config.ScreenSettings;
        s.MusicModulationDepth = Math.Round(ScreenMusicDepthSlider.Value / 100.0, 2);
        s.BeatFlashBoost = Math.Round(ScreenMusicBeatSlider.Value / 100.0, 2);
        s.MusicFloorBrightness = Math.Round(ScreenMusicFloorSlider.Value / 100.0, 2);
        UpdateScreenMusicSliderLabels();
        _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
    }

    private void UpdateScreenMusicSliderLabels()
    {
        if (ScreenMusicDepthText == null) return;
        ScreenMusicDepthText.Text = $"{(int)Math.Round(ScreenMusicDepthSlider.Value)}%";
        ScreenMusicBeatText.Text = $"{(int)Math.Round(ScreenMusicBeatSlider.Value)}%";
        ScreenMusicFloorText.Text = $"{(int)Math.Round(ScreenMusicFloorSlider.Value)}%";
    }

    private async Task RefreshMonitorsAsync(bool forceRefresh = false)
    {
        IReadOnlyList<MonitorOption> monitors;
        try
        {
            monitors = await Task.Run(() => _manager.ScreenService.GetMonitors(forceRefresh));
        }
        catch
        {
            return;
        }

        await Dispatcher.InvokeAsync(() =>
        {
            bool prevSuppress = _suppressUiEvents;
            _suppressUiEvents = true;
            MonitorCombo.Items.Clear();

            int savedIdx = Math.Clamp(_manager.Config.ScreenSettings.MonitorIndex, 0, Math.Max(0, monitors.Count - 1));
            foreach (var mon in monitors)
                MonitorCombo.Items.Add(mon);

            if (MonitorCombo.Items.Count > 0)
                MonitorCombo.SelectedIndex = savedIdx;
            _suppressUiEvents = prevSuppress;
        });
    }

    private void RefreshMonitorsBtn_Click(object sender, RoutedEventArgs e)
    {
        _ = RefreshMonitorsAsync(forceRefresh: true);
    }

    private void MonitorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        if (MonitorCombo.SelectedItem is not MonitorOption mon) return;
        _manager.Config.ScreenSettings.MonitorIndex = mon.Index;
        _manager.SaveConfig();
    }

    private void ToggleScreenCaptureBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_manager.ScreenService.IsCapturing)
            _manager.ScreenService.Stop();
        else
            _manager.ScreenService.Start();

        UpdateScreenStatusBadges();
    }

    private void UpdateScreenStatusBadges()
    {
        bool active = _manager.ScreenService.IsCapturing;
        if (LiveScreenStateText != null)
        {
            LiveScreenStateText.Text = active ? "Захват активен" : "На паузе";
            LiveScreenStateText.SetResourceReference(TextBlock.ForegroundProperty, active ? "SuccessBrush" : "TextSecondaryBrush");
        }
        if (ToggleScreenCaptureBtn != null)
            ToggleScreenCaptureBtn.Content = active ? "Пауза" : "Включить";
    }

    private void ScreenSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _manager == null) return;
        var s = _manager.Config.ScreenSettings;
        s.Smoothing = Math.Round(ScreenSmoothSlider.Value / 100.0, 2);
        s.SaturationBoost = Math.Round(ScreenSaturationSlider.Value / 100.0, 2);
        s.MinBrightness = Math.Round(ScreenMinBrightSlider.Value / 100.0, 2);
        UpdateScreenSliderLabels();
        _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
    }

    private void UpdateScreenSliderLabels()
    {
        ScreenSmoothText.Text = $"{(int)Math.Round(ScreenSmoothSlider.Value)}%";
        ScreenSaturationText.Text = $"{ScreenSaturationSlider.Value / 100.0:0.00}x";
        ScreenMinBrightText.Text = $"{(int)Math.Round(ScreenMinBrightSlider.Value)}%";
    }

    private void AudioSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _manager == null) return;
        var a = _manager.Config.AudioSettings;
        a.TransitionSmoothness = Math.Round(TransitionSmoothSlider.Value / 100.0, 2);
        a.BeatSensitivity = Math.Round(BeatSensitivitySlider.Value / 100.0, 2);
        a.MinIdleBrightness = Math.Round(IdleBrightnessSlider.Value / 100.0, 2);
        UpdateAudioSliderLabels();
        _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
    }

    private void UpdateAudioSliderLabels()
    {
        TransitionSmoothText.Text = $"{(int)Math.Round(TransitionSmoothSlider.Value)}%";
        BeatSensitivityText.Text = $"{(int)Math.Round(BeatSensitivitySlider.Value)}%";
        IdleBrightnessText.Text = $"{(int)Math.Round(IdleBrightnessSlider.Value)}%";
    }

    private void AudioBaseColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            _manager.Config.AudioSettings.BaseColorHex = hex;
            _manager.SaveConfig();
        }
    }

    private void AudioPeakColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            _manager.Config.AudioSettings.PeakColorHex = hex;
            _manager.SaveConfig();
        }
    }

    private void UseStaticColorForBeat_Click(object sender, RoutedEventArgs e)
    {
        _manager.Config.AudioSettings.BaseColorHex = _manager.Config.StaticColorHex;
        _manager.SaveConfig();
    }

    // --- Automation, Global Hotkeys & Local HTTP API Handlers ---

    private sealed record RuleModeOption(ControlMode Mode, string Label)
    {
        public override string ToString() => Label;
    }

    private void InitializeAutomationControls()
    {
        if (RuleModeCombo == null) return;
        RuleModeCombo.Items.Clear();
        foreach (var m in Enum.GetValues<ControlMode>())
            RuleModeCombo.Items.Add(new RuleModeOption(m, m.ToDisplayName()));

        var defaultScreen = RuleModeCombo.Items.OfType<RuleModeOption>().FirstOrDefault(x => x.Mode == ControlMode.ScreenSync);
        RuleModeCombo.SelectedItem = defaultScreen ?? (RuleModeCombo.Items.Count > 0 ? RuleModeCombo.Items[0] : null);
    }

    private void SyncAutomationControlsFromConfig()
    {
        if (HotkeysEnabledCheck == null || _manager == null) return;
        var auto = _manager.Config.Automation;

        HotkeysEnabledCheck.IsChecked = auto.Hotkeys.Enabled;
        HotkeyPowerBox.Text = auto.Hotkeys.TogglePowerHotkey;
        HotkeyModeBox.Text = auto.Hotkeys.CycleModeHotkey;
        HotkeyBrightUpBox.Text = auto.Hotkeys.BrightnessUpHotkey;
        HotkeyBrightDownBox.Text = auto.Hotkeys.BrightnessDownHotkey;

        AutoOffLockCheck.IsChecked = auto.TurnOffOnLockOrSleep;
        AutoRestoreUnlockCheck.IsChecked = auto.RestorePowerOnUnlock;
        AutoRestoreRuleExitCheck.IsChecked = auto.RestoreModeWhenProcessExits;

        LocalApiEnabledCheck.IsChecked = auto.LocalApi.Enabled;
        LocalApiPortBox.Text = auto.LocalApi.Port.ToString();
        LocalApiTokenBox.Text = auto.LocalApi.BearerToken;
        UpdateLocalApiStatusUi(_httpApiServer.StatusMessage);

        if (NotifFlashEnabledCheck != null)
            NotifFlashEnabledCheck.IsChecked = auto.Notifications.Enabled;
        if (NotifFlashStatusText != null)
            NotifFlashStatusText.Text = _notificationService.StatusMessage;

        RebuildProcessRulesPanel();
        RebuildNotifRulesPanel();
    }

    private void UpdateLocalApiStatusUi(string statusMessage)
    {
        if (LocalApiStatusText == null) return;
        LocalApiStatusText.Text = statusMessage;
        LocalApiStatusText.SetResourceReference(
            TextBlock.ForegroundProperty,
            _httpApiServer.IsRunning ? "SuccessBrush" : "TextSecondaryBrush");
    }

    private void HotkeysEnabledCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        _manager.Config.Automation.Hotkeys.Enabled = HotkeysEnabledCheck.IsChecked == true;
        HotkeysStatusText.Text = _hotkeyService.ApplySettings(_manager.Config.Automation.Hotkeys);
        _manager.SaveConfig();
    }

    private void ApplyHotkeysBtn_Click(object sender, RoutedEventArgs e)
    {
        var hk = _manager.Config.Automation.Hotkeys;
        hk.Enabled = HotkeysEnabledCheck.IsChecked == true;
        hk.TogglePowerHotkey = HotkeyPowerBox.Text.Trim();
        hk.CycleModeHotkey = HotkeyModeBox.Text.Trim();
        hk.BrightnessUpHotkey = HotkeyBrightUpBox.Text.Trim();
        hk.BrightnessDownHotkey = HotkeyBrightDownBox.Text.Trim();

        HotkeysStatusText.Text = _hotkeyService.ApplySettings(hk);
        _manager.SaveConfig();
    }

    private void AutomationRoutineCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        var auto = _manager.Config.Automation;
        auto.TurnOffOnLockOrSleep = AutoOffLockCheck.IsChecked == true;
        auto.RestorePowerOnUnlock = AutoRestoreUnlockCheck.IsChecked == true;
        auto.RestoreModeWhenProcessExits = AutoRestoreRuleExitCheck.IsChecked == true;
        _manager.SaveConfig();
    }

    private void AddProcessRuleBtn_Click(object sender, RoutedEventArgs e)
    {
        string raw = RuleProcessBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(raw)) return;

        string normalized = WindowsAutomationService.NormalizeProcessName(raw);
        if (string.IsNullOrWhiteSpace(normalized)) return;

        string displayExe = normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? normalized
            : normalized + ".exe";
        var targetMode = RuleModeCombo.SelectedItem is RuleModeOption opt ? opt.Mode : ControlMode.ScreenSync;

        _manager.Config.Automation.ProcessRules.Add(new ProcessLightRule
        {
            ProcessName = displayExe,
            TargetMode = targetMode,
            IsEnabled = true
        });
        RuleProcessBox.Text = string.Empty;
        _manager.SaveConfig();
        RebuildProcessRulesPanel();
        _ = Task.Run(() => _automationService.EvaluateProcessRulesOnce());
    }

    private void RebuildProcessRulesPanel()
    {
        if (ProcessRulesPanel == null || _manager == null) return;
        ProcessRulesPanel.Children.Clear();

        var rules = _manager.Config.Automation.ProcessRules;
        if (rules.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = "Пока нет правил. Добавьте .exe игры или видеоплеера, чтобы 4NECT сам переключал режим.",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            ProcessRulesPanel.Children.Add(empty);
            return;
        }

        foreach (var rule in rules.ToList())
        {
            var rowBorder = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 6)
            };
            rowBorder.SetResourceReference(Border.BackgroundProperty, "M3SurfaceContainerLowBrush");
            rowBorder.SetResourceReference(Border.BorderBrushProperty, "M3OutlineVariantBrush");

            var dock = new DockPanel();
            var delBtn = new Button
            {
                Content = "✕",
                Style = (Style)FindResource("DarkButton"),
                Padding = new Thickness(8, 2, 8, 2),
                FontSize = 11
            };
            DockPanel.SetDock(delBtn, Dock.Right);
            delBtn.Click += (_, _) =>
            {
                _manager.Config.Automation.ProcessRules.Remove(rule);
                _manager.SaveConfig();
                RebuildProcessRulesPanel();
                _ = Task.Run(() => _automationService.EvaluateProcessRulesOnce());
            };
            dock.Children.Add(delBtn);

            var toggle = new CheckBox
            {
                IsChecked = rule.IsEnabled,
                Content = $"{rule.ProcessName}  →  {rule.TargetMode.ToDisplayName()}",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            toggle.Checked += (_, _) =>
            {
                rule.IsEnabled = true;
                _manager.SaveConfig();
                _ = Task.Run(() => _automationService.EvaluateProcessRulesOnce());
            };
            toggle.Unchecked += (_, _) =>
            {
                rule.IsEnabled = false;
                _manager.SaveConfig();
                _ = Task.Run(() => _automationService.EvaluateProcessRulesOnce());
            };
            dock.Children.Add(toggle);

            rowBorder.Child = dock;
            ProcessRulesPanel.Children.Add(rowBorder);
        }
    }

    private void LocalApiEnabledCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        ApplyLocalApiSettingsFromUi();
    }

    private void ApplyLocalApiBtn_Click(object sender, RoutedEventArgs e)
    {
        ApplyLocalApiSettingsFromUi();
    }

    private void ApplyLocalApiSettingsFromUi()
    {
        var api = _manager.Config.Automation.LocalApi;
        api.Enabled = LocalApiEnabledCheck.IsChecked == true;
        if (int.TryParse(LocalApiPortBox.Text.Trim(), out int parsedPort))
            api.Port = Math.Clamp(parsedPort, 1024, 65535);
        LocalApiPortBox.Text = api.Port.ToString();
        if (string.IsNullOrWhiteSpace(api.BearerToken))
            api.BearerToken = ConfigStore.GenerateApiToken();
        LocalApiTokenBox.Text = api.BearerToken;

        _httpApiServer.ApplySettings(api);
        _manager.SaveConfig();
    }

    private void CopyApiTokenBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_manager.Config.Automation.LocalApi.BearerToken);
            CopyApiTokenBtn.Content = "Скопировано!";
            _ = Task.Run(async () =>
            {
                await Task.Delay(1400);
                _ = Dispatcher.BeginInvoke(() => CopyApiTokenBtn.Content = "Скопировать токен");
            });
        }
        catch { }
    }

    private void RegenerateApiTokenBtn_Click(object sender, RoutedEventArgs e)
    {
        var api = _manager.Config.Automation.LocalApi;
        api.BearerToken = ConfigStore.GenerateApiToken();
        LocalApiTokenBox.Text = api.BearerToken;
        _httpApiServer.ApplySettings(api);
        _manager.SaveConfig();
    }

    // --- Zonal RGBIC Ambilight, DDP Receiver, Notification Flashes & HEX Laboratory ---

    private sealed record NotifStyleOption(NotificationFlashStyle Style, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record HexLabStripOption(string StripId, string Label)
    {
        public override string ToString() => Label;
    }

    private void InitializeToolsAndNotificationControls()
    {
        if (NotifStyleCombo != null)
        {
            NotifStyleCombo.Items.Clear();
            foreach (var st in Enum.GetValues<NotificationFlashStyle>())
                NotifStyleCombo.Items.Add(new NotifStyleOption(st, st.ToDisplayName()));
            if (NotifStyleCombo.Items.Count > 0)
                NotifStyleCombo.SelectedIndex = 0;
        }
        UpdateHexLabPreview();
    }

    private void AmbilightSingleZoneBtn_Click(object sender, RoutedEventArgs e)
    {
        _manager.Config.ScreenSettings.MappingMode = AmbilightMappingMode.SingleZone;
        AmbilightSingleZoneBtn.IsChecked = true;
        AmbilightZonalRgbicBtn.IsChecked = false;
        ZonalRgbicEditorCard.Visibility = Visibility.Collapsed;
        _manager.NotifyInteractiveChange(resetSmoothing: true, saveDebounced: true);
    }

    private void AmbilightZonalRgbicBtn_Click(object sender, RoutedEventArgs e)
    {
        _manager.Config.ScreenSettings.MappingMode = AmbilightMappingMode.ZonalRgbic;
        AmbilightSingleZoneBtn.IsChecked = false;
        AmbilightZonalRgbicBtn.IsChecked = true;
        ZonalRgbicEditorCard.Visibility = Visibility.Visible;
        RebuildZonalSegmentsEditor();
        _manager.NotifyInteractiveChange(resetSmoothing: true, saveDebounced: true);
    }

    private void ZonalPresetUShape_Click(object sender, RoutedEventArgs e)
    {
        _manager.Config.ScreenSettings.SegmentSides = new List<AmbilightSide>
        {
            AmbilightSide.Left, AmbilightSide.Left, AmbilightSide.Left, AmbilightSide.Left,
            AmbilightSide.Top, AmbilightSide.Top, AmbilightSide.Top, AmbilightSide.Top, AmbilightSide.Top, AmbilightSide.Top, AmbilightSide.Top,
            AmbilightSide.Right, AmbilightSide.Right, AmbilightSide.Right, AmbilightSide.Right
        };
        RebuildZonalSegmentsEditor();
        _manager.NotifyInteractiveChange(resetSmoothing: true, saveDebounced: true);
    }

    private void ZonalPresetPerimeter_Click(object sender, RoutedEventArgs e)
    {
        _manager.Config.ScreenSettings.SegmentSides = ScreenSyncSettings.CreateDefaultSegmentSides();
        RebuildZonalSegmentsEditor();
        _manager.NotifyInteractiveChange(resetSmoothing: true, saveDebounced: true);
    }

    private void ZonalPresetTopOnly_Click(object sender, RoutedEventArgs e)
    {
        _manager.Config.ScreenSettings.SegmentSides = Enumerable.Repeat(AmbilightSide.Top, 15).ToList();
        RebuildZonalSegmentsEditor();
        _manager.NotifyInteractiveChange(resetSmoothing: true, saveDebounced: true);
    }

    private void QuickColorOrder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string orderTag || !Enum.TryParse<ColorOrder>(orderTag, out var order))
            return;

        foreach (var strip in _manager.GetSyncTargetStrips().Where(s => !s.IsVirtual))
            strip.ColorOrder = order;
        _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
    }

    private void RebuildZonalSegmentsEditor()
    {
        if (ZonalSegmentsPanel == null || _manager == null) return;
        ZonalSegmentsPanel.Children.Clear();

        var sides = _manager.Config.ScreenSettings.SegmentSides;
        if (sides.Count == 0)
            sides = _manager.Config.ScreenSettings.SegmentSides = ScreenSyncSettings.CreateDefaultSegmentSides();

        for (int i = 0; i < sides.Count; i++)
        {
            int idx = i;
            var side = sides[i];
            Color accent = side switch
            {
                AmbilightSide.Left => Color.FromRgb(59, 130, 246),
                AmbilightSide.Top => Color.FromRgb(16, 185, 129),
                AmbilightSide.Right => Color.FromRgb(245, 158, 11),
                AmbilightSide.Bottom => Color.FromRgb(168, 85, 247),
                _ => Color.FromRgb(100, 116, 139)
            };

            var btn = new Button
            {
                Content = $"S{idx + 1} · {side.ToShortLabel()}",
                Style = (Style)FindResource("DarkButton"),
                Padding = new Thickness(8, 4, 8, 4),
                FontSize = 10.3,
                Margin = new Thickness(0, 0, 5, 5),
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(1.5)
            };
            btn.Click += (_, _) =>
            {
                sides[idx] = sides[idx] switch
                {
                    AmbilightSide.Left => AmbilightSide.Top,
                    AmbilightSide.Top => AmbilightSide.Right,
                    AmbilightSide.Right => AmbilightSide.Bottom,
                    AmbilightSide.Bottom => AmbilightSide.Off,
                    _ => AmbilightSide.Left
                };
                RebuildZonalSegmentsEditor();
                _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
            };
            ZonalSegmentsPanel.Children.Add(btn);
        }
    }

    private void ToggleDdpBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_manager.DdpService.IsListening)
        {
            _manager.DdpService.Stop();
            if (_manager.Config.ControlMode == ControlMode.DdpNetwork)
            {
                var fallback = _lastLightModeBeforeDdp == ControlMode.DdpNetwork
                    ? ControlMode.StaticColor
                    : _lastLightModeBeforeDdp;
                _manager.SetControlMode(fallback, notifyExternal: true);
            }
        }
        else
        {
            if (int.TryParse(DdpPortBox.Text.Trim(), out int port))
                _manager.Config.DdpSettings.Port = Math.Clamp(port, 1024, 65535);
            DdpPortBox.Text = _manager.Config.DdpSettings.Port.ToString();
            if (_manager.Config.ControlMode != ControlMode.DdpNetwork)
                _lastLightModeBeforeDdp = _manager.Config.ControlMode;
            _manager.SaveConfig();
            _manager.DdpService.Start(_manager.Config.DdpSettings.Port);
            _manager.SetControlMode(ControlMode.DdpNetwork, notifyExternal: true);
        }
        UpdateDdpStatusUi();
    }

    private void UpdateDdpStatusUi()
    {
        if (DdpLiveStatusText == null || ToggleDdpBtn == null) return;
        bool listening = _manager.DdpService.IsListening;
        DdpLiveStatusText.Text = _manager.DdpService.StatusMessage;
        DdpLiveStatusText.SetResourceReference(TextBlock.ForegroundProperty, listening ? "SuccessBrush" : "TextSecondaryBrush");
        ToggleDdpBtn.Content = listening ? "Остановить DDP" : "Запустить DDP";
    }

    private async void NotifFlashEnabledCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _manager == null) return;
        _manager.Config.Automation.Notifications.Enabled = NotifFlashEnabledCheck.IsChecked == true;
        _manager.SaveConfig();
        await _notificationService.ApplySettingsAsync(_manager.Config.Automation.Notifications);
    }

    private void NotifNewColorSwatch_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var init = RgbColor.FromHexOrDefault(_newNotifColorHex, new RgbColor(88, 101, 242));
        var dlg = new ColorPickerDialog("Цвет вспышки уведомления", init, _ => { })
        {
            Owner = this,
            Icon = this.Icon
        };
        if (dlg.ShowDialog() == true)
        {
            _newNotifColorHex = dlg.SelectedColor.ToHex();
            NotifNewColorSwatch.Background = new SolidColorBrush(Color.FromRgb(dlg.SelectedColor.R, dlg.SelectedColor.G, dlg.SelectedColor.B));
        }
    }

    private void AddNotifRuleBtn_Click(object sender, RoutedEventArgs e)
    {
        string app = NotifAppBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(app)) return;
        var style = NotifStyleCombo.SelectedItem is NotifStyleOption opt ? opt.Style : NotificationFlashStyle.DoubleBlink;

        _manager.Config.Automation.Notifications.Rules.Add(new NotificationRule
        {
            AppKeyword = app,
            ColorHex = _newNotifColorHex,
            FlashStyle = style,
            IsEnabled = true
        });
        NotifAppBox.Text = string.Empty;
        _manager.SaveConfig();
        RebuildNotifRulesPanel();
    }

    private void RebuildNotifRulesPanel()
    {
        if (NotifRulesPanel == null || _manager == null) return;
        NotifRulesPanel.Children.Clear();

        var rules = _manager.Config.Automation.Notifications.Rules;
        foreach (var rule in rules.ToList())
        {
            var c = RgbColor.FromHexOrDefault(rule.ColorHex, new RgbColor(88, 101, 242));
            var border = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            border.SetResourceReference(Border.BackgroundProperty, "M3SurfaceContainerLowBrush");
            border.SetResourceReference(Border.BorderBrushProperty, "M3OutlineVariantBrush");

            var dock = new DockPanel();
            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightBtns, Dock.Right);

            var testBtn = new Button
            {
                Content = "Тест",
                Style = (Style)FindResource("DarkButton"),
                Padding = new Thickness(9, 3, 9, 3),
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 5, 0)
            };
            testBtn.Click += (_, _) => _notificationService.TriggerTestFlash(rule);
            rightBtns.Children.Add(testBtn);

            var delBtn = new Button
            {
                Content = "✕",
                Style = (Style)FindResource("DarkButton"),
                Padding = new Thickness(8, 2, 8, 2),
                FontSize = 10.8
            };
            delBtn.Click += (_, _) =>
            {
                _manager.Config.Automation.Notifications.Rules.Remove(rule);
                _manager.SaveConfig();
                RebuildNotifRulesPanel();
            };
            rightBtns.Children.Add(delBtn);
            dock.Children.Add(rightBtns);

            var leftRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var check = new CheckBox { IsChecked = rule.IsEnabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            check.Checked += (_, _) => { rule.IsEnabled = true; _manager.SaveConfig(); };
            check.Unchecked += (_, _) => { rule.IsEnabled = false; _manager.SaveConfig(); };
            leftRow.Children.Add(check);

            var dot = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)),
                BorderBrush = (Brush)FindResource("BorderStrongBrush"),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Нажмите, чтобы изменить цвет вспышки"
            };
            dot.MouseLeftButtonUp += (_, _) =>
            {
                var dlg = new ColorPickerDialog($"Цвет вспышки для {rule.AppKeyword}", c, _ => { }) { Owner = this, Icon = this.Icon };
                if (dlg.ShowDialog() == true)
                {
                    rule.ColorHex = dlg.SelectedColor.ToHex();
                    _manager.SaveConfig();
                    RebuildNotifRulesPanel();
                }
            };
            leftRow.Children.Add(dot);

            leftRow.Children.Add(new TextBlock
            {
                Text = $"{rule.AppKeyword}  •  {rule.FlashStyle.ToDisplayName()}",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            });
            dock.Children.Add(leftRow);

            border.Child = dock;
            NotifRulesPanel.Children.Add(border);
        }
    }

    private void RefreshHexLabBtn_Click(object sender, RoutedEventArgs e)
    {
        RefreshHexLabTargets();
        RebuildCustomProtocolsList();
    }

    private void RefreshHexLabTargets()
    {
        if (HexLabStripCombo == null || _manager == null) return;
        string? prevStripId = (HexLabStripCombo.SelectedItem as HexLabStripOption)?.StripId;
        HexLabStripCombo.Items.Clear();

        var connected = _manager.Config.Strips
            .Where(s => !s.IsVirtual && _bleTransport.IsConnected(s.Id))
            .ToList();

        HexLabStripOption? toSelect = null;
        foreach (var s in connected)
        {
            var opt = new HexLabStripOption(s.Id, $"{s.Name} ({s.MacFormatted})");
            HexLabStripCombo.Items.Add(opt);
            if (opt.StripId == prevStripId) toSelect = opt;
        }

        HexLabStripCombo.SelectedItem = toSelect ?? (HexLabStripCombo.Items.Count > 0 ? HexLabStripCombo.Items[0] : null);
        RefreshHexLabCharacteristics();
    }

    private void HexLabStripCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshHexLabCharacteristics();
    }

    private void RefreshHexLabCharacteristics()
    {
        if (HexLabCharCombo == null) return;
        HexLabCharCombo.Items.Clear();
        if (HexLabStripCombo.SelectedItem is not HexLabStripOption opt) return;

        var chars = _bleTransport.GetWritableCharacteristics(opt.StripId);
        foreach (var ch in chars)
            HexLabCharCombo.Items.Add(ch);
        if (HexLabCharCombo.Items.Count > 0)
            HexLabCharCombo.SelectedIndex = 0;
    }

    private void HexLabInsertToken_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string token || HexLabTemplateBox == null) return;
        string current = HexLabTemplateBox.Text.TrimEnd();
        HexLabTemplateBox.Text = string.IsNullOrEmpty(current) ? token : $"{current} {token}";
        HexLabTemplateBox.CaretIndex = HexLabTemplateBox.Text.Length;
        UpdateHexLabPreview();
    }

    private void HexLabColorSwatch_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var dlg = new ColorPickerDialog("Тестовый цвет для HEX-лаборатории", _hexLabColor, c =>
        {
            _hexLabColor = c;
            UpdateHexLabPreview();
        })
        {
            Owner = this,
            Icon = this.Icon
        };
        if (dlg.ShowDialog() == true)
            _hexLabColor = dlg.SelectedColor;
        UpdateHexLabPreview();
    }

    private void HexLabBriSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (HexLabBriText != null)
            HexLabBriText.Text = ((int)Math.Round(e.NewValue)).ToString();
        UpdateHexLabPreview();
    }

    private void HexLabInputs_Changed(object sender, TextChangedEventArgs e)
    {
        UpdateHexLabPreview();
    }

    private void UpdateHexLabPreview()
    {
        if (HexLabPreviewText == null || HexLabTemplateBox == null || HexLabBriSlider == null) return;
        if (HexLabColorSwatch != null)
            HexLabColorSwatch.Background = new SolidColorBrush(Color.FromRgb(_hexLabColor.R, _hexLabColor.G, _hexLabColor.B));
        if (HexLabRgbText != null)
            HexLabRgbText.Text = $"R={_hexLabColor.R} G={_hexLabColor.G} B={_hexLabColor.B}";

        byte bri = (byte)Math.Clamp(Math.Round(HexLabBriSlider.Value), 0, 255);
        if (HexTemplateEngine.TryRender(HexLabTemplateBox.Text, _hexLabColor.R, _hexLabColor.G, _hexLabColor.B, bri, out var bytes, out var err))
        {
            HexLabPreviewText.Text = bytes.Length > 0
                ? $"Итоговые байты ({bytes.Length}): {HexTemplateEngine.FormatHex(bytes)}"
                : "Введите HEX-байты или переменные шаблона";
            HexLabPreviewText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        }
        else
        {
            HexLabPreviewText.Text = $"Ошибка шаблона: {err}";
            HexLabPreviewText.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        }
    }

    private async void HexLabSendBtn_Click(object sender, RoutedEventArgs e)
    {
        if (HexLabStripCombo.SelectedItem is not HexLabStripOption stripOpt)
        {
            HexLabResultText.Text = "Сначала подключите реальную Bluetooth-ленту.";
            return;
        }

        byte bri = (byte)Math.Clamp(Math.Round(HexLabBriSlider.Value), 0, 255);
        if (!HexTemplateEngine.TryRender(HexLabTemplateBox.Text, _hexLabColor.R, _hexLabColor.G, _hexLabColor.B, bri, out var payload, out var err) || payload.Length == 0)
        {
            HexLabResultText.Text = string.IsNullOrEmpty(err) ? "Пакет пуст." : err;
            return;
        }

        Guid charUuid = HexLabCharCombo.SelectedItem is GattCharacteristicInfo chInfo
            ? chInfo.CharacteristicUuid
            : Guid.Empty;

        HexLabSendBtn.IsEnabled = false;
        try
        {
            var (_, message) = await _bleTransport.SendRawToCharacteristicAsync(stripOpt.StripId, charUuid, payload);
            HexLabResultText.Text = message;
        }
        finally
        {
            HexLabSendBtn.IsEnabled = true;
        }
    }

    private void ExportCustomProtocolBtn_Click(object sender, RoutedEventArgs e)
    {
        string name = HexLabProtoNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            HexLabResultText.Text = "Укажите название протокола.";
            return;
        }

        if (!HexTemplateEngine.TryRender(HexLabTemplateBox.Text, 255, 0, 128, 255, out var testBytes, out var err) || testBytes.Length == 0)
        {
            HexLabResultText.Text = string.IsNullOrEmpty(err) ? "Заполните шаблон цвета перед экспортом." : err;
            return;
        }

        var prefixes = HexLabPrefixesBox.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var serviceUuids = new List<string>();
        var writeCharUuids = new List<string>();
        if (HexLabCharCombo.SelectedItem is GattCharacteristicInfo chInfo)
        {
            serviceUuids.Add(chInfo.ServiceUuid.ToString("D"));
            writeCharUuids.Add(chInfo.CharacteristicUuid.ToString("D"));
        }

        var def = new CustomProtocolDefinition
        {
            Id = CustomJsonLedProtocol.SanitizeId(name),
            Name = name,
            NamePrefixes = prefixes,
            ServiceUuids = serviceUuids,
            WriteCharacteristicUuids = writeCharUuids,
            PreferredWriteMode = BleWriteMode.WriteWithoutResponse,
            PowerOnTemplate = HexLabPowerOnBox.Text.Trim(),
            PowerOffTemplate = HexLabPowerOffBox.Text.Trim(),
            ColorTemplate = HexLabTemplateBox.Text.Trim()
        };

        try
        {
            string savedPath = CustomProtocolLoader.SaveDefinition(def);
            int total = LedProtocolRegistry.ReloadCustomProtocolsFromDirectory();
            RebuildCustomProtocolsList();
            HexLabResultText.Text = $"Протокол сохранён в {savedPath} и сразу подключён (всего JSON-протоколов: {total}).";
        }
        catch (Exception ex)
        {
            HexLabResultText.Text = $"Ошибка сохранения JSON: {ex.Message}";
        }
    }

    private void ReloadCustomProtocolsBtn_Click(object sender, RoutedEventArgs e)
    {
        int total = LedProtocolRegistry.ReloadCustomProtocolsFromDirectory();
        RebuildCustomProtocolsList();
        HexLabResultText.Text = $"Загружено кастомных JSON-протоколов из %AppData%\\4NECT\\CustomProtocols\\: {total}.";
    }

    private void RebuildCustomProtocolsList()
    {
        if (CustomProtocolsListPanel == null) return;
        CustomProtocolsListPanel.Children.Clear();

        var customs = LedProtocolRegistry.GetCustomProtocols();
        if (customs.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = "Пока нет кастомных протоколов. Соберите шаблон выше и нажмите «экспортировать в CustomProtocols (.json)».",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            CustomProtocolsListPanel.Children.Add(empty);
            return;
        }

        foreach (var proto in customs)
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 5)
            };
            card.SetResourceReference(Border.BackgroundProperty, "M3SurfaceContainerLowBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "M3OutlineVariantBrush");

            string prefixes = proto.Definition.NamePrefixes.Count > 0
                ? string.Join(", ", proto.Definition.NamePrefixes)
                : "по UUID / вручную";
            card.Child = new TextBlock
            {
                Text = $"{proto.DisplayName}  •  префиксы: {prefixes}  •  шаблон: {proto.Definition.ColorTemplate}",
                FontSize = 11,
                FontFamily = new FontFamily("Consolas"),
                TextWrapping = TextWrapping.Wrap
            };
            CustomProtocolsListPanel.Children.Add(card);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_isExplicitExit)
        {
            e.Cancel = true;
            _isWindowRenderingActive = false;
            StopAudioPillWakeAnimation();
            if (AudioSourcePopup != null && AudioSourcePopup.IsOpen)
                AudioSourcePopup.IsOpen = false;
            Hide();
            _trayService.ShowMinimizedHintOnce();
            return;
        }

        PerformExplicitShutdownCleanup();
        Application.Current.Shutdown();
    }

    private void PerformExplicitShutdownCleanup()
    {
        if (_shutdownCleanedUp) return;
        _shutdownCleanedUp = true;

        _manager?.SaveConfig(immediate: true);
        _windowsThemeService.SystemAppearanceChanged -= OnWindowsSystemAppearanceChanged;
        _windowsThemeService.Dispose();
        _hotkeyService.Dispose();
        _automationService.Dispose();
        _notificationService.Dispose();
        _httpApiServer.Dispose();
        _trayService.Dispose();
        _manager?.Dispose();
    }
}
