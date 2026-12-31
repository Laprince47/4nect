using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// BLE protocol for LEDDMX-00- / LEDDMX-03- controllers (LED LAMP / wall-led).
/// Uses 9-byte 7B ... BF command frames on GATT Service 0xFFE0 / Characteristic 0xFFE1.
/// </summary>
public sealed class LedDmxProtocol : ILedProtocol
{
    public static readonly Guid PrimaryServiceUuid = LedProtocolHelpers.MakeBluetoothGuid(0xFFE0);
    public static readonly Guid PrimaryWriteCharUuid = LedProtocolHelpers.MakeBluetoothGuid(0xFFE1);

    public static readonly IReadOnlyList<string> NamePrefixes = new[]
    {
        "LEDDMX-00", "LEDDMX-03", "LEDDMX-", "LEDDMX"
    };

    private static readonly Guid[] Services = { PrimaryServiceUuid };
    private static readonly Guid[] WriteChars = { PrimaryWriteCharUuid, LedProtocolHelpers.MakeBluetoothGuid(0xFFE2) };

    private static readonly IReadOnlyList<HardwareIcMode> BuiltInModes = new[]
    {
        new HardwareIcMode("Симфония авто", 0x00),
        new HardwareIcMode("Радуга поток", 0x03),
        new HardwareIcMode("Волна RGBIC", 0x0B),
        new HardwareIcMode("Метеор поток", 0x1A),
        new HardwareIcMode("Северное сияние", 0x2B),
        new HardwareIcMode("Огонь бегущий", 0x45),
        new HardwareIcMode("Киберпанк градиент", 0x68),
        new HardwareIcMode("Строб неон", 0x90)
    };

    public StripProtocol ProtocolId => StripProtocol.LedDmx;
    public string DisplayName => "LEDDMX (LEDDMX-00 / LEDDMX-03)";
    public IReadOnlyList<Guid> ServiceUuids => Services;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => WriteChars;
    public BleWriteMode PreferredWriteMode => BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs => 7500;

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
    {
        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        return !string.IsNullOrEmpty(upper) &&
               NamePrefixes.Any(k => upper.Contains(k, StringComparison.Ordinal));
    }

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => false; // 0xFFE0/0xFFE1 is shared with SP110E/BanlanX; match explicitly via LEDDMX prefix or user selection

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public byte[][] GetInitPackets() => Array.Empty<byte[]>();

    public byte[][] BuildPowerPacket(bool isOn) => isOn
        ? new[] { new byte[] { 0x7B, 0xFF, 0x04, 0x01, 0x00, 0x00, 0xFF, 0x00, 0xBF } }
        : new[] { new byte[] { 0x7B, 0xFF, 0x04, 0x00, 0x00, 0x00, 0xFF, 0x00, 0xBF } };

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return new byte[] { 0x7B, 0xFF, 0x07, cr, cg, cb, 0x00, 0xFF, 0xBF };
    }

    public byte[] BuildBrightnessPacket(byte percent0To100)
    {
        byte pct = Math.Clamp(percent0To100, (byte)0, (byte)100);
        byte scaled = (byte)Math.Clamp((int)Math.Round(pct * 0.32), 0, 32);
        return new byte[] { 0x7B, 0xFF, 0x01, scaled, pct, 0x00, 0xFF, 0xFF, 0xBF };
    }

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => new byte[] { 0x7B, 0xFF, 0x03, Math.Clamp(modeIndex, (byte)0, (byte)0xD2), 0xFF, 0xFF, 0xFF, 0xFF, 0xBF };

    public byte[] BuildSpeedPacket(byte speed0To100)
        => new byte[] { 0x7B, 0xFF, 0x02, Math.Clamp(speed0To100, (byte)0, (byte)100), 0xFF, 0xFF, 0xFF, 0xFF, 0xBF };

    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();
    public byte[]? BuildKeepAlivePacket() => null;
    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => BuiltInModes;
}
