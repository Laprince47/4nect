using FourNect.Core.Models;
using FourNect.Core.Protocols;
using Xunit;

namespace FourNect.Tests;

public sealed class BleProtocolEncoderTests
{
    private static readonly RgbColor SampleColor = new(0x11, 0x22, 0x33);

    [Fact]
    public void BuildColorPacket_MatchesExactProtocolFormats()
    {
        Assert.Equal(
            new byte[] { 0x7E, 0x00, 0x05, 0x03, 0x11, 0x22, 0x33, 0x00, 0xEF },
            BleProtocolEncoder.BuildColorPacket(StripProtocol.ElkBledom, SampleColor, ColorOrder.RGB));

        Assert.Equal(
            new byte[] { 0x7E, 0x07, 0x05, 0x03, 0x11, 0x22, 0x33, 0x10, 0xEF },
            BleProtocolEncoder.BuildColorPacket(StripProtocol.ElkBledomAlt, SampleColor, ColorOrder.RGB));

        Assert.Equal(
            new byte[] { 0x56, 0x11, 0x22, 0x33, 0x00, 0xF0, 0xAA },
            BleProtocolEncoder.BuildColorPacket(StripProtocol.Triones, SampleColor, ColorOrder.RGB));

        byte expectedMagicSum = (byte)((0x31 + 0x11 + 0x22 + 0x33 + 0x00 + 0xF0 + 0x0F) & 0xFF);
        Assert.Equal(
            new byte[] { 0x31, 0x11, 0x22, 0x33, 0x00, 0xF0, 0x0F, expectedMagicSum },
            BleProtocolEncoder.BuildColorPacket(StripProtocol.MagicHomeZengge, SampleColor, ColorOrder.RGB));

        Assert.Equal(
            new byte[] { 0x38, 0x11, 0x22, 0x33, 0x22, 0x83 },
            BleProtocolEncoder.BuildColorPacket(StripProtocol.Sp110e, SampleColor, ColorOrder.RGB));

        Assert.Equal(
            new byte[] { 0x69, 0x96, 0x05, 0x02, 0x11, 0x22, 0x33 },
            BleProtocolEncoder.BuildColorPacket(StripProtocol.BjLed, SampleColor, ColorOrder.RGB));

        Assert.Equal(
            new byte[] { 0x5A, 0x00, 0x01, 0x11, 0x22, 0x33, 0x00, 0x64, 0x00, 0xA5 },
            BleProtocolEncoder.BuildColorPacket(StripProtocol.KeepSmile, SampleColor, ColorOrder.RGB));
    }

    [Theory]
    [InlineData(ColorOrder.RGB, 0x11, 0x22, 0x33)]
    [InlineData(ColorOrder.GRB, 0x22, 0x11, 0x33)]
    [InlineData(ColorOrder.BRG, 0x33, 0x11, 0x22)]
    [InlineData(ColorOrder.BGR, 0x33, 0x22, 0x11)]
    [InlineData(ColorOrder.RBG, 0x11, 0x33, 0x22)]
    [InlineData(ColorOrder.GBR, 0x22, 0x33, 0x11)]
    public void BuildColorPacket_AppliesAllSixColorOrders(ColorOrder order, byte c1, byte c2, byte c3)
    {
        var packet = BleProtocolEncoder.BuildColorPacket(StripProtocol.ElkBledom, SampleColor, order);
        Assert.Equal(c1, packet[4]);
        Assert.Equal(c2, packet[5]);
        Assert.Equal(c3, packet[6]);
    }

    [Theory]
    [InlineData("ELK-BLEDDM 29", StripProtocol.ElkBledom)]
    [InlineData("MELK-OA10", StripProtocol.MelkSymphony)]
    [InlineData("SKYLED-01", StripProtocol.ElkBledom)]
    [InlineData("LED-1234", StripProtocol.ElkBledom)]
    [InlineData("Triones-01", StripProtocol.Triones)]
    [InlineData("BRGlight01", StripProtocol.Triones)]
    [InlineData("LEDBlue-99", StripProtocol.Triones)]
    [InlineData("Dream-123", StripProtocol.Triones)]
    [InlineData("Dream~123", StripProtocol.QhmDream)]
    [InlineData("Dream=01", StripProtocol.QhmDream)]
    [InlineData("QLAMP-01", StripProtocol.QhmDream)]
    public void KnownControllerPrefixes_AreRecognizedWithoutInterference(string name, StripProtocol expected)
    {
        Assert.True(BleProtocolEncoder.IsLikelyLedStrip(name, Array.Empty<Guid>()));
        Assert.Equal(expected, BleProtocolEncoder.DetectProtocol(name, Array.Empty<Guid>(), Array.Empty<Guid>()));
    }

    [Fact]
    public void SanitizeBleName_And_LotusCustomUuids_WorkProperly()
    {
        Assert.Equal("ELK-BLEDOM", BleProtocolEncoder.SanitizeBleName("\0\u0001ELK-BLEDOM\r\n\0 "));
        var lotusSvc = new[] { new Guid("003784cf-f7e3-55b4-6c4c-9fd140100a16") };
        Assert.True(BleProtocolEncoder.IsLikelyLedStrip("", lotusSvc));
        Assert.Equal(StripProtocol.ElkBledom, BleProtocolEncoder.DetectProtocol("", lotusSvc, Array.Empty<Guid>()));
    }

    [Fact]
    public void AppConfig_Theme_DefaultsToDark_And_RoundTripsLight()
    {
        var cfg = AppConfig.CreateDefault();
        Assert.Equal(AppTheme.Dark, cfg.Theme);
        Assert.Equal(60, cfg.TargetFps);
        Assert.Equal(60, cfg.AudioSettings.TargetFps);
        Assert.All(cfg.Strips, s => Assert.Equal(BleWriteMode.Auto, s.WriteMode));

        cfg.Theme = AppTheme.Light;
        cfg.Strips[0].WriteMode = BleWriteMode.WriteWithResponse;

        var opts = new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        string json = System.Text.Json.JsonSerializer.Serialize(cfg, opts);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json, opts);
        Assert.NotNull(loaded);
        Assert.Equal(AppTheme.Light, loaded!.Theme);
        Assert.Equal(60, loaded.TargetFps);
        Assert.Equal(60, loaded.AudioSettings.TargetFps);
        Assert.Equal(BleWriteMode.WriteWithResponse, loaded.Strips[0].WriteMode);
    }

    [Fact]
    public void AppConfig_LayoutPreferences_DefaultAndRoundTrip()
    {
        var cfg = AppConfig.CreateDefault();
        Assert.Equal(365.0, cfg.SidebarWidth);
        Assert.False(cfg.IsSidebarCollapsed);
        Assert.Equal(1360.0, cfg.WindowWidth);
        Assert.Equal(870.0, cfg.WindowHeight);

        cfg.SidebarWidth = 280.0;
        cfg.IsSidebarCollapsed = true;
        cfg.WindowWidth = 980.0;
        cfg.WindowHeight = 640.0;

        var opts = new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        string json = System.Text.Json.JsonSerializer.Serialize(cfg, opts);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json, opts);
        Assert.NotNull(loaded);
        Assert.Equal(280.0, loaded!.SidebarWidth);
        Assert.True(loaded.IsSidebarCollapsed);
        Assert.Equal(980.0, loaded.WindowWidth);
        Assert.Equal(640.0, loaded.WindowHeight);
    }

    [Fact]
    public void DetectProtocol_And_IsLikelyLedStrip_WorkForCommonChineseStrips()
    {
        var fff0 = new[] { BleProtocolEncoder.MakeBluetoothGuid(0xFFF0) };
        var fff3 = new[] { BleProtocolEncoder.MakeBluetoothGuid(0xFFF3) };
        var ffe0 = new[] { BleProtocolEncoder.MakeBluetoothGuid(0xFFE0) };
        var ffe1 = new[] { BleProtocolEncoder.MakeBluetoothGuid(0xFFE1) };

        Assert.True(BleProtocolEncoder.IsLikelyLedStrip("ELK-BLEDOM", Array.Empty<Guid>()));
        Assert.True(BleProtocolEncoder.IsLikelyLedStrip("Unknown", fff0));
        Assert.False(BleProtocolEncoder.IsLikelyLedStrip("Galaxy Buds", Array.Empty<Guid>()));

        Assert.Equal(StripProtocol.ElkBledom, BleProtocolEncoder.DetectProtocol("ELK-BLEDOM ", fff0, fff3));
        Assert.Equal(StripProtocol.Sp110e, BleProtocolEncoder.DetectProtocol("SP110E", ffe0, ffe1));
        Assert.Equal(StripProtocol.Triones, BleProtocolEncoder.DetectProtocol("Triones:A1B2", Array.Empty<Guid>(), Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.KeepSmile, BleProtocolEncoder.DetectProtocol("KS03-01", Array.Empty<Guid>(), Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.BjLed, BleProtocolEncoder.DetectProtocol("BJ_LED_M", Array.Empty<Guid>(), Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.ElkBledom, BleProtocolEncoder.DetectProtocol("LEDBLE-1234", Array.Empty<Guid>(), Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.MagicHomeZengge, BleProtocolEncoder.DetectProtocol("LEDNET-1234", Array.Empty<Guid>(), Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.BanlanX, BleProtocolEncoder.DetectProtocol("SP611E", Array.Empty<Guid>(), Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.GoveeRgbic, BleProtocolEncoder.DetectProtocol("Govee_H617A_AB12", Array.Empty<Guid>(), Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.GoveeBle, BleProtocolEncoder.DetectProtocol("Govee_H6159_AB12", Array.Empty<Guid>(), Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.LedDmx, BleProtocolEncoder.DetectProtocol("LEDDMX-00-1234", Array.Empty<Guid>(), Array.Empty<Guid>()));

        // Characteristic UUID priority overrides generic names
        Assert.Equal(StripProtocol.Triones, BleProtocolEncoder.DetectProtocol("LED-123", fff0, new[] { BleProtocolEncoder.MakeBluetoothGuid(0xFFD9) }));
    }

    [Fact]
    public void BuildPowerPackets_ReturnsNonEmptyValidFrames()
    {
        foreach (var protocol in new[]
        {
            StripProtocol.MelkSymphony,
            StripProtocol.ElkBledom,
            StripProtocol.ElkBledomAlt,
            StripProtocol.Triones,
            StripProtocol.QhmFast,
            StripProtocol.QhmDream,
            StripProtocol.MagicHomeZengge,
            StripProtocol.Sp110e,
            StripProtocol.BjLed,
            StripProtocol.KeepSmile
        })
        {
            Assert.NotEmpty(BleProtocolEncoder.BuildPowerPackets(protocol, true));
            Assert.NotEmpty(BleProtocolEncoder.BuildPowerPackets(protocol, false));
        }
    }
}
