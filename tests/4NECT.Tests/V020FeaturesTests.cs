using System.Buffers.Binary;
using System.IO;
using FourNect.Core.Audio;
using FourNect.Core.Effects;
using FourNect.Core.Models;
using FourNect.Core.Network;
using FourNect.Core.Protocols;
using FourNect.Core.Screen;
using Xunit;

namespace FourNect.Tests;

public sealed class V020FeaturesTests
{
    [Fact]
    public void HexTemplateEngine_RendersVariablesAndChecksums()
    {
        bool ok = HexTemplateEngine.TryRender(
            "33 05 02 {R} {G} {B} 00 {BRI} {XOR}",
            0xFF, 0x10, 0x20, 0x80,
            out var bytes,
            out var err);

        Assert.True(ok, err);
        Assert.Equal(9, bytes.Length);
        Assert.Equal(0x33, bytes[0]);
        Assert.Equal(0xFF, bytes[3]);
        Assert.Equal(0x10, bytes[4]);
        Assert.Equal(0x20, bytes[5]);
        Assert.Equal(0x80, bytes[7]);
        Assert.Equal((byte)(0x33 ^ 0x05 ^ 0x02 ^ 0xFF ^ 0x10 ^ 0x20 ^ 0x00 ^ 0x80), bytes[8]);

        bool okSum = HexTemplateEngine.TryRender("31 {R} {G} {B} {SUM}", 0x10, 0x20, 0x30, 0xFF, out var sumBytes, out _);
        Assert.True(okSum);
        Assert.Equal((byte)((0x31 + 0x10 + 0x20 + 0x30) & 0xFF), sumBytes[4]);

        Assert.False(HexTemplateEngine.TryRender("7E {BADTOKEN} EF", 0, 0, 0, 255, out _, out var badErr));
        Assert.NotEmpty(badErr);
    }

    [Fact]
    public void CustomJsonProtocol_RoundTripsDiskLoadAndAutoDetection()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "4nect_custom_proto_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var def = new CustomProtocolDefinition
            {
                Id = "test-v020-strip",
                Name = "Test V020 Strip",
                NamePrefixes = new List<string> { "V020STRIP-" },
                ServiceUuids = new List<string> { "fff0" },
                WriteCharacteristicUuids = new List<string> { "fff3" },
                PowerOnTemplate = "AA 01 01 {XOR}",
                PowerOffTemplate = "AA 01 00 {XOR}",
                ColorTemplate = "AA 02 {R} {G} {B} {BRI} {XOR}"
            };

            string file = CustomProtocolLoader.SaveDefinition(def, tempDir);
            Assert.True(File.Exists(file));

            int loaded = LedProtocolRegistry.ReloadCustomProtocolsFromDirectory(tempDir);
            Assert.Equal(1, loaded);

            var resolved = LedProtocolRegistry.Resolve(StripProtocol.Auto, "V020STRIP-99", Array.Empty<Guid>(), Array.Empty<Guid>());
            Assert.Equal(StripProtocol.CustomJson, resolved.ProtocolId);
            Assert.Equal("test-v020-strip", resolved.CustomId);

            byte[] pkt = resolved.BuildColorPacket(0x11, 0x22, 0x33, 0xFE);
            Assert.Equal(new byte[] { 0xAA, 0x02, 0x11, 0x22, 0x33, 0xFE, (byte)(0xAA ^ 0x02 ^ 0x11 ^ 0x22 ^ 0x33 ^ 0xFE) }, pkt);
        }
        finally
        {
            LedProtocolRegistry.RegisterCustomProtocols(Array.Empty<CustomJsonLedProtocol>());
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("Govee_H618F_1122")]
    [InlineData("Govee_H617A_3344")]
    [InlineData("ihoment_H6127_5566")]
    public void GoveeRgbicProtocol_Supports15SegmentsAnd20ByteXorBitmasks(string name)
    {
        var proto = new GoveeRgbicProtocol();
        Assert.True(proto.SupportsSegments);
        Assert.Equal(15, proto.MaxSegments);
        Assert.True(proto.CanHandle(name, Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.GoveeRgbic, BleProtocolEncoder.DetectProtocol(name, Array.Empty<Guid>(), Array.Empty<Guid>()));

        byte[] solid = proto.BuildColorPacket(0xFF, 0x00, 0x80);
        Assert.Equal(20, solid.Length);
        Assert.Equal(0x33, solid[0]);
        Assert.Equal(0x05, solid[1]);
        Assert.Equal(0x15, solid[2]);
        Assert.Equal(0x01, solid[3]);
        Assert.Equal(0xFF, solid[12]);
        Assert.Equal(0x7F, solid[13]);

        byte xor = 0;
        for (int i = 0; i < 19; i++) xor ^= solid[i];
        Assert.Equal(xor, solid[19]);

        var segs = new RgbColor[15];
        for (int i = 0; i < 5; i++) segs[i] = new RgbColor(255, 0, 0);
        for (int i = 5; i < 10; i++) segs[i] = new RgbColor(0, 255, 0);
        for (int i = 10; i < 15; i++) segs[i] = new RgbColor(0, 0, 255);

        byte[][] frames = proto.BuildSegmentColorsPackets(segs);
        Assert.Equal(3, frames.Length);
        Assert.All(frames, f => Assert.Equal(20, f.Length));
    }

    [Theory]
    [InlineData("LEDDMX-00-A1B2")]
    [InlineData("LEDDMX-03-9988")]
    public void LedDmxProtocol_MatchesPrefixesAndEncodes9Byte7BBfFrames(string name)
    {
        var proto = new LedDmxProtocol();
        Assert.True(proto.CanHandle(name, Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.LedDmx, BleProtocolEncoder.DetectProtocol(name, new[] { LedDmxProtocol.PrimaryServiceUuid }, new[] { LedDmxProtocol.PrimaryWriteCharUuid }));

        Assert.Equal(new byte[] { 0x7B, 0xFF, 0x04, 0x01, 0x00, 0x00, 0xFF, 0x00, 0xBF }, proto.BuildPowerPacket(true)[0]);
        Assert.Equal(new byte[] { 0x7B, 0xFF, 0x04, 0x00, 0x00, 0x00, 0xFF, 0x00, 0xBF }, proto.BuildPowerPacket(false)[0]);
        Assert.Equal(new byte[] { 0x7B, 0xFF, 0x07, 0x12, 0x34, 0x56, 0x00, 0xFF, 0xBF }, proto.BuildColorPacket(0x12, 0x34, 0x56));
    }

    [Fact]
    public void DdpPacketParser_AssemblesMultiPacketFrameAndFeedsLightEngine()
    {
        var parser = new DdpPacketParser();

        // Packet 1 (offset 0, 2 pixels: Red, Green, no PUSH yet)
        byte[] pkt1 = new byte[10 + 6];
        pkt1[0] = 0x40; // Ver 1, no push
        pkt1[3] = 0x01; // Display ID
        BinaryPrimitives.WriteUInt32BigEndian(pkt1.AsSpan(4, 4), 0);
        BinaryPrimitives.WriteUInt16BigEndian(pkt1.AsSpan(8, 2), 6);
        pkt1[10] = 255; pkt1[11] = 0; pkt1[12] = 0;
        pkt1[13] = 0; pkt1[14] = 255; pkt1[15] = 0;

        Assert.True(parser.TryProcessPacket(pkt1, out var partialFrame, nowTickMs: 100));
        Assert.NotNull(partialFrame);

        // Packet 2 (offset 6, 1 pixel: Blue, PUSH=1)
        byte[] pkt2 = new byte[10 + 3];
        pkt2[0] = 0x41; // Ver 1 + PUSH
        pkt2[3] = 0x01;
        BinaryPrimitives.WriteUInt32BigEndian(pkt2.AsSpan(4, 4), 6);
        BinaryPrimitives.WriteUInt16BigEndian(pkt2.AsSpan(8, 2), 3);
        pkt2[10] = 0; pkt2[11] = 0; pkt2[12] = 255;

        Assert.True(parser.TryProcessPacket(pkt2, out var finalFrame, nowTickMs: 110));
        Assert.NotNull(finalFrame);
        Assert.Equal(3, finalFrame!.Pixels.Length);
        Assert.Equal(new RgbColor(255, 0, 0), finalFrame.Pixels[0]);
        Assert.Equal(new RgbColor(0, 255, 0), finalFrame.Pixels[1]);
        Assert.Equal(new RgbColor(0, 0, 255), finalFrame.Pixels[2]);

        var engine = new LightEngine();
        var strips = new List<LedStripConfig> { new() { Id = "s1", IsVirtual = true, LedCount = 6, BrightnessScale = 1.0 } };
        var state = new LightEngineState
        {
            MasterPower = true,
            ControlMode = ControlMode.DdpNetwork,
            MasterBrightness = 1.0,
            DdpFrame = finalFrame
        };

        var stripFrame = engine.ComputeFrame(state, AudioAnalysisFrame.CreateSilent(), strips, 1.0, 0.02)["s1"];
        Assert.Equal(255, stripFrame.SegmentColors[0].R);
        Assert.Equal(255, stripFrame.SegmentColors[2].G);
        Assert.Equal(255, stripFrame.SegmentColors[5].B);
    }

    [Fact]
    public void ZonalRgbicAmbilight_MapsDistinctMonitorEdgesToAssignedSegments()
    {
        // Build a 16x16 BGRA frame: Left=Red, Right=Blue, Top=Green, Bottom=Yellow
        int w = 16, h = 16;
        byte[] bgra = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                byte r = 0, g = 0, b = 0;
                if (x < 3) { r = 255; }
                else if (x >= w - 3) { b = 255; }
                else if (y < 3) { g = 255; }
                else if (y >= h - 3) { r = 255; g = 255; }

                int idx = (y * w + x) * 4;
                bgra[idx] = b;
                bgra[idx + 1] = g;
                bgra[idx + 2] = r;
                bgra[idx + 3] = 255;
            }
        }

        var frame = ScreenColorAnalyzer.AnalyzeBgraFrame(bgra, w, h, saturationBoost: 1.0);
        var sides = new[] { AmbilightSide.Left, AmbilightSide.Top, AmbilightSide.Right, AmbilightSide.Bottom };
        var zoned = ScreenColorAnalyzer.SampleZonalRgbicSegments(frame, sides);

        Assert.Equal(4, zoned.Length);
        Assert.True(zoned[0].R > zoned[0].G && zoned[0].R > zoned[0].B); // Left -> Red
        Assert.True(zoned[1].G > zoned[1].R && zoned[1].G > zoned[1].B); // Top -> Green
        Assert.True(zoned[2].B > zoned[2].R && zoned[2].B > zoned[2].G); // Right -> Blue
        Assert.True(zoned[3].R > 150 && zoned[3].G > 150);               // Bottom -> Yellow
    }

    [Fact]
    public void LightEngine_AppliesNotificationFlashOverlayAndPerStripWhiteBalance()
    {
        var engine = new LightEngine();
        var strips = new List<LedStripConfig>
        {
            new() { Id = "s1", IsVirtual = true, LedCount = 8, BrightnessScale = 1.0, WhiteBalanceR = 1.0, WhiteBalanceG = 0.5, WhiteBalanceB = 0.5 }
        };

        var state = new LightEngineState
        {
            MasterPower = true,
            ControlMode = ControlMode.StaticColor,
            MasterBrightness = 1.0,
            StaticColor = new RgbColor(200, 200, 200),
            NotificationOverlay = new NotificationOverlayState(true, new RgbColor(0, 0, 255), NotificationFlashStyle.DoubleBlink, 0.10)
        };

        var flashColor = engine.ComputeFrame(state, AudioAnalysisFrame.CreateSilent(), strips, 1.0, 0.02)["s1"].PrimaryColor;
        Assert.Equal(0, flashColor.R);
        Assert.InRange(flashColor.B, 120, 132); // 255 * 0.5 WhiteBalanceB

        state.NotificationOverlay = NotificationOverlayState.Inactive;
        var restored = engine.ComputeFrame(state, AudioAnalysisFrame.CreateSilent(), strips, 2.6, 0.02)["s1"].PrimaryColor;
        Assert.Equal(200, restored.R);
        Assert.Equal(100, restored.G);
        Assert.Equal(100, restored.B);
    }
}
