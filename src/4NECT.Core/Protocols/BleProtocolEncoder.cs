using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// Compatibility facade delegating protocol detection and packet encoding to LedProtocolRegistry / ILedProtocol.
/// </summary>
public static class BleProtocolEncoder
{
    public static Guid MakeBluetoothGuid(ushort shortId)
        => LedProtocolHelpers.MakeBluetoothGuid(shortId);

    public static IReadOnlyList<ProtocolUuidProfile> KnownProfiles { get; } = LedProtocolRegistry.AllProtocols
        .Select(p => new ProtocolUuidProfile(p.ProtocolId, p.ServiceUuids.ToArray(), p.WriteCharacteristicUuids.ToArray()))
        .ToArray();

    public static string SanitizeBleName(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        var chars = new List<char>(raw.Length);
        foreach (char c in raw)
        {
            if (c >= 0x20 && c != 0x7F && !char.IsControl(c))
                chars.Add(c);
        }

        return new string(chars.ToArray()).Trim();
    }

    public static bool IsLikelyLedStrip(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
        => LedProtocolRegistry.IsLikelyLedStrip(deviceName, serviceUuids);

    public static StripProtocol DetectProtocol(
        string? deviceName,
        IReadOnlyCollection<Guid> serviceUuids,
        IReadOnlyCollection<Guid> charUuids)
        => LedProtocolRegistry.Resolve(StripProtocol.Auto, deviceName, serviceUuids, charUuids).ProtocolId;

    public static byte[][] BuildInitHandshakePackets(StripProtocol protocol)
        => protocol is StripProtocol.Auto or StripProtocol.Virtual
            ? Array.Empty<byte[]>()
            : LedProtocolRegistry.Get(protocol).GetInitPackets();

    public static byte[][] BuildPowerPackets(StripProtocol protocol, bool on)
        => protocol is StripProtocol.Auto or StripProtocol.Virtual
            ? Array.Empty<byte[]>()
            : LedProtocolRegistry.Get(protocol).BuildPowerPacket(on);

    public static byte[] BuildColorPacket(StripProtocol protocol, RgbColor color, ColorOrder order, byte brightness = 255)
    {
        if (protocol is StripProtocol.Auto or StripProtocol.Virtual)
            return Array.Empty<byte>();

        (byte c1, byte c2, byte c3) = color.ApplyColorOrder(order);
        return LedProtocolRegistry.Get(protocol).BuildColorPacket(c1, c2, c3, brightness);
    }

    public static byte[] BuildBrightnessPacket(StripProtocol protocol, byte percent0To100)
        => protocol is StripProtocol.Auto or StripProtocol.Virtual
            ? Array.Empty<byte>()
            : LedProtocolRegistry.Get(protocol).BuildBrightnessPacket(percent0To100);

    public static byte[] BuildHardwareEffectPacket(StripProtocol protocol, byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => protocol is StripProtocol.Auto or StripProtocol.Virtual
            ? Array.Empty<byte>()
            : LedProtocolRegistry.Get(protocol).BuildEffectPacket(modeIndex, speed0To100, brightness0To100, effectLength);

    public static byte[] BuildHardwareSpeedPacket(StripProtocol protocol, byte speed0To100)
        => protocol is StripProtocol.Auto or StripProtocol.Virtual
            ? Array.Empty<byte>()
            : LedProtocolRegistry.Get(protocol).BuildSpeedPacket(speed0To100);

    public static byte[] BuildHardwareEffectLengthPacket(StripProtocol protocol, ushort ledCount)
        => protocol is StripProtocol.Auto or StripProtocol.Virtual
            ? Array.Empty<byte>()
            : LedProtocolRegistry.Get(protocol).BuildEffectLengthPacket(ledCount);

    public static byte[] AppendChecksum(byte[] payload)
        => LedProtocolHelpers.AppendSumChecksum(payload);

    public static IReadOnlyList<HardwareIcMode> GetHardwareModes(StripProtocol protocol)
        => LedProtocolRegistry.Get(protocol).GetHardwareModes();
}
