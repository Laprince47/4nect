using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

public sealed class ElkBledomAltProtocol : ILedProtocol
{
    private static readonly Guid[] Services = { LedProtocolHelpers.MakeBluetoothGuid(0xFFF0) };
    private static readonly Guid[] WriteChars = { LedProtocolHelpers.MakeBluetoothGuid(0xFFF3), LedProtocolHelpers.MakeBluetoothGuid(0xFFF4) };

    public StripProtocol ProtocolId => StripProtocol.ElkBledomAlt;
    public string DisplayName => "ELK-BLEDOM Alt (0x07)";
    public IReadOnlyList<Guid> ServiceUuids => Services;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => WriteChars;
    public BleWriteMode PreferredWriteMode => BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs => 7500;

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids) => false;
    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids) => false;
    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public byte[][] GetInitPackets() => Array.Empty<byte[]>();

    public byte[][] BuildPowerPacket(bool isOn) => isOn
        ? new[] { new byte[] { 0x7E, 0x07, 0x04, 0x01, 0x00, 0x00, 0x00, 0x10, 0xEF } }
        : new[] { new byte[] { 0x7E, 0x07, 0x04, 0x00, 0x00, 0x00, 0x00, 0x10, 0xEF } };

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return new byte[] { 0x7E, 0x07, 0x05, 0x03, cr, cg, cb, 0x10, 0xEF };
    }

    public byte[] BuildBrightnessPacket(byte percent0To100)
        => new byte[] { 0x7E, 0x07, 0x01, Math.Clamp(percent0To100, (byte)0, (byte)100), 0x00, 0x00, 0x00, 0x10, 0xEF };

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => new byte[] { 0x7E, 0x07, 0x03, modeIndex, 0x03, 0x00, 0x00, 0x10, 0xEF };

    public byte[] BuildSpeedPacket(byte speed0To100)
        => new byte[] { 0x7E, 0x07, 0x02, Math.Clamp(speed0To100, (byte)0, (byte)100), 0x00, 0x00, 0x00, 0x10, 0xEF };

    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();
    public byte[]? BuildKeepAlivePacket() => null;
    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => LedProtocolRegistry.Get(StripProtocol.ElkBledom).GetHardwareModes();
}

public sealed class Sp110eProtocol : ILedProtocol
{
    private static readonly Guid ServiceFfe0 = LedProtocolHelpers.MakeBluetoothGuid(0xFFE0);
    private static readonly Guid CharFfe1 = LedProtocolHelpers.MakeBluetoothGuid(0xFFE1);
    private static readonly Guid CharFfe2 = LedProtocolHelpers.MakeBluetoothGuid(0xFFE2);
    private static readonly Guid[] Services = { ServiceFfe0 };
    private static readonly Guid[] WriteChars = { CharFfe1, CharFfe2 };
    private static readonly string[] Prefixes = { "SP110", "SP105", "SP107", "SP108" };

    private static readonly IReadOnlyList<HardwareIcMode> Modes = new[]
    {
        new HardwareIcMode("Радуга поток", 0x01),
        new HardwareIcMode("Радуга волна", 0x04),
        new HardwareIcMode("Метеор RGB", 0x08),
        new HardwareIcMode("Плавный RGB", 0x0C),
        new HardwareIcMode("Звезда пульс", 0x10),
        new HardwareIcMode("Бегущий огонь", 0x14),
        new HardwareIcMode("Циан волна", 0x18),
        new HardwareIcMode("Строб неон", 0x1C),
        new HardwareIcMode("Симфония", 0x20)
    };

    public StripProtocol ProtocolId => StripProtocol.Sp110e;
    public string DisplayName => "SP110E (LED Hue / Magic LED)";
    public IReadOnlyList<Guid> ServiceUuids => Services;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => WriteChars;
    public BleWriteMode PreferredWriteMode => BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs => 7500;

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
    {
        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        if (!string.IsNullOrEmpty(upper) && Prefixes.Any(p => upper.Contains(p, StringComparison.Ordinal)))
            return true;
        return serviceUuids.Contains(ServiceFfe0);
    }

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => characteristicUuids.Contains(CharFfe1) || characteristicUuids.Contains(CharFfe2);

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public byte[][] GetInitPackets() => Array.Empty<byte[]>();

    public byte[][] BuildPowerPacket(bool isOn) => isOn
        ? new[] { new byte[] { 0x38, 0x00, 0x00, 0x00, 0xAA, 0x83 } }
        : new[] { new byte[] { 0x38, 0x00, 0x00, 0x00, 0xAB, 0x83 } };

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return new byte[] { 0x38, cr, cg, cb, 0x22, 0x83 };
    }

    public byte[] BuildBrightnessPacket(byte percent0To100)
    {
        byte b255 = (byte)Math.Clamp((int)Math.Round(Math.Clamp(percent0To100, (byte)0, (byte)100) * 2.55), 0, 255);
        return new byte[] { 0x38, b255, 0x00, 0x00, 0x2A, 0x83 };
    }

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => new byte[] { 0x38, modeIndex, 0x00, 0x00, 0x2C, 0x83 };

    public byte[] BuildSpeedPacket(byte speed0To100)
    {
        byte spSpeed = (byte)Math.Clamp((int)Math.Round(Math.Clamp(speed0To100, (byte)0, (byte)100) * 2.55), 0, 255);
        return new byte[] { 0x38, spSpeed, 0x00, 0x00, 0x03, 0x83 };
    }

    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();
    public byte[]? BuildKeepAlivePacket() => null;
    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => Modes;
}

public sealed class BjLedProtocol : ILedProtocol
{
    private static readonly Guid SvcEe01 = LedProtocolHelpers.MakeBluetoothGuid(0xEE01);
    private static readonly Guid SvcAe00 = LedProtocolHelpers.MakeBluetoothGuid(0xAE00);
    private static readonly Guid CharEe02 = LedProtocolHelpers.MakeBluetoothGuid(0xEE02);
    private static readonly Guid CharAe01 = LedProtocolHelpers.MakeBluetoothGuid(0xAE01);
    private static readonly Guid[] Services = { SvcEe01, SvcAe00, LedProtocolHelpers.MakeBluetoothGuid(0xFFF0) };
    private static readonly Guid[] WriteChars = { CharEe02, CharAe01, LedProtocolHelpers.MakeBluetoothGuid(0xFFF3) };
    private static readonly string[] Prefixes = { "BJ_LED", "BJLED", "HILIGHT", "HI-LIGHT" };

    public StripProtocol ProtocolId => StripProtocol.BjLed;
    public string DisplayName => "BJ_LED / HiLighting";
    public IReadOnlyList<Guid> ServiceUuids => Services;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => WriteChars;
    public BleWriteMode PreferredWriteMode => BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs => 7500;

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
    {
        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        if (!string.IsNullOrEmpty(upper) && Prefixes.Any(p => upper.Contains(p, StringComparison.Ordinal)))
            return true;
        return serviceUuids.Contains(SvcEe01) || serviceUuids.Contains(SvcAe00);
    }

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => characteristicUuids.Contains(CharEe02) || characteristicUuids.Contains(CharAe01);

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public byte[][] GetInitPackets() => Array.Empty<byte[]>();

    public byte[][] BuildPowerPacket(bool isOn) => new[]
    {
        new byte[] { 0x69, 0x96, 0x02, 0x01, isOn ? (byte)0x01 : (byte)0x00 }
    };

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return new byte[] { 0x69, 0x96, 0x05, 0x02, cr, cg, cb };
    }

    public byte[] BuildBrightnessPacket(byte percent0To100)
        => new byte[] { 0x69, 0x96, 0x02, 0x02, Math.Clamp(percent0To100, (byte)0, (byte)100) };

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => new byte[] { 0x69, 0x96, 0x03, 0x03, modeIndex, 0x01 };

    public byte[] BuildSpeedPacket(byte speed0To100)
        => new byte[] { 0x69, 0x96, 0x02, 0x04, Math.Clamp(speed0To100, (byte)0, (byte)100) };

    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();
    public byte[]? BuildKeepAlivePacket() => null;
    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => LedProtocolRegistry.Get(StripProtocol.ElkBledom).GetHardwareModes();
}

public sealed class KeepSmileProtocol : ILedProtocol
{
    private static readonly Guid SvcAfd0 = LedProtocolHelpers.MakeBluetoothGuid(0xAFD0);
    private static readonly Guid CharAfd1 = LedProtocolHelpers.MakeBluetoothGuid(0xAFD1);
    private static readonly Guid[] Services = { SvcAfd0, LedProtocolHelpers.MakeBluetoothGuid(0xFFF0) };
    private static readonly Guid[] WriteChars = { CharAfd1, LedProtocolHelpers.MakeBluetoothGuid(0xFFF3) };
    private static readonly string[] Prefixes = { "KEEPSMILE", "KS03", "KS01" };

    public StripProtocol ProtocolId => StripProtocol.KeepSmile;
    public string DisplayName => "KeepSmile / KS03";
    public IReadOnlyList<Guid> ServiceUuids => Services;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => WriteChars;
    public BleWriteMode PreferredWriteMode => BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs => 7500;

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
    {
        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        if (!string.IsNullOrEmpty(upper) && Prefixes.Any(p => upper.Contains(p, StringComparison.Ordinal)))
            return true;
        return serviceUuids.Contains(SvcAfd0);
    }

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => characteristicUuids.Contains(CharAfd1);

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public byte[][] GetInitPackets() => Array.Empty<byte[]>();

    public byte[][] BuildPowerPacket(bool isOn) => isOn
        ? new[] { new byte[] { 0x5B, 0xF0, 0x00, 0xB5 } }
        : new[] { new byte[] { 0x5B, 0x0F, 0x00, 0xB5 } };

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return new byte[] { 0x5A, 0x00, 0x01, cr, cg, cb, 0x00, 0x64, 0x00, 0xA5 };
    }

    public byte[] BuildBrightnessPacket(byte percent0To100)
        => new byte[] { 0x5A, 0x00, 0x02, Math.Clamp(percent0To100, (byte)0, (byte)100), 0x00, 0x00, 0x00, 0x00, 0x00, 0xA5 };

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => new byte[] { 0x5C, 0x00, modeIndex, 0x50, 0x50, 0x00, 0xC5 };

    public byte[] BuildSpeedPacket(byte speed0To100) => Array.Empty<byte>();
    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();
    public byte[]? BuildKeepAlivePacket() => null;
    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => LedProtocolRegistry.Get(StripProtocol.ElkBledom).GetHardwareModes();
}
