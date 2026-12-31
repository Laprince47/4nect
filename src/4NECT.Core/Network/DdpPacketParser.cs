using System.Buffers.Binary;
using FourNect.Core.Models;

namespace FourNect.Core.Network;

public sealed record DdpFrame(
    RgbColor AverageColor,
    RgbColor[] Pixels,
    long ReceivedTickMs,
    bool IsActive)
{
    public static DdpFrame Empty { get; } = new(RgbColor.Black, Array.Empty<RgbColor>(), 0, false);
}

/// <summary>
/// Stateful parser for Distributed Display Protocol (DDP v1) UDP packets (10-byte header + raw RGB payload).
/// Compatible with OpenRGB Effects, SignalRGB, WLED, and LedFx on UDP port 4048.
/// </summary>
public sealed class DdpPacketParser
{
    public const int DefaultPort = 4048;
    public const int MaxSupportedPixels = 1024;
    private const byte Flags1VersionMask = 0xC0;
    private const byte Flags1Version1 = 0x40;
    private const byte Flags1Push = 0x01;
    private const byte Flags1Query = 0x02;
    private const byte Flags1Time = 0x10;

    private readonly byte[] _rgbBuffer = new byte[MaxSupportedPixels * 3];
    private int _highestByteWritten;

    public bool TryProcessPacket(ReadOnlySpan<byte> datagram, out DdpFrame? completedFrame, long nowTickMs = 0)
    {
        completedFrame = null;
        if (datagram.Length < 10)
            return false;

        byte flags1 = datagram[0];
        if ((flags1 & Flags1VersionMask) != Flags1Version1)
            return false;

        bool isQuery = (flags1 & Flags1Query) != 0;
        byte destinationId = datagram[3];
        if (isQuery || destinationId is 250 or 251)
            return false;

        bool hasTimecode = (flags1 & Flags1Time) != 0;
        int headerLength = hasTimecode ? 14 : 10;
        if (datagram.Length < headerLength)
            return false;

        uint offset = BinaryPrimitives.ReadUInt32BigEndian(datagram.Slice(4, 4));
        ushort payloadLength = BinaryPrimitives.ReadUInt16BigEndian(datagram.Slice(8, 2));

        int availableBytes = datagram.Length - headerLength;
        int copyLen = Math.Min(payloadLength, availableBytes);
        if (copyLen <= 0)
            return false;

        if (offset < (uint)_rgbBuffer.Length)
        {
            int dstOffset = (int)offset;
            int maxCopy = Math.Min(copyLen, _rgbBuffer.Length - dstOffset);
            if (maxCopy > 0)
            {
                datagram.Slice(headerLength, maxCopy).CopyTo(_rgbBuffer.AsSpan(dstOffset, maxCopy));
                _highestByteWritten = Math.Max(_highestByteWritten, dstOffset + maxCopy);
            }
        }

        bool isPush = (flags1 & Flags1Push) != 0;
        if (isPush || offset == 0)
        {
            int pixelCount = Math.Clamp(_highestByteWritten / 3, 0, MaxSupportedPixels);
            if (pixelCount <= 0)
                return false;

            var pixels = new RgbColor[pixelCount];
            long sumR = 0, sumG = 0, sumB = 0;
            for (int i = 0; i < pixelCount; i++)
            {
                byte r = _rgbBuffer[i * 3];
                byte g = _rgbBuffer[i * 3 + 1];
                byte b = _rgbBuffer[i * 3 + 2];
                pixels[i] = new RgbColor(r, g, b);
                sumR += r;
                sumG += g;
                sumB += b;
            }

            var avg = new RgbColor(
                (byte)(sumR / pixelCount),
                (byte)(sumG / pixelCount),
                (byte)(sumB / pixelCount));

            long tick = nowTickMs > 0 ? nowTickMs : Environment.TickCount64;
            completedFrame = new DdpFrame(avg, pixels, tick, IsActive: true);

            if (isPush)
                _highestByteWritten = 0;
        }

        return true;
    }

    public void Reset()
    {
        Array.Clear(_rgbBuffer);
        _highestByteWritten = 0;
    }
}
