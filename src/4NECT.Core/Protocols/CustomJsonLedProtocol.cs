using System.Text.Json;
using System.Text.Json.Serialization;
using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// JSON schema for user-defined BLE LED protocols stored in %AppData%\4NECT\CustomProtocols\*.json.
/// </summary>
public sealed class CustomProtocolDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = "Custom BLE Controller";
    public List<string> NamePrefixes { get; set; } = new();
    public List<string> ServiceUuids { get; set; } = new();
    public List<string> WriteCharacteristicUuids { get; set; } = new();
    public BleWriteMode PreferredWriteMode { get; set; } = BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs { get; set; } = 7500;
    public List<string> InitTemplates { get; set; } = new();
    public string PowerOnTemplate { get; set; } = string.Empty;
    public string PowerOffTemplate { get; set; } = string.Empty;
    public string ColorTemplate { get; set; } = string.Empty;
    public string BrightnessTemplate { get; set; } = string.Empty;
    public string EffectTemplate { get; set; } = string.Empty;
    public string SpeedTemplate { get; set; } = string.Empty;
    public string KeepAliveTemplate { get; set; } = string.Empty;
}

/// <summary>
/// Runtime ILedProtocol backed by a JSON CustomProtocolDefinition loaded without recompiling 4NECT.
/// </summary>
public sealed class CustomJsonLedProtocol : ILedProtocol
{
    private readonly CustomProtocolDefinition _def;
    private readonly Guid[] _serviceUuids;
    private readonly Guid[] _writeCharUuids;
    private readonly string[] _upperPrefixes;

    public CustomJsonLedProtocol(CustomProtocolDefinition definition)
    {
        _def = definition;
        CustomId = string.IsNullOrWhiteSpace(definition.Id)
            ? SanitizeId(definition.Name)
            : SanitizeId(definition.Id);
        DisplayName = string.IsNullOrWhiteSpace(definition.Name)
            ? $"Custom ({CustomId})"
            : $"{definition.Name.Trim()} [JSON]";

        _upperPrefixes = (definition.NamePrefixes ?? new List<string>())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim().ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        _serviceUuids = ParseUuidList(definition.ServiceUuids);
        _writeCharUuids = ParseUuidList(definition.WriteCharacteristicUuids);
    }

    public CustomProtocolDefinition Definition => _def;
    public StripProtocol ProtocolId => StripProtocol.CustomJson;
    public string CustomId { get; }
    public string DisplayName { get; }
    public IReadOnlyList<Guid> ServiceUuids => _serviceUuids;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => _writeCharUuids;
    public BleWriteMode PreferredWriteMode => _def.PreferredWriteMode;
    public int KeepAliveIntervalMs => Math.Clamp(_def.KeepAliveIntervalMs <= 0 ? 7500 : _def.KeepAliveIntervalMs, 1500, 30000);

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
    {
        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        if (!string.IsNullOrEmpty(upper) &&
            _upperPrefixes.Any(p => upper.Contains(p, StringComparison.Ordinal)))
        {
            return true;
        }

        return _serviceUuids.Length > 0 && serviceUuids.Any(u => _serviceUuids.Contains(u));
    }

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => _writeCharUuids.Length > 0 &&
           characteristicUuids.Any(c => _writeCharUuids.Contains(c)) &&
           (_serviceUuids.Length == 0 || serviceUuids.Any(s => _serviceUuids.Contains(s)));

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, _writeCharUuids, _serviceUuids);

    public byte[][] GetInitPackets()
    {
        if (_def.InitTemplates == null || _def.InitTemplates.Count == 0)
            return Array.Empty<byte[]>();

        var packets = new List<byte[]>();
        foreach (string tpl in _def.InitTemplates)
        {
            byte[] pkt = HexTemplateEngine.RenderOrEmpty(tpl);
            if (pkt.Length > 0) packets.Add(pkt);
        }
        return packets.ToArray();
    }

    public byte[][] BuildPowerPacket(bool isOn)
    {
        string tpl = isOn ? _def.PowerOnTemplate : _def.PowerOffTemplate;
        byte[] pkt = HexTemplateEngine.RenderOrEmpty(tpl);
        return pkt.Length > 0 ? new[] { pkt } : Array.Empty<byte[]>();
    }

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        bool usesBriToken = _def.ColorTemplate.Contains("{BRI", StringComparison.OrdinalIgnoreCase);
        var (cr, cg, cb) = usesBriToken ? (r, g, b) : LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return HexTemplateEngine.RenderOrEmpty(_def.ColorTemplate, cr, cg, cb, brightness);
    }

    public byte[] BuildBrightnessPacket(byte percent0To100)
    {
        byte bri255 = (byte)Math.Clamp((int)Math.Round(Math.Clamp(percent0To100, (byte)0, (byte)100) * 2.55), 0, 255);
        return HexTemplateEngine.RenderOrEmpty(_def.BrightnessTemplate, 0, 0, 0, bri255);
    }

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
    {
        byte bri255 = (byte)Math.Clamp((int)Math.Round(Math.Clamp(brightness0To100, (byte)0, (byte)100) * 2.55), 0, 255);
        return HexTemplateEngine.RenderOrEmpty(_def.EffectTemplate, 0, 0, 0, bri255, modeIndex, speed0To100);
    }

    public byte[] BuildSpeedPacket(byte speed0To100)
        => HexTemplateEngine.RenderOrEmpty(_def.SpeedTemplate, 0, 0, 0, 255, 0, speed0To100);

    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();

    public byte[]? BuildKeepAlivePacket()
    {
        byte[] pkt = HexTemplateEngine.RenderOrEmpty(_def.KeepAliveTemplate);
        return pkt.Length > 0 ? pkt : null;
    }

    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => Array.Empty<HardwareIcMode>();

    public static Guid ParseBluetoothUuid(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Guid.Empty;
        string trimmed = raw.Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[2..];

        if (trimmed.Length == 4 && ushort.TryParse(trimmed, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out ushort shortId))
            return LedProtocolHelpers.MakeBluetoothGuid(shortId);

        return Guid.TryParse(trimmed, out var guid) ? guid : Guid.Empty;
    }

    private static Guid[] ParseUuidList(IEnumerable<string>? items)
    {
        if (items == null) return Array.Empty<Guid>();
        return items
            .Select(ParseBluetoothUuid)
            .Where(g => g != Guid.Empty)
            .Distinct()
            .ToArray();
    }

    public static string SanitizeId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "custom";
        string cleaned = new string(raw.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray());
        cleaned = cleaned.Trim('-');
        return string.IsNullOrEmpty(cleaned) ? "custom" : cleaned;
    }
}

public static class CustomProtocolLoader
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string GetDefaultDirectory()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "4NECT", "CustomProtocols");
    }

    public static IReadOnlyList<CustomJsonLedProtocol> LoadFromDirectory(string? directoryPath = null)
    {
        string dir = string.IsNullOrWhiteSpace(directoryPath) ? GetDefaultDirectory() : directoryPath;
        var loaded = new List<CustomJsonLedProtocol>();

        try
        {
            if (!Directory.Exists(dir))
                return loaded;

            foreach (string file in Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    string json = File.ReadAllText(file);
                    var def = JsonSerializer.Deserialize<CustomProtocolDefinition>(json, JsonOptions);
                    if (def == null || string.IsNullOrWhiteSpace(def.ColorTemplate))
                        continue;

                    if (string.IsNullOrWhiteSpace(def.Id))
                        def.Id = Path.GetFileNameWithoutExtension(file);

                    loaded.Add(new CustomJsonLedProtocol(def));
                }
                catch
                {
                    // Skip malformed JSON files gracefully
                }
            }
        }
        catch
        {
            // Non-fatal
        }

        return loaded;
    }

    public static string SaveDefinition(CustomProtocolDefinition definition, string? directoryPath = null)
    {
        string dir = string.IsNullOrWhiteSpace(directoryPath) ? GetDefaultDirectory() : directoryPath;
        Directory.CreateDirectory(dir);

        string safeId = CustomJsonLedProtocol.SanitizeId(string.IsNullOrWhiteSpace(definition.Id) ? definition.Name : definition.Id);
        definition.Id = safeId;

        string filePath = Path.Combine(dir, $"{safeId}.json");
        string json = JsonSerializer.Serialize(definition, JsonOptions);
        File.WriteAllText(filePath, json);
        return filePath;
    }
}
