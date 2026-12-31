using FourNect.Core.Audio;
using FourNect.Core.Effects;
using FourNect.Core.Models;
using Xunit;

namespace FourNect.Tests;

public sealed class BassAndMusicStrobeTests
{
    private static float[] MakeSineBurst(int count, int sampleRate, double freqHz, float amplitude)
    {
        var buf = new float[count];
        for (int i = 0; i < count; i++)
            buf[i] = amplitude * MathF.Sin((float)(2.0 * Math.PI * freqHz * i / sampleRate));
        return buf;
    }

    [Fact]
    public void FftAnalyzer_BassHeavy_IgnoresHighFreqBursts_And_DetectsBassKick()
    {
        const int sr = 48000;
        const int hop = 1024;
        var analyzer = new FftAnalyzer();
        var bassSettings = new AudioSyncSettings
        {
            FeelPreset = MusicFeelPreset.BassHeavy,
            BeatSensitivity = 0.80,
            BeatDecay = 0.44
        };

        // Prime flux history with steady quiet mid tone
        for (int i = 0; i < 16; i++)
            analyzer.PushSamples(MakeSineBurst(hop, sr, 440, 0.03f), sr, bassSettings);

        // Inject a sharp 2500 Hz high-frequency burst — BassHeavy must NOT trigger a beat
        bool trebleTriggeredBeat = false;
        for (int i = 0; i < 4; i++)
        {
            var f = analyzer.PushSamples(MakeSineBurst(hop, sr, 2500, 0.75f), sr, bassSettings);
            if (f.IsBeat) trebleTriggeredBeat = true;
        }
        Assert.False(trebleTriggeredBeat);

        // Reset with quiet steady floor and inject a strong 65 Hz bass kick
        var analyzer2 = new FftAnalyzer();
        for (int i = 0; i < 18; i++)
            analyzer2.PushSamples(MakeSineBurst(hop, sr, 440, 0.03f), sr, bassSettings);

        bool bassTriggeredBeat = false;
        for (int i = 0; i < 6; i++)
        {
            var f = analyzer2.PushSamples(MakeSineBurst(hop, sr, 65, 0.9f), sr, bassSettings);
            if (f.IsBeat) bassTriggeredBeat = true;
        }
        Assert.True(bassTriggeredBeat);
    }

    [Fact]
    public void LightEngine_MusicStrobe_SilentIsBlack_And_BeatFlashesRainbowOrCustom()
    {
        var engine = new LightEngine();
        var strips = new List<LedStripConfig> { new() { Id = "s1", IsVirtual = true, LedCount = 12 } };

        var silentState = new LightEngineState
        {
            MasterPower = true,
            MasterBrightness = 1.0,
            ControlMode = ControlMode.Strobe,
            StrobeMode = StrobeMode.MusicCustomColor,
            StrobeColor1 = new RgbColor(255, 0, 128),
            StrobeSpeed = 6.0,
            StrobeDuty = 0.45
        };

        var silentFrame = engine.ComputeFrame(silentState, AudioAnalysisFrame.CreateSilent(), strips, 1.0, 0.03);
        Assert.Equal(RgbColor.Black, silentFrame["s1"].PrimaryColor);

        var beatAudio = new AudioAnalysisFrame
        {
            IsActiveAudio = true,
            IsBeat = true,
            IsKickBeat = true,
            BeatPulse = 1.0f,
            KickPulse = 1.0f,
            Bass = 0.9f
        };

        var customBeat = engine.ComputeFrame(silentState, beatAudio, strips, 2.0, 0.03);
        Assert.True(customBeat["s1"].PrimaryColor.R > 200);
        Assert.True(customBeat["s1"].PrimaryColor.B > 80);
        Assert.Equal(0, customBeat["s1"].PrimaryColor.G);

        silentState.StrobeMode = StrobeMode.MusicRainbow;
        var rainbowBeat = engine.ComputeFrame(silentState, beatAudio, strips, 2.0, 0.03);
        Assert.NotEqual(RgbColor.Black, rainbowBeat["s1"].PrimaryColor);
        Assert.NotEqual(rainbowBeat["s1"].SegmentColors[0], rainbowBeat["s1"].SegmentColors[^1]);
    }
}
