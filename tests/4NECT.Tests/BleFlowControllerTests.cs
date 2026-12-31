using FourNect.Core.Audio;
using FourNect.Core.Effects;
using FourNect.Core.Models;
using FourNect.Core.Protocols;
using FourNect.Core.Screen;
using Xunit;

namespace FourNect.Tests;

public sealed class BleFlowControllerTests
{
    [Fact]
    public void AutoHybridMode_EnforcesSyncFenceEveryMaxUnackedFramesAndOnForcedChange()
    {
        var flow = new BleFlowController();
        long tick = 1000;

        // First MaxUnackedNoRespFrames normal frames use WriteWithoutResponse
        for (int i = 0; i < BleFlowController.MaxUnackedNoRespFrames; i++)
        {
            bool useFence = flow.ShouldUseWriteWithResponse(
                BleWriteMode.Auto,
                BleWriteMode.WriteWithoutResponse,
                supportsWriteWithoutResponse: true,
                supportsWrite: true,
                isForcedInteractiveChange: false,
                nowTickMs: tick);
            Assert.False(useFence);

            // Simulate Windows kernel instant 0ms enqueue
            flow.RecordWriteResult(usedSyncFence: false, ok: true, elapsedMs: 0, packetCountInFrame: 1, currentIntervalMs: 36, writeStartTickMs: tick, finishTickMs: tick);
            tick += 36;
        }

        Assert.Equal(BleFlowController.MaxUnackedNoRespFrames, flow.UnackedNoRespCount);

        // Next frame MUST trigger a WriteWithResponse Sync Fence to drain the Windows kernel buffer
        bool nextUsesFence = flow.ShouldUseWriteWithResponse(
            BleWriteMode.Auto,
            BleWriteMode.WriteWithoutResponse,
            supportsWriteWithoutResponse: true,
            supportsWrite: true,
            isForcedInteractiveChange: false,
            nowTickMs: tick);
        Assert.True(nextUsesFence);

        flow.RecordWriteResult(usedSyncFence: true, ok: true, elapsedMs: 70, packetCountInFrame: 1, currentIntervalMs: 36, writeStartTickMs: tick, finishTickMs: tick + 70);
        tick += 70;
        Assert.Equal(0, flow.UnackedNoRespCount);
        Assert.Equal(1, flow.SyncFencesCompleted);

        // Interactive forced mode switch after >= 180ms uses Sync Fence even when UnackedNoRespCount == 0
        bool forcedUsesFence = flow.ShouldUseWriteWithResponse(
            BleWriteMode.Auto,
            BleWriteMode.WriteWithoutResponse,
            supportsWriteWithoutResponse: true,
            supportsWrite: true,
            isForcedInteractiveChange: true,
            nowTickMs: tick + 200);
        Assert.True(forcedUsesFence);

        // Rapid forced click only 50ms later when queue is empty skips redundant ATT Write Request
        bool rapidSpamFence = flow.ShouldUseWriteWithResponse(
            BleWriteMode.Auto,
            BleWriteMode.WriteWithoutResponse,
            supportsWriteWithoutResponse: true,
            supportsWrite: true,
            isForcedInteractiveChange: true,
            nowTickMs: tick + 50);
        Assert.False(rapidSpamFence);
    }

    [Fact]
    public void ZeroMsWriteWithoutResponse_DoesNotDragEwmaAirMsDownward()
    {
        var flow = new BleFlowController();
        double initialEwma = flow.EwmaAirMs;

        for (int i = 0; i < 50; i++)
        {
            long t = 1000 + i * 40;
            flow.RecordWriteResult(
                usedSyncFence: false,
                ok: true,
                elapsedMs: 0,
                packetCountInFrame: 1,
                currentIntervalMs: 40,
                writeStartTickMs: t,
                finishTickMs: t);
        }

        Assert.Equal(initialEwma, flow.EwmaAirMs);
    }

    [Fact]
    public void ThreeZoneHeadroomController_LocksBelowCeilingWithReserveAndNeverRatchets()
    {
        var flow = new BleFlowController();
        long tick = 5000;
        int windowPkts = BleFlowController.MaxUnackedNoRespFrames + 1;

        // Simulate a strip with ~90ms true air ceiling per packet (faster initial 46ms interval triggers Zone 3!)
        // Controller must step back smoothly until Sync Fence lands in the 85-195ms headroom sweet spot (Zone 2) and lock steady!
        for (int cycle = 0; cycle < 20; cycle++)
        {
            int interval = flow.ComputeAdaptiveIntervalMs(60, 1, BleWriteMode.Auto, true, true, tick);
            long winStart = tick;
            for (int i = 0; i < BleFlowController.MaxUnackedNoRespFrames; i++)
            {
                flow.RecordWriteResult(false, true, 0, 1, interval, tick, tick);
                tick += interval;
            }

            long airFinish = winStart + windowPkts * 90;
            long finish = Math.Max(tick + 60, airFinish);
            long fenceMs = finish - tick;
            flow.RecordWriteResult(true, true, fenceMs, 1, interval, tick, finish);
            tick = finish;
        }

        // Must climb out of initial 40ms and lock below ceiling with comfortable headroom, NEVER ratcheting up to 190ms!
        int finalInterval = flow.ComputeAdaptiveIntervalMs(60, 1, BleWriteMode.Auto, true, true, tick);
        Assert.InRange(flow.EwmaAirMs, 48.0, 105.0);
        Assert.InRange(finalInterval, 58, 125);
    }

    [Fact]
    public void HeavyCongestion_ExpandsIntervalWithHeadroomAndRecoversWhenClear()
    {
        var flow = new BleFlowController();
        long tick = 10_000;
        int windowPkts = BleFlowController.MaxUnackedNoRespFrames + 1;

        // Heavy congestion: 5 packets take 750ms over the air (150ms/pkt)
        for (int cycle = 0; cycle < 10; cycle++)
        {
            int interval = flow.ComputeAdaptiveIntervalMs(60, 1, BleWriteMode.Auto, true, true, tick);
            long winStart = tick;
            for (int i = 0; i < BleFlowController.MaxUnackedNoRespFrames; i++)
            {
                flow.RecordWriteResult(false, true, 0, 1, interval, tick, tick);
                tick += interval;
            }
            long finish = Math.Max(tick + 60, winStart + windowPkts * 150);
            flow.RecordWriteResult(true, true, finish - tick, 1, interval, tick, finish);
            tick = finish;
        }

        int congestedInterval = flow.ComputeAdaptiveIntervalMs(60, 1, BleWriteMode.Auto, true, true, tick);
        Assert.True(congestedInterval > 110, $"Expected congested interval > 110ms, got {congestedInterval}ms");

        // Now radio clears up: fences complete crisply in 45ms (Zone 1)!
        for (int cycle = 0; cycle < 20; cycle++)
        {
            int interval = flow.ComputeAdaptiveIntervalMs(60, 1, BleWriteMode.Auto, true, true, tick);
            for (int i = 0; i < BleFlowController.MaxUnackedNoRespFrames; i++)
            {
                flow.RecordWriteResult(false, true, 0, 1, interval, tick, tick);
                tick += interval;
            }
            flow.RecordWriteResult(true, true, 45, 1, interval, tick, tick + 45);
            tick += 45;
        }

        int recoveredInterval = flow.ComputeAdaptiveIntervalMs(60, 1, BleWriteMode.Auto, true, true, tick);
        Assert.True(recoveredInterval < congestedInterval - 35, $"Expected smooth recovery below {congestedInterval - 35}ms, got {recoveredInterval}ms");
    }

    [Fact]
    public void DisableSyncFence_FallsBackToSafeConservativeNoRespInterval()
    {
        var flow = new BleFlowController();
        flow.DisableSyncFence();

        Assert.False(flow.SyncFenceSupported);
        Assert.False(flow.ShouldUseWriteWithResponse(
            BleWriteMode.Auto,
            BleWriteMode.WriteWithoutResponse,
            supportsWriteWithoutResponse: true,
            supportsWrite: true,
            isForcedInteractiveChange: true,
            nowTickMs: 1000));

        int interval = flow.ComputeAdaptiveIntervalMs(
            targetFps: 60,
            activeSessionCount: 1,
            configuredWriteMode: BleWriteMode.Auto,
            supportsWriteWithoutResponse: true,
            supportsWrite: true,
            nowTickMs: 1000);

        Assert.True(interval >= 58, $"Unprotected NoResp floor must stay >= 58ms, got {interval}ms");
    }

    [Fact]
    public void MultiStripAndNoRespReadOnly_UsesReadCharacteristicSyncFence()
    {
        var flow = new BleFlowController();
        long tick = 2000;

        // ELK-BLEDOB (SupportsWrite=false, SupportsWriteWithoutResponse=true, SupportsRead=true):
        // After MaxUnackedNoRespFrames frames, MUST select ReadCharacteristic Sync Fence!
        for (int i = 0; i < BleFlowController.MaxUnackedNoRespFrames; i++)
        {
            Assert.Equal(BleSyncFenceKind.None, flow.ChooseSyncFence(
                BleWriteMode.Auto, BleWriteMode.WriteWithoutResponse,
                supportsWriteWithoutResponse: true, supportsWrite: false, supportsRead: true,
                activeSessionCount: 1, isForcedInteractiveChange: false, nowTickMs: tick));
            flow.RecordWriteResult(false, true, 0, 1, 45, tick, tick, activeSessionCount: 1);
            tick += 45;
        }

        Assert.Equal(BleSyncFenceKind.ReadCharacteristic, flow.ChooseSyncFence(
            BleWriteMode.Auto, BleWriteMode.WriteWithoutResponse,
            supportsWriteWithoutResponse: true, supportsWrite: false, supportsRead: true,
            activeSessionCount: 1, isForcedInteractiveChange: false, nowTickMs: tick));

        // Multi-strip mode (activeSessionCount = 2) on ELK-BLEDDM 29 (Write=true, Read=true):
        // Prefers ReadCharacteristic so color WriteWithoutResponse snaps simultaneously across strips!
        var multiFlow = new BleFlowController();
        Assert.Equal(BleSyncFenceKind.ReadCharacteristic, multiFlow.ChooseSyncFence(
            BleWriteMode.Auto, BleWriteMode.WriteWithoutResponse,
            supportsWriteWithoutResponse: true, supportsWrite: true, supportsRead: true,
            activeSessionCount: 2, isForcedInteractiveChange: true, nowTickMs: tick));

        int multiInterval = multiFlow.ComputeAdaptiveIntervalMs(
            60, activeSessionCount: 2, BleWriteMode.Auto,
            supportsWriteWithoutResponse: true, supportsWrite: true,
            nowTickMs: tick, supportsRead: true);
        Assert.True(multiInterval >= 66, $"2-strip pacing floor should reserve dual-link airtime (>= 66ms), got {multiInterval}ms");

        // If ReadFence is rejected by firmware, gracefully falls back to WriteWithResponse
        multiFlow.DisableReadFence();
        Assert.Equal(BleSyncFenceKind.WriteWithResponse, multiFlow.ChooseSyncFence(
            BleWriteMode.Auto, BleWriteMode.WriteWithoutResponse,
            supportsWriteWithoutResponse: true, supportsWrite: true, supportsRead: true,
            activeSessionCount: 2, isForcedInteractiveChange: true, nowTickMs: tick));
    }

    [Fact]
    public void ThreeStripSyncedNetworkInterval_StaysWithinSharedAdapterBudget()
    {
        int i2 = BleFlowController.ComputeSyncedNetworkIntervalMs(2, 90, false, 1000, 0);
        int i3 = BleFlowController.ComputeSyncedNetworkIntervalMs(3, 120, false, 1000, 0);
        int i3Congested = BleFlowController.ComputeSyncedNetworkIntervalMs(3, 250, true, 1000, 2500);

        Assert.InRange(i2, 120, 260);
        Assert.InRange(i3, 170, 340);
        Assert.True(i3 > i2, "3 strips must pace wider than 2 strips on a shared Bluetooth adapter");
        Assert.True(i3Congested > i3, "Recent fence timeout/backoff should widen 3-strip pacing");
    }

    [Fact]
    public void ThreeStripStrobeMusicScreen_AreSynchronizedAndAliasFree()
    {
        var engine = new LightEngine();
        var strips = new List<LedStripConfig>
        {
            new() { Id = "s1", LedCount = 24, BrightnessScale = 1.0 },
            new() { Id = "s2", LedCount = 24, BrightnessScale = 1.0 },
            new() { Id = "s3", LedCount = 24, BrightnessScale = 1.0 }
        };

        // 1. Strobe NetworkChase at extreme 15 Hz sampled at 200ms 3-strip BLE interval MUST hit ALL 3 strips cleanly!
        var chaseState = new LightEngineState
        {
            MasterPower = true,
            MasterBrightness = 1.0,
            ControlMode = ControlMode.Strobe,
            StrobeMode = StrobeMode.NetworkChase,
            StrobeSpeed = 15.0,
            StrobeDuty = 0.42,
            StrobeColor1 = RgbColor.White,
            EffectiveBleIntervalMs = 200
        };
        var hitStrips = new HashSet<string>();
        for (int tick = 0; tick < 12; tick++)
        {
            double t = tick * 0.20;
            var f = engine.ComputeFrame(chaseState, AudioAnalysisFrame.CreateSilent(), strips, t, 0.20);
            foreach (var kv in f)
                if (kv.Value.PrimaryColor.R > 200)
                    hitStrips.Add(kv.Key);
        }
        Assert.Equal(3, hitStrips.Count);

        // 2. ClassicWhite strobe at 15 Hz sampled at 200ms MUST toggle ON and OFF synchronously across all 3 strips!
        chaseState.StrobeMode = StrobeMode.ClassicWhite;
        bool sawAllOn = false, sawAllOff = false;
        for (int tick = 0; tick < 10; tick++)
        {
            double t = tick * 0.20;
            var f = engine.ComputeFrame(chaseState, AudioAnalysisFrame.CreateSilent(), strips, t, 0.20);
            Assert.Equal(f["s1"].PrimaryColor, f["s2"].PrimaryColor);
            Assert.Equal(f["s2"].PrimaryColor, f["s3"].PrimaryColor);
            if (f["s1"].PrimaryColor.R > 200) sawAllOn = true;
            if (f["s1"].PrimaryColor.R == 0) sawAllOff = true;
        }
        Assert.True(sawAllOn && sawAllOff, "All 3 strips must flash ON and OFF together without aliasing!");

        // 3. MusicSync (NeonLounge) & ScreenSync (FullScreen) must output identical synced colors across all 3 strips!
        var musicState = new LightEngineState
        {
            MasterPower = true,
            MasterBrightness = 1.0,
            ControlMode = ControlMode.MusicSync,
            AudioSettings = new AudioSyncSettings { Mode = MusicSyncMode.NeonLounge, TransitionSmoothness = 0.2 },
            EffectiveBleIntervalMs = 200
        };
        var audio = new AudioAnalysisFrame { IsActiveAudio = true, OverallLevel = 0.8f, Bass = 0.9f, BeatPulse = 0.95f, IsBeat = true };
        var mf = engine.ComputeFrame(musicState, audio, strips, 3.5, 0.02);
        Assert.Equal(mf["s1"].PrimaryColor, mf["s2"].PrimaryColor);
        Assert.Equal(mf["s2"].PrimaryColor, mf["s3"].PrimaryColor);

        byte[] bgra = new byte[16 * 16 * 4];
        for (int i = 0; i < bgra.Length; i += 4) { bgra[i] = 120; bgra[i + 1] = 60; bgra[i + 2] = 200; bgra[i + 3] = 255; }
        var scrFrame = ScreenColorAnalyzer.AnalyzeBgraFrame(bgra, 16, 16, saturationBoost: 1.2);
        var scrState = new LightEngineState
        {
            MasterPower = true,
            MasterBrightness = 1.0,
            ControlMode = ControlMode.ScreenSync,
            ScreenSettings = new ScreenSyncSettings { Mode = ScreenSyncMode.FullScreen, MappingMode = AmbilightMappingMode.SingleZone },
            ScreenFrame = scrFrame,
            EffectiveBleIntervalMs = 200
        };
        var sf = engine.ComputeFrame(scrState, AudioAnalysisFrame.CreateSilent(), strips, 4.0, 0.02);
        Assert.Equal(sf["s1"].PrimaryColor, sf["s2"].PrimaryColor);
        Assert.Equal(sf["s2"].PrimaryColor, sf["s3"].PrimaryColor);
    }
}
