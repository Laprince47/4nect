using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// BLE protocol for ELK-BLEDOM, MELK-, LEDBLE, XROCKER, DuoCo, and LotusLantern LED controllers.
/// Standard GATT Service: 0xFFF0, Write Characteristic: 0xFFF3.
/// </summary>
public sealed class ElkBledomProtocol : ILedProtocol
{
    public static readonly Guid PrimaryServiceUuid = LedProtocolHelpers.MakeBluetoothGuid(0xFFF0);
    public static readonly Guid PrimaryWriteCharUuid = LedProtocolHelpers.MakeBluetoothGuid(0xFFF3);
    public static readonly Guid LotusCustomService1 = new("003784cf-f7e3-55b4-6c4c-9fd140100a16");
    public static readonly Guid LotusCustomChar1 = new("013784cf-f7e3-55b4-6c4c-9fd140100a16");
    public static readonly Guid LotusCustomService2 = new("d44bc439-abfd-45a2-b575-925416129600");
    public static readonly Guid LotusCustomChar2 = new("d44bc439-abfd-45a2-b575-925416129601");

    public static readonly IReadOnlyList<string> NamePrefixes = new[]
    {
        "ELK-BLEDOM", "ELK-BLE", "ELK-DOB", "ELK-", "ELK",
        "MELK-", "MELK",
        "LEDBLE", "XROCKER",
        "ELBU", "_BBL",
        "BLEDOM", "BLEDOMA", "BLEDOMB", "BLEDOB", "BLEDDM", "BLEDD",
        "BLEDR", "BLEDW", "BTCW", "BTHW", "FANLED", "FIRES", "QXFIRE",
        "AZUMI", "LAMPA", "LAMPAS", "LAMPB", "LAMPL", "LAMPLS", "LAMPY",
        "SKYLED", "TVLED", "HX6-", "HCW-", "MERKURY", "OY-RGBW", "JSY-BT5V",
        "LOTUS", "DUOCO"
    };

    private static readonly Guid[] Services =
    {
        PrimaryServiceUuid,
        LedProtocolHelpers.MakeBluetoothGuid(0xFEE8),
        LedProtocolHelpers.MakeBluetoothGuid(0xFEE9),
        LotusCustomService1,
        LotusCustomService2
    };

    private static readonly Guid[] WriteChars =
    {
        PrimaryWriteCharUuid,
        LedProtocolHelpers.MakeBluetoothGuid(0xFFF4),
        LotusCustomChar1,
        LotusCustomChar2
    };

    private static readonly IReadOnlyList<HardwareIcMode> BuiltInModes = new[]
    {
        new HardwareIcMode("Статик красный", 0x80),
        new HardwareIcMode("Статик синий", 0x81),
        new HardwareIcMode("Статик зелёный", 0x82),
        new HardwareIcMode("Статик циан", 0x83),
        new HardwareIcMode("Статик жёлтый", 0x84),
        new HardwareIcMode("Статик пурпур", 0x85),
        new HardwareIcMode("Статик белый", 0x86),
        new HardwareIcMode("Прыжок 3 цвета", 0x87),
        new HardwareIcMode("Прыжок 7 цветов", 0x88),
        new HardwareIcMode("Перелив К-З", 0x89),
        new HardwareIcMode("Перелив К-С", 0x8A),
        new HardwareIcMode("Перелив З-С", 0x8B),
        new HardwareIcMode("Дыхание 7 цветов", 0x8C),
        new HardwareIcMode("Красный градиент", 0x8D),
        new HardwareIcMode("Зелёный градиент", 0x8E),
        new HardwareIcMode("Синий градиент", 0x8F),
        new HardwareIcMode("Строб 7 цветов", 0x95),
        new HardwareIcMode("Прыжок RGB", 0x98),
        new HardwareIcMode("IC Волна быстрая", 0x9C)
    };

    public StripProtocol ProtocolId => StripProtocol.ElkBledom;
    public string DisplayName => "ELK-BLEDOM / MELK";
    public IReadOnlyList<Guid> ServiceUuids => Services;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => WriteChars;
    public BleWriteMode PreferredWriteMode => BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs => 7500;

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
    {
        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        if (!string.IsNullOrEmpty(upper) &&
            NamePrefixes.Any(k => upper.Contains(k, StringComparison.Ordinal)))
        {
            return true;
        }

        return serviceUuids.Any(u => Services.Contains(u));
    }

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => characteristicUuids.Contains(PrimaryWriteCharUuid) ||
           characteristicUuids.Contains(LotusCustomChar1) ||
           characteristicUuids.Contains(LotusCustomChar2);

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public byte[][] GetInitPackets() => Array.Empty<byte[]>();

    public byte[][] BuildPowerPacket(bool isOn) => isOn
        ? new[]
        {
            new byte[] { 0x7E, 0x00, 0x04, 0x01, 0x00, 0x00, 0x00, 0x00, 0xEF },
            new byte[] { 0x7E, 0x00, 0x04, 0xF0, 0x00, 0x01, 0xFF, 0x00, 0xEF }
        }
        : new[]
        {
            new byte[] { 0x7E, 0x00, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
            new byte[] { 0x7E, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0x00, 0xEF }
        };

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return new byte[] { 0x7E, 0x00, 0x05, 0x03, cr, cg, cb, 0x00, 0xEF };
    }

    public byte[] BuildBrightnessPacket(byte percent0To100)
    {
        byte p = Math.Clamp(percent0To100, (byte)0, (byte)100);
        return new byte[] { 0x7E, 0x00, 0x01, p, 0x00, 0x00, 0x00, 0x00, 0xEF };
    }

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => new byte[] { 0x7E, 0x07, 0x03, modeIndex, 0x03, 0xFF, 0xFF, 0x00, 0xEF };

    public byte[] BuildSpeedPacket(byte speed0To100)
    {
        byte s = Math.Clamp(speed0To100, (byte)0, (byte)100);
        return new byte[] { 0x7E, 0x00, 0x02, s, 0x00, 0x00, 0x00, 0x00, 0xEF };
    }

    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();

    public byte[]? BuildKeepAlivePacket() => null;

    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => BuiltInModes;
}
