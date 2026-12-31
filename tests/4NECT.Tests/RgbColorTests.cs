using FourNect.Core.Models;
using Xunit;

namespace FourNect.Tests;

public sealed class RgbColorTests
{
    [Fact]
    public void HexParsingAndFormatting_RoundTrips()
    {
        Assert.True(RgbColor.TryParseHex("#ff00aa", out var c));
        Assert.Equal(new RgbColor(255, 0, 170), c);
        Assert.Equal("#FF00AA", c.ToHex());

        Assert.True(RgbColor.TryParseHex("0f8", out var shortHex));
        Assert.Equal(new RgbColor(0, 255, 136), shortHex);

        Assert.False(RgbColor.TryParseHex("not-a-color", out _));
    }

    [Theory]
    [InlineData(255, 0, 0)]
    [InlineData(0, 255, 128)]
    [InlineData(64, 128, 255)]
    [InlineData(200, 180, 30)]
    [InlineData(120, 120, 120)]
    public void HsvRoundTrip_PreservesColorWithinTolerance(byte r, byte g, byte b)
    {
        var original = new RgbColor(r, g, b);
        var (h, s, v) = original.ToHsv();
        var rebuilt = RgbColor.FromHsv(h, s, v);

        Assert.InRange(rebuilt.R, Math.Max(0, r - 2), Math.Min(255, r + 2));
        Assert.InRange(rebuilt.G, Math.Max(0, g - 2), Math.Min(255, g + 2));
        Assert.InRange(rebuilt.B, Math.Max(0, b - 2), Math.Min(255, b + 2));
    }

    [Fact]
    public void ScaleLerpAndGamma_WorkCorrectly()
    {
        var scaled = new RgbColor(200, 100, 50).Scale(0.5);
        Assert.Equal(new RgbColor(100, 50, 25), scaled);

        var mid = RgbColor.Lerp(new RgbColor(0, 0, 0), new RgbColor(200, 100, 50), 0.5);
        Assert.Equal(new RgbColor(100, 50, 25), mid);

        var gamma = new RgbColor(128, 255, 0).ApplyGamma(2.0);
        Assert.True(gamma.R < 128);
        Assert.Equal(255, gamma.G);
        Assert.Equal(0, gamma.B);
    }
}
