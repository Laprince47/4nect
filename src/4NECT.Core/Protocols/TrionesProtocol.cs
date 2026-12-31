using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// Isolated BLE command protocol for Triones / HappyLighting RGB and Dream RGBIC controllers.
/// Implements ILedProtocol cleanly while preserving PIN unlock (CF 01 02 03 04 FC) and Dream RGBIC frames.
/// </summary>
public sealed class TrionesProtocol : ILedProtocol
{
    private static readonly Guid ServiceFfd5 = LedProtocolHelpers.MakeBluetoothGuid(0xFFD5);
    private static readonly Guid ServiceFfd0 = LedProtocolHelpers.MakeBluetoothGuid(0xFFD0);
    private static readonly Guid ServiceFfe5 = LedProtocolHelpers.MakeBluetoothGuid(0xFFE5);
    private static readonly Guid ServiceFfe0 = LedProtocolHelpers.MakeBluetoothGuid(0xFFE0);

    private static readonly Guid CharFfd9 = LedProtocolHelpers.MakeBluetoothGuid(0xFFD9);
    private static readonly Guid CharFfe9 = LedProtocolHelpers.MakeBluetoothGuid(0xFFE9);
    private static readonly Guid CharFfd4 = LedProtocolHelpers.MakeBluetoothGuid(0xFFD4);

    public static readonly IReadOnlyList<Guid> PrimaryServiceUuids = new[]
    {
        ServiceFfd5,
        ServiceFfd0,
        ServiceFfe5
    };

    private static readonly Guid[] AllCandidateServiceUuids =
    {
        ServiceFfd5,
        ServiceFfd0,
        ServiceFfe5,
        ServiceFfe0
    };

    private static readonly Guid[] AllCandidateWriteCharUuids =
    {
        CharFfd9,
        CharFfe9,
        LedProtocolHelpers.MakeBluetoothGuid(0xFFE1),
        LedProtocolHelpers.MakeBluetoothGuid(0xFFE2),
        LedProtocolHelpers.MakeBluetoothGuid(0xFFD1),
        LedProtocolHelpers.MakeBluetoothGuid(0xFFD2),
        LedProtocolHelpers.MakeBluetoothGuid(0xFFD3),
        CharFfd4
    };

    /// <summary>
    /// Strict controller prefixes specific to the Triones / HappyLighting family.
    /// </summary>
    public static readonly IReadOnlyList<string> NameKeywords = new[]
    {
        "TRIONES",
        "QHM-",
        "QHM_",
        "QHM",
        "QH-",
        "BRGLIGHT",
        "LEDBLUE",
        "DREAM-",
        "DREAM*",
        "DREAM#",
        "DREAM~",
        "DREAM&",
        "DREAM=",
        "QLAMP",
        "HAPPYLIGHT"
    };

    private static readonly string[] DreamRgbicKeywords =
    {
        "DREAM=",
        "DREAM~",
        "DREAM#",
        "DREAM*",
        "DREAM&",
        "QLAMP"
    };

    private static readonly IReadOnlyList<HardwareIcMode> ClassicModes = new[]
    {
        new HardwareIcMode("Перелив 7 цветов", 0x25),
        new HardwareIcMode("Красный пульс", 0x26),
        new HardwareIcMode("Зелёный пульс", 0x27),
        new HardwareIcMode("Синий пульс", 0x28),
        new HardwareIcMode("Жёлтый пульс", 0x29),
        new HardwareIcMode("Голубой пульс", 0x2A),
        new HardwareIcMode("Фиолетовый пульс", 0x2B),
        new HardwareIcMode("Белый пульс", 0x2C),
        new HardwareIcMode("Перелив К-З", 0x2D),
        new HardwareIcMode("Перелив К-С", 0x2E),
        new HardwareIcMode("Перелив З-С", 0x2F),
        new HardwareIcMode("Строб 7 цветов", 0x30),
        new HardwareIcMode("Красный строб", 0x31),
        new HardwareIcMode("Зелёный строб", 0x32),
        new HardwareIcMode("Синий строб", 0x33),
        new HardwareIcMode("Жёлтый строб", 0x34),
        new HardwareIcMode("Голубой строб", 0x35),
        new HardwareIcMode("Фиолетовый строб", 0x36),
        new HardwareIcMode("Белая вспышка", 0x37),
        new HardwareIcMode("Прыжок 7 цветов", 0x38),
        new HardwareIcMode("Симфония A", 0x61),
        new HardwareIcMode("Симфония B", 0x62),
        new HardwareIcMode("Симфония C", 0x63)
    };

    private static readonly IReadOnlyList<HardwareIcMode> DreamRgbicModes = new[]
    {
        new HardwareIcMode("Симфония 1 (авто)", 0x01),
        new HardwareIcMode("Радуга бегущая", 0x05),
        new HardwareIcMode("Северное сияние IC", 0x0C),
        new HardwareIcMode("Комета RGB", 0x14),
        new HardwareIcMode("Волна бирюзовая", 0x1E),
        new HardwareIcMode("Перелив неон", 0x28),
        new HardwareIcMode("Метеор поток", 0x34),
        new HardwareIcMode("Огонь бегущий", 0x40),
        new HardwareIcMode("Дыхание радуга", 0x4E),
        new HardwareIcMode("Симфония встречная", 0x5C),
        new HardwareIcMode("Звёзды IC", 0x6A),
        new HardwareIcMode("Прыжок спектр", 0x78),
        new HardwareIcMode("Киберпанк волна", 0x86),
        new HardwareIcMode("Лава IC", 0x94),
        new HardwareIcMode("Океан глубина", 0xA0),
        new HardwareIcMode("Строб радуга IC", 0xAC),
        new HardwareIcMode("Перелив 7 цветов IC", 0xB8),
        new HardwareIcMode("Метеор двойной", 0xC2),
        new HardwareIcMode("Плавный градиент IC", 0xCC),
        new HardwareIcMode("Макс. симфония #210", 0xD2)
    };

    private readonly StripProtocol _variant;

    public TrionesProtocol(StripProtocol variant = StripProtocol.Triones)
    {
        _variant = IsTrionesFamily(variant) ? variant : StripProtocol.Triones;
    }

    public StripProtocol ProtocolId => _variant;

    public string DisplayName => _variant switch
    {
        StripProtocol.QhmFast => "Triones / HappyLighting (Fast 0x78)",
        StripProtocol.QhmDream => "Triones / Dream RGBIC",
        _ => "Triones / HappyLighting"
    };

    public IReadOnlyList<Guid> ServiceUuids => AllCandidateServiceUuids;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => AllCandidateWriteCharUuids;
    public BleWriteMode PreferredWriteMode => BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs => 7500;

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
    {
        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        if (_variant == StripProtocol.QhmDream)
            return IsDreamVariantName(upper);

        if (_variant == StripProtocol.QhmFast)
            return false;

        if (MatchesName(upper))
            return !IsDreamVariantName(upper);

        return serviceUuids.Any(MatchesServiceUuid);
    }

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => _variant == StripProtocol.Triones && characteristicUuids.Any(MatchesCharacteristicUuid);

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, AllCandidateWriteCharUuids, AllCandidateServiceUuids);

    public byte[][] GetInitPackets() => BuildInitHandshakePackets(_variant);
    public byte[][] BuildPowerPacket(bool isOn) => BuildPowerPackets(isOn);

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return BuildColorPacket(_variant, new RgbColor(cr, cg, cb), ColorOrder.RGB);
    }

    public byte[] BuildBrightnessPacket(byte percent0To100) => Array.Empty<byte>();

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => _variant == StripProtocol.QhmDream
            ? BuildDreamRgbicModePacket(modeIndex, speed0To100, brightness0To100, effectLength)
            : BuildHardwareEffectPacket(_variant, modeIndex);

    public byte[] BuildSpeedPacket(byte speed0To100) => BuildHardwareSpeedPacket(_variant, speed0To100);
    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();
    public byte[]? BuildKeepAlivePacket() => null;
    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => GetHardwareModes(_variant);

    public static ProtocolUuidProfile CreateUuidProfile(StripProtocol protocol)
        => new(protocol, AllCandidateServiceUuids, AllCandidateWriteCharUuids);

    public static bool IsTrionesFamily(StripProtocol protocol)
        => protocol is StripProtocol.Triones or StripProtocol.QhmFast or StripProtocol.QhmDream;

    public static bool MatchesName(string upperSanitizedName)
        => !string.IsNullOrEmpty(upperSanitizedName) &&
           NameKeywords.Any(k => upperSanitizedName.Contains(k, StringComparison.Ordinal));

    public static bool IsDreamVariantName(string upperSanitizedName)
        => !string.IsNullOrEmpty(upperSanitizedName) &&
           DreamRgbicKeywords.Any(k => upperSanitizedName.Contains(k, StringComparison.Ordinal));

    public static bool MatchesCharacteristicUuid(Guid charUuid)
        => charUuid == CharFfd9 || charUuid == CharFfe9 || charUuid == CharFfd4;

    public static bool MatchesServiceUuid(Guid serviceUuid)
        => serviceUuid == ServiceFfd5 || serviceUuid == ServiceFfd0 || serviceUuid == ServiceFfe5;

    public static StripProtocol ResolveVariant(string upperSanitizedName)
        => IsDreamVariantName(upperSanitizedName) ? StripProtocol.QhmDream : StripProtocol.Triones;

    /// <summary>
    /// Builds the 6-byte 4-digit PIN unlock packet (default "1234" -> CF 01 02 03 04 FC).
    /// </summary>
    public static byte[] BuildPinPacket(string pin = "1234")
    {
        byte d0 = 1, d1 = 2, d2 = 3, d3 = 4;
        if (!string.IsNullOrEmpty(pin) && pin.Length >= 4)
        {
            static byte ParseDigit(char ch, byte fallback) => ch is >= '0' and <= '9' ? (byte)(ch - '0') : fallback;
            d0 = ParseDigit(pin[0], 1);
            d1 = ParseDigit(pin[1], 2);
            d2 = ParseDigit(pin[2], 3);
            d3 = ParseDigit(pin[3], 4);
        }

        return new byte[] { 0xCF, d0, d1, d2, d3, 0xFC };
    }

    public static byte[][] BuildInitHandshakePackets(StripProtocol protocol) => protocol switch
    {
        StripProtocol.Triones or StripProtocol.QhmFast => new[]
        {
            BuildPinPacket(),
            new byte[] { 0xEF, 0x01, 0x77 },
            new byte[] { 0x24, 0x2A, 0x2B, 0x42 },
            new byte[] { 0x1D, 0xF0, 0x00, 0xF1 }
        },
        StripProtocol.QhmDream => new[]
        {
            BuildPinPacket(),
            new byte[] { 0xEF, 0x01, 0x77 },
            new byte[] { 0x24, 0x2A, 0x2B, 0x42 },
            new byte[] { 0xC5, 0xF0, 0x5C }
        },
        _ => Array.Empty<byte[]>()
    };

    public static byte[][] BuildPowerPackets(bool on) => on
        ? new[] { new byte[] { 0xCC, 0x23, 0x33 } }
        : new[] { new byte[] { 0xCC, 0x24, 0x33 } };

    public static byte[] BuildColorPacket(StripProtocol protocol, RgbColor color, ColorOrder order)
    {
        (byte c1, byte c2, byte c3) = color.ApplyColorOrder(order);

        return protocol switch
        {
            StripProtocol.Triones => new byte[] { 0x56, c1, c2, c3, 0x00, 0xF0, 0xAA },
            StripProtocol.QhmFast => color == RgbColor.Black
                ? new byte[] { 0x56, 0x00, 0x00, 0x00, 0x00, 0xF0, 0xAA }
                : new byte[] { 0x78, c1, c2, c3, 0x00, 0xF0, 0xEE },
            StripProtocol.QhmDream => new byte[] { 0x57, c1, c2, c3, 0x00, 0xF0, 0x75 },
            _ => Array.Empty<byte>()
        };
    }

    public static byte[] BuildDreamRgbicModePacket(
        byte mode1To210,
        byte speed1To100 = 80,
        byte brightness0To100 = 100,
        byte pixelCount = 50)
    {
        byte m = Math.Clamp(mode1To210, (byte)1, (byte)0xD2);
        byte spd = (byte)Math.Clamp(speed1To100 + 1, 1, 255);
        byte brt = (byte)Math.Clamp((int)Math.Round(brightness0To100 * 2.30) + 25, 25, 255);
        byte pix = (byte)Math.Clamp(pixelCount + 128, 128, 255);
        byte xor = (byte)(0x03 ^ m ^ spd ^ brt ^ pix);
        return new byte[] { 0xFF, 0x03, 0x00, m, spd, brt, 0x00, pix, xor, 0xFE };
    }

    public static byte[] BuildDreamRgbicSpeedBrightnessPacket(byte speed1To100, byte brightness0To100 = 100)
    {
        byte spd = (byte)Math.Clamp(speed1To100 + 1, 1, 255);
        byte brt = (byte)Math.Clamp((int)Math.Round(brightness0To100 * 2.30) + 25, 25, 255);
        return new byte[] { 0x9E, 0xFF, 0xFF, spd, brt, 0x00, 0xE9 };
    }

    public static byte[] BuildHardwareEffectPacket(StripProtocol protocol, byte modeIndex) => protocol switch
    {
        StripProtocol.Triones or StripProtocol.QhmFast => new byte[] { 0xBB, modeIndex, 0x05, 0x44 },
        StripProtocol.QhmDream => BuildDreamRgbicModePacket(modeIndex),
        _ => Array.Empty<byte>()
    };

    public static byte[] BuildHardwareSpeedPacket(StripProtocol protocol, byte speed0To100)
    {
        byte s = Math.Clamp(speed0To100, (byte)0, (byte)100);
        byte trionesDelay = (byte)Math.Clamp(31 - (s * 30 / 100), 1, 31);

        return protocol switch
        {
            StripProtocol.Triones or StripProtocol.QhmFast => new byte[] { 0xBB, 0x25, trionesDelay, 0x44 },
            StripProtocol.QhmDream => BuildDreamRgbicSpeedBrightnessPacket(s),
            _ => Array.Empty<byte>()
        };
    }

    public static IReadOnlyList<HardwareIcMode> GetHardwareModes(StripProtocol protocol)
        => protocol == StripProtocol.QhmDream ? DreamRgbicModes : ClassicModes;
}
