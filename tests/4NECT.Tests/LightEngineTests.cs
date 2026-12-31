using FourNect.Core.Audio;
using FourNect.Core.Effects;
using FourNect.Core.Models;
using Xunit;

namespace FourNect.Tests;

public sealed class LightEngineTests
{
    private static List<LedStripConfig> CreateStrips(int count = 3)
        => Enumerable.Range(0, count).Select(i => new LedStripConfig
        {
            Id = $"s-{i}",
            Name = $"Strip {i}",
            IsVirtual = true,
            LedCount = 24,
            BrightnessScale = 1.0,
            OrderIndex = i
        }).ToList();

    [Fact]
    public void MasterPowerOff_OutputsBlackForAllStrips()
    {
        var engine = new LightEngine();
        var strips = CreateStrips(2);
        var state = new LightEngineState
        {
            MasterPower = false,
            ControlMode = ControlMode.StaticColor,
            StaticColor = new RgbColor(255, 100, 50)
        };

        var frames = engine.ComputeFrame(state, AudioAnalysisFrame.CreateSilent(), strips, 1.0, 0.03);
        foreach (var s in strips)
        {
            Assert.Equal(RgbColor.Black, frames[s.Id].PrimaryColor);
            Assert.All(frames[s.Id].SegmentColors, c => Assert.Equal(RgbColor.Black, c));
        }
    }

    [Fact]
    public void StaticColor_ScalesByMasterBrightness()
    {
        var engine = new LightEngine();
        var strips = CreateStrips(1);
        var state = new LightEngineState
        {
            MasterPower = true,
            ControlMode = ControlMode.StaticColor,
            MasterBrightness = 0.5,
            StaticColor = new RgbColor(200, 100, 50)
        };

        var frames = engine.ComputeFrame(state, AudioAnalysisFrame.CreateSilent(), strips, 0.0, 0.03);
        Assert.Equal(new RgbColor(100, 50, 25), frames["s-0"].PrimaryColor);
    }

    [Fact]
    public void AllNineteenIcEffects_ProduceLitFrames()
    {
        var engine = new LightEngine();
        var strips = CreateStrips(3);
        Assert.Equal(19, Enum.GetValues<IcEffectType>().Length);

        foreach (var effect in Enum.GetValues<IcEffectType>())
        {
            var state = new LightEngineState
            {
                MasterPower = true,
                ControlMode = ControlMode.IcEffect,
                MasterBrightness = 1.0,
                IcEffect = effect,
                NetworkPhaseSpread = true,
                StaticColor = new RgbColor(255, 0, 128),
                SecondaryColor = new RgbColor(0, 220, 255)
            };

            var frames = engine.ComputeFrame(state, AudioAnalysisFrame.CreateSilent(), strips, 1.23, 0.03);
            Assert.Equal(3, frames.Count);
            Assert.All(frames.Values, f => Assert.Equal(24, f.SegmentColors.Length));

            bool anyLit = frames.Values.Any(f => f.SegmentColors.Any(c => c.R > 10 || c.G > 10 || c.B > 10));
            Assert.True(anyLit, $"Effect {effect} produced completely black output");
        }
    }

    [Fact]
    public void AllEightStrobeModes_ProduceDynamicFlashes()
    {
        var engine = new LightEngine();
        var strips = CreateStrips(3);
        Assert.Equal(10, Enum.GetValues<StrobeMode>().Length);

        var beatAudio = new AudioAnalysisFrame
        {
            IsActiveAudio = true,
            IsBeat = true,
            IsKickBeat = true,
            BeatPulse = 1.0f,
            KickPulse = 1.0f,
            Bass = 0.9f
        };

        foreach (var mode in Enum.GetValues<StrobeMode>())
        {
            var state = new LightEngineState
            {
                MasterPower = true,
                ControlMode = ControlMode.Strobe,
                MasterBrightness = 1.0,
                StrobeMode = mode,
                StrobeSpeed = 5.0,
                StrobeDuty = 0.35,
                StrobeColor1 = RgbColor.White,
                StrobeColor2 = new RgbColor(0, 120, 255)
            };

            bool sawBright = false;
            bool sawDark = false;
            for (int step = 0; step < 30; step++)
            {
                double t = step * 0.04;
                var audio = mode.IsMusicStrobe()
                    ? new AudioAnalysisFrame
                    {
                        IsActiveAudio = true,
                        IsBeat = step == 0 || step == 15,
                        IsKickBeat = step == 0 || step == 15,
                        BeatPulse = 1.0f,
                        KickPulse = 1.0f,
                        Bass = 0.9f
                    }
                    : AudioAnalysisFrame.CreateSilent();
                var frames = engine.ComputeFrame(state, audio, strips, t, 0.04);
                int maxVal = frames.Values.Max(f => Math.Max(f.PrimaryColor.R, Math.Max(f.PrimaryColor.G, f.PrimaryColor.B)));
                if (maxVal > 120) sawBright = true;
                if (maxVal < 30) sawDark = true;
            }

            Assert.True(sawBright, $"Strobe mode {mode} never flashed brightly");
            Assert.True(sawDark, $"Strobe mode {mode} never went dark between flashes");
        }
    }

    [Fact]
    public void AllThirteenMusicModes_ProduceOutputOnActiveAudio()
    {
        var strips = CreateStrips(3);
        Assert.Equal(14, Enum.GetValues<MusicSyncMode>().Length);

        var spectrum = new float[AudioAnalysisFrame.BandCount];
        Array.Fill(spectrum, 0.65f);

        var activeAudio = new AudioAnalysisFrame
        {
            Spectrum32 = spectrum,
            Bass = 0.85f,
            Mid = 0.65f,
            High = 0.55f,
            OverallLevel = 0.8f,
            IsBeat = true,
            IsKickBeat = true,
            IsSnareBeat = true,
            BeatIntensity = 1.0f,
            BeatPulse = 1.0f,
            KickPulse = 1.0f,
            SnarePulse = 1.0f,
            IsActiveAudio = true
        };

        foreach (var mode in Enum.GetValues<MusicSyncMode>())
        {
            var engine = new LightEngine();
            var state = new LightEngineState
            {
                MasterPower = true,
                ControlMode = ControlMode.MusicSync,
                MasterBrightness = 1.0,
                AudioSettings = new AudioSyncSettings
                {
                    Mode = mode,
                    TransitionSmoothness = 0.5,
                    MinIdleBrightness = 0.08
                }
            };

            var frames = engine.ComputeFrame(state, activeAudio, strips, 2.0, 0.04);
            int maxChannel = frames.Values.Max(f => Math.Max(f.PrimaryColor.R, Math.Max(f.PrimaryColor.G, f.PrimaryColor.B)));
            Assert.True(maxChannel > 40, $"Music mode {mode} output too dim: {maxChannel}");
        }
    }

    [Fact]
    public void TemporalSmoothing_PreventsInstantJumpInMusicModes()
    {
        var engine = new LightEngine();
        var strips = CreateStrips(1);
        var state = new LightEngineState
        {
            MasterPower = true,
            ControlMode = ControlMode.MusicSync,
            MasterBrightness = 1.0,
            AudioSettings = new AudioSyncSettings
            {
                Mode = MusicSyncMode.BassPulse,
                TransitionSmoothness = 0.85,
                MinIdleBrightness = 0.0,
                BaseColorHex = "#FF0000",
                PeakColorHex = "#FF0000"
            }
        };

        var silent = new AudioAnalysisFrame { IsActiveAudio = false, BeatPulse = 0f };
        var frame1 = engine.ComputeFrame(state, silent, strips, 0.0, 0.03);
        Assert.Equal(0, frame1["s-0"].PrimaryColor.R);

        var hit = new AudioAnalysisFrame { IsActiveAudio = true, IsBeat = true, BeatPulse = 1.0f, KickPulse = 1.0f };
        var frame2 = engine.ComputeFrame(state, hit, strips, 0.03, 0.03);

        // With 0.85 smoothness, a single 30ms tick should rise smoothly instead of jumping straight to 255!
        Assert.InRange(frame2["s-0"].PrimaryColor.R, 20, 170);
    }

    [Fact]
    public void ModeSwitch_ResetsSmoothingImmediately()
    {
        var engine = new LightEngine();
        var strips = CreateStrips(1);

        // Prime smoothing with bright red in BassPulse
        var redState = new LightEngineState
        {
            MasterPower = true,
            ControlMode = ControlMode.MusicSync,
            MasterBrightness = 1.0,
            AudioSettings = new AudioSyncSettings
            {
                Mode = MusicSyncMode.BassPulse,
                TransitionSmoothness = 0.92,
                MinIdleBrightness = 1.0,
                BaseColorHex = "#FF0000",
                PeakColorHex = "#FF0000"
            }
        };
        var active = new AudioAnalysisFrame { IsActiveAudio = true, BeatPulse = 1.0f, KickPulse = 1.0f };
        var frame1 = engine.ComputeFrame(redState, active, strips, 0.0, 0.02);
        Assert.True(frame1["s-0"].PrimaryColor.R > 220);
        Assert.Equal(0, frame1["s-0"].PrimaryColor.B);

        // Switch music mode to pure blue with very high smoothness — must snap immediately without red bleed
        var blueState = new LightEngineState
        {
            MasterPower = true,
            ControlMode = ControlMode.MusicSync,
            MasterBrightness = 1.0,
            AudioSettings = new AudioSyncSettings
            {
                Mode = MusicSyncMode.SoftBeatAccent,
                TransitionSmoothness = 0.92,
                MinIdleBrightness = 1.0,
                BaseColorHex = "#0000FF",
                PeakColorHex = "#0000FF"
            }
        };
        var frame2 = engine.ComputeFrame(blueState, active, strips, 0.02, 0.02);
        Assert.Equal(0, frame2["s-0"].PrimaryColor.R);
        Assert.True(frame2["s-0"].PrimaryColor.B > 220);
    }
}
