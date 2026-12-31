using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// BLE protocol for Govee smart LED strips (e.g. H617A, H6159, H618A, ihoment_*, GBK_*).
/// Uses fixed 20-byte XOR-checksummed frames on characteristic 00010203-0405-0607-0809-0a0b0c0d2b11
/// and a 2-second AA 01 keepalive heartbeat to maintain persistent BLE links.
/// </summary>
public sealed class GoveeBleProtocol : ILedProtocol
{
    public static readonly Guid PrimaryServiceUuid = new("00010203-0405-0607-0809-0a0b0c0d1910");
    public static readonly Guid PrimaryWriteCharUuid = new("00010203-0405-0607-0809-0a0b0c0d2b11");

    public static readonly IReadOnlyList<string> NamePrefixes = new[]
    {
        "GOVEE_", "GOVEE", "IHOMENT_", "IHOMENT", "GBK_", "H617", "H618", "H615", "H619", "H611"
    };

    private static readonly Guid[] Services = { PrimaryServiceUuid };
    private static readonly Guid[] WriteChars = { PrimaryWriteCharUuid };

    private static readonly IReadOnlyList<HardwareIcMode> BuiltInModes = new[]
    {
        new HardwareIcMode("Рассвет (Govee)", 0x00),
        new HardwareIcMode("Закат (Govee)", 0x01),
        new HardwareIcMode("Лес (Govee)", 0x02),
        new HardwareIcMode("Океан (Govee)", 0x03),
        new HardwareIcMode("Радуга (Govee)", 0x04),
        new HardwareIcMode("Вечеринка (Govee)", 0x05),
        new HardwareIcMode("Романтика (Govee)", 0x07),
        new HardwareIcMode("Мерцание (Govee)", 0x08)
    };

    public StripProtocol ProtocolId => StripProtocol.GoveeBle;
    public string DisplayName => "Govee BLE (H617A)";
    public IReadOnlyList<Guid> ServiceUuids => Services;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => WriteChars;
    public BleWriteMode PreferredWriteMode => BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs => 2000;

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
    {
        if (serviceUuids.Contains(PrimaryServiceUuid))
            return true;

        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        return !string.IsNullOrEmpty(upper) &&
               NamePrefixes.Any(k => upper.Contains(k, StringComparison.Ordinal));
    }

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => characteristicUuids.Contains(PrimaryWriteCharUuid) || serviceUuids.Contains(PrimaryServiceUuid);

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public static byte[] BuildXorFrame(params byte[] headerAndPayload)
    {
        byte[] packet = new byte[20];
        int copyLen = Math.Min(headerAndPayload.Length, 19);
        Array.Copy(headerAndPayload, packet, copyLen);

        byte xor = 0;
        for (int i = 0; i < 19; i++)
            xor ^= packet[i];

        packet[19] = xor;
        return packet;
    }

    public byte[][] GetInitPackets() => new[]
    {
        BuildXorFrame(0xAA, 0x01)
    };

    public byte[][] BuildPowerPacket(bool isOn) => new[]
    {
        BuildXorFrame(0x33, 0x01, isOn ? (byte)0x01 : (byte)0x00)
    };

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return BuildXorFrame(0x33, 0x05, 0x02, cr, cg, cb);
    }

    public byte[] BuildBrightnessPacket(byte percent0To100)
    {
        byte level = Math.Clamp(percent0To100, (byte)0, (byte)100);
        return BuildXorFrame(0x33, 0x04, level);
    }

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => BuildXorFrame(0x33, 0x05, 0x04, modeIndex);

    public byte[] BuildSpeedPacket(byte speed0To100) => Array.Empty<byte>();

    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();

    /// <summary>
    /// Standard 20-byte Govee BLE heartbeat packet: AA 01 00...00 AB.
    /// </summary>
    public byte[]? BuildKeepAlivePacket() => BuildXorFrame(0xAA, 0x01);

    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => BuiltInModes;
}
