using FourNect.Core.Effects;
using FourNect.Core.Models;
using FourNect.Core.Screen;
using Xunit;

namespace FourNect.Tests;

public sealed class ScreenColorAnalyzerTests
{
    private static byte[] MakeFrame(int width, int height, Func<int, int, RgbColor> pixel)
    {
        var data = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var c = pixel(x, y);
                int idx = (y * width + x) * 4;
                data[idx] = c.B;
                data[idx + 1] = c.G;
                data[idx + 2] = c.R;
                data[idx + 3] = 255;
            }
        }
        return data;
    }

    [Fact]
    public void AnalyzeBgraFrame_RejectsBlackLetterboxBars()
    {
        var frame = MakeFrame(64, 36, (x, y) =>
            (y < 6 || y >= 30) ? RgbColor.Black : new RgbColor(200, 30, 30));

        var result = ScreenColorAnalyzer.AnalyzeBgraFrame(frame, 64, 36, 1.0);
        Assert.True(result.IsActive);
        Assert.True(result.FullColor.R > 180);
        Assert.True(result.FullColor.G < 45);
        Assert.True(result.EdgeColor.R > 180);
    }

    [Fact]
    public void AnalyzeBgraFrame_SplitsLeftCenterRightPanorama()
    {
        var frame = MakeFrame(64, 36, (x, _) =>
            x < 21 ? new RgbColor(255, 0, 0) :
            (x < 42 ? new RgbColor(0, 255, 0) : new RgbColor(0, 0, 255)));

        var result = ScreenColorAnalyzer.AnalyzeBgraFrame(frame, 64, 36, 1.0);
        Assert.True(result.LeftColor.R > 200 && result.LeftColor.B < 30);
        Assert.True(result.CenterColor.G > 200 && result.CenterColor.R < 30);
        Assert.True(result.RightColor.B > 200 && result.RightColor.G < 30);
        Assert.Equal(16, result.HorizontalPreview16.Length);
    }

    [Fact]
    public void AnalyzeBgraFrame_VividPicksSaturatedAccentOverGrayBackground()
    {
        var frame = MakeFrame(64, 36, (x, y) =>
            (x >= 24 && x < 40 && y >= 12 && y < 24)
                ? new RgbColor(0, 200, 255)
                : new RgbColor(120, 120, 120));

        var result = ScreenColorAnalyzer.AnalyzeBgraFrame(frame, 64, 36, 1.2);
        Assert.True(result.VividColor.B > 200 && result.VividColor.G > 170 && result.VividColor.R < 30);
    }

    [Fact]
    public void LightEngine_ScreenSync_RoomPanoramaMapsAcrossMultipleStrips()
    {
        var engine = new LightEngine();
        var strips = new List<LedStripConfig>
        {
            new() { Id = "s1", IsVirtual = true, LedCount = 12 },
            new() { Id = "s2", IsVirtual = true, LedCount = 12 }
        };

        var screen = new ScreenAnalysisFrame(
            FullColor: new RgbColor(100, 100, 100),
            EdgeColor: new RgbColor(100, 100, 100),
            VividColor: new RgbColor(100, 100, 100),
            BottomActionColor: new RgbColor(100, 100, 100),
            LeftColor: new RgbColor(255, 0, 0),
            CenterColor: new RgbColor(0, 255, 0),
            RightColor: new RgbColor(0, 0, 255),
            HorizontalPreview16: new RgbColor[16],
            SceneBrightness: 0.8,
            IsActive: true);

        var state = new LightEngineState
        {
            MasterPower = true,
            MasterBrightness = 1.0,
            ControlMode = ControlMode.ScreenSync,
            ScreenSettings = new ScreenSyncSettings { Mode = ScreenSyncMode.RoomPanorama, Smoothing = 0.0, MinBrightness = 0.0 },
            ScreenFrame = screen
        };

        var frames = engine.ComputeFrame(state, new FourNect.Core.Audio.AudioAnalysisFrame(), strips, 1.0, 0.04);
        Assert.Equal(255, frames["s1"].PrimaryColor.R);
        Assert.Equal(0, frames["s1"].PrimaryColor.B);
        Assert.Equal(255, frames["s2"].PrimaryColor.B);
        Assert.Equal(0, frames["s2"].PrimaryColor.R);
    }
}
