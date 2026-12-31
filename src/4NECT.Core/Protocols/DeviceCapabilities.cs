using FourNect.Core.Localization;
using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// Declarative capability profile describing what a specific LED strip controller/driver supports
/// so the UI and runtime adapt automatically without manual guesswork.
/// </summary>
public sealed record DeviceCapabilities(
    StripProtocol ProtocolId,
    string DriverName,
    bool IsAddressableRgbic,
    bool SupportsHardwareRoadFlow,
    bool SupportsSceneDiyFlow,
    bool SupportsLiveSegments,
    int MaxSegments,
    bool SupportsHardwareSpeed,
    bool SupportsHardwareBrightness,
    bool SupportsHardwareModes,
    int HardwareModeCount,
    double DefaultSmoothing,
    bool DefaultGamma,
    BleWriteMode RecommendedWriteMode,
    ColorOrder DefaultChannelOrder)
{
    public string GetLocalizedDriverName()
    {
        if (!AppLocalizer.IsEnglish)
            return DriverName;

        return ProtocolId switch
        {
            StripProtocol.MelkSymphony => "MELK-OA10 / Symphony RGBIC",
            StripProtocol.ElkBledom => "ELK-BLEDOM • Basic RGB",
            StripProtocol.ElkBledomAlt => "ELK-BLEDOM Alt (0x07) • Basic RGB",
            StripProtocol.GoveeRgbic => "Govee RGBIC (15 zones)",
            StripProtocol.BanlanX => "BanlanX SP611E • RGBIC",
            StripProtocol.QhmDream => "Triones Dream • RGBIC",
            StripProtocol.Triones => "Triones • Basic RGB",
            StripProtocol.QhmFast => "Triones Fast • Basic RGB",
            StripProtocol.GoveeBle => "Govee BLE • Basic RGB",
            StripProtocol.LedDmx => "LEDDMX",
            StripProtocol.MagicHomeZengge => "Magic Home / Zengge",
            StripProtocol.Sp110e => "SP110E / LED Hue",
            StripProtocol.BjLed => "BJ_LED / HiLighting",
            StripProtocol.KeepSmile => "SP110E / KeepSmile",
            StripProtocol.Virtual => "Virtual strip (on-screen)",
            _ => DriverName
        };
    }

    public string BuildCapabilitySummary()
    {
        var parts = new List<string>();
        if (SupportsHardwareModes && HardwareModeCount > 0)
            parts.Add(IsAddressableRgbic
                ? AppLocalizer.Pick($"{HardwareModeCount} IC-эффектов", $"{HardwareModeCount} IC effects")
                : AppLocalizer.Pick($"{HardwareModeCount} режимов чипа", $"{HardwareModeCount} chip modes"));
        if (SupportsSceneDiyFlow)
            parts.Add(AppLocalizer.Pick("Плавная дорога (DIY Flow)", "Smooth Road (DIY Flow)"));
        else if (SupportsHardwareRoadFlow)
            parts.Add(AppLocalizer.Pick("Аппаратные потоки", "Hardware flows"));
        if (SupportsLiveSegments && MaxSegments > 0)
            parts.Add(AppLocalizer.Pick($"{MaxSegments} зон в реальном времени", $"{MaxSegments} live zones"));
        if (SupportsHardwareSpeed)
            parts.Add(AppLocalizer.Pick("Аппаратная скорость", "Hardware speed"));
        if (parts.Count == 0)
            parts.Add(AppLocalizer.Pick("Базовое RGB-управление", "Basic RGB control"));
        return string.Join(" • ", parts);
    }
}

/// <summary>
/// Auto-driver registry mapping every supported protocol / BLE controller to its exact DeviceCapabilities
/// and optimal default strip settings.
/// </summary>
public static class StripDriverRegistry
{
    public static readonly DeviceCapabilities MelkSymphonyProfile = new(
        ProtocolId: StripProtocol.MelkSymphony,
        DriverName: "MELK-OA10 / Symphony RGBIC",
        IsAddressableRgbic: true,
        SupportsHardwareRoadFlow: true,
        SupportsSceneDiyFlow: true,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: true,
        SupportsHardwareBrightness: true,
        SupportsHardwareModes: true,
        HardwareModeCount: 234,
        DefaultSmoothing: 0.45,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities ElkBledomProfile = new(
        ProtocolId: StripProtocol.ElkBledom,
        DriverName: "ELK-BLEDOM • Базовый RGB",
        IsAddressableRgbic: false,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: true,
        SupportsHardwareBrightness: true,
        SupportsHardwareModes: true,
        HardwareModeCount: 19,
        DefaultSmoothing: 0.25,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.Auto,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities ElkBledomAltProfile = ElkBledomProfile with
    {
        ProtocolId = StripProtocol.ElkBledomAlt,
        DriverName = "ELK-BLEDOM Alt (0x07) • Базовый RGB"
    };

    public static readonly DeviceCapabilities GoveeRgbicProfile = new(
        ProtocolId: StripProtocol.GoveeRgbic,
        DriverName: "Govee RGBIC (15 зон)",
        IsAddressableRgbic: true,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: true,
        MaxSegments: GoveeRgbicProtocol.SegmentCount,
        SupportsHardwareSpeed: false,
        SupportsHardwareBrightness: true,
        SupportsHardwareModes: true,
        HardwareModeCount: 8,
        DefaultSmoothing: 0.25,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities BanlanXProfile = new(
        ProtocolId: StripProtocol.BanlanX,
        DriverName: "BanlanX SP611E • RGBIC",
        IsAddressableRgbic: true,
        SupportsHardwareRoadFlow: true,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: true,
        SupportsHardwareBrightness: true,
        SupportsHardwareModes: true,
        HardwareModeCount: 18,
        DefaultSmoothing: 0.30,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities TrionesDreamProfile = new(
        ProtocolId: StripProtocol.QhmDream,
        DriverName: "Triones Dream • RGBIC",
        IsAddressableRgbic: true,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: true,
        SupportsHardwareBrightness: false,
        SupportsHardwareModes: true,
        HardwareModeCount: 20,
        DefaultSmoothing: 0.30,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities TrionesProfile = new(
        ProtocolId: StripProtocol.Triones,
        DriverName: "Triones • Базовый RGB",
        IsAddressableRgbic: false,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: true,
        SupportsHardwareBrightness: false,
        SupportsHardwareModes: true,
        HardwareModeCount: 23,
        DefaultSmoothing: 0.25,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities QhmFastProfile = TrionesProfile with
    {
        ProtocolId = StripProtocol.QhmFast,
        DriverName = "Triones Fast • Базовый RGB"
    };

    public static readonly DeviceCapabilities GoveeBleProfile = new(
        ProtocolId: StripProtocol.GoveeBle,
        DriverName: "Govee BLE • Базовый RGB",
        IsAddressableRgbic: false,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: false,
        SupportsHardwareBrightness: true,
        SupportsHardwareModes: true,
        HardwareModeCount: 8,
        DefaultSmoothing: 0.25,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities LedDmxProfile = new(
        ProtocolId: StripProtocol.LedDmx,
        DriverName: "LEDDMX",
        IsAddressableRgbic: false,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: true,
        SupportsHardwareBrightness: true,
        SupportsHardwareModes: true,
        HardwareModeCount: 8,
        DefaultSmoothing: 0.25,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities MagicHomeProfile = new(
        ProtocolId: StripProtocol.MagicHomeZengge,
        DriverName: "Magic Home / Zengge",
        IsAddressableRgbic: false,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: true,
        SupportsHardwareBrightness: false,
        SupportsHardwareModes: true,
        HardwareModeCount: 23,
        DefaultSmoothing: 0.25,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities Sp110eProfile = new(
        ProtocolId: StripProtocol.Sp110e,
        DriverName: "SP110E / LED Hue",
        IsAddressableRgbic: false,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: true,
        SupportsHardwareBrightness: true,
        SupportsHardwareModes: true,
        HardwareModeCount: 9,
        DefaultSmoothing: 0.25,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities BjLedProfile = new(
        ProtocolId: StripProtocol.BjLed,
        DriverName: "BJ_LED / HiLighting",
        IsAddressableRgbic: false,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: true,
        SupportsHardwareBrightness: true,
        SupportsHardwareModes: true,
        HardwareModeCount: 19,
        DefaultSmoothing: 0.25,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities KeepSmileProfile = new(
        ProtocolId: StripProtocol.KeepSmile,
        DriverName: "SP110E / KeepSmile",
        IsAddressableRgbic: false,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: false,
        SupportsHardwareBrightness: true,
        SupportsHardwareModes: true,
        HardwareModeCount: 19,
        DefaultSmoothing: 0.25,
        DefaultGamma: true,
        RecommendedWriteMode: BleWriteMode.WriteWithoutResponse,
        DefaultChannelOrder: ColorOrder.RGB);

    public static readonly DeviceCapabilities VirtualProfile = new(
        ProtocolId: StripProtocol.Virtual,
        DriverName: "Виртуальная лента (экран)",
        IsAddressableRgbic: false,
        SupportsHardwareRoadFlow: false,
        SupportsSceneDiyFlow: false,
        SupportsLiveSegments: false,
        MaxSegments: 0,
        SupportsHardwareSpeed: false,
        SupportsHardwareBrightness: false,
        SupportsHardwareModes: false,
        HardwareModeCount: 0,
        DefaultSmoothing: 0.25,
        DefaultGamma: false,
        RecommendedWriteMode: BleWriteMode.Auto,
        DefaultChannelOrder: ColorOrder.RGB);

    public static DeviceCapabilities GetByProtocol(StripProtocol protocol, string? customProtocolId = null)
    {
        if (protocol == StripProtocol.CustomJson)
        {
            var custom = LedProtocolRegistry.Get(StripProtocol.CustomJson, customProtocolId);
            return new DeviceCapabilities(
                ProtocolId: StripProtocol.CustomJson,
                DriverName: custom.DisplayName,
                IsAddressableRgbic: custom.SupportsSegments,
                SupportsHardwareRoadFlow: false,
                SupportsSceneDiyFlow: false,
                SupportsLiveSegments: custom.SupportsSegments,
                MaxSegments: custom.MaxSegments,
                SupportsHardwareSpeed: false,
                SupportsHardwareBrightness: false,
                SupportsHardwareModes: custom.GetHardwareModes().Count > 0,
                HardwareModeCount: custom.GetHardwareModes().Count,
                DefaultSmoothing: 0.25,
                DefaultGamma: true,
                RecommendedWriteMode: custom.PreferredWriteMode,
                DefaultChannelOrder: ColorOrder.RGB);
        }

        return protocol switch
        {
            StripProtocol.MelkSymphony => MelkSymphonyProfile,
            StripProtocol.ElkBledom => ElkBledomProfile,
            StripProtocol.ElkBledomAlt => ElkBledomAltProfile,
            StripProtocol.GoveeRgbic => GoveeRgbicProfile,
            StripProtocol.BanlanX => BanlanXProfile,
            StripProtocol.QhmDream => TrionesDreamProfile,
            StripProtocol.Triones => TrionesProfile,
            StripProtocol.QhmFast => QhmFastProfile,
            StripProtocol.GoveeBle => GoveeBleProfile,
            StripProtocol.LedDmx => LedDmxProfile,
            StripProtocol.MagicHomeZengge => MagicHomeProfile,
            StripProtocol.Sp110e => Sp110eProfile,
            StripProtocol.BjLed => BjLedProfile,
            StripProtocol.KeepSmile => KeepSmileProfile,
            StripProtocol.Virtual => VirtualProfile,
            _ => ElkBledomProfile
        };
    }

    public static DeviceCapabilities Resolve(
        string? deviceName,
        StripProtocol configuredProtocol = StripProtocol.Auto,
        StripProtocol? resolvedProtocol = null,
        IReadOnlyCollection<Guid>? serviceUuids = null,
        IReadOnlyCollection<Guid>? characteristicUuids = null,
        string? customProtocolId = null)
    {
        if (configuredProtocol == StripProtocol.Virtual)
            return VirtualProfile;

        if (configuredProtocol != StripProtocol.Auto)
            return GetByProtocol(configuredProtocol, customProtocolId);

        var svcs = serviceUuids ?? Array.Empty<Guid>();
        var chars = characteristicUuids ?? Array.Empty<Guid>();

        if (!string.IsNullOrWhiteSpace(deviceName) || svcs.Count > 0 || chars.Count > 0)
        {
            var detected = LedProtocolRegistry.Resolve(StripProtocol.Auto, deviceName, svcs, chars, customProtocolId);
            if (detected is CustomJsonLedProtocol customProto)
                return GetByProtocol(StripProtocol.CustomJson, customProto.CustomId);
            return GetByProtocol(detected.ProtocolId, customProtocolId);
        }

        if (resolvedProtocol.HasValue && resolvedProtocol.Value != StripProtocol.Auto)
            return GetByProtocol(resolvedProtocol.Value, customProtocolId);

        return ElkBledomProfile;
    }

    public static DeviceCapabilities Resolve(LedStripConfig strip)
    {
        if (strip.IsVirtual)
            return VirtualProfile;

        return Resolve(
            deviceName: strip.Name,
            configuredProtocol: strip.Protocol,
            resolvedProtocol: strip.ResolvedProtocol,
            customProtocolId: strip.CustomProtocolId);
    }

    /// <summary>
    /// Applies auto-driver defaults to a strip without overwriting existing user-customized saved strips
    /// unless forceReset == true (e.g. user clicked "Сбросить по драйверу").
    /// </summary>
    public static bool ApplyDriverDefaults(LedStripConfig strip, DeviceCapabilities caps, bool forceReset = false)
    {
        if (strip.IsVirtual)
            return false;

        if (!forceReset && (strip.IsUserCustomized || strip.Protocol != StripProtocol.Auto || strip.HasEverConnected || strip.IsDriverAutoConfigured))
            return false;

        strip.Protocol = StripProtocol.Auto;
        strip.ResolvedProtocol = caps.ProtocolId;
        strip.ColorSmoothing = caps.DefaultSmoothing;
        strip.GammaCorrectionEnabled = caps.DefaultGamma;
        strip.WriteMode = caps.RecommendedWriteMode;
        strip.ColorOrder = caps.DefaultChannelOrder;
        strip.IsDriverAutoConfigured = true;
        strip.IsUserCustomized = false;
        return true;
    }
}
