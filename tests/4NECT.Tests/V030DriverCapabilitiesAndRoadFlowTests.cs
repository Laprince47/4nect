using FourNect.Core.Models;
using FourNect.Core.Protocols;
using Xunit;

namespace FourNect.Tests;

public sealed class V030DriverCapabilitiesAndRoadFlowTests
{
    [Fact]
    public void StripDriverRegistry_DetectsExactCapabilitiesForKeyControllers()
    {
        // MELK-OA10 67 & MELK-OA21 -> Addressable RGBIC + Road Flow + Scene DIY Flow
        foreach (string melkName in new[] { "MELK-OA10 67", "MELK-OA21", "MELK-OF21" })
        {
            var caps = StripDriverRegistry.Resolve(melkName);
            Assert.Equal(StripProtocol.MelkSymphony, caps.ProtocolId);
            Assert.True(caps.IsAddressableRgbic);
            Assert.True(caps.SupportsHardwareRoadFlow);
            Assert.True(caps.SupportsSceneDiyFlow);
            Assert.True(caps.SupportsHardwareModes);
            Assert.True(caps.SupportsHardwareSpeed);
            Assert.Equal(234, caps.HardwareModeCount);
            Assert.Equal(0.45, caps.DefaultSmoothing);
            Assert.True(caps.DefaultGamma);
            Assert.Equal(BleWriteMode.WriteWithoutResponse, caps.RecommendedWriteMode);
        }

        // ELK-BLEDDM 29 & ELK-BLEDOB -> Basic 1-zone RGB (NOT RGBIC, NO DIY Flow)
        foreach (string elkName in new[] { "ELK-BLEDDM 29", "ELK-BLEDOB", "ELK-BLEDOM" })
        {
            var caps = StripDriverRegistry.Resolve(elkName);
            Assert.Equal(StripProtocol.ElkBledom, caps.ProtocolId);
            Assert.False(caps.IsAddressableRgbic);
            Assert.False(caps.SupportsHardwareRoadFlow);
            Assert.False(caps.SupportsSceneDiyFlow);
            Assert.True(caps.SupportsHardwareModes);
            Assert.Equal(19, caps.HardwareModeCount);
            Assert.Equal(0.25, caps.DefaultSmoothing);
            Assert.True(caps.DefaultGamma);
        }

        // Govee_H618F -> Addressable RGBIC with 15 live segments
        var goveeIc = StripDriverRegistry.Resolve("Govee_H618F");
        Assert.Equal(StripProtocol.GoveeRgbic, goveeIc.ProtocolId);
        Assert.True(goveeIc.IsAddressableRgbic);
        Assert.True(goveeIc.SupportsLiveSegments);
        Assert.Equal(15, goveeIc.MaxSegments);
        Assert.False(goveeIc.SupportsHardwareRoadFlow);
        Assert.False(goveeIc.SupportsSceneDiyFlow);

        // BanlanX SP611E -> Addressable RGBIC + Hardware Road Flow + Hardware Speed
        var banlan = StripDriverRegistry.Resolve("SP611E");
        Assert.Equal(StripProtocol.BanlanX, banlan.ProtocolId);
        Assert.True(banlan.IsAddressableRgbic);
        Assert.True(banlan.SupportsHardwareRoadFlow);
        Assert.False(banlan.SupportsSceneDiyFlow);
        Assert.True(banlan.SupportsHardwareSpeed);

        // Triones Dream RGBIC
        var dream = StripDriverRegistry.Resolve("Dream=01");
        Assert.Equal(StripProtocol.QhmDream, dream.ProtocolId);
        Assert.True(dream.IsAddressableRgbic);
        Assert.True(dream.SupportsHardwareModes);

        // Standard 1-zone strips remain non-RGBIC
        foreach (string basicName in new[] { "Triones-01", "Govee_H6159", "LEDDMX-00-12", "LEDNET-01", "SP110E", "BJ_LED", "KS03-01" })
        {
            var basic = StripDriverRegistry.Resolve(basicName);
            Assert.False(basic.IsAddressableRgbic, $"{basicName} should not be flagged as addressable RGBIC");
            Assert.False(basic.SupportsSceneDiyFlow);
        }
    }

    [Fact]
    public void StripDriverRegistry_AppliesDefaultsToNewStrip_WithoutOverwritingSavedCustomConfig()
    {
        // Brand-new MELK-OA10 strip -> auto-configured cleanly by driver
        var freshStrip = new LedStripConfig { Id = "melk-new", Name = "MELK-OA10 67" };
        var freshCaps = StripDriverRegistry.Resolve(freshStrip);
        bool appliedFresh = StripDriverRegistry.ApplyDriverDefaults(freshStrip, freshCaps, forceReset: false);
        Assert.True(appliedFresh);
        Assert.True(freshStrip.IsDriverAutoConfigured);
        Assert.False(freshStrip.IsUserCustomized);
        Assert.Equal(StripProtocol.MelkSymphony, freshStrip.ResolvedProtocol);
        Assert.Equal(0.45, freshStrip.ColorSmoothing);
        Assert.Equal(BleWriteMode.WriteWithoutResponse, freshStrip.WriteMode);

        // Existing saved strip with user's custom settings -> NOT overwritten automatically
        var savedStrip = new LedStripConfig
        {
            Id = "melk-saved",
            Name = "MELK-OA10 67",
            HasEverConnected = true,
            ColorSmoothing = 0.80,
            GammaCorrectionEnabled = false,
            WriteMode = BleWriteMode.WriteWithResponse
        };
        var savedCaps = StripDriverRegistry.Resolve(savedStrip);
        Assert.True(savedCaps.IsAddressableRgbic);
        Assert.False(StripDriverRegistry.ApplyDriverDefaults(savedStrip, savedCaps, forceReset: false));
        Assert.Equal(0.80, savedStrip.ColorSmoothing);
        Assert.False(savedStrip.GammaCorrectionEnabled);
        Assert.Equal(BleWriteMode.WriteWithResponse, savedStrip.WriteMode);

        // Explicit "Сбросить по драйверу" (forceReset: true) restores driver defaults
        Assert.True(StripDriverRegistry.ApplyDriverDefaults(savedStrip, savedCaps, forceReset: true));
        Assert.Equal(0.45, savedStrip.ColorSmoothing);
        Assert.True(savedStrip.GammaCorrectionEnabled);
        Assert.Equal(BleWriteMode.WriteWithoutResponse, savedStrip.WriteMode);
    }

    [Fact]
    public void HardwareEffectStateTracker_IsolatesPerStripAndResetsAllOnNetworkModeSwitch()
    {
        var tracker = new HardwareEffectStateTracker();

        Assert.False(tracker.HasAnyRunning);
        Assert.False(tracker.IsRunning("melk-1"));
        Assert.False(tracker.IsRunning("elk-1"));

        // Launching Symphony road on melk-1 only locks melk-1; elk-1 & elk-2 keep running live sync
        tracker.SetRunning("melk-1", "Плавная дорога (DIY Flow)");
        Assert.True(tracker.HasAnyRunning);
        Assert.True(tracker.IsRunning("melk-1"));
        Assert.False(tracker.IsRunning("elk-1"));
        Assert.False(tracker.IsRunning("elk-2"));
        Assert.Equal("Плавная дорога (DIY Flow)", tracker.GetActiveLabel("melk-1"));

        // Returning just one strip clears only that strip
        tracker.SetRunning("banlan-1", "Радуга поток");
        Assert.True(tracker.Clear("melk-1"));
        Assert.False(tracker.IsRunning("melk-1"));
        Assert.True(tracker.IsRunning("banlan-1"));

        // Switching the global network mode clears ALL strips so LightEngine regains instant synchronized control
        tracker.SetRunning("melk-1", "Комета #23");
        int cleared = tracker.ClearAll();
        Assert.Equal(2, cleared);
        Assert.False(tracker.HasAnyRunning);
        Assert.False(tracker.IsRunning("melk-1"));
        Assert.False(tracker.IsRunning("banlan-1"));
    }

    [Fact]
    public void MelkSymphony_SceneDiyFlowAndEffectSequence_BuildValidChecksumsAndPreMultipliedBrightness()
    {
        var anchors = new[]
        {
            new RgbColor(255, 0, 128),
            new RgbColor(139, 92, 246),
            new RgbColor(0, 229, 255)
        };

        // Smooth palette generator produces 10 seamlessly interpolated control points
        RgbColor[] smooth10 = MelkSymphonyProtocol.GenerateSmoothGradientPalette(anchors, targetPoints: 10, seamlessLoop: true);
        Assert.Equal(10, smooth10.Length);
        Assert.NotEqual(smooth10[0], smooth10[1]);
        Assert.NotEqual(smooth10[4], smooth10[7]);

        // Full-brightness Scene DIY Flow (mode 0x03, gradient 0x01, 10 points -> 5 pairs -> 8 total packets)
        byte[][] fullPackets = MelkSymphonyProtocol.BuildSceneDiyFlowPackets(
            anchors,
            flowMode: true,
            gradient: true,
            speed: 60,
            brightnessScale: 1.0,
            applyGamma: true,
            colorOrder: ColorOrder.RGB,
            targetPoints: 10);

        Assert.Equal(8, fullPackets.Length); // Setup + Start + 5 Color pairs + End
        Assert.Equal(new byte[] { 0x7E, 0x07, 0x37, 10, 0x00, 10, 0x01, 0x00, 0xEF }, fullPackets[0]);
        Assert.Equal((byte)0x7E, fullPackets[1][0]);
        Assert.Equal((byte)0x32, fullPackets[1][1]);
        Assert.Equal((byte)30, fullPackets[1][2]); // 10 * 3 = 30 bytes (LE lo)
        Assert.Equal((byte)0x00, fullPackets[1][3]);
        Assert.Equal(new byte[] { 0x7E, 0x34, 0x03, 0x01, 60, 0xFF, 0xFF, 0xFF, 0xEF }, fullPackets[^1]);

        // Independently verify 16-bit big-endian checksum (Setup packet excluded!)
        uint sum = 0;
        byte[] startZero = (byte[])fullPackets[1].Clone();
        startZero[4] = 0;
        startZero[5] = 0;
        foreach (byte b in startZero) sum += b;
        for (int p = 2; p < fullPackets.Length; p++)
            foreach (byte b in fullPackets[p]) sum += b;

        ushort expectedCsum = (ushort)(sum & 0xFFFF);
        Assert.Equal((byte)(expectedCsum >> 8), fullPackets[1][4]);
        Assert.Equal((byte)(expectedCsum & 0xFF), fullPackets[1][5]);

        // Half-brightness Scene DIY Flow must pre-multiply RGB channels inside 7E 33 frames
        byte[][] halfPackets = MelkSymphonyProtocol.BuildSceneDiyFlowPackets(
            anchors,
            flowMode: true,
            gradient: true,
            speed: 60,
            brightnessScale: 0.5,
            applyGamma: true,
            colorOrder: ColorOrder.RGB,
            targetPoints: 10);

        int fullRgbSum = fullPackets.Skip(2).Take(5).Sum(pkt => pkt[2] + pkt[3] + pkt[4] + pkt[5] + pkt[6] + pkt[7]);
        int halfRgbSum = halfPackets.Skip(2).Take(5).Sum(pkt => pkt[2] + pkt[3] + pkt[4] + pkt[5] + pkt[6] + pkt[7]);
        Assert.True(halfRgbSum < fullRgbSum * 0.5, $"Expected gamma + 50% brightness pre-multiplication to scale RGB down: {halfRgbSum} vs {fullRgbSum}");

        // 3-packet Symphony sequence (effect + speed 0x04 + brightness 0x01)
        var symphony = new MelkSymphonyProtocol();
        byte[][] seq = symphony.BuildEffectSequencePackets(57, 62, 85);
        Assert.Equal(3, seq.Length);
        Assert.Equal(new byte[] { 0x7E, 0x07, 0x03, 57, 0x06, 0xFF, 0xFF, 0x00, 0xEF }, seq[0]);
        Assert.Equal(new byte[] { 0x7E, 0x04, 0x02, 62, 0xFF, 0xFF, 0xFF, 0x00, 0xEF }, seq[1]);
        Assert.Equal(new byte[] { 0x7E, 0x07, 0x01, 85, 0xFF, 0xFF, 0xFF, 0x00, 0xEF }, seq[2]);
    }
}
