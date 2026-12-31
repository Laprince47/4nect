using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// BLE protocol for BanlanX addressable pixel controllers (SP611E, SP617E, SP613E, SP620E, SP621E).
/// Uses A0-framed <= 20-byte packets over GATT Service 0xFFE0 / Characteristic 0xFFE1.
/// </summary>
public sealed class BanlanXProtocol : ILedProtocol
{
    public const byte SolidColorModeId = 0xBE;
    public const byte MusicEffectBaseId = 0xC8;

    public static readonly Guid PrimaryServiceUuid = LedProtocolHelpers.MakeBluetoothGuid(0xFFE0);
    public static readonly Guid PrimaryWriteCharUuid = LedProtocolHelpers.MakeBluetoothGuid(0xFFE1);

    public static readonly IReadOnlyList<string> NamePrefixes = new[]
    {
        "SP611", "SP617", "SP613", "SP614", "SP615", "SP616", "SP618",
        "SP620", "SP621", "SP630", "SP601", "BANLAN"
    };

    private static readonly Guid[] Services =
    {
        PrimaryServiceUuid
    };

    private static readonly Guid[] WriteChars =
    {
        PrimaryWriteCharUuid,
        LedProtocolHelpers.MakeBluetoothGuid(0xFFE2)
    };

    private static readonly IReadOnlyList<HardwareIcMode> BuiltInModes = new[]
    {
        // Dynamic SPI pixel effects (0x01..0x8E)
        new HardwareIcMode("Радуга поток", 0x01),
        new HardwareIcMode("Радуга волна", 0x08),
        new HardwareIcMode("Метеор RGB", 0x16),
        new HardwareIcMode("Комета неон", 0x24),
        new HardwareIcMode("Северное сияние", 0x32),
        new HardwareIcMode("Огонь бегущий", 0x42),
        new HardwareIcMode("Звёздный дождь", 0x55),
        new HardwareIcMode("Киберпанк сканер", 0x6A),
        new HardwareIcMode("Калейдоскоп IC", 0x7E),
        new HardwareIcMode("Сплошной цвет", SolidColorModeId),

        // Built-in controller music effects (0xC9..0xDA, 18 effects)
        new HardwareIcMode("Музыка: Спектр (1)", 0xC9, IsMusicMode: true),
        new HardwareIcMode("Музыка: VU-метр (2)", 0xCA, IsMusicMode: true),
        new HardwareIcMode("Музыка: Звёзды в ритм (3)", 0xCB, IsMusicMode: true),
        new HardwareIcMode("Музыка: Волна энергии (4)", 0xCC, IsMusicMode: true),
        new HardwareIcMode("Музыка: Бегущий бас (5)", 0xCD, IsMusicMode: true),
        new HardwareIcMode("Музыка: Встречный ритм (6)", 0xCE, IsMusicMode: true),
        new HardwareIcMode("Музыка: Вспышка бита (7)", 0xCF, IsMusicMode: true),
        new HardwareIcMode("Музыка: Неон-эквалайзер (8)", 0xD0, IsMusicMode: true)
    };

    public StripProtocol ProtocolId => StripProtocol.BanlanX;
    public string DisplayName => "BanlanX (SP611E / SP617E / SP613E)";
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
        => false; // 0xFFE0/0xFFE1 is shared with SP110E; match BanlanX explicitly by name or user selection

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public byte[][] GetInitPackets() => new[]
    {
        new byte[] { 0xA0, 0x70, 0x00 }, // State query
        new byte[] { 0xA0, 0x63, 0x01, SolidColorModeId } // Solid-color controllable mode
    };

    public byte[][] BuildPowerPacket(bool isOn) => new[]
    {
        new byte[] { 0xA0, 0x62, 0x01, isOn ? (byte)0x01 : (byte)0x00 }
    };

    /// <summary>
    /// BanlanX solid color + brightness level command: A0 69 04 R G B L.
    /// </summary>
    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
        => new byte[] { 0xA0, 0x69, 0x04, r, g, b, brightness };

    public byte[] BuildBrightnessPacket(byte percent0To100)
    {
        byte level = (byte)Math.Clamp((int)Math.Round(Math.Clamp(percent0To100, (byte)0, (byte)100) * 2.55), 0, 255);
        return new byte[] { 0xA0, 0x66, 0x01, level };
    }

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => new byte[] { 0xA0, 0x63, 0x01, modeIndex };

    public byte[] BuildSpeedPacket(byte speed0To100)
    {
        byte speed1To10 = (byte)Math.Clamp((int)Math.Round(Math.Clamp(speed0To100, (byte)0, (byte)100) / 10.0), 1, 10);
        return new byte[] { 0xA0, 0x67, 0x01, speed1To10 };
    }

    /// <summary>
    /// Configures SPI effect/segment pixel length (16-bit little-endian): A0 68 02 Lo Hi.
    /// </summary>
    public byte[] BuildEffectLengthPacket(ushort ledCount)
    {
        ushort clamped = Math.Clamp(ledCount, (ushort)1, (ushort)600);
        return new byte[] { 0xA0, 0x68, 0x02, (byte)(clamped & 0xFF), (byte)((clamped >> 8) & 0xFF) };
    }

    /// <summary>
    /// Launches one of the 18 built-in controller music effects (1..18 -> 0xC9..0xDA).
    /// </summary>
    public static byte[] BuildMusicEffectPacket(byte musicEffect1To18)
    {
        byte idx = Math.Clamp(musicEffect1To18, (byte)1, (byte)18);
        return new byte[] { 0xA0, 0x63, 0x01, (byte)(MusicEffectBaseId + idx) };
    }

    /// <summary>
    /// Switches audio source between onboard controller microphone (0x00) and app/PC stream (0x01).
    /// </summary>
    public static byte[] BuildAudioInputSourcePacket(bool useAppStream)
        => new byte[] { 0xA0, 0x6C, 0x01, useAppStream ? (byte)0x01 : (byte)0x00 };

    /// <summary>
    /// Streams up to 16 audio spectrum bins (0..255), keeping frame strictly <= 19 bytes (below 20-byte BLE MTU).
    /// </summary>
    public static byte[] BuildAudioSpectrumPacket(ReadOnlySpan<byte> levels)
    {
        int count = Math.Clamp(levels.Length, 1, 16);
        byte[] frame = new byte[3 + count];
        frame[0] = 0xA0;
        frame[1] = 0x6D;
        frame[2] = (byte)count;
        levels.Slice(0, count).CopyTo(frame.AsSpan(3));
        return frame;
    }

    public byte[]? BuildKeepAlivePacket() => null;

    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => BuiltInModes;
}
