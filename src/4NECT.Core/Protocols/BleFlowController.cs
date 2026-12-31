using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

public enum BleSyncFenceKind
{
    None,
    WriteWithResponse,
    ReadCharacteristic
}

/// <summary>
/// Credit-based, 3-zone self-calibrating BLE air-time flow controller.
/// Drives each strip smoothly up to its sustainable over-the-air rate while always reserving ~15-20%
/// radio headroom below saturation, preventing Windows kernel (bthport.sys) queue buildup and keeping
/// multi-strip mode/color switching synchronized on shared USB BLE adapters (e.g. CSR8510).
/// </summary>
public sealed class BleFlowController
{
    /// <summary>
    /// Maximum unacknowledged WriteWithoutResponse frames before a Sync Fence (single-strip mode).
    /// </summary>
    public const int MaxUnackedNoRespFrames = 4;

    /// <summary>
    /// Slightly wider credit window when multiple BLE strips share one USB adapter to reduce ATT round-trip overhead.
    /// </summary>
    public const int MaxUnackedNoRespFramesMultiStrip = 5;

    /// <summary>
    /// Headroom reserve multiplier applied on top of measured raw air time per packet (~15% spare air capacity)
    /// so each strip cruises comfortably below saturation instead of hammering the radio ceiling.
    /// </summary>
    public const double HeadroomMultiplier = 1.15;

    public double EwmaAirMs { get; private set; } = 40.0;
    public double BaselineFenceRttMs { get; private set; } = 52.0;
    public int UnackedNoRespCount { get; private set; }
    public bool SyncFenceSupported { get; private set; } = true;
    public bool ReadFenceSupported { get; private set; } = true;
    public long SlowWriteBackoffUntilTickMs { get; private set; }
    public long LastWriteAttemptTickMs { get; private set; }
    public long WindowStartTickMs { get; private set; }
    public long LastFenceCompleteTickMs { get; private set; }
    public long SyncFencesCompleted { get; private set; }
    public long MaxFenceDrainMs { get; private set; }
    public long PacketsSent { get; private set; }
    public long StaleFramesDropped { get; private set; }

    public void RecordStaleFrameDropped() => StaleFramesDropped++;

    public void MarkWriteAttempt(long nowTickMs) => LastWriteAttemptTickMs = nowTickMs;

    public void DisableSyncFence()
    {
        SyncFenceSupported = false;
        UnackedNoRespCount = 0;
        WindowStartTickMs = 0;
        EwmaAirMs = Math.Max(EwmaAirMs, 56.0);
    }

    public void DisableReadFence()
    {
        ReadFenceSupported = false;
        UnackedNoRespCount = 0;
        WindowStartTickMs = 0;
        EwmaAirMs = Math.Max(EwmaAirMs, 64.0);
    }

    public void ResetWindow()
    {
        UnackedNoRespCount = 0;
        WindowStartTickMs = 0;
    }

    /// <summary>
    /// Selects the optimal Sync Fence strategy for the current write:
    /// - Single-strip with Write support: WriteWithResponse Sync Fence (fast ~40-130ms).
    /// - Strips without Write support (e.g. ELK-BLEDOB [Read, WriteWithoutResponse]): ReadCharacteristic Sync Fence.
    /// - Multi-strip Auto mode with Read+NoResp support: instant WriteWithoutResponse for simultaneous visual sync across
    ///   all strips followed by staggered ReadCharacteristic Sync Fence (avoids CSR8510 dual-link ATT Write stalls).
    /// </summary>
    public BleSyncFenceKind ChooseSyncFence(
        BleWriteMode configuredWriteMode,
        BleWriteMode protocolPreferredMode,
        bool supportsWriteWithoutResponse,
        bool supportsWrite,
        bool supportsRead,
        int activeSessionCount,
        bool isForcedInteractiveChange,
        long nowTickMs = 0)
    {
        if (!supportsWrite && !supportsWriteWithoutResponse)
            return BleSyncFenceKind.None;

        if (!supportsWriteWithoutResponse)
            return BleSyncFenceKind.WriteWithResponse;

        if (configuredWriteMode == BleWriteMode.WriteWithResponse)
            return supportsWrite ? BleSyncFenceKind.WriteWithResponse : BleSyncFenceKind.None;

        if (configuredWriteMode == BleWriteMode.WriteWithoutResponse)
            return BleSyncFenceKind.None;

        // Auto mode: honor protocol preference if WriteWithResponse
        if (protocolPreferredMode == BleWriteMode.WriteWithResponse && supportsWrite)
            return BleSyncFenceKind.WriteWithResponse;

        bool canWriteFence = supportsWrite && SyncFenceSupported;
        bool canReadFence = supportsRead && ReadFenceSupported;
        if (!canWriteFence && !canReadFence)
            return BleSyncFenceKind.None;

        int maxUnacked = activeSessionCount > 1 ? MaxUnackedNoRespFramesMultiStrip : MaxUnackedNoRespFrames;
        bool fenceDue = UnackedNoRespCount >= maxUnacked;

        if (!fenceDue && isForcedInteractiveChange)
        {
            long minInteractiveGap = activeSessionCount > 1 ? 350 : 180;
            if (UnackedNoRespCount > 0 || LastFenceCompleteTickMs == 0 || nowTickMs <= 0)
                fenceDue = true;
            else if ((nowTickMs - LastFenceCompleteTickMs) >= minInteractiveGap)
                fenceDue = true;
        }

        if (!fenceDue)
            return BleSyncFenceKind.None;

        // Multi-strip Auto mode or NoResp+Read-only strips (e.g. ELK-BLEDOB): prefer non-blocking color WriteWithoutResponse + ReadCharacteristic Sync Fence
        if (canReadFence && (!canWriteFence || activeSessionCount > 1))
            return BleSyncFenceKind.ReadCharacteristic;

        return canWriteFence ? BleSyncFenceKind.WriteWithResponse : BleSyncFenceKind.ReadCharacteristic;
    }

    /// <summary>
    /// Backward-compatible helper returning whether the packet itself should be sent via WriteWithResponse.
    /// </summary>
    public bool ShouldUseWriteWithResponse(
        BleWriteMode configuredWriteMode,
        BleWriteMode protocolPreferredMode,
        bool supportsWriteWithoutResponse,
        bool supportsWrite,
        bool isForcedInteractiveChange,
        long nowTickMs = 0)
    {
        return ChooseSyncFence(
            configuredWriteMode,
            protocolPreferredMode,
            supportsWriteWithoutResponse,
            supportsWrite,
            supportsRead: false,
            activeSessionCount: 1,
            isForcedInteractiveChange: isForcedInteractiveChange,
            nowTickMs: nowTickMs) == BleSyncFenceKind.WriteWithResponse;
    }

    /// <summary>
    /// Computes the required minimum spacing before submitting the next BLE write.
    /// Automatically scales for multi-strip shared Bluetooth adapters and reserves ~15% radio headroom.
    /// </summary>
    public int ComputeAdaptiveIntervalMs(
        int targetFps,
        int activeSessionCount,
        BleWriteMode configuredWriteMode,
        bool supportsWriteWithoutResponse,
        bool supportsWrite,
        long nowTickMs,
        bool supportsRead = false)
    {
        int extraStrips = Math.Max(0, activeSessionCount - 1);
        bool fullWithResp = configuredWriteMode == BleWriteMode.WriteWithResponse || !supportsWriteWithoutResponse;
        bool hasAnyFence = (supportsWrite && SyncFenceSupported) || (supportsRead && ReadFenceSupported);
        bool unprotectedNoRespOnly = !fullWithResp && (!hasAnyFence || configuredWriteMode == BleWriteMode.WriteWithoutResponse);

        int safeFloorMs;
        double paceFactor;
        double maxIntervalMs = activeSessionCount > 1 ? 360.0 : 195.0;

        if (fullWithResp)
        {
            safeFloorMs = 38 + extraStrips * 40;
            paceFactor = 1.12;
        }
        else if (unprotectedNoRespOnly)
        {
            // Conservative air-time budget when hardware supports neither WriteWithResponse nor Read fence
            safeFloorMs = 64 + extraStrips * 45;
            paceFactor = 1.24;
        }
        else
        {
            // Hybrid credit-fenced mode: smooth pacing with ~15% headroom below saturation
            safeFloorMs = 28 + extraStrips * 38;
            paceFactor = HeadroomMultiplier;
        }

        int ewmaFloorMs = (int)Math.Clamp(Math.Round(EwmaAirMs * paceFactor), safeFloorMs, maxIntervalMs);
        if (nowTickMs < SlowWriteBackoffUntilTickMs)
            ewmaFloorMs = Math.Min((int)maxIntervalMs + 20, Math.Max(ewmaFloorMs, safeFloorMs + 24));

        int requestedIntervalMs = Math.Max(16, (int)Math.Floor(1000.0 / Math.Clamp(targetFps, 15, 60)));
        return Math.Max(requestedIntervalMs, ewmaFloorMs);
    }

    /// <summary>
    /// Computes the synchronized master broadcast interval when 2+ BLE strips are driven together
    /// from one shared network clock on a single PC Bluetooth adapter (e.g. CSR8510).
    /// Keeps total adapter packet rate safely below HCI saturation while reserving ~15-20% headroom.
    /// </summary>
    public static int ComputeSyncedNetworkIntervalMs(
        int connectedStripCount,
        double medianEwmaAirMs,
        bool hadRecentTimeout,
        long nowTickMs,
        long backoffUntilTickMs)
    {
        int n = Math.Max(1, connectedStripCount);
        if (n <= 1)
            return (int)Math.Clamp(Math.Round(medianEwmaAirMs * HeadroomMultiplier), 28, 195);

        // On CSR8510 BT 4.0: safe combined air budget is ~12-16 total packets/sec across all connected strips:
        // 2 strips -> ~125-185ms (~5.5-8 synced FPS = 11-16 total pkt/s)
        // 3 strips -> ~175-250ms (~4-5.7 synced FPS = 12-17 total pkt/s)
        int baseFloorMs = n == 2 ? 120 : 170 + (n - 3) * 55;
        int maxCapMs = n == 2 ? 260 : 340 + (n - 3) * 60;

        int ewmaDriven = (int)Math.Round(medianEwmaAirMs * 0.72 + baseFloorMs * 0.35);
        int interval = Math.Clamp(Math.Max(baseFloorMs, ewmaDriven), baseFloorMs, maxCapMs);

        if (hadRecentTimeout || nowTickMs < backoffUntilTickMs)
            interval = Math.Min(maxCapMs, interval + 35);

        return interval;
    }

    /// <summary>
    /// Records the outcome of a BLE packet write (and optional Read/WriteWithResponse Sync Fence) and updates
    /// raw over-the-air EWMA latency using a 3-zone headroom controller.
    /// Crucial: 0-5 ms kernel-enqueue times from WriteWithoutResponse NEVER drag EwmaAirMs downward.
    /// </summary>
    public void RecordWriteResult(
        bool usedSyncFence,
        bool ok,
        long elapsedMs,
        int packetCountInFrame,
        int currentIntervalMs,
        long writeStartTickMs,
        long finishTickMs,
        int activeSessionCount = 1)
    {
        int pkts = Math.Max(1, packetCountInFrame);
        double maxEwma = activeSessionCount > 1 ? 310.0 : 165.0;

        if (!ok)
        {
            SlowWriteBackoffUntilTickMs = finishTickMs + 1200;
            EwmaAirMs = Math.Clamp(EwmaAirMs + 16.0, 35.0, maxEwma);
            if (usedSyncFence)
            {
                UnackedNoRespCount = 0;
                WindowStartTickMs = 0;
            }
            return;
        }

        PacketsSent += pkts;

        if (usedSyncFence)
        {
            int priorUnacked = UnackedNoRespCount;
            long windowStart = WindowStartTickMs > 0 ? WindowStartTickMs : writeStartTickMs;
            UnackedNoRespCount = 0;
            WindowStartTickMs = 0;
            LastFenceCompleteTickMs = finishTickMs;
            SyncFencesCompleted++;
            if (elapsedMs > MaxFenceDrainMs)
                MaxFenceDrainMs = elapsedMs;

            if (priorUnacked == 0 && pkts == 1)
            {
                // Clean single-packet ATT Sync Fence RTT measurement
                double clampedRtt = Math.Clamp(elapsedMs, 20.0, activeSessionCount > 1 ? 350.0 : 180.0);
                BaselineFenceRttMs = BaselineFenceRttMs * 0.85 + clampedRtt * 0.15;
                double targetSingle = Math.Clamp(elapsedMs * 0.65, 26.0, maxEwma);
                EwmaAirMs = EwmaAirMs * 0.88 + targetSingle * 0.12;
            }
            else
            {
                // 3-zone headroom controller
                double cleanFastMs = activeSessionCount > 1
                    ? Math.Max(140.0, BaselineFenceRttMs * 1.35)
                    : Math.Max(85.0, BaselineFenceRttMs * 1.40);
                double sweetUpperMs = activeSessionCount > 1
                    ? Math.Max(420.0, BaselineFenceRttMs * 3.20)
                    : Math.Max(195.0, BaselineFenceRttMs * 3.00);

                if (elapsedMs <= cleanFastMs)
                {
                    // Zone 1: queue was completely empty & fence was super crisp -> gently probe faster
                    double relaxed = Math.Max(activeSessionCount > 1 ? 52.0 : 26.0, EwmaAirMs * 0.90);
                    EwmaAirMs = EwmaAirMs * 0.70 + relaxed * 0.30;
                }
                else if (elapsedMs <= sweetUpperMs)
                {
                    // Zone 2: ideal ~80-85% utilization with ~15-20% free air headroom -> hold rock-steady!
                }
                else
                {
                    // Zone 3: packets started queuing in the credit window -> measure un-padded raw air time/pkt
                    int totalWindowPackets = Math.Max(1, priorUnacked + pkts);
                    long windowWallMs = Math.Max(elapsedMs, finishTickMs - windowStart);
                    double rawAirMsPerPkt = Math.Clamp((windowWallMs / (double)totalWindowPackets) / HeadroomMultiplier, 32.0, maxEwma);

                    EwmaAirMs = EwmaAirMs * 0.72 + rawAirMsPerPkt * 0.28;
                    if (elapsedMs > (activeSessionCount > 1 ? 900 : 300))
                        SlowWriteBackoffUntilTickMs = finishTickMs + 800;
                }
            }
        }
        else
        {
            if (UnackedNoRespCount == 0)
                WindowStartTickMs = writeStartTickMs;

            UnackedNoRespCount += pkts;

            // Only react if even kernel-enqueue stalled (driver backpressure); ignore artificial 0ms returns!
            if (elapsedMs > 45)
            {
                EwmaAirMs = EwmaAirMs * 0.75 + Math.Clamp(elapsedMs, 45.0, maxEwma) * 0.25;
                SlowWriteBackoffUntilTickMs = finishTickMs + 1000;
            }
        }
    }
}
