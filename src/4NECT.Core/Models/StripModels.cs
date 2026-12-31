namespace FourNect.Core.Models;

public sealed class LedStripConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "RGB IC Лента";
    public ulong BleAddress { get; set; }
    public string MacFormatted { get; set; } = string.Empty;
    public bool IsVirtual { get; set; }
    public StripProtocol Protocol { get; set; } = StripProtocol.Auto;
    public StripProtocol ResolvedProtocol { get; set; } = StripProtocol.ElkBledom;
    public string CustomProtocolId { get; set; } = string.Empty;
    public ColorOrder ColorOrder { get; set; } = ColorOrder.RGB;
    public double WhiteBalanceR { get; set; } = 1.0;
    public double WhiteBalanceG { get; set; } = 1.0;
    public double WhiteBalanceB { get; set; } = 1.0;
    public double ColorSmoothing { get; set; } = 0.25;
    public bool GammaCorrectionEnabled { get; set; } = true;
    public string GroupName { get; set; } = "Общая сеть";
    public bool IsEnabledInSync { get; set; } = true;
    public double BrightnessScale { get; set; } = 1.0;
    public int LedCount { get; set; } = 24;
    public int OrderIndex { get; set; }
    public bool HasEverConnected { get; set; }
    public BleWriteMode WriteMode { get; set; } = BleWriteMode.Auto;
    public bool IsDriverAutoConfigured { get; set; } = false;
    public bool IsUserCustomized { get; set; } = false;

    public StripProtocol EffectiveProtocol =>
        IsVirtual
            ? StripProtocol.Virtual
            : (Protocol == StripProtocol.Auto ? ResolvedProtocol : Protocol);

    public RgbColor ApplyWhiteBalance(RgbColor color)
    {
        double wr = Math.Clamp(WhiteBalanceR, 0.2, 1.0);
        double wg = Math.Clamp(WhiteBalanceG, 0.2, 1.0);
        double wb = Math.Clamp(WhiteBalanceB, 0.2, 1.0);
        if (wr >= 0.999 && wg >= 0.999 && wb >= 0.999)
            return color;

        return new RgbColor(
            (byte)Math.Clamp(Math.Round(color.R * wr), 0, 255),
            (byte)Math.Clamp(Math.Round(color.G * wg), 0, 255),
            (byte)Math.Clamp(Math.Round(color.B * wb), 0, 255));
    }
}

public sealed class ColorPreset
{
    public string Name { get; set; } = "Цвет";
    public string HexColor { get; set; } = "#FF0088";
}

public sealed class AudioSyncSettings
{
    public string SelectedDeviceId { get; set; } = string.Empty;
    public string CaptureTargetMode { get; set; } = "AllSystem";
    public string TargetProcessName { get; set; } = string.Empty;
    public int TargetProcessId { get; set; }
    public MusicSyncMode Mode { get; set; } = MusicSyncMode.SmoothWave;
    public MusicFeelPreset FeelPreset { get; set; } = MusicFeelPreset.BalancedPretty;
    public double TransitionSmoothness { get; set; } = 0.68;
    public double Sensitivity { get; set; } = 1.2;
    public bool AutoGain { get; set; } = true;
    public double Smoothing { get; set; } = 0.45;
    public double BeatThreshold { get; set; } = 1.35;
    public double BeatSensitivity { get; set; } = 0.58;
    public double BeatDecay { get; set; } = 0.65;
    public int TargetFps { get; set; } = 60;
    public double MinIdleBrightness { get; set; } = 0.22;
    public string BaseColorHex { get; set; } = "#FF007A";
    public string PeakColorHex { get; set; } = "#00E5FF";
}

public sealed class ScreenSyncSettings
{
    public int MonitorIndex { get; set; } = 0;
    public ScreenSyncMode Mode { get; set; } = ScreenSyncMode.EdgesAmbilight;
    public AmbilightMappingMode MappingMode { get; set; } = AmbilightMappingMode.SingleZone;
    public List<AmbilightSide> SegmentSides { get; set; } = CreateDefaultSegmentSides();
    public double Smoothing { get; set; } = 0.62;
    public double SaturationBoost { get; set; } = 1.35;
    public double MinBrightness { get; set; } = 0.08;
    // Screen + Music hybrid modulation settings
    public double MusicModulationDepth { get; set; } = 0.72;
    public double BeatFlashBoost { get; set; } = 0.45;
    public double MusicFloorBrightness { get; set; } = 0.28;

    public static List<AmbilightSide> CreateDefaultSegmentSides() => new()
    {
        AmbilightSide.Left, AmbilightSide.Left, AmbilightSide.Left,
        AmbilightSide.Top, AmbilightSide.Top, AmbilightSide.Top, AmbilightSide.Top, AmbilightSide.Top, AmbilightSide.Top,
        AmbilightSide.Right, AmbilightSide.Right, AmbilightSide.Right,
        AmbilightSide.Bottom, AmbilightSide.Bottom, AmbilightSide.Bottom
    };
}

public sealed class DdpReceiverSettings
{
    public int Port { get; set; } = 4048;
    public bool AutoStartWithMode { get; set; } = true;
}

public sealed class NotificationRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string AppKeyword { get; set; } = "Discord";
    public string ColorHex { get; set; } = "#5865F2";
    public NotificationFlashStyle FlashStyle { get; set; } = NotificationFlashStyle.DoubleBlink;
    public bool IsEnabled { get; set; } = true;
}

public sealed class NotificationFlashSettings
{
    public bool Enabled { get; set; } = false;
    public List<NotificationRule> Rules { get; set; } = CreateDefaultRules();

    public static List<NotificationRule> CreateDefaultRules() => new()
    {
        new() { AppKeyword = "Discord", ColorHex = "#5865F2", FlashStyle = NotificationFlashStyle.DoubleBlink, IsEnabled = true },
        new() { AppKeyword = "Telegram", ColorHex = "#26A5E4", FlashStyle = NotificationFlashStyle.SmoothPulse, IsEnabled = true },
        new() { AppKeyword = "Steam", ColorHex = "#00ADEE", FlashStyle = NotificationFlashStyle.DoubleBlink, IsEnabled = true }
    };
}

public sealed class HotkeySettings
{
    public bool Enabled { get; set; } = true;
    public string TogglePowerHotkey { get; set; } = "Ctrl+Alt+F9";
    public string CycleModeHotkey { get; set; } = "Ctrl+Alt+F10";
    public string BrightnessUpHotkey { get; set; } = "Ctrl+Alt+Up";
    public string BrightnessDownHotkey { get; set; } = "Ctrl+Alt+Down";
}

public sealed class ProcessLightRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProcessName { get; set; } = string.Empty;
    public ControlMode TargetMode { get; set; } = ControlMode.ScreenSync;
    public bool IsEnabled { get; set; } = true;
}

public sealed class LocalApiSettings
{
    public bool Enabled { get; set; } = false;
    public int Port { get; set; } = 4789;
    public string BearerToken { get; set; } = string.Empty;
}

public sealed class AutomationSettings
{
    public bool TurnOffOnLockOrSleep { get; set; } = true;
    public bool RestorePowerOnUnlock { get; set; } = true;
    public bool RestoreModeWhenProcessExits { get; set; } = true;
    public HotkeySettings Hotkeys { get; set; } = new();
    public List<ProcessLightRule> ProcessRules { get; set; } = new();
    public LocalApiSettings LocalApi { get; set; } = new();
    public NotificationFlashSettings Notifications { get; set; } = new();
}

public sealed class AppConfig
{
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public AppLanguage Language { get; set; } = AppLanguage.System;
    public bool UseWindowsAccent { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimizedToTray { get; set; } = false;
    public List<LedStripConfig> Strips { get; set; } = new();
    public List<string> Groups { get; set; } = new() { "Стол", "Комната" };
    public List<ColorPreset> Presets { get; set; } = new();
    public string ActiveGroup { get; set; } = "Все ленты";
    public ControlMode ControlMode { get; set; } = ControlMode.MusicSync;
    public int TargetFps { get; set; } = 60;
    public double SidebarWidth { get; set; } = 365.0;
    public bool IsSidebarCollapsed { get; set; } = false;
    public double WindowWidth { get; set; } = 1360.0;
    public double WindowHeight { get; set; } = 870.0;
    public bool MasterPower { get; set; } = true;
    public double MasterBrightness { get; set; } = 0.9;
    public string StaticColorHex { get; set; } = "#7C3AED";
    public string SecondaryColorHex { get; set; } = "#06B6D4";
    public IcEffectType IcEffect { get; set; } = IcEffectType.NetworkWave;
    public double EffectSpeed { get; set; } = 1.0;
    public bool NetworkPhaseSpread { get; set; } = true;

    // Dedicated Strobe settings
    public StrobeMode StrobeMode { get; set; } = StrobeMode.ClassicWhite;
    public double StrobeSpeed { get; set; } = 6.0;
    public double StrobeDuty { get; set; } = 0.32;
    public string StrobeColor1Hex { get; set; } = "#FFFFFF";
    public string StrobeColor2Hex { get; set; } = "#0055FF";

    public AudioSyncSettings AudioSettings { get; set; } = new();
    public ScreenSyncSettings ScreenSettings { get; set; } = new();
    public DdpReceiverSettings DdpSettings { get; set; } = new();
    public AutomationSettings Automation { get; set; } = new();

    public static AppConfig CreateDefault()
    {
        return new AppConfig
        {
            Strips = new List<LedStripConfig>
            {
                new()
                {
                    Id = "virtual-desk-1",
                    Name = "Тестовая лента 1 (на экране)",
                    MacFormatted = "ЭКРАН-1",
                    IsVirtual = true,
                    Protocol = StripProtocol.Virtual,
                    ResolvedProtocol = StripProtocol.Virtual,
                    GroupName = "Стол",
                    IsEnabledInSync = true,
                    BrightnessScale = 1.0,
                    LedCount = 24,
                    OrderIndex = 0
                },
                new()
                {
                    Id = "virtual-monitor-2",
                    Name = "Тестовая лента 2 (на экране)",
                    MacFormatted = "ЭКРАН-2",
                    IsVirtual = true,
                    Protocol = StripProtocol.Virtual,
                    ResolvedProtocol = StripProtocol.Virtual,
                    GroupName = "Стол",
                    IsEnabledInSync = true,
                    BrightnessScale = 1.0,
                    LedCount = 24,
                    OrderIndex = 1
                }
            },
            Groups = new List<string> { "Стол", "Комната" },
            Presets = new List<ColorPreset>
            {
                new() { Name = "Голубой неон", HexColor = "#00E5FF" },
                new() { Name = "Розовый неон", HexColor = "#FF0080" },
                new() { Name = "Фиолетовый", HexColor = "#6366F1" },
                new() { Name = "Изумрудный", HexColor = "#10B981" },
                new() { Name = "Закат", HexColor = "#FF5722" },
                new() { Name = "Тёплый уютный", HexColor = "#FFD49B" }
            },
            ActiveGroup = "Все ленты",
            ControlMode = ControlMode.MusicSync,
            MasterPower = true,
            MasterBrightness = 0.9,
            StaticColorHex = "#7C3AED",
            SecondaryColorHex = "#06B6D4",
            IcEffect = IcEffectType.NetworkWave,
            EffectSpeed = 1.0,
            NetworkPhaseSpread = true,
            StrobeMode = StrobeMode.ClassicWhite,
            StrobeSpeed = 6.0,
            StrobeDuty = 0.32,
            StrobeColor1Hex = "#FFFFFF",
            StrobeColor2Hex = "#0055FF",
            AudioSettings = new AudioSyncSettings(),
            ScreenSettings = new ScreenSyncSettings(),
            DdpSettings = new DdpReceiverSettings(),
            Automation = new AutomationSettings()
        };
    }
}
