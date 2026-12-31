using FourNect.Core.Audio;
using FourNect.Core.Effects;
using FourNect.Core.Models;
using FourNect.Core.Protocols;
using FourNect.Core.Screen;
using Xunit;

namespace FourNect.Tests;

public sealed class ProtocolAndHybridModeTests
{
    [Theory]
    [InlineData("ELK-BLEDOM")]
    [InlineData("MELK-OA10")]
    [InlineData("LEDBLE-01")]
    [InlineData("XROCKER-RGB")]
    public void ElkBledomProtocol_MatchesTargetNamesAndEncodesExactFrames(string deviceName)
    {
        var proto = new ElkBledomProtocol();

        Assert.True(proto.CanHandle(deviceName, Array.Empty<Guid>()));
        Assert.True(proto.CanHandle("", new[] { ElkBledomProtocol.PrimaryServiceUuid }));
        Assert.Equal(BleWriteMode.WriteWithoutResponse, proto.PreferredWriteMode);

        Assert.Equal(
            new byte[] { 0x7E, 0x00, 0x05, 0x03, 0xAA, 0xBB, 0xCC, 0x00, 0xEF },
            proto.BuildColorPacket(0xAA, 0xBB, 0xCC));
        Assert.Equal(
            new byte[] { 0x7E, 0x00, 0x01, 0x50, 0x00, 0x00, 0x00, 0x00, 0xEF },
            proto.BuildBrightnessPacket(0x50));
        Assert.Equal(
            new byte[] { 0x7E, 0x00, 0x04, 0x01, 0x00, 0x00, 0x00, 0x00, 0xEF },
            proto.BuildPowerPacket(true)[0]);
        Assert.Equal(
            new byte[] { 0x7E, 0x00, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
            proto.BuildPowerPacket(false)[0]);
    }

    [Theory]
    [InlineData("SP611E")]
    [InlineData("SP617E-01")]
    [InlineData("SP613E")]
    [InlineData("BanlanX_RGB")]
    public void BanlanXProtocol_SupportsSolidColorSpeedLengthAndMusicEffects(string deviceName)
    {
        var proto = new BanlanXProtocol();

        Assert.True(proto.CanHandle(deviceName, Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.BanlanX, BleProtocolEncoder.DetectProtocol(deviceName, new[] { BanlanXProtocol.PrimaryServiceUuid }, new[] { BanlanXProtocol.PrimaryWriteCharUuid }));

        Assert.Equal(new byte[] { 0xA0, 0x62, 0x01, 0x01 }, proto.BuildPowerPacket(true)[0]);
        Assert.Equal(new byte[] { 0xA0, 0x62, 0x01, 0x00 }, proto.BuildPowerPacket(false)[0]);
        Assert.Equal(new byte[] { 0xA0, 0x69, 0x04, 0xFF, 0x40, 0x10, 0xC8 }, proto.BuildColorPacket(0xFF, 0x40, 0x10, 0xC8));
        Assert.Equal(new byte[] { 0xA0, 0x67, 0x01, 0x08 }, proto.BuildSpeedPacket(80));
        Assert.Equal(new byte[] { 0xA0, 0x68, 0x02, 0x96, 0x00 }, proto.BuildEffectLengthPacket(150));
        Assert.Equal(new byte[] { 0xA0, 0x63, 0x01, 0xC9 }, BanlanXProtocol.BuildMusicEffectPacket(1));
        Assert.Equal(new byte[] { 0xA0, 0x6C, 0x01, 0x01 }, BanlanXProtocol.BuildAudioInputSourcePacket(true));

        byte[] spectrum = BanlanXProtocol.BuildAudioSpectrumPacket(new byte[24]);
        Assert.Equal(19, spectrum.Length); // Always <= 20-byte BLE MTU
        Assert.Equal(0xA0, spectrum[0]);
        Assert.Equal(0x6D, spectrum[1]);
        Assert.Equal(16, spectrum[2]);
        Assert.Contains(proto.GetHardwareModes(), m => m.IsMusicMode);
    }

    [Theory]
    [InlineData("Govee_H6159_1234")]
    [InlineData("ihoment_H6159_99")]
    [InlineData("GBK_H6199")]
    public void GoveeBleProtocol_MatchesNamesAndEncodes20ByteXorFrames(string deviceName)
    {
        var proto = new GoveeBleProtocol();

        Assert.True(proto.CanHandle(deviceName, Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.GoveeBle, BleProtocolEncoder.DetectProtocol(deviceName, Array.Empty<Guid>(), Array.Empty<Guid>()));

        byte[] powerOn = proto.BuildPowerPacket(true)[0];
        Assert.Equal(20, powerOn.Length);
        Assert.Equal(0x33, powerOn[0]);
        Assert.Equal(0x01, powerOn[1]);
        Assert.Equal(0x01, powerOn[2]);
        Assert.Equal(0x33, powerOn[19]); // 0x33 ^ 0x01 ^ 0x01 = 0x33

        byte[] red = proto.BuildColorPacket(0xFF, 0x00, 0x00);
        Assert.Equal(20, red.Length);
        Assert.Equal(0x33, red[0]);
        Assert.Equal(0x05, red[1]);
        Assert.Equal(0x02, red[2]);
        Assert.Equal(0xFF, red[3]);
        Assert.Equal((byte)(0x33 ^ 0x05 ^ 0x02 ^ 0xFF), red[19]);

        byte[]? keepAlive = proto.BuildKeepAlivePacket();
        Assert.NotNull(keepAlive);
        Assert.Equal(20, keepAlive!.Length);
        Assert.Equal(0xAA, keepAlive[0]);
        Assert.Equal(0x01, keepAlive[1]);
        Assert.Equal(0xAB, keepAlive[19]);
        Assert.Equal(2000, proto.KeepAliveIntervalMs);
    }

    [Fact]
    public void MagicHomeBleProtocol_MatchesNameAndGattWithChecksum()
    {
        var proto = new MagicHomeBleProtocol();
        Assert.True(proto.CanHandle("MagicHome-A1", Array.Empty<Guid>()));
        Assert.True(proto.CanHandle("Surplife_02", Array.Empty<Guid>()));
        Assert.Equal(StripProtocol.MagicHomeZengge, BleProtocolEncoder.DetectProtocol("MagicHome-A1", Array.Empty<Guid>(), Array.Empty<Guid>()));

        byte[] pwrOn = proto.BuildPowerPacket(true)[0];
        Assert.Equal(new byte[] { 0x71, 0x23, 0x0F, 0xA3 }, pwrOn);
    }

    [Fact]
    public void LedProtocolRegistry_SelectsMatchingGattWriteCharacteristic()
    {
        var govee = LedProtocolRegistry.Get(StripProtocol.GoveeBle);
        var candidates = new[]
        {
            new GattChannelCandidate(ElkBledomProtocol.PrimaryServiceUuid, ElkBledomProtocol.PrimaryWriteCharUuid, true, true),
            new GattChannelCandidate(GoveeBleProtocol.PrimaryServiceUuid, GoveeBleProtocol.PrimaryWriteCharUuid, true, false)
        };

        var chosen = LedProtocolRegistry.SelectBestWriteCharacteristic(govee, candidates);
        Assert.Equal(GoveeBleProtocol.PrimaryWriteCharUuid, chosen.CharacteristicUuid);
    }

    [Fact]
    public void LightEngine_ScreenMusicSync_ModulatesScreenColorBrightnessWithAudioBeats()
    {
        var engine = new LightEngine();
        var strips = new List<LedStripConfig>
        {
            new() { Id = "s1", IsVirtual = true, LedCount = 12, BrightnessScale = 1.0 }
        };

        var blueScreen = new RgbColor(20, 80, 220);
        var preview16 = Enumerable.Repeat(blueScreen, 16).ToArray();
        var screenFrame = new ScreenAnalysisFrame(
            FullColor: blueScreen,
            EdgeColor: blueScreen,
            VividColor: blueScreen,
            BottomActionColor: blueScreen,
            LeftColor: blueScreen,
            CenterColor: blueScreen,
            RightColor: blueScreen,
            HorizontalPreview16: preview16,
            SceneBrightness: 0.75,
            IsActive: true);

        var state = new LightEngineState
        {
            MasterPower = true,
            ControlMode = ControlMode.ScreenMusicSync,
            MasterBrightness = 1.0,
            ScreenFrame = screenFrame,
            ScreenSettings = new ScreenSyncSettings
            {
                Mode = ScreenSyncMode.EdgesAmbilight,
                Smoothing = 0.0,
                MusicModulationDepth = 0.80,
                BeatFlashBoost = 0.55,
                MusicFloorBrightness = 0.20
            }
        };

        var quietAudio = AudioAnalysisFrame.CreateSilent();
        var beatAudio = new AudioAnalysisFrame
        {
            Spectrum32 = new float[AudioAnalysisFrame.BandCount],
            Bass = 0.90f,
            Mid = 0.50f,
            High = 0.30f,
            OverallLevel = 0.85f,
            BeatPulse = 0.95f,
            KickPulse = 0.95f,
            SnarePulse = 0.20f,
            IsBeat = true,
            EstimatedBpm = 128,
            IsActiveAudio = true
        };

        var quietRes = engine.ComputeFrame(state, quietAudio, strips, 1.0, 0.03)["s1"].PrimaryColor;
        var beatRes = engine.ComputeFrame(state, beatAudio, strips, 1.03, 0.03)["s1"].PrimaryColor;

        Assert.True(beatRes.B > quietRes.B, $"Expected beat blue ({beatRes.B}) > quiet blue ({quietRes.B})");
        Assert.True(beatRes.B > beatRes.R, "Hybrid mode must preserve the screen color dominant blue channel");
    }

    [Fact]
    public void AutomationSettings_DefaultSafeAndRoundTripJson()
    {
        var cfg = AppConfig.CreateDefault();
        Assert.False(cfg.Automation.LocalApi.Enabled);
        Assert.Equal(4789, cfg.Automation.LocalApi.Port);
        Assert.True(cfg.Automation.Hotkeys.Enabled);
        Assert.True(cfg.Automation.TurnOffOnLockOrSleep);

        cfg.Automation.LocalApi.Enabled = true;
        cfg.Automation.LocalApi.BearerToken = "abc123token";
        cfg.Automation.ProcessRules.Add(new ProcessLightRule
        {
            ProcessName = "cs2.exe",
            TargetMode = ControlMode.ScreenMusicSync,
            IsEnabled = true
        });

        var opts = new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        string json = System.Text.Json.JsonSerializer.Serialize(cfg, opts);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json, opts);

        Assert.NotNull(loaded);
        Assert.True(loaded!.Automation.LocalApi.Enabled);
        Assert.Equal("abc123token", loaded.Automation.LocalApi.BearerToken);
        Assert.Single(loaded.Automation.ProcessRules);
        Assert.Equal("cs2.exe", loaded.Automation.ProcessRules[0].ProcessName);
        Assert.Equal(ControlMode.ScreenMusicSync, loaded.Automation.ProcessRules[0].TargetMode);
    }
}
