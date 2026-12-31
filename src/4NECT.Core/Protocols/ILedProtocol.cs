using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

public sealed record HardwareIcMode(string Name, byte ModeByte, bool IsMusicMode = false);

public sealed record ProtocolUuidProfile(
    StripProtocol Protocol,
    Guid[] ServiceUuids,
    Guid[] WriteCharUuids);

public sealed record GattChannelCandidate(
    Guid ServiceUuid,
    Guid CharacteristicUuid,
    bool SupportsWriteWithoutResponse,
    bool SupportsWrite);

/// <summary>
/// Strict contract for BLE LED strip controller protocols: discovery matching, GATT selection,
/// solid-color encoding, and addressable RGBIC segment frame encoding.
/// </summary>
public interface ILedProtocol
{
    StripProtocol ProtocolId { get; }
    string CustomId => ProtocolId.ToString();
    string DisplayName { get; }
    IReadOnlyList<Guid> ServiceUuids { get; }
    IReadOnlyList<Guid> WriteCharacteristicUuids { get; }
    BleWriteMode PreferredWriteMode { get; }
    int KeepAliveIntervalMs { get; }

    bool SupportsSegments => false;
    int MaxSegments => 1;

    bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids);
    bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids);
    GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates);

    byte[][] GetInitPackets();
    byte[][] BuildPowerPacket(bool isOn);
    byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255);
    byte[] BuildSegmentColorsPacket(ReadOnlySpan<RgbColor> segments)
    {
        if (segments.IsEmpty)
            return Array.Empty<byte>();

        RgbColor avg = LedProtocolHelpers.AverageRgb(segments);
        return BuildColorPacket(avg.R, avg.G, avg.B, 255);
    }

    byte[][] BuildSegmentColorsPackets(ReadOnlySpan<RgbColor> segments)
    {
        byte[] single = BuildSegmentColorsPacket(segments);
        return single.Length > 0 ? new[] { single } : Array.Empty<byte[]>();
    }

    byte[] BuildBrightnessPacket(byte percent0To100);
    byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50);
    byte[] BuildSpeedPacket(byte speed0To100);
    byte[] BuildEffectLengthPacket(ushort ledCount);
    byte[]? BuildKeepAlivePacket();
    IReadOnlyList<HardwareIcMode> GetHardwareModes();
}

internal static class LedProtocolHelpers
{
    public static Guid MakeBluetoothGuid(ushort shortId)
        => new($"0000{shortId:x4}-0000-1000-8000-00805f9b34fb");

    public static string NormalizeUpperName(string? raw)
        => BleProtocolEncoder.SanitizeBleName(raw).ToUpperInvariant();

    public static (byte R, byte G, byte B) ScaleRgbByBrightness(byte r, byte g, byte b, byte brightness)
    {
        if (brightness >= 255)
            return (r, g, b);

        double scale = brightness / 255.0;
        return (
            (byte)Math.Clamp(Math.Round(r * scale), 0, 255),
            (byte)Math.Clamp(Math.Round(g * scale), 0, 255),
            (byte)Math.Clamp(Math.Round(b * scale), 0, 255));
    }

    public static RgbColor AverageRgb(ReadOnlySpan<RgbColor> colors)
    {
        if (colors.IsEmpty)
            return RgbColor.Black;

        long r = 0, g = 0, b = 0;
        for (int i = 0; i < colors.Length; i++)
        {
            r += colors[i].R;
            g += colors[i].G;
            b += colors[i].B;
        }
        return new RgbColor(
            (byte)(r / colors.Length),
            (byte)(g / colors.Length),
            (byte)(b / colors.Length));
    }

    public static RgbColor[] ResampleSegments(ReadOnlySpan<RgbColor> source, int targetCount)
    {
        if (targetCount <= 0 || source.IsEmpty)
            return Array.Empty<RgbColor>();

        var output = new RgbColor[targetCount];
        if (source.Length == targetCount)
        {
            source.CopyTo(output);
            return output;
        }

        for (int i = 0; i < targetCount; i++)
        {
            int start = (int)Math.Floor((double)i * source.Length / targetCount);
            int end = Math.Max(start + 1, (int)Math.Ceiling((double)(i + 1) * source.Length / targetCount));
            end = Math.Min(end, source.Length);

            long r = 0, g = 0, b = 0;
            int count = Math.Max(1, end - start);
            for (int j = start; j < end; j++)
            {
                r += source[j].R;
                g += source[j].G;
                b += source[j].B;
            }
            output[i] = new RgbColor((byte)(r / count), (byte)(g / count), (byte)(b / count));
        }

        return output;
    }

    public static GattChannelCandidate? SelectByUuidLists(
        IReadOnlyList<GattChannelCandidate> candidates,
        IReadOnlyList<Guid> preferredChars,
        IReadOnlyList<Guid> preferredServices)
    {
        foreach (var chUuid in preferredChars)
        {
            var exact = candidates.FirstOrDefault(c => c.CharacteristicUuid == chUuid);
            if (exact != null) return exact;
        }

        foreach (var svcUuid in preferredServices)
        {
            var bySvc = candidates.FirstOrDefault(c => c.ServiceUuid == svcUuid);
            if (bySvc != null) return bySvc;
        }

        return null;
    }

    public static byte[] AppendSumChecksum(byte[] payload)
    {
        int sum = 0;
        for (int i = 0; i < payload.Length; i++)
            sum += payload[i];

        byte[] result = new byte[payload.Length + 1];
        Array.Copy(payload, result, payload.Length);
        result[^1] = (byte)(sum & 0xFF);
        return result;
    }
}
