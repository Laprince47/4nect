using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

/// <summary>
/// Segmented RGBIC BLE protocol for Govee strips (H618F, H617A, H6127, H617E, H618A).
/// Uses 20-byte XOR-checksummed frames with 15-segment bitmask encoding (33 05 15 01 R G B ... maskLo maskHi ... XOR).
/// </summary>
public sealed class GoveeRgbicProtocol : ILedProtocol
{
    public const int SegmentCount = 15;
    public static readonly Guid PrimaryServiceUuid = GoveeBleProtocol.PrimaryServiceUuid;
    public static readonly Guid PrimaryWriteCharUuid = GoveeBleProtocol.PrimaryWriteCharUuid;

    public static readonly IReadOnlyList<string> NamePrefixes = new[]
    {
        "H618F", "H617A", "H6127", "H617E", "H618A", "H618C", "H618E",
        "GOVEE_H618", "GOVEE_H617", "GOVEE_H612",
        "IHOMENT_H618", "IHOMENT_H617", "IHOMENT_H612",
        "GBK_H618", "GBK_H617", "GBK_H612"
    };

    private static readonly Guid[] Services = { PrimaryServiceUuid };
    private static readonly Guid[] WriteChars = { PrimaryWriteCharUuid };

    public StripProtocol ProtocolId => StripProtocol.GoveeRgbic;
    public string DisplayName => "Govee RGBIC (H618F / H617A / H6127)";
    public IReadOnlyList<Guid> ServiceUuids => Services;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => WriteChars;
    public BleWriteMode PreferredWriteMode => BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs => 2000;
    public bool SupportsSegments => true;
    public int MaxSegments => SegmentCount;

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
    {
        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        return !string.IsNullOrEmpty(upper) &&
               NamePrefixes.Any(k => upper.Contains(k, StringComparison.Ordinal));
    }

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => false; // Matched via specific RGBIC model prefix or explicit selection; generic GoveeBle matches UUID fallback

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public byte[][] GetInitPackets() => new[]
    {
        GoveeBleProtocol.BuildXorFrame(0xAA, 0x01)
    };

    public byte[][] BuildPowerPacket(bool isOn) => new[]
    {
        GoveeBleProtocol.BuildXorFrame(0x33, 0x01, isOn ? (byte)0x01 : (byte)0x00)
    };

    /// <summary>
    /// Paints all 15 RGBIC segments using the 33 05 15 01 R G B ... FF 7F ... XOR frame required by H618F/H617A/H6127.
    /// </summary>
    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return BuildMaskedSegmentFrame(cr, cg, cb, 0x7FFF);
    }

    /// <summary>
    /// Builds a 20-byte XOR-checksummed frame targeting specific segments via a 15-bit mask (bits 0..14).
    /// </summary>
    public static byte[] BuildMaskedSegmentFrame(byte r, byte g, byte b, ushort segmentBitmask)
    {
        byte maskLo = (byte)(segmentBitmask & 0xFF);
        byte maskHi = (byte)((segmentBitmask >> 8) & 0x7F);

        return GoveeBleProtocol.BuildXorFrame(
            0x33, 0x05, 0x15, 0x01,
            r, g, b,
            0x00, 0x00, 0x00, 0x00, 0x00,
            maskLo, maskHi);
    }

    public byte[] BuildSegmentColorsPacket(ReadOnlySpan<RgbColor> segments)
    {
        var packets = BuildSegmentColorsPackets(segments);
        return packets.Length > 0 ? packets[0] : Array.Empty<byte>();
    }

    /// <summary>
    /// Groups up to 15 segment colors into compact bitmask-batched 20-byte XOR frames (max 4 BLE frames per update
    /// so EWMA pacing stays smooth during zonal Ambilight and 120 FPS DDP streams).
    /// </summary>
    public byte[][] BuildSegmentColorsPackets(ReadOnlySpan<RgbColor> segments)
    {
        if (segments.IsEmpty)
            return Array.Empty<byte[]>();

        RgbColor[] resampled = LedProtocolHelpers.ResampleSegments(segments, SegmentCount);

        // Quantize to 5-bit buckets so similar neighboring segments share a single bitmask packet
        var buckets = new Dictionary<int, (long SumR, long SumG, long SumB, int Count, ushort Mask)>();
        for (int i = 0; i < resampled.Length; i++)
        {
            var c = resampled[i];
            int key = ((c.R >> 3) << 10) | ((c.G >> 3) << 5) | (c.B >> 3);
            ushort bit = (ushort)(1 << i);
            if (buckets.TryGetValue(key, out var entry))
            {
                buckets[key] = (entry.SumR + c.R, entry.SumG + c.G, entry.SumB + c.B, entry.Count + 1, (ushort)(entry.Mask | bit));
            }
            else
            {
                buckets[key] = (c.R, c.G, c.B, 1, bit);
            }
        }

        // Fast path: 1..4 distinct color zones -> exact bitmask frames
        if (buckets.Count <= 4)
        {
            var frames = new List<byte[]>(buckets.Count);
            foreach (var b in buckets.Values)
            {
                frames.Add(BuildMaskedSegmentFrame(
                    (byte)(b.SumR / b.Count),
                    (byte)(b.SumG / b.Count),
                    (byte)(b.SumB / b.Count),
                    b.Mask));
            }
            return frames.ToArray();
        }

        // Otherwise divide the 15 segments into 4 balanced contiguous spatial zones (4, 4, 4, 3) -> 4 compact BLE frames
        (int Start, int Len)[] zones = { (0, 4), (4, 4), (8, 4), (12, 3) };
        var zoneFrames = new byte[zones.Length][];
        for (int z = 0; z < zones.Length; z++)
        {
            var (start, len) = zones[z];
            RgbColor avg = LedProtocolHelpers.AverageRgb(resampled.AsSpan(start, len));
            ushort mask = 0;
            for (int k = start; k < start + len; k++)
                mask |= (ushort)(1 << k);
            zoneFrames[z] = BuildMaskedSegmentFrame(avg.R, avg.G, avg.B, mask);
        }
        return zoneFrames;
    }

    public byte[] BuildBrightnessPacket(byte percent0To100)
        => GoveeBleProtocol.BuildXorFrame(0x33, 0x04, Math.Clamp(percent0To100, (byte)0, (byte)100));

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
        => GoveeBleProtocol.BuildXorFrame(0x33, 0x05, 0x04, modeIndex);

    public byte[] BuildSpeedPacket(byte speed0To100) => Array.Empty<byte>();
    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();
    public byte[]? BuildKeepAlivePacket() => GoveeBleProtocol.BuildXorFrame(0xAA, 0x01);

    public IReadOnlyList<HardwareIcMode> GetHardwareModes()
        => LedProtocolRegistry.Get(StripProtocol.GoveeBle).GetHardwareModes();
}
