using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// Central registry of built-in and JSON-loaded ILedProtocol implementations.
/// </summary>
public static class LedProtocolRegistry
{
    private static readonly object CustomLock = new();
    private static List<CustomJsonLedProtocol> _customProtocols = new();

    private static readonly ILedProtocol MelkSymphonyInstance = new MelkSymphonyProtocol();
    private static readonly ILedProtocol ElkBledomInstance = new ElkBledomProtocol();
    private static readonly ILedProtocol ElkBledomAltInstance = new ElkBledomAltProtocol();
    private static readonly ILedProtocol TrionesInstance = new TrionesProtocol(StripProtocol.Triones);
    private static readonly ILedProtocol QhmFastInstance = new TrionesProtocol(StripProtocol.QhmFast);
    private static readonly ILedProtocol QhmDreamInstance = new TrionesProtocol(StripProtocol.QhmDream);
    private static readonly ILedProtocol BanlanXInstance = new BanlanXProtocol();
    private static readonly ILedProtocol MagicHomeInstance = new MagicHomeBleProtocol();
    private static readonly ILedProtocol GoveeRgbicInstance = new GoveeRgbicProtocol();
    private static readonly ILedProtocol GoveeInstance = new GoveeBleProtocol();
    private static readonly ILedProtocol LedDmxInstance = new LedDmxProtocol();
    private static readonly ILedProtocol Sp110eInstance = new Sp110eProtocol();
    private static readonly ILedProtocol BjLedInstance = new BjLedProtocol();
    private static readonly ILedProtocol KeepSmileInstance = new KeepSmileProtocol();

    private static readonly IReadOnlyDictionary<StripProtocol, ILedProtocol> ById = new Dictionary<StripProtocol, ILedProtocol>
    {
        [StripProtocol.MelkSymphony] = MelkSymphonyInstance,
        [StripProtocol.ElkBledom] = ElkBledomInstance,
        [StripProtocol.ElkBledomAlt] = ElkBledomAltInstance,
        [StripProtocol.Triones] = TrionesInstance,
        [StripProtocol.QhmFast] = QhmFastInstance,
        [StripProtocol.QhmDream] = QhmDreamInstance,
        [StripProtocol.BanlanX] = BanlanXInstance,
        [StripProtocol.MagicHomeZengge] = MagicHomeInstance,
        [StripProtocol.GoveeRgbic] = GoveeRgbicInstance,
        [StripProtocol.GoveeBle] = GoveeInstance,
        [StripProtocol.LedDmx] = LedDmxInstance,
        [StripProtocol.Sp110e] = Sp110eInstance,
        [StripProtocol.BjLed] = BjLedInstance,
        [StripProtocol.KeepSmile] = KeepSmileInstance
    };

    /// <summary>
    /// Ordered priority list for name/advertisement detection (specific RGBIC/brand prefixes before generic UUIDs).
    /// </summary>
    public static readonly IReadOnlyList<ILedProtocol> AllProtocols = new[]
    {
        GoveeRgbicInstance,
        GoveeInstance,
        LedDmxInstance,
        BanlanXInstance,
        MelkSymphonyInstance,
        ElkBledomInstance,
        KeepSmileInstance,
        BjLedInstance,
        MagicHomeInstance,
        QhmDreamInstance,
        TrionesInstance,
        Sp110eInstance,
        ElkBledomAltInstance,
        QhmFastInstance
    };

    private static readonly string[] GenericLedNameKeywords =
    {
        "LED", "STRIP", "RGB", "LAMP", "SYMPHONY", "SMARTLED", "MOHUAN", "IDEAL"
    };

    private static readonly HashSet<Guid> ExtraLedServiceUuids = new()
    {
        LedProtocolHelpers.MakeBluetoothGuid(0xFF00),
        LedProtocolHelpers.MakeBluetoothGuid(0xFFB0),
        LedProtocolHelpers.MakeBluetoothGuid(0xFFC0),
        LedProtocolHelpers.MakeBluetoothGuid(0xFD50),
        LedProtocolHelpers.MakeBluetoothGuid(0xFE00),
        LedProtocolHelpers.MakeBluetoothGuid(0x1910)
    };

    public static void RegisterCustomProtocols(IEnumerable<CustomJsonLedProtocol> protocols)
    {
        lock (CustomLock)
        {
            _customProtocols = protocols
                .GroupBy(p => p.CustomId, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Last())
                .ToList();
        }
    }

    public static int ReloadCustomProtocolsFromDirectory(string? directoryPath = null)
    {
        var loaded = CustomProtocolLoader.LoadFromDirectory(directoryPath);
        RegisterCustomProtocols(loaded);
        return loaded.Count;
    }

    public static IReadOnlyList<CustomJsonLedProtocol> GetCustomProtocols()
    {
        lock (CustomLock)
        {
            return _customProtocols.ToArray();
        }
    }

    public static ILedProtocol Get(StripProtocol protocol, string? customProtocolId = null)
    {
        if (protocol == StripProtocol.CustomJson && !string.IsNullOrWhiteSpace(customProtocolId))
        {
            lock (CustomLock)
            {
                var found = _customProtocols.FirstOrDefault(p => string.Equals(p.CustomId, customProtocolId, StringComparison.OrdinalIgnoreCase));
                if (found != null)
                    return found;
            }
        }

        return ById.TryGetValue(protocol, out var impl) ? impl : ElkBledomInstance;
    }

    public static bool TryGet(StripProtocol protocol, out ILedProtocol? impl)
        => ById.TryGetValue(protocol, out impl);

    public static bool IsLikelyLedStrip(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
    {
        foreach (var custom in GetCustomProtocols())
        {
            if (custom.CanHandle(deviceName, serviceUuids))
                return true;
        }

        foreach (var proto in AllProtocols)
        {
            if (proto.CanHandle(deviceName, serviceUuids))
                return true;
        }

        if (serviceUuids.Any(u => ExtraLedServiceUuids.Contains(u)))
            return true;

        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        if (!string.IsNullOrEmpty(upper))
        {
            foreach (var kw in GenericLedNameKeywords)
            {
                if (upper.Contains(kw, StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    public static ILedProtocol Resolve(
        StripProtocol configuredProtocol,
        string? deviceName,
        IReadOnlyCollection<Guid> serviceUuids,
        IReadOnlyCollection<Guid> characteristicUuids,
        string? customProtocolId = null)
    {
        if (configuredProtocol == StripProtocol.CustomJson && !string.IsNullOrWhiteSpace(customProtocolId))
            return Get(StripProtocol.CustomJson, customProtocolId);

        if (configuredProtocol != StripProtocol.Auto &&
            configuredProtocol != StripProtocol.Virtual &&
            ById.TryGetValue(configuredProtocol, out var explicitProto))
        {
            return explicitProto;
        }

        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        var customs = GetCustomProtocols();

        // 0. Check user-defined custom JSON protocols by exact name prefix first
        if (!string.IsNullOrEmpty(upper))
        {
            foreach (var custom in customs)
            {
                if (custom.CanHandle(deviceName, Array.Empty<Guid>()))
                    return custom;
            }
        }

        // 1. Exact GATT characteristic/service matches when connected
        if (characteristicUuids.Count > 0)
        {
            if (GoveeInstance.MatchesGatt(serviceUuids, characteristicUuids))
                return GoveeRgbicInstance.CanHandle(deviceName, Array.Empty<Guid>()) ? GoveeRgbicInstance : GoveeInstance;

            if (TrionesInstance.MatchesGatt(serviceUuids, characteristicUuids))
                return TrionesProtocol.IsDreamVariantName(upper) ? QhmDreamInstance : TrionesInstance;

            if (MagicHomeInstance.MatchesGatt(serviceUuids, characteristicUuids))
                return MagicHomeInstance;

            if (KeepSmileInstance.MatchesGatt(serviceUuids, characteristicUuids))
                return KeepSmileInstance;

            if (BjLedInstance.MatchesGatt(serviceUuids, characteristicUuids))
                return BjLedInstance;

            if (MelkSymphonyInstance.MatchesGatt(serviceUuids, characteristicUuids) &&
                MelkSymphonyInstance.CanHandle(deviceName, Array.Empty<Guid>()))
                return MelkSymphonyInstance;

            if (ElkBledomInstance.MatchesGatt(serviceUuids, characteristicUuids))
                return ElkBledomInstance;

            if (Sp110eInstance.MatchesGatt(serviceUuids, characteristicUuids))
            {
                if (LedDmxInstance.CanHandle(deviceName, Array.Empty<Guid>()))
                    return LedDmxInstance;
                if (BanlanXInstance.CanHandle(deviceName, Array.Empty<Guid>()))
                    return BanlanXInstance;
                if (TrionesProtocol.MatchesName(upper))
                    return TrionesProtocol.IsDreamVariantName(upper) ? QhmDreamInstance : TrionesInstance;
                return Sp110eInstance;
            }

            foreach (var custom in customs)
            {
                if (custom.MatchesGatt(serviceUuids, characteristicUuids))
                    return custom;
            }
        }

        // 2. Built-in device name matching (without generic service UUID ambiguity)
        if (!string.IsNullOrEmpty(upper))
        {
            foreach (var proto in AllProtocols)
            {
                if (proto.CanHandle(deviceName, Array.Empty<Guid>()))
                    return proto;
            }
        }

        // 3. Service UUID matching (during BLE advertisement scan or unnamed GATT devices)
        if (serviceUuids.Count > 0)
        {
            foreach (var custom in customs)
            {
                if (custom.CanHandle(null, serviceUuids))
                    return custom;
            }

            foreach (var proto in AllProtocols)
            {
                if (proto.CanHandle(null, serviceUuids))
                    return proto;
            }
        }

        return ElkBledomInstance;
    }

    public static GattChannelCandidate SelectBestWriteCharacteristic(
        ILedProtocol protocol,
        IReadOnlyList<GattChannelCandidate> candidates)
    {
        var exact = protocol.SelectWriteCharacteristic(candidates);
        if (exact != null)
            return exact;

        foreach (var other in AllProtocols)
        {
            var match = other.SelectWriteCharacteristic(candidates);
            if (match != null)
                return match;
        }

        return candidates.FirstOrDefault(c => c.SupportsWriteWithoutResponse) ?? candidates[0];
    }
}
