using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using FourNect.Core.Localization;
using FourNect.Core.Models;
using FourNect.Core.Protocols;
using FourNect.Services;

namespace FourNect.Views;

public partial class StripSettingsDialog : Window
{
    private static readonly StripProtocol[] OrderedBleProtocols =
    {
        StripProtocol.Auto,
        StripProtocol.MelkSymphony,
        StripProtocol.ElkBledom,
        StripProtocol.Triones,
        StripProtocol.BanlanX,
        StripProtocol.MagicHomeZengge,
        StripProtocol.GoveeRgbic,
        StripProtocol.GoveeBle,
        StripProtocol.LedDmx,
        StripProtocol.QhmFast,
        StripProtocol.QhmDream,
        StripProtocol.ElkBledomAlt,
        StripProtocol.Sp110e,
        StripProtocol.BjLed,
        StripProtocol.KeepSmile
    };

    private sealed record ProtocolOption(StripProtocol Protocol, string Label, string CustomId = "")
    {
        public override string ToString() => Label;
    }

    private sealed record ColorOrderOption(ColorOrder Order, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record WriteModeOption(BleWriteMode Mode, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly (string Name, string[] Hexes)[] RoadDiyPalettes =
    {
        ("Киберпанк", new[] { "#FF0080", "#8B5CF6", "#00E5FF" }),
        ("Закат", new[] { "#FF3D00", "#FF2E93", "#FFD166" }),
        ("Радуга", new[] { "#FF0000", "#FF9900", "#00E676", "#00B4FF", "#8B5CF6" }),
        ("Северное сияние", new[] { "#10F5A5", "#00C6FF", "#9448FF" }),
        ("Мои цвета", Array.Empty<string>())
    };

    private readonly LedStripConfig _strip;
    private readonly StripNetworkManager _manager;
    private bool _isInitialized;
    private bool _driverResetApplied;
    private string _selectedRoadPalette = "Киберпанк";

    public bool Deleted { get; private set; }

    public StripSettingsDialog(LedStripConfig strip, StripNetworkManager manager)
    {
        InitializeComponent();
        WpfUiLocalizer.Apply(this);
        _strip = strip;
        _manager = manager;

        string settingsPrefix = AppLocalizer.Pick("Настройки", "Settings");
        DialogTitleText.Text = $"{settingsPrefix} • {strip.Name}";
        Title = $"{settingsPrefix} • {strip.Name}";
        NameBox.Text = strip.Name;
        MacText.Text = strip.IsVirtual
            ? AppLocalizer.Pick(
                "Виртуальная лента на экране — помогает проверять цвета и эффекты без Bluetooth",
                "Virtual on-screen strip — great for previewing colors and effects without Bluetooth")
            : AppLocalizer.Pick(
                $"Bluetooth-адрес: {strip.MacFormatted}  •  Протокол: {strip.EffectiveProtocol.ToShortName()}",
                $"Bluetooth address: {strip.MacFormatted}  •  Protocol: {strip.EffectiveProtocol.ToShortName()}");

        var workArea = SystemParameters.WorkArea;
        if (Height > workArea.Height - 40)
            Height = Math.Max(520, workArea.Height - 40);

        // Groups / Zones
        foreach (var g in manager.Config.Groups)
            GroupCombo.Items.Add(g);
        if (!manager.Config.Groups.Contains(strip.GroupName))
            GroupCombo.Items.Add(strip.GroupName);
        GroupCombo.SelectedItem = strip.GroupName;

        // Protocols (Built-in + dynamically loaded Custom JSON protocols)
        if (strip.IsVirtual)
        {
            var opt = new ProtocolOption(StripProtocol.Virtual, StripProtocol.Virtual.ToDisplayName());
            ProtocolCombo.Items.Add(opt);
            ProtocolCombo.SelectedItem = opt;
        }
        else
        {
            foreach (var p in OrderedBleProtocols)
            {
                var opt = new ProtocolOption(p, p.ToDisplayName());
                ProtocolCombo.Items.Add(opt);
                if (p == strip.Protocol && strip.Protocol != StripProtocol.CustomJson)
                    ProtocolCombo.SelectedItem = opt;
            }

            foreach (var custom in LedProtocolRegistry.GetCustomProtocols())
            {
                var opt = new ProtocolOption(StripProtocol.CustomJson, custom.DisplayName, custom.CustomId);
                ProtocolCombo.Items.Add(opt);
                if (strip.Protocol == StripProtocol.CustomJson &&
                    string.Equals(strip.CustomProtocolId, custom.CustomId, StringComparison.OrdinalIgnoreCase))
                {
                    ProtocolCombo.SelectedItem = opt;
                }
            }
        }
        if (ProtocolCombo.SelectedItem == null && ProtocolCombo.Items.Count > 0)
            ProtocolCombo.SelectedIndex = 0;

        // Color orders
        foreach (var o in Enum.GetValues<ColorOrder>())
        {
            var opt = new ColorOrderOption(o, o.ToDisplayName());
            ColorOrderCombo.Items.Add(opt);
            if (o == strip.ColorOrder)
                ColorOrderCombo.SelectedItem = opt;
        }
        if (ColorOrderCombo.SelectedItem == null && ColorOrderCombo.Items.Count > 0)
            ColorOrderCombo.SelectedIndex = 0;

        // White balance per-strip calibration
        WbRSlider.Value = Math.Clamp(Math.Round(strip.WhiteBalanceR * 100.0), 20, 100);
        WbGSlider.Value = Math.Clamp(Math.Round(strip.WhiteBalanceG * 100.0), 20, 100);
        WbBSlider.Value = Math.Clamp(Math.Round(strip.WhiteBalanceB * 100.0), 20, 100);
        UpdateWhiteBalanceLabels();

        // Manual BLE Write Mode selector
        foreach (var wm in Enum.GetValues<BleWriteMode>())
        {
            var opt = new WriteModeOption(wm, wm.ToDisplayName());
            WriteModeCombo.Items.Add(opt);
            if (wm == strip.WriteMode)
                WriteModeCombo.SelectedItem = opt;
        }
        if (WriteModeCombo.SelectedItem == null && WriteModeCombo.Items.Count > 0)
            WriteModeCombo.SelectedIndex = 0;

        BrightnessSlider.Value = Math.Clamp(Math.Round(strip.BrightnessScale * 100.0), 10, 100);
        BrightnessValueText.Text = $"{(int)BrightnessSlider.Value}%";

        // Per-strip EMA color smoothing & Gamma 2.2 LUT
        ColorSmoothingSlider.Value = Math.Clamp(Math.Round(strip.ColorSmoothing * 100.0), 0, 100);
        GammaCorrectionToggle.IsChecked = strip.GammaCorrectionEnabled;

        bool isConnectedBle = !strip.IsVirtual && manager.BleTransport.IsConnected(strip.Id);
        FlashBtn.IsEnabled = isConnectedBle;
        TestRedBtn.IsEnabled = isConnectedBle;
        TestGreenBtn.IsEnabled = isConnectedBle;
        TestBlueBtn.IsEnabled = isConnectedBle;
        AutoCycleBtn.IsEnabled = isConnectedBle;
        ExportDiagnosticsBtn.IsEnabled = !strip.IsVirtual;

        DiagnosticsBox.Text = strip.IsVirtual
            ? AppLocalizer.Pick(
                "Это тестовый макет на экране. Когда подключите настоящую Bluetooth-ленту, здесь появится её техническая информация.",
                "This is a virtual preview strip. Connect a real Bluetooth strip to view GATT diagnostics here.")
            : manager.BleTransport.GetDiagnostics(strip.Id);

        _isInitialized = true;
        UpdateWhiteBalanceLabels();
        UpdateColorSmoothingLabel();
        UpdateDriverAndRgbicUi();

        // Force clean immediate themed repaint on first show (prevents DWM white-frame flicker)
        Loaded += (_, _) =>
        {
            InvalidateVisual();
            UpdateLayout();
        };
        ContentRendered += (_, _) => InvalidateVisual();
    }

    private DeviceCapabilities GetCurrentSelectedCapabilities()
    {
        if (_strip.IsVirtual)
            return StripDriverRegistry.VirtualProfile;

        if (ProtocolCombo?.SelectedItem is ProtocolOption po)
        {
            return StripDriverRegistry.Resolve(
                _strip.Name,
                po.Protocol,
                _strip.ResolvedProtocol,
                customProtocolId: po.CustomId);
        }

        return StripDriverRegistry.Resolve(_strip);
    }

    private void ProtocolCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        _driverResetApplied = false;
        UpdateDriverAndRgbicUi();
    }

    private void ResetDriverBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_strip.IsVirtual) return;

        var autoCaps = StripDriverRegistry.Resolve(_strip.Name, StripProtocol.Auto, _strip.ResolvedProtocol);
        _driverResetApplied = true;

        bool prevInit = _isInitialized;
        _isInitialized = false;
        try
        {
            // Select "Auto" protocol option
            foreach (var item in ProtocolCombo.Items)
            {
                if (item is ProtocolOption po && po.Protocol == StripProtocol.Auto)
                {
                    ProtocolCombo.SelectedItem = po;
                    break;
                }
            }

            foreach (var item in ColorOrderCombo.Items)
            {
                if (item is ColorOrderOption co && co.Order == autoCaps.DefaultChannelOrder)
                {
                    ColorOrderCombo.SelectedItem = co;
                    break;
                }
            }

            foreach (var item in WriteModeCombo.Items)
            {
                if (item is WriteModeOption wm && wm.Mode == autoCaps.RecommendedWriteMode)
                {
                    WriteModeCombo.SelectedItem = wm;
                    break;
                }
            }

            ColorSmoothingSlider.Value = Math.Clamp(Math.Round(autoCaps.DefaultSmoothing * 100.0), 0, 100);
            GammaCorrectionToggle.IsChecked = autoCaps.DefaultGamma;
            WbRSlider.Value = 100;
            WbGSlider.Value = 100;
            WbBSlider.Value = 100;
            BrightnessSlider.Value = 100;
            BrightnessValueText.Text = "100%";
        }
        finally
        {
            _isInitialized = prevInit;
        }

        UpdateWhiteBalanceLabels();
        UpdateColorSmoothingLabel();
        UpdateDriverAndRgbicUi();
    }

    private void UpdateDriverAndRgbicUi()
    {
        if (DriverTitleText == null || RgbicFeaturesCard == null)
            return;

        var caps = GetCurrentSelectedCapabilities();
        bool isAutoMode = ProtocolCombo?.SelectedItem is ProtocolOption po && po.Protocol == StripProtocol.Auto;
        bool isAutoConfigured = !_strip.IsVirtual && (_driverResetApplied || (isAutoMode && !_strip.IsUserCustomized));

        DriverTitleText.Text = _strip.IsVirtual
            ? $"{AppLocalizer.Pick("Драйвер", "Driver")}: {caps.GetLocalizedDriverName()}"
            : $"{AppLocalizer.Pick("Драйвер", "Driver")}: {caps.GetLocalizedDriverName()}" +
              (isAutoConfigured ? AppLocalizer.Pick(" (настроен автоматически)", " (auto-configured)") : "");
        if (DriverRgbicBadge != null)
            DriverRgbicBadge.Visibility = caps.IsAddressableRgbic ? Visibility.Visible : Visibility.Collapsed;
        if (ResetDriverBtn != null)
            ResetDriverBtn.Visibility = _strip.IsVirtual ? Visibility.Collapsed : Visibility.Visible;

        MacText.Text = _strip.IsVirtual
            ? AppLocalizer.Pick(
                "Виртуальная лента на экране — помогает проверять цвета и эффекты без Bluetooth",
                "Virtual on-screen strip — preview colors and effects without Bluetooth")
            : $"{AppLocalizer.Pick("Bluetooth-адрес", "Bluetooth address")}: {_strip.MacFormatted}  •  {caps.BuildCapabilitySummary()}";

        // Strictly hide all RGBIC sections when IsAddressableRgbic == false (e.g. ELK-BLEDDM, ELK-BLEDOB)
        if (!caps.IsAddressableRgbic)
        {
            RgbicFeaturesCard.Visibility = Visibility.Collapsed;
            return;
        }

        RgbicFeaturesCard.Visibility = Visibility.Visible;
        if (RgbicCapabilitiesText != null)
            RgbicCapabilitiesText.Text = caps.BuildCapabilitySummary();

        bool isConnected = !_strip.IsVirtual && _manager.BleTransport.IsConnected(_strip.Id);
        if (DialogDiyRoadSection != null)
            DialogDiyRoadSection.Visibility = caps.SupportsSceneDiyFlow ? Visibility.Visible : Visibility.Collapsed;
        if (LaunchDialogRoadFlowBtn != null)
            LaunchDialogRoadFlowBtn.IsEnabled = isConnected;
        if (ReturnStripToNetworkBtn != null)
            ReturnStripToNetworkBtn.IsEnabled = isConnected;

        if (caps.SupportsSceneDiyFlow)
            RebuildDialogRoadPalettePills();

        RebuildDialogQuickRoadButtons(caps, isConnected);

        if (DialogRgbicStatusText != null)
        {
            if (_manager.IsStripRunningHardwareEffect(_strip.Id))
            {
                string? label = _manager.HardwareEffects.GetActiveLabel(_strip.Id);
                DialogRgbicStatusText.Text = AppLocalizer.Pick(
                    $"Сейчас на чипе: {label ?? "Аппаратный режим"}",
                    $"Running on chip: {label ?? "Hardware mode"}");
                DialogRgbicStatusText.Visibility = Visibility.Visible;
            }
            else if (!isConnected)
            {
                DialogRgbicStatusText.Text = AppLocalizer.Pick(
                    "Подключите ленту по Bluetooth, чтобы запускать эффекты на чипе.",
                    "Connect this strip via Bluetooth to launch onboard chip effects.");
                DialogRgbicStatusText.Visibility = Visibility.Visible;
            }
            else
            {
                DialogRgbicStatusText.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void RebuildDialogRoadPalettePills()
    {
        if (DialogDiyPalettePanel == null) return;
        DialogDiyPalettePanel.Children.Clear();

        foreach (var (name, hexes) in RoadDiyPalettes)
        {
            string captured = name;
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            string[] stops = hexes.Length > 0
                ? hexes
                : new[] { _manager.Config.StaticColorHex, _manager.Config.SecondaryColorHex, _manager.Config.StaticColorHex };
            for (int i = 0; i < stops.Length; i++)
            {
                var c = RgbColor.FromHexOrDefault(stops[i], new RgbColor(124, 58, 237));
                grad.GradientStops.Add(new GradientStop(Color.FromRgb(c.R, c.G, c.B), i / (double)Math.Max(1, stops.Length - 1)));
            }
            grad.Freeze();

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new Border
            {
                Width = 18,
                Height = 7,
                CornerRadius = new CornerRadius(3.5),
                Background = grad,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            row.Children.Add(new TextBlock { Text = LocalizeRoadPaletteName(name), VerticalAlignment = VerticalAlignment.Center });

            var chip = new ToggleButton
            {
                Content = row,
                Style = (Style)FindResource("SidebarGroupChipToggle"),
                IsChecked = string.Equals(_selectedRoadPalette, name, StringComparison.OrdinalIgnoreCase),
                Margin = new Thickness(0, 0, 5, 5)
            };
            chip.Click += (_, _) =>
            {
                _selectedRoadPalette = captured;
                RebuildDialogRoadPalettePills();
            };
            DialogDiyPalettePanel.Children.Add(chip);
        }
    }

    private void RebuildDialogQuickRoadButtons(DeviceCapabilities caps, bool isConnected)
    {
        if (DialogQuickRoadButtonsPanel == null || DialogQuickRoadEffectsSection == null)
            return;

        DialogQuickRoadButtonsPanel.Children.Clear();

        if (caps.ProtocolId == StripProtocol.MelkSymphony)
        {
            DialogQuickRoadEffectsSection.Visibility = Visibility.Visible;
            foreach (var preset in MelkSymphonyProtocol.CuratedRoadPresets.Where(p => !p.IsSceneDiyFlow))
            {
                var captured = preset;
                var btn = new Button
                {
                    Content = captured.DisplayName,
                    Style = (Style)FindResource("DarkButton"),
                    Padding = new Thickness(10, 5, 10, 5),
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 6, 6),
                    IsEnabled = isConnected,
                    ToolTip = captured.DisplayDescription
                };
                btn.Click += async (_, _) =>
                {
                    byte spd = (byte)Math.Clamp(Math.Round(DialogRoadSpeedSlider?.Value ?? captured.RecommendedSpeed), 10, 100);
                    int sent = await _manager.SendHardwareEffectAsync(
                        captured.ModeIndex,
                        symphonyOnly: true,
                        specificStripId: _strip.Id,
                        speed0To100: spd);
                    if (DialogRgbicStatusText != null)
                    {
                        DialogRgbicStatusText.Visibility = Visibility.Visible;
                        DialogRgbicStatusText.Text = sent > 0
                            ? AppLocalizer.Pick(
                                $"Запущено: {captured.DisplayName} (#{captured.ModeIndex}) • Чтобы вернуть общую сеть, смените режим на главном экране или нажмите «Вернуть в общую сеть».",
                                $"Running: {captured.DisplayName} (#{captured.ModeIndex}) • Switch any main mode or click «Return to network sync» to rejoin.")
                            : AppLocalizer.Pick("Лента не подключена по Bluetooth.", "Strip is not connected via Bluetooth.");
                    }
                };
                DialogQuickRoadButtonsPanel.Children.Add(btn);
            }
            return;
        }

        if (caps.SupportsHardwareModes)
        {
            var modes = BleProtocolEncoder.GetHardwareModes(caps.ProtocolId).Take(5).ToList();
            DialogQuickRoadEffectsSection.Visibility = modes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var m in modes)
            {
                var captured = m;
                var btn = new Button
                {
                    Content = captured.Name,
                    Style = (Style)FindResource("DarkButton"),
                    Padding = new Thickness(10, 5, 10, 5),
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 6, 6),
                    IsEnabled = isConnected
                };
                btn.Click += async (_, _) =>
                {
                    int sent = await _manager.SendHardwareEffectAsync(captured.ModeByte, specificStripId: _strip.Id);
                    if (DialogRgbicStatusText != null)
                    {
                        DialogRgbicStatusText.Visibility = Visibility.Visible;
                        DialogRgbicStatusText.Text = sent > 0
                            ? $"Запущено на чипе: {captured.Name}"
                            : "Лента не подключена по Bluetooth.";
                    }
                };
                DialogQuickRoadButtonsPanel.Children.Add(btn);
            }
            return;
        }

        DialogQuickRoadEffectsSection.Visibility = Visibility.Collapsed;
    }

    private void DialogRoadSpeedSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isInitialized || DialogRoadSpeedText == null) return;
        DialogRoadSpeedText.Text = $"{(int)Math.Round(e.NewValue)}%";
    }

    private async void LaunchDialogRoadFlowBtn_Click(object sender, RoutedEventArgs e)
    {
        if (LaunchDialogRoadFlowBtn != null)
            LaunchDialogRoadFlowBtn.IsEnabled = false;
        try
        {
            var entry = RoadDiyPalettes.FirstOrDefault(p =>
                string.Equals(p.Name, _selectedRoadPalette, StringComparison.OrdinalIgnoreCase));
            IReadOnlyList<RgbColor> palette = entry.Hexes != null && entry.Hexes.Length > 0
                ? entry.Hexes.Select(h => RgbColor.FromHexOrDefault(h, RgbColor.White)).ToArray()
                : new[]
                {
                    RgbColor.FromHexOrDefault(_manager.Config.StaticColorHex, new RgbColor(124, 58, 237)),
                    RgbColor.FromHexOrDefault(_manager.Config.SecondaryColorHex, new RgbColor(6, 182, 212))
                };

            bool gradient = DialogRoadGradientToggle?.IsChecked == true;
            byte speed = (byte)Math.Clamp(Math.Round(DialogRoadSpeedSlider?.Value ?? 58.0), 10, 100);
            var (sent, pkts) = await _manager.SendSymphonySceneDiyAsync(
                palette,
                MelkSymphonyProtocol.SceneDiyModeFlow,
                gradient,
                speed,
                specificStripId: _strip.Id);

            if (DialogRgbicStatusText != null)
            {
                DialogRgbicStatusText.Visibility = Visibility.Visible;
                DialogRgbicStatusText.Text = sent > 0
                    ? AppLocalizer.Pick(
                        $"Плавная дорога «{LocalizeRoadPaletteName(_selectedRoadPalette)}» запущена на чипе ({pkts} пакетов).",
                        $"Smooth road «{LocalizeRoadPaletteName(_selectedRoadPalette)}» launched on chip ({pkts} packets).")
                    : AppLocalizer.Pick(
                        "Не удалось отправить — проверьте Bluetooth-подключение ленты.",
                        "Failed to send — check the strip's Bluetooth connection.");
            }
        }
        finally
        {
            if (LaunchDialogRoadFlowBtn != null)
                LaunchDialogRoadFlowBtn.IsEnabled = _manager.BleTransport.IsConnected(_strip.Id);
        }
    }

    private static string LocalizeRoadPaletteName(string ruName) => ruName switch
    {
        "Киберпанк" => AppLocalizer.Pick("Киберпанк", "Cyberpunk"),
        "Закат" => AppLocalizer.Pick("Закат", "Sunset"),
        "Радуга" => AppLocalizer.Pick("Радуга", "Rainbow"),
        "Северное сияние" => AppLocalizer.Pick("Северное сияние", "Aurora"),
        "Мои цвета" => AppLocalizer.Pick("Мои цвета", "My Colors"),
        _ => ruName
    };

    private async void ReturnStripToNetworkBtn_Click(object sender, RoutedEventArgs e)
    {
        await _manager.ReturnStripToNetworkAsync(_strip.Id);
        if (DialogRgbicStatusText != null)
        {
            DialogRgbicStatusText.Visibility = Visibility.Visible;
            DialogRgbicStatusText.Text = AppLocalizer.Pick(
                "Лента возвращена в общую синхронную сеть 4NECT.",
                "Strip returned to synchronized 4NECT network.");
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
            e.Handled = true;
        }
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isInitialized || BrightnessValueText == null) return;
        BrightnessValueText.Text = $"{(int)Math.Round(e.NewValue)}%";
    }

    private void WhiteBalanceSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isInitialized) return;
        UpdateWhiteBalanceLabels();
    }

    private void ColorSmoothingSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isInitialized) return;
        UpdateColorSmoothingLabel();
    }

    private void UpdateColorSmoothingLabel()
    {
        if (ColorSmoothingValueText == null || ColorSmoothingSlider == null)
            return;

        int pct = (int)Math.Round(ColorSmoothingSlider.Value);
        ColorSmoothingValueText.Text = pct == 0
            ? AppLocalizer.Pick("0% (мгновенно)", "0% (instant)")
            : (pct == 100 ? AppLocalizer.Pick("100% (шёлк)", "100% (silky)") : $"{pct}%");
    }

    private void UpdateWhiteBalanceLabels()
    {
        if (WbRText == null || WbGText == null || WbBText == null ||
            WbRSlider == null || WbGSlider == null || WbBSlider == null)
            return;

        WbRText.Text = $"{(int)Math.Round(WbRSlider.Value)}%";
        WbGText.Text = $"{(int)Math.Round(WbGSlider.Value)}%";
        WbBText.Text = $"{(int)Math.Round(WbBSlider.Value)}%";
    }

    private async void FlashBtn_Click(object sender, RoutedEventArgs e)
    {
        FlashBtn.IsEnabled = false;
        try
        {
            await _manager.FlashIdentifyStripAsync(_strip.Id);
        }
        finally
        {
            FlashBtn.IsEnabled = true;
        }
    }

    private async void TestRedBtn_Click(object sender, RoutedEventArgs e) => await SendSingleTestColorAsync(new RgbColor(255, 0, 0));
    private async void TestGreenBtn_Click(object sender, RoutedEventArgs e) => await SendSingleTestColorAsync(new RgbColor(0, 255, 0));
    private async void TestBlueBtn_Click(object sender, RoutedEventArgs e) => await SendSingleTestColorAsync(new RgbColor(0, 0, 255));

    private async void AutoCycleBtn_Click(object sender, RoutedEventArgs e)
    {
        AutoCycleBtn.IsEnabled = false;
        AutoCycleStatusText.Visibility = Visibility.Visible;
        try
        {
            await _manager.AutoCycleProtocolsTestAsync(_strip.Id, proto =>
            {
                Dispatcher.Invoke(() =>
                {
                    AutoCycleStatusText.Visibility = Visibility.Visible;
                    AutoCycleStatusText.Text = $"Пробуем: {proto.ToDisplayName()} — смотрите, загорелась ли лента зелёным!";
                });
            });
            AutoCycleStatusText.Text = "Перебор завершён. Выберите сверху тот тип, на котором лента загорелась зелёным, и нажмите «Сохранить».";
        }
        finally
        {
            AutoCycleBtn.IsEnabled = true;
        }
    }

    private void ExportDiagnosticsBtn_Click(object sender, RoutedEventArgs e)
    {
        string safeName = new string(_strip.Name.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (string.IsNullOrWhiteSpace(safeName))
            safeName = "strip";

        var dlg = new SaveFileDialog
        {
            Title = "Экспорт диагностики BLE-ленты",
            Filter = "Текстовый отчёт (*.txt)|*.txt",
            DefaultExt = ".txt",
            FileName = $"4nect_diagnostics_{safeName}.txt"
        };

        if (dlg.ShowDialog(this) != true)
            return;

        try
        {
            string report = _manager.BleTransport.BuildDiagnosticsExportReport(_strip);
            File.WriteAllText(dlg.FileName, report, Encoding.UTF8);
            AutoCycleStatusText.Visibility = Visibility.Visible;
            AutoCycleStatusText.Text = $"Диагностика сохранена в {Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось сохранить файл диагностики:\n{ex.Message}",
                "4NECT — Экспорт диагностики",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private (StripProtocol Protocol, string CustomId) GetSelectedProtocol()
    {
        if (ProtocolCombo.SelectedItem is ProtocolOption po)
        {
            return po.Protocol == StripProtocol.Auto
                ? (_strip.ResolvedProtocol, _strip.CustomProtocolId)
                : (po.Protocol, po.CustomId);
        }
        return (_strip.EffectiveProtocol, _strip.CustomProtocolId);
    }

    private async Task SendSingleTestColorAsync(RgbColor color)
    {
        var (selectedProtocol, customId) = GetSelectedProtocol();
        var selectedOrder = ColorOrderCombo.SelectedItem is ColorOrderOption co ? co.Order : _strip.ColorOrder;
        await _manager.BleTransport.SendColorAsync(_strip.Id, color, selectedProtocol, selectedOrder, force: true, customProtocolId: customId);
    }

    private async void DeleteBtn_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            $"Удалить ленту «{_strip.Name}»?",
            "Удалить ленту",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes) return;

        await _manager.RemoveStripAsync(_strip.Id);
        Deleted = true;
        DialogResult = true;
        Close();
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        string newName = NameBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(newName))
            _strip.Name = newName;

        if (GroupCombo.SelectedItem is string grp && !string.IsNullOrWhiteSpace(grp))
            _strip.GroupName = grp;

        if (ProtocolCombo.SelectedItem is ProtocolOption po)
        {
            _strip.Protocol = po.Protocol;
            _strip.CustomProtocolId = po.CustomId;
            _manager.BleTransport.UpdateSessionProtocol(_strip.Id, po.Protocol, po.CustomId);
        }

        if (ColorOrderCombo.SelectedItem is ColorOrderOption co)
            _strip.ColorOrder = co.Order;

        _strip.WhiteBalanceR = Math.Clamp(Math.Round(WbRSlider.Value / 100.0, 2), 0.2, 1.0);
        _strip.WhiteBalanceG = Math.Clamp(Math.Round(WbGSlider.Value / 100.0, 2), 0.2, 1.0);
        _strip.WhiteBalanceB = Math.Clamp(Math.Round(WbBSlider.Value / 100.0, 2), 0.2, 1.0);

        if (WriteModeCombo.SelectedItem is WriteModeOption wm)
        {
            _strip.WriteMode = wm.Mode;
            _manager.BleTransport.UpdateSessionWriteMode(_strip.Id, wm.Mode);
        }

        _strip.BrightnessScale = Math.Clamp(BrightnessSlider.Value / 100.0, 0.1, 1.0);
        _strip.ColorSmoothing = Math.Clamp(Math.Round(ColorSmoothingSlider.Value / 100.0, 2), 0.0, 1.0);
        _strip.GammaCorrectionEnabled = GammaCorrectionToggle.IsChecked == true;
        if (!_strip.IsVirtual)
        {
            if (_driverResetApplied)
            {
                _strip.IsDriverAutoConfigured = true;
                _strip.IsUserCustomized = false;
            }
            else
            {
                _strip.IsUserCustomized = true;
            }
        }
        _manager.SaveConfig();
        _manager.NotifyInteractiveChange(resetSmoothing: false, saveDebounced: false);

        DialogResult = true;
        Close();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
