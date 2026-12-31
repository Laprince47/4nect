using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// BLE protocol for Magic Home / Zengge controllers (Surplife, LEDnet, MagicHome BLE).
/// </summary>
public sealed class MagicHomeBleProtocol : ILedProtocol
{
    private static readonly Guid ServiceFfff = LedProtocolHelpers.MakeBluetoothGuid(0xFFFF);
    private static readonly Guid ServiceFfe5 = LedProtocolHelpers.MakeBluetoothGuid(0xFFE5);
    private static readonly Guid ServiceFfb0 = LedProtocolHelpers.MakeBluetoothGuid(0xFFB0);

    private static readonly Guid CharFf01 = LedProtocolHelpers.MakeBluetoothGuid(0xFF01);
    private static readonly Guid CharFfe9 = LedProtocolHelpers.MakeBluetoothGuid(0xFFE9);
    private static readonly Guid CharFfb2 = LedProtocolHelpers.MakeBluetoothGuid(0xFFB2);

    public static readonly IReadOnlyList<string> NamePrefixes = new[]
    {
        "MAGIC", "ZENGGE", "LEDNET", "SURPLIFE", "FLUX"
    };

    private static readonly Guid[] Services = { ServiceFfff, ServiceFfe5, ServiceFfb0 };
    private static readonly Guid[] WriteChars = { CharFf01, CharFfe9, CharFfb2 };

    public StripProtocol ProtocolId => StripProtocol.MagicHomeZengge;
    public string DisplayName => "Magic Home BLE";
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

        return serviceUuids.Contains(ServiceFfff) || serviceUuids.Contains(ServiceFfb0);
    }

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => characteristicUuids.Contains(CharFf01) || characteristicUuids.Contains(CharFfb2);

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public byte[][] GetInitPackets() => Array.Empty<byte[]>();

    public byte[][] BuildPowerPacket(bool isOn) => new[]
    {
        LedProtocolHelpers.AppendSumChecksum(isOn
            ? new byte[] { 0x71, 0x23, 0x0F }
            : new byte[] { 0x71, 0x24, 0x0F })
    };

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return LedProtocolHelpers.AppendSumChecksum(new byte[] { 0x31, cr, cg, cb, 0x00, 0xF0, 0x0F });
    }

    public byte[] BuildBrightnessPacket(byte percent0To100) => Array.Empty<byte>();

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
    {
        byte delay = (byte)Math.Clamp(31 - (Math.Clamp(speed0To100, (byte)0, (byte)100) * 30 / 100), 1, 31);
        return LedProtocolHelpers.AppendSumChecksum(new byte[] { 0x61, modeIndex, delay, 0x0F });
    }

    public byte[] BuildSpeedPacket(byte speed0To100)
    {
        byte delay = (byte)Math.Clamp(31 - (Math.Clamp(speed0To100, (byte)0, (byte)100) * 30 / 100), 1, 31);
        return LedProtocolHelpers.AppendSumChecksum(new byte[] { 0x61, 0x25, delay, 0x0F });
    }

    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();

    public byte[]? BuildKeepAlivePacket() => null;

    public IReadOnlyList<HardwareIcMode> GetHardwareModes()
        => TrionesProtocol.GetHardwareModes(StripProtocol.Triones);
}
