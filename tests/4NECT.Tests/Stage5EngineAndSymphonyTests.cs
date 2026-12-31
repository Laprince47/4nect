using System.Text.Json;
using FourNect.Core.Audio;
using FourNect.Core.Effects;
using FourNect.Core.Models;
using FourNect.Core.Protocols;
using FourNect.Core.Screen;
using Xunit;

namespace FourNect.Tests;

public sealed class Stage5EngineAndSymphonyTests
{
    private const int SampleRate = 48000;

    // -------------------------------------------------------------------------
    // 1. Gamma 2.2 LUT & Per-Strip EMA (StripColorProcessor)
    // -------------------------------------------------------------------------

    [Fact]
    public void Gamma22Lut_HasExactBoundaryDarkFloorAndMonotonicity()
    {
        Assert.Equal(256, StripColorProcessor.Gamma22Lut.Length);
        Assert.Equal((byte)0, StripColorProcessor.ApplyGamma22(0));
        Assert.Equal((byte)0, StripColorProcessor.ApplyGamma22(1));
        Assert.Equal((byte)1, StripColorProcessor.ApplyGamma22(3));
        Assert.Equal((byte)56, StripColorProcessor.ApplyGamma22(128));
        Assert.Equal((byte)255, StripColorProcessor.ApplyGamma22(255));

        // Monotonic non-decreasing across the full 0..255 domain, and >= 3 never collapses to 0
        for (int i = 1; i < 256; i++)
        {
            Assert.True(
                StripColorProcessor.Gamma22Lut[i] >= StripColorProcessor.Gamma22Lut[i - 1],
                $"Gamma LUT must be monotonic at index {i}");
            if (i >= StripColorProcessor.DarkFloorInputThreshold)
            {
                Assert.True(
                    StripColorProcessor.Gamma22Lut[i] >= 1,
                    $"Dark floor protection failed at input {i}");
            }
        }
    }

    [Fact]
    public void PerStripEma_ZeroIsInstant_PositiveConvergesSmoothly_AndStrobePassesSharpEdges()
    {
        var proc = new StripColorProcessor();

        // Zero smoothing: immediate jump with zero lag
        var start = proc.ApplyEma("s-instant", new RgbColor(0, 0, 0), 0.0, 0.016);
        Assert.Equal(RgbColor.Black, start);
        var jumped = proc.ApplyEma("s-instant", new RgbColor(255, 128, 64), 0.0, 0.016);
        Assert.Equal(new RgbColor(255, 128, 64), jumped);

        // Positive smoothing (0.65): smooth convergence toward target over dt
        proc.ApplyEma("s-smooth", new RgbColor(0, 0, 0), 0.65, 0.016);
        var step1 = proc.ApplyEma("s-smooth", new RgbColor(255, 0, 0), 0.65, 0.016);
        var step2 = proc.ApplyEma("s-smooth", new RgbColor(255, 0, 0), 0.65, 0.016);
        Assert.InRange(step1.R, 5, 120);
        Assert.True(step2.R > step1.R && step2.R < 255, $"Expected monotonic convergence: {step1.R} -> {step2.R}");

        // Converges closely after ~1.5s of 60Hz ticks
        RgbColor finalCol = step2;
        for (int i = 0; i < 90; i++)
            finalCol = proc.ApplyEma("s-smooth", new RgbColor(255, 0, 0), 0.65, 0.016);
        Assert.InRange(finalCol.R, 245, 255);

        // Strobe smart exception: crisp ON/OFF flashes pass through even at high smoothing
        proc.ApplyEma("s-strobe", RgbColor.Black, 0.90, 0.016, isStrobeMode: true);
        var flashOn = proc.ApplyEma("s-strobe", RgbColor.White, 0.90, 0.016, isStrobeMode: true);
        var flashOff = proc.ApplyEma("s-strobe", RgbColor.Black, 0.90, 0.016, isStrobeMode: true);
        Assert.Equal(RgbColor.White, flashOn);
        Assert.Equal(RgbColor.Black, flashOff);
    }

    [Fact]
    public void ProcessForBleOutput_RespectsGammaToggleAndLegacyConfigDefaults()
    {
        // Legacy JSON missing ColorSmoothing and GammaCorrectionEnabled must deserialize with safe defaults
        const string legacyJson = "{\"Id\":\"legacy-1\",\"Name\":\"ELK-BLEDDM 29\"}";
        var loaded = JsonSerializer.Deserialize<LedStripConfig>(legacyJson);
        Assert.NotNull(loaded);
        Assert.Equal(0.25, loaded!.ColorSmoothing);
        Assert.True(loaded.GammaCorrectionEnabled);

        var proc = new StripColorProcessor();
        var linearStrip = new LedStripConfig { Id = "lin", ColorSmoothing = 0.0, GammaCorrectionEnabled = false };
        var gammaStrip = new LedStripConfig { Id = "gam", ColorSmoothing = 0.0, GammaCorrectionEnabled = true };

        var input = new RgbColor(128, 128, 128);
        Assert.Equal(input, proc.ProcessForBleOutput("lin", input, linearStrip, 0.016, isStrobeMode: false));
        Assert.Equal(new RgbColor(56, 56, 56), proc.ProcessForBleOutput("gam", input, gammaStrip, 0.016, isStrobeMode: false));
    }

    // -------------------------------------------------------------------------
    // 2. LightEngine Crossfade (~350ms) & 3 New IcEffects
    // -------------------------------------------------------------------------

    [Fact]
    public void LightEngine_CrossfadesSmoothlyOnModeSwitch_AndSnapsOnStrobe()
    {
        var engine = new LightEngine();
        var strips = new List<LedStripConfig> { new() { Id = "s1", IsVirtual = true, LedCount = 12 } };

        // Start in solid red
        var redState = new LightEngineState
        {
            MasterPower = true,
            MasterBrightness = 1.0,
            ControlMode = ControlMode.StaticColor,
            StaticColor = new RgbColor(255, 0, 0)
        };
        var f0 = engine.ComputeFrame(redState, AudioAnalysisFrame.CreateSilent(), strips, 0.0, 0.02);
        Assert.Equal(new RgbColor(255, 0, 0), f0["s1"].PrimaryColor);

        // Switch to solid blue via ScreenSync (cinematic crossfade target)
        var blueScreenState = new LightEngineState
        {
            MasterPower = true,
            MasterBrightness = 1.0,
            ControlMode = ControlMode.ScreenSync,
            ScreenSettings = new ScreenSyncSettings { Smoothing = 0.0, Mode = ScreenSyncMode.FullScreen },
            ScreenFrame = ScreenAnalysisFrame.Empty with
            {
                IsActive = true,
                FullColor = new RgbColor(0, 0, 255),
                EdgeColor = new RgbColor(0, 0, 255),
                HorizontalPreview16 = Enumerable.Repeat(new RgbColor(0, 0, 255), 16).ToArray()
            }
        };

        // Halfway through 350ms crossfade (~175ms): both Red and Blue should be clearly blended
        var mid = engine.ComputeFrame(blueScreenState, AudioAnalysisFrame.CreateSilent(), strips, 0.175, 0.175);
        Assert.InRange(mid["s1"].PrimaryColor.R, 80, 180);
        Assert.InRange(mid["s1"].PrimaryColor.B, 80, 180);

        // Past 350ms: crossfade completes cleanly to pure blue
        var done = engine.ComputeFrame(blueScreenState, AudioAnalysisFrame.CreateSilent(), strips, 0.40, 0.225);
        Assert.Equal(0, done["s1"].PrimaryColor.R);
        Assert.Equal(255, done["s1"].PrimaryColor.B);

        // Switch to Strobe: must snap immediately without crossfade blur
        var strobeState = new LightEngineState
        {
            MasterPower = true,
            MasterBrightness = 1.0,
            ControlMode = ControlMode.Strobe,
            StrobeMode = StrobeMode.ClassicWhite,
            StrobeSpeed = 4.0,
            StrobeDuty = 0.5
        };
        var strobeSnap = engine.ComputeFrame(strobeState, AudioAnalysisFrame.CreateSilent(), strips, 0.0, 0.02);
        Assert.Equal(RgbColor.White, strobeSnap["s1"].PrimaryColor);
    }

    [Theory]
    [InlineData(IcEffectType.Plasma)]
    [InlineData(IcEffectType.WarmEmbers)]
    [InlineData(IcEffectType.AuroraPulse)]
    public void NewStage5IcEffects_ProduceDynamicAnimatedMultiSegmentFrames(IcEffectType effect)
    {
        var engine = new LightEngine();
        var strips = new List<LedStripConfig> { new() { Id = "s1", IsVirtual = true, LedCount = 24 } };
        var state = new LightEngineState
        {
            MasterPower = true,
            MasterBrightness = 1.0,
            ControlMode = ControlMode.IcEffect,
            IcEffect = effect,
            EffectSpeed = 1.0
        };

        var frameA = engine.ComputeFrame(state, AudioAnalysisFrame.CreateSilent(), strips, 0.5, 0.03)["s1"];
        var frameB = engine.ComputeFrame(state, AudioAnalysisFrame.CreateSilent(), strips, 2.2, 0.03)["s1"];

        Assert.Contains(frameA.SegmentColors, c => c.R > 25 || c.G > 25 || c.B > 25);
        Assert.NotEqual(frameA.SegmentColors[0], frameA.SegmentColors[12]);
        Assert.NotEqual(frameA.SegmentColors[4], frameB.SegmentColors[4]);
    }

    // -------------------------------------------------------------------------
    // 3. MelkSymphonyProtocol Detection, Commands & Scene DIY Checksum
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("MELK-OA10")]
    [InlineData("MELK-OA10 67")]
    [InlineData("MELK-OF21")]
    [InlineData("MELK-OC10 12")]
    [InlineData("MELK-OF10")]
    [InlineData("MELK-OG10")]
    public void MelkSymphonyProtocol_HasPriorityOverElkBledom_EvenWithSharedFff0Fff3Gatt(string deviceName)
    {
        var fff0 = new[] { BleProtocolEncoder.MakeBluetoothGuid(0xFFF0) };
        var fff3 = new[] { BleProtocolEncoder.MakeBluetoothGuid(0xFFF3) };

        Assert.Equal(StripProtocol.MelkSymphony, BleProtocolEncoder.DetectProtocol(deviceName, Array.Empty<Guid>(), Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.MelkSymphony, BleProtocolEncoder.DetectProtocol(deviceName, fff0, fff3));
    }

    [Fact]
    public void MelkSymphonyProtocol_BuildsExact9ByteCommands_AndUpdatedElkEffectPacket()
    {
        var symphony = new MelkSymphonyProtocol();

        // Color: 7E 07 05 03 RR GG BB 10 EF
        Assert.Equal(
            new byte[] { 0x7E, 0x07, 0x05, 0x03, 0xAA, 0xBB, 0xCC, 0x10, 0xEF },
            symphony.BuildColorPacket(0xAA, 0xBB, 0xCC));

        // Power On / Off
        Assert.Equal(
            new byte[] { 0x7E, 0x07, 0x04, 0xFF, 0x00, 0x01, 0x02, 0x01, 0xEF },
            symphony.BuildPowerPacket(true)[0]);
        Assert.Equal(
            new byte[] { 0x7E, 0x07, 0x04, 0x00, 0x00, 0x00, 0x02, 0x01, 0xEF },
            symphony.BuildPowerPacket(false)[0]);

        // Brightness: 7E 07 01 <bri> FF FF FF 00 EF
        Assert.Equal(
            new byte[] { 0x7E, 0x07, 0x01, 0x50, 0xFF, 0xFF, 0xFF, 0x00, 0xEF },
            symphony.BuildBrightnessPacket(80));

        // Speed: 7E 04 02 <spd> FF FF FF 00 EF (critical length byte 0x04!)
        Assert.Equal(
            new byte[] { 0x7E, 0x04, 0x02, 0x32, 0xFF, 0xFF, 0xFF, 0x00, 0xEF },
            symphony.BuildSpeedPacket(50));

        // Symphony built-in effect 0..233: 7E 07 03 <mode> 06 FF FF 00 EF
        Assert.Equal(
            new byte[] { 0x7E, 0x07, 0x03, 213, 0x06, 0xFF, 0xFF, 0x00, 0xEF },
            symphony.BuildEffectPacket(213));

        // Base ELK-BLEDOM effect packet: 7E 07 03 <mode> 03 FF FF 00 EF
        var elk = new ElkBledomProtocol();
        Assert.Equal(
            new byte[] { 0x7E, 0x07, 0x03, 0x87, 0x03, 0xFF, 0xFF, 0x00, 0xEF },
            elk.BuildEffectPacket(0x87));
    }

    [Fact]
    public void MelkSymphonySceneDiy_6LedAlternatingRedGreen_MatchesExactBytesAnd16BitChecksum()
    {
        var red = new RgbColor(255, 0, 0);
        var green = new RgbColor(0, 255, 0);
        var colors = new[] { red, green, red, green, red, green };

        byte[][] packets = MelkSymphonyProtocol.BuildSceneDiyPackets(
            colors,
            mode: 0x00,
            gradient: true,
            speed: 50,
            brightnessScale: 1.0,
            applyGamma: false,
            colorOrder: ColorOrder.RGB);

        Assert.Equal(6, packets.Length);
        // Setup (excluded from checksum)
        Assert.Equal(new byte[] { 0x7E, 0x07, 0x37, 0x06, 0x00, 0x06, 0x01, 0x00, 0xEF }, packets[0]);
        // Start: len = 6*3 = 18 (0x0012 LE), checksum = 0x1093 (BE)
        Assert.Equal(new byte[] { 0x7E, 0x32, 0x12, 0x00, 0x10, 0x93, 0xFF, 0xFF, 0xEF }, packets[1]);
        // 3 Color pairs (1-based index)
        Assert.Equal(new byte[] { 0x7E, 0x33, 0xFF, 0x00, 0x00, 0x00, 0xFF, 0x00, 0x01 }, packets[2]);
        Assert.Equal(new byte[] { 0x7E, 0x33, 0xFF, 0x00, 0x00, 0x00, 0xFF, 0x00, 0x02 }, packets[3]);
        Assert.Equal(new byte[] { 0x7E, 0x33, 0xFF, 0x00, 0x00, 0x00, 0xFF, 0x00, 0x03 }, packets[4]);
        // End: mode 0x00, gradient 0x01, speed 50 (0x32)
        Assert.Equal(new byte[] { 0x7E, 0x34, 0x00, 0x01, 0x32, 0xFF, 0xFF, 0xFF, 0xEF }, packets[5]);
    }

    [Fact]
    public void MelkSymphonySceneDiy_OddLedCountPadsFfFfFf_AndPreMultipliesBrightness()
    {
        var colors = new[]
        {
            new RgbColor(200, 0, 0),
            new RgbColor(0, 200, 0),
            new RgbColor(0, 0, 200)
        };

        byte[][] packets = MelkSymphonyProtocol.BuildSceneDiyPackets(
            colors,
            mode: 0x03,
            gradient: false,
            speed: 75,
            brightnessScale: 0.5,
            applyGamma: false,
            colorOrder: ColorOrder.RGB);

        Assert.Equal(5, packets.Length);
        // Setup for 3 LEDs
        Assert.Equal(new byte[] { 0x7E, 0x07, 0x37, 0x03, 0x00, 0x03, 0x01, 0x00, 0xEF }, packets[0]);
        // Pair 1: pre-multiplied 50% -> 100
        Assert.Equal(new byte[] { 0x7E, 0x33, 100, 0, 0, 0, 100, 0, 0x01 }, packets[2]);
        // Pair 2: LED 3 + odd slot padded with FF FF FF
        Assert.Equal(new byte[] { 0x7E, 0x33, 0, 0, 100, 0xFF, 0xFF, 0xFF, 0x02 }, packets[3]);
        // End: mode 0x03 (flowing), gradient 0x00, speed 75 (0x4B)
        Assert.Equal(new byte[] { 0x7E, 0x34, 0x03, 0x00, 0x4B, 0xFF, 0xFF, 0xFF, 0xEF }, packets[4]);

        // Verify checksum independently
        uint expectedSum = 0;
        byte[] startZero = (byte[])packets[1].Clone();
        startZero[4] = 0;
        startZero[5] = 0;
        foreach (byte b in startZero) expectedSum += b;
        foreach (byte b in packets[2]) expectedSum += b;
        foreach (byte b in packets[3]) expectedSum += b;
        foreach (byte b in packets[4]) expectedSum += b;
        ushort csum = (ushort)(expectedSum & 0xFFFF);
        Assert.Equal((byte)(csum >> 8), packets[1][4]);
        Assert.Equal((byte)(csum & 0xFF), packets[1][5]);
    }

    // -------------------------------------------------------------------------
    // 4. FftAnalyzer Adaptive AGC & Attack/Release Envelope
    // -------------------------------------------------------------------------

    private static float[] GenerateSine(double frequencyHz, int sampleCount, float amplitude)
    {
        var data = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
            data[i] = amplitude * MathF.Sin((float)(2.0 * Math.PI * frequencyHz * i / SampleRate));
        return data;
    }

    [Fact]
    public void FftAnalyzer_AgcNormalizesQuietAndLoudSignals_WithoutAmplifyingNoiseFloor()
    {
        var settings = new AudioSyncSettings { AutoGain = true, Sensitivity = 1.0, TransitionSmoothness = 0.25 };

        // Quiet 15% volume signal
        var quietAnalyzer = new FftAnalyzer();
        AudioAnalysisFrame quietFrame = AudioAnalysisFrame.CreateSilent();
        var quietWave = GenerateSine(70.0, 1024, 0.12f);
        for (int i = 0; i < 30; i++)
            quietFrame = quietAnalyzer.PushSamples(quietWave, SampleRate, settings);

        // Loud 100% volume signal
        var loudAnalyzer = new FftAnalyzer();
        AudioAnalysisFrame loudFrame = AudioAnalysisFrame.CreateSilent();
        var loudWave = GenerateSine(70.0, 1024, 0.85f);
        for (int i = 0; i < 30; i++)
            loudFrame = loudAnalyzer.PushSamples(loudWave, SampleRate, settings);

        // Both quiet and loud tracks drive strong normalized levels within a tight band
        Assert.True(quietFrame.Bass > 0.55f, $"Expected AGC to lift quiet signal Bass > 0.55, got {quietFrame.Bass}");
        Assert.True(loudFrame.Bass > 0.55f, $"Expected loud signal Bass > 0.55, got {loudFrame.Bass}");
        Assert.True(MathF.Abs(quietFrame.Bass - loudFrame.Bass) < 0.30f,
            $"Expected quiet ({quietFrame.Bass}) and loud ({loudFrame.Bass}) AGC levels close");

        // Sub-AgcNoiseFloor line hiss must NEVER be amplified into fake activity
        var noiseAnalyzer = new FftAnalyzer();
        var hiss = GenerateSine(70.0, 1024, FftAnalyzer.AgcNoiseFloor * 0.35f);
        AudioAnalysisFrame noiseFrame = AudioAnalysisFrame.CreateSilent();
        for (int i = 0; i < 30; i++)
            noiseFrame = noiseAnalyzer.PushSamples(hiss, SampleRate, settings);

        Assert.True(noiseFrame.OverallLevel < 0.02f, $"Noise floor should stay silent, got {noiseFrame.OverallLevel}");
        Assert.False(noiseFrame.IsActiveAudio);
    }

    [Fact]
    public void FftAnalyzer_AttackIsFasterThanRelease_AndSmoothnessControlsReleaseDecay()
    {
        var silence = new float[1024];
        var kick = GenerateSine(65.0, 1024, 0.75f);

        // Smooth release settings (high TransitionSmoothness)
        var smoothSettings = new AudioSyncSettings
        {
            AutoGain = false,
            Sensitivity = 1.0,
            Smoothing = 0.55,
            TransitionSmoothness = 0.85,
            FeelPreset = MusicFeelPreset.BalancedPretty
        };

        var smoothAnalyzer = new FftAnalyzer();
        // Prime window with kick onset (2 hops = ~42ms): fast attack should jump sharply
        smoothAnalyzer.PushSamples(kick, SampleRate, smoothSettings);
        var attackFrame = smoothAnalyzer.PushSamples(kick, SampleRate, smoothSettings);
        float peakBass = attackFrame.Bass;
        Assert.True(peakBass > 0.55f, $"Fast attack should reach > 0.55 quickly, got {peakBass}");

        // Feed 3 frames of silence (~64ms): smooth release should decay gently (much less than it rose)
        AudioAnalysisFrame afterSmoothRelease = attackFrame;
        for (int i = 0; i < 3; i++)
            afterSmoothRelease = smoothAnalyzer.PushSamples(silence, SampleRate, smoothSettings);

        float riseDelta = peakBass;
        float fallDelta = peakBass - afterSmoothRelease.Bass;
        Assert.True(fallDelta < riseDelta * 0.75f,
            $"Release ({fallDelta:F3}) should be slower than Attack ({riseDelta:F3})");

        // Compare against snappy release settings (low TransitionSmoothness)
        var snappySettings = new AudioSyncSettings
        {
            AutoGain = false,
            Sensitivity = 1.0,
            Smoothing = 0.10,
            TransitionSmoothness = 0.05,
            FeelPreset = MusicFeelPreset.SharpClub
        };
        var snappyAnalyzer = new FftAnalyzer();
        snappyAnalyzer.PushSamples(kick, SampleRate, snappySettings);
        snappyAnalyzer.PushSamples(kick, SampleRate, snappySettings);
        AudioAnalysisFrame afterSnappyRelease = AudioAnalysisFrame.CreateSilent();
        for (int i = 0; i < 3; i++)
            afterSnappyRelease = snappyAnalyzer.PushSamples(silence, SampleRate, snappySettings);

        Assert.True(afterSmoothRelease.Bass > afterSnappyRelease.Bass + 0.08f,
            $"High smoothness ({afterSmoothRelease.Bass:F3}) should hold higher tail than low smoothness ({afterSnappyRelease.Bass:F3})");
    }
}
