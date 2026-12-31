using FourNect.Core.Models;
using FourNect.Core.Protocols;
using Xunit;

namespace FourNect.Tests;

public sealed class TrionesProtocolTests
{
    private static readonly RgbColor SampleColor = new(0x11, 0x22, 0x33);

    [Fact]
    public void BuildPinPacket_EncodesDefaultAndCustomPins()
    {
        Assert.Equal(
            new byte[] { 0xCF, 0x01, 0x02, 0x03, 0x04, 0xFC },
            TrionesProtocol.BuildPinPacket());

        Assert.Equal(
            new byte[] { 0xCF, 0x09, 0x08, 0x07, 0x06, 0xFC },
            TrionesProtocol.BuildPinPacket("9876"));
    }

    [Fact]
    public void BuildInitHandshakePackets_IncludesPinUnlockFrame()
    {
        var classicInit = TrionesProtocol.BuildInitHandshakePackets(StripProtocol.Triones);
        Assert.Equal(4, classicInit.Length);
        Assert.Equal(new byte[] { 0xCF, 0x01, 0x02, 0x03, 0x04, 0xFC }, classicInit[0]);
        Assert.Equal(new byte[] { 0xEF, 0x01, 0x77 }, classicInit[1]);
        Assert.Equal(new byte[] { 0x24, 0x2A, 0x2B, 0x42 }, classicInit[2]);
        Assert.Equal(new byte[] { 0x1D, 0xF0, 0x00, 0xF1 }, classicInit[3]);

        var dreamInit = TrionesProtocol.BuildInitHandshakePackets(StripProtocol.QhmDream);
        Assert.Equal(4, dreamInit.Length);
        Assert.Equal(new byte[] { 0xCF, 0x01, 0x02, 0x03, 0x04, 0xFC }, dreamInit[0]);
        Assert.Equal(new byte[] { 0xC5, 0xF0, 0x5C }, dreamInit[3]);
    }

    [Fact]
    public void BuildColorAndDreamPackets_EncodeAllTrionesVariants()
    {
        Assert.Equal(
            new byte[] { 0x56, 0x11, 0x22, 0x33, 0x00, 0xF0, 0xAA },
            TrionesProtocol.BuildColorPacket(StripProtocol.Triones, SampleColor, ColorOrder.RGB));

        Assert.Equal(
            new byte[] { 0x78, 0x11, 0x22, 0x33, 0x00, 0xF0, 0xEE },
            TrionesProtocol.BuildColorPacket(StripProtocol.QhmFast, SampleColor, ColorOrder.RGB));
        Assert.Equal(
            new byte[] { 0x56, 0x00, 0x00, 0x00, 0x00, 0xF0, 0xAA },
            TrionesProtocol.BuildColorPacket(StripProtocol.QhmFast, RgbColor.Black, ColorOrder.RGB));

        Assert.Equal(
            new byte[] { 0x57, 0x11, 0x22, 0x33, 0x00, 0xF0, 0x75 },
            TrionesProtocol.BuildColorPacket(StripProtocol.QhmDream, SampleColor, ColorOrder.RGB));

        var dreamMode = TrionesProtocol.BuildDreamRgbicModePacket(1, 80, 100, 50);
        Assert.Equal(10, dreamMode.Length);
        Assert.Equal(0xFF, dreamMode[0]);
        Assert.Equal((byte)(0x03 ^ 0x01 ^ 81 ^ 255 ^ 178), dreamMode[8]);
        Assert.Equal(0xFE, dreamMode[9]);

        var dreamSpeed = TrionesProtocol.BuildDreamRgbicSpeedBrightnessPacket(80, 100);
        Assert.Equal(new byte[] { 0x9E, 0xFF, 0xFF, 81, 255, 0x00, 0xE9 }, dreamSpeed);

        Assert.Equal(23, TrionesProtocol.GetHardwareModes(StripProtocol.Triones).Count);
        Assert.Equal(20, TrionesProtocol.GetHardwareModes(StripProtocol.QhmDream).Count);
    }

    [Theory]
    [InlineData("TRIONES-01", true)]
    [InlineData("BRGLIGHT-A", true)]
    [InlineData("LEDBLUE-02", true)]
    [InlineData("QHM-1234", true)]
    [InlineData("DREAM~05", true)]
    [InlineData("ELK-BLEDOM", false)]
    [InlineData("LED-STRIP", false)]
    [InlineData("LIGHT-ROOM", false)]
    [InlineData("SP110E", false)]
    public void MatchesName_IsIsolatedAndNeverHijacksOtherLedStrips(string upperName, bool expected)
    {
        Assert.Equal(expected, TrionesProtocol.MatchesName(upperName));
    }
}
