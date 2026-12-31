using FourNect.Core.Audio;
using FourNect.Core.Models;
using Xunit;

namespace FourNect.Tests;

public sealed class FftAnalyzerTests
{
    private const int SampleRate = 48000;

    private static float[] GenerateSine(double frequencyHz, int sampleCount, float amplitude = 0.6f)
    {
        var data = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            data[i] = amplitude * (float)Math.Sin(2.0 * Math.PI * frequencyHz * i / SampleRate);
        }
        return data;
    }

    [Fact]
    public void BassTone60Hz_DominatesBassBand()
    {
        var analyzer = new FftAnalyzer();
        var settings = new AudioSyncSettings { AutoGain = false, Sensitivity = 1.0, Smoothing = 0.1 };
        var wave = GenerateSine(60.0, 4096);

        AudioAnalysisFrame frame = analyzer.PushSamples(wave, SampleRate, settings);
        for (int i = 0; i < 4; i++)
            frame = analyzer.PushSamples(wave.AsSpan(0, 1024), SampleRate, settings);

        Assert.True(frame.Bass > frame.Mid, $"Expected Bass ({frame.Bass}) > Mid ({frame.Mid})");
        Assert.True(frame.Bass > frame.High, $"Expected Bass ({frame.Bass}) > High ({frame.High})");
        Assert.True(frame.IsActiveAudio);
    }

    [Fact]
    public void MidTone1000Hz_DominatesMidBand()
    {
        var analyzer = new FftAnalyzer();
        var settings = new AudioSyncSettings { AutoGain = false, Sensitivity = 1.0, Smoothing = 0.1 };
        var wave = GenerateSine(1000.0, 4096);

        AudioAnalysisFrame frame = analyzer.PushSamples(wave, SampleRate, settings);
        for (int i = 0; i < 4; i++)
            frame = analyzer.PushSamples(wave.AsSpan(0, 1024), SampleRate, settings);

        Assert.True(frame.Mid > frame.Bass, $"Expected Mid ({frame.Mid}) > Bass ({frame.Bass})");
        Assert.True(frame.Mid > frame.High, $"Expected Mid ({frame.Mid}) > High ({frame.High})");
    }

    [Fact]
    public void HighTone6000Hz_DominatesHighBand()
    {
        var analyzer = new FftAnalyzer();
        var settings = new AudioSyncSettings { AutoGain = false, Sensitivity = 1.0, Smoothing = 0.1 };
        var wave = GenerateSine(6000.0, 4096);

        AudioAnalysisFrame frame = analyzer.PushSamples(wave, SampleRate, settings);
        for (int i = 0; i < 4; i++)
            frame = analyzer.PushSamples(wave.AsSpan(0, 1024), SampleRate, settings);

        Assert.True(frame.High > frame.Bass, $"Expected High ({frame.High}) > Bass ({frame.Bass})");
        Assert.True(frame.High > frame.Mid, $"Expected High ({frame.High}) > Mid ({frame.Mid})");
    }

    [Theory]
    [InlineData(0.04f)] // Very quiet Spotify volume
    [InlineData(0.85f)] // Loud volume
    public void RhythmicKickPulses_TriggerBeatsRegardlessOfVolume(float amplitude)
    {
        var analyzer = new FftAnalyzer();
        var settings = new AudioSyncSettings { BeatSensitivity = 0.65, BeatDecay = 0.35 };
        var silence = new float[1024];
        var kick = GenerateSine(75.0, 1024, amplitude);
        var ambientFloor = GenerateSine(240.0, 1024, amplitude * 0.12f);

        int beatsDetected = 0;
        // 8 rhythmic beats at ~120 BPM (24 frames per beat at 1024/48000 ≈ 21.3 ms/frame)
        for (int beat = 0; beat < 8; beat++)
        {
            for (int f = 0; f < 22; f++)
            {
                float[] chunk = f < 3 ? kick : (f < 20 ? ambientFloor : silence);
                var frame = analyzer.PushSamples(chunk, SampleRate, settings);
                if (frame.IsBeat)
                    beatsDetected++;
            }
        }

        Assert.True(beatsDetected >= 3, $"Expected >= 3 beats at amplitude {amplitude}, got {beatsDetected}");
    }

    [Fact]
    public void SteadyLoudTone_DoesNotKeepTriggeringBeatsAndDecaysBeatPulse()
    {
        var analyzer = new FftAnalyzer();
        var settings = new AudioSyncSettings { BeatSensitivity = 0.60, BeatDecay = 0.30 };
        var steadyLoud = GenerateSine(80.0, 1024, amplitude: 0.80f);

        // Warm up history so steady tone is established
        for (int i = 0; i < 24; i++)
            analyzer.PushSamples(steadyLoud, SampleRate, settings);

        int lateBeats = 0;
        AudioAnalysisFrame lastFrame = AudioAnalysisFrame.CreateSilent();
        for (int i = 0; i < 40; i++)
        {
            lastFrame = analyzer.PushSamples(steadyLoud, SampleRate, settings);
            if (lastFrame.IsBeat) lateBeats++;
        }

        Assert.Equal(0, lateBeats);
        Assert.True(lastFrame.BeatPulse < 0.15f, $"Expected steady tone BeatPulse < 0.15, got {lastFrame.BeatPulse}");
    }

    [Fact]
    public void DecayOnSilence_ClearsLevelsAndBeatPulse()
    {
        var analyzer = new FftAnalyzer();
        var settings = new AudioSyncSettings { BeatSensitivity = 0.70, BeatDecay = 0.30 };
        var quiet = GenerateSine(70.0, 1024, amplitude: 0.05f);
        for (int i = 0; i < 12; i++)
            analyzer.PushSamples(quiet, SampleRate, settings);

        var loud = GenerateSine(70.0, 2048, amplitude: 0.85f);
        var active = analyzer.PushSamples(loud, SampleRate, settings);
        Assert.True(active.IsActiveAudio);

        AudioAnalysisFrame silent = active;
        for (int i = 0; i < 16; i++)
            silent = analyzer.DecayOnSilence(0.12, settings);

        Assert.True(silent.OverallLevel < 0.02f);
        Assert.True(silent.BeatPulse < 0.02f);
        Assert.False(silent.IsActiveAudio);
    }
}
