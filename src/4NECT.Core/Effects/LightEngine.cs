using FourNect.Core.Audio;
using FourNect.Core.Models;
using FourNect.Core.Network;
using FourNect.Core.Screen;

namespace FourNect.Core.Effects;

public sealed record StripFrame(RgbColor PrimaryColor, RgbColor[] SegmentColors);

public sealed record NotificationOverlayState(
    bool IsActive,
    RgbColor Color,
    NotificationFlashStyle Style,
    double Progress0To1)
{
    public static NotificationOverlayState Inactive { get; } = new(false, RgbColor.Black, NotificationFlashStyle.DoubleBlink, 0.0);
}

public sealed class LightEngineState
{
    public bool MasterPower { get; set; } = true;
    public ControlMode ControlMode { get; set; } = ControlMode.MusicSync;
    public double MasterBrightness { get; set; } = 0.9;
    public RgbColor StaticColor { get; set; } = new(124, 58, 237);
    public RgbColor SecondaryColor { get; set; } = new(6, 182, 212);
    public IcEffectType IcEffect { get; set; } = IcEffectType.NetworkWave;
    public double EffectSpeed { get; set; } = 1.0;
    public bool NetworkPhaseSpread { get; set; } = true;

    // Strobe settings
    public StrobeMode StrobeMode { get; set; } = StrobeMode.ClassicWhite;
    public double StrobeSpeed { get; set; } = 6.0;
    public double StrobeDuty { get; set; } = 0.32;
    public RgbColor StrobeColor1 { get; set; } = RgbColor.White;
    public RgbColor StrobeColor2 { get; set; } = new(0, 85, 255);

    public AudioSyncSettings AudioSettings { get; set; } = new();
    public ScreenSyncSettings ScreenSettings { get; set; } = new();
    public ScreenAnalysisFrame ScreenFrame { get; set; } = ScreenAnalysisFrame.Empty;
    public DdpFrame DdpFrame { get; set; } = DdpFrame.Empty;
    public NotificationOverlayState NotificationOverlay { get; set; } = NotificationOverlayState.Inactive;

    /// <summary>
    /// Real current BLE network broadcast interval in ms (0 for virtual-only).
    /// Used by Strobe / NetworkChase to prevent Nyquist aliasing when 2-3 strips share one BLE adapter.
    /// </summary>
    public int EffectiveBleIntervalMs { get; set; }
}

public sealed class LightEngine
{
    public const double CrossfadeDurationSeconds = 0.35;

    private double _beatHue = 200.0;
    private double _glideCurrentHue = 200.0;
    private double _glideTargetHue = 200.0;
    private double _lastBeatElapsedSeconds = -10.0;
    private int _activeBeatStripIndex;
    private int _beatStepCount;

    // Per-strip temporal RGB smoothing for gorgeous non-jerky real-life music & screen sync
    private readonly Dictionary<string, (double R, double G, double B)> _smoothedMusicRgb = new();
    private readonly Dictionary<string, (double R, double G, double B)> _smoothedScreenRgb = new();
    private readonly Dictionary<string, StripFrame> _lastPreOverlayFrames = new();
    private Dictionary<string, StripFrame>? _crossfadeFromFrames;
    private double _crossfadeElapsedSeconds;
    private bool _crossfadeActive;

    private ControlMode? _lastControlMode;
    private IcEffectType? _lastIcEffect;
    private MusicSyncMode? _lastMusicMode;
    private ScreenSyncMode? _lastScreenMode;

    public void ResetSmoothing()
    {
        _smoothedMusicRgb.Clear();
        _smoothedScreenRgb.Clear();
    }

    private static bool IsCinematicCrossfadeTarget(ControlMode mode)
        => mode is ControlMode.StaticColor or ControlMode.IcEffect or ControlMode.ScreenSync;

    private static Dictionary<string, StripFrame> CloneFrames(Dictionary<string, StripFrame> source)
    {
        var copy = new Dictionary<string, StripFrame>(source.Count);
        foreach (var kv in source)
        {
            var segCopy = new RgbColor[kv.Value.SegmentColors.Length];
            Array.Copy(kv.Value.SegmentColors, segCopy, segCopy.Length);
            copy[kv.Key] = new StripFrame(kv.Value.PrimaryColor, segCopy);
        }
        return copy;
    }

    private static StripFrame BlendFrames(StripFrame from, StripFrame to, double t)
    {
        RgbColor primary = RgbColor.Lerp(from.PrimaryColor, to.PrimaryColor, t);
        var blendedSegs = new RgbColor[to.SegmentColors.Length];
        int fromLen = from.SegmentColors.Length;
        for (int i = 0; i < blendedSegs.Length; i++)
        {
            RgbColor fromColor = fromLen > 0
                ? from.SegmentColors[Math.Clamp((int)((double)i / Math.Max(1, blendedSegs.Length) * fromLen), 0, fromLen - 1)]
                : from.PrimaryColor;
            blendedSegs[i] = RgbColor.Lerp(fromColor, to.SegmentColors[i], t);
        }
        return new StripFrame(primary, blendedSegs);
    }

    public Dictionary<string, StripFrame> ComputeFrame(
        LightEngineState state,
        AudioAnalysisFrame audio,
        IReadOnlyList<LedStripConfig> strips,
        double elapsedSeconds,
        double deltaSeconds)
    {
        bool controlModeChanged = _lastControlMode.HasValue && _lastControlMode.Value != state.ControlMode;
        bool icPresetChanged = _lastControlMode == ControlMode.IcEffect &&
                               state.ControlMode == ControlMode.IcEffect &&
                               _lastIcEffect.HasValue &&
                               _lastIcEffect.Value != state.IcEffect;

        // Cinematic ~350 ms Crossfade when switching between StaticColor / IcEffect / ScreenSync
        // or changing IcEffect presets; snap crisply for Strobe and MusicSync mode switches.
        if (state.MasterPower &&
            _lastPreOverlayFrames.Count > 0 &&
            (icPresetChanged ||
             (controlModeChanged &&
              IsCinematicCrossfadeTarget(state.ControlMode) &&
              _lastControlMode!.Value != ControlMode.Strobe)))
        {
            _crossfadeFromFrames = CloneFrames(_lastPreOverlayFrames);
            _crossfadeElapsedSeconds = 0.0;
            _crossfadeActive = true;
        }
        else if (!state.MasterPower ||
                 (controlModeChanged && !IsCinematicCrossfadeTarget(state.ControlMode)) ||
                 (_lastMusicMode.HasValue && _lastMusicMode.Value != state.AudioSettings.Mode))
        {
            _crossfadeActive = false;
            _crossfadeFromFrames = null;
        }

        // Snap temporal music/screen accumulators immediately when switching modes so old mode colors never bleed
        if (_lastControlMode != state.ControlMode ||
            _lastMusicMode != state.AudioSettings.Mode ||
            _lastScreenMode != state.ScreenSettings.Mode)
        {
            ResetSmoothing();
        }

        _lastControlMode = state.ControlMode;
        _lastIcEffect = state.IcEffect;
        _lastMusicMode = state.AudioSettings.Mode;
        _lastScreenMode = state.ScreenSettings.Mode;

        var result = new Dictionary<string, StripFrame>(strips.Count);

        if (audio.IsBeat)
        {
            _beatHue = (_beatHue + 67.0) % 360.0;
            _glideTargetHue = (_glideTargetHue + 54.0) % 360.0;
            _lastBeatElapsedSeconds = elapsedSeconds;
            _beatStepCount++;
            if (strips.Count > 0)
                _activeBeatStripIndex = (_activeBeatStripIndex + 1) % strips.Count;
        }
        else if (strips.Count > 0 && _activeBeatStripIndex >= strips.Count)
        {
            _activeBeatStripIndex = 0;
        }

        // Smooth hue glide toward target hue for SmoothBeatColorGlide mode
        double hueDiff = _glideTargetHue - _glideCurrentHue;
        while (hueDiff > 180.0) hueDiff -= 360.0;
        while (hueDiff < -180.0) hueDiff += 360.0;
        double hueAlpha = 1.0 - Math.Exp(-Math.Max(0.001, deltaSeconds) * 4.5);
        _glideCurrentHue = (_glideCurrentHue + hueDiff * hueAlpha + 360.0) % 360.0;

        int totalStrips = Math.Max(1, strips.Count);
        double masterBright = Math.Clamp(state.MasterBrightness, 0.0, 1.0);
        RgbColor baseAudioColor = RgbColor.FromHexOrDefault(state.AudioSettings.BaseColorHex, new RgbColor(255, 0, 122));
        RgbColor peakAudioColor = RgbColor.FromHexOrDefault(state.AudioSettings.PeakColorHex, new RgbColor(0, 229, 255));

        double smoothness = Math.Clamp(state.AudioSettings.TransitionSmoothness, 0.0, 0.95);
        double musicSmoothRate = 3.5 + (1.0 - smoothness) * 34.0;
        double musicAlpha = Math.Clamp(1.0 - Math.Exp(-Math.Max(0.001, deltaSeconds) * musicSmoothRate), 0.02, 1.0);

        double crossfadeBlend = 1.0;
        if (_crossfadeActive && _crossfadeFromFrames != null)
        {
            _crossfadeElapsedSeconds += Math.Clamp(deltaSeconds, 0.001, 0.25);
            double rawT = Math.Clamp(_crossfadeElapsedSeconds / CrossfadeDurationSeconds, 0.0, 1.0);
            // Smoothstep curve for silky cinematic mode/preset crossfade
            crossfadeBlend = rawT * rawT * (3.0 - 2.0 * rawT);
            if (rawT >= 1.0)
            {
                _crossfadeActive = false;
                _crossfadeFromFrames = null;
            }
        }

        for (int sIdx = 0; sIdx < strips.Count; sIdx++)
        {
            var strip = strips[sIdx];
            int ledCount = Math.Clamp(strip.LedCount, 4, 60);
            var segments = new RgbColor[ledCount];

            if (!state.MasterPower)
            {
                _smoothedMusicRgb.Remove(strip.Id);
                _smoothedScreenRgb.Remove(strip.Id);
                _lastPreOverlayFrames.Remove(strip.Id);
                result[strip.Id] = new StripFrame(RgbColor.Black, segments);
                continue;
            }

            double stripScale = masterBright * Math.Clamp(strip.BrightnessScale, 0.05, 1.0);
            double stripPhase = state.NetworkPhaseSpread
                ? (double)sIdx / totalStrips
                : 0.0;

            switch (state.ControlMode)
            {
                case ControlMode.StaticColor:
                    {
                        RgbColor c = state.StaticColor.Scale(stripScale);
                        Array.Fill(segments, c);
                        result[strip.Id] = new StripFrame(c, segments);
                        break;
                    }

                case ControlMode.IcEffect:
                    {
                        RgbColor primary = ComputeIcEffectStrip(
                            state,
                            stripPhase,
                            elapsedSeconds,
                            stripScale,
                            segments);
                        result[strip.Id] = new StripFrame(primary, segments);
                        break;
                    }

                case ControlMode.Strobe:
                    {
                        RgbColor primary = ComputeStrobeStrip(
                            state,
                            audio,
                            sIdx,
                            totalStrips,
                            elapsedSeconds,
                            stripScale,
                            segments);
                        result[strip.Id] = new StripFrame(primary, segments);
                        break;
                    }

                case ControlMode.MusicSync:
                    {
                        RgbColor rawPrimary = ComputeMusicSyncStrip(
                            state.AudioSettings,
                            audio,
                            baseAudioColor,
                            peakAudioColor,
                            sIdx,
                            totalStrips,
                            elapsedSeconds,
                            stripScale,
                            segments);

                        // Apply temporal RGB slew smoothing on everything except BeatStrobe
                        RgbColor finalPrimary = rawPrimary;
                        if (state.AudioSettings.Mode != MusicSyncMode.BeatStrobe && smoothness > 0.02)
                        {
                            if (_smoothedMusicRgb.TryGetValue(strip.Id, out var prev))
                            {
                                double nr = prev.R + (rawPrimary.R - prev.R) * musicAlpha;
                                double ng = prev.G + (rawPrimary.G - prev.G) * musicAlpha;
                                double nb = prev.B + (rawPrimary.B - prev.B) * musicAlpha;
                                _smoothedMusicRgb[strip.Id] = (nr, ng, nb);
                                finalPrimary = new RgbColor(
                                    (byte)Math.Clamp(Math.Round(nr), 0, 255),
                                    (byte)Math.Clamp(Math.Round(ng), 0, 255),
                                    (byte)Math.Clamp(Math.Round(nb), 0, 255));
                            }
                            else
                            {
                                _smoothedMusicRgb[strip.Id] = (rawPrimary.R, rawPrimary.G, rawPrimary.B);
                            }
                        }
                        else
                        {
                            _smoothedMusicRgb[strip.Id] = (rawPrimary.R, rawPrimary.G, rawPrimary.B);
                        }

                        result[strip.Id] = new StripFrame(finalPrimary, segments);
                        break;
                    }

                case ControlMode.ScreenSync:
                case ControlMode.ScreenMusicSync:
                    {
                        bool isHybrid = state.ControlMode == ControlMode.ScreenMusicSync;
                        RgbColor rawPrimary = ComputeScreenSyncStrip(
                            state.ScreenSettings,
                            state.ScreenFrame,
                            sIdx,
                            totalStrips,
                            isHybrid ? 1.0 : stripScale,
                            segments);

                        double scrSmooth = Math.Clamp(state.ScreenSettings.Smoothing, 0.0, 0.95);
                        double scrRate = 3.2 + (1.0 - scrSmooth) * 32.0;
                        double scrAlpha = Math.Clamp(1.0 - Math.Exp(-Math.Max(0.001, deltaSeconds) * scrRate), 0.02, 1.0);

                        // Share one unified smoothing state across all strips in SingleZone non-panorama modes
                        // so 2-3 strips mirror the monitor in exact lockstep even right after a reconnect!
                        bool useSharedScreenSmooth = state.ScreenSettings.MappingMode == AmbilightMappingMode.SingleZone &&
                                                     state.ScreenSettings.Mode != ScreenSyncMode.RoomPanorama;
                        string smoothKey = useSharedScreenSmooth ? "__shared_screen__" : strip.Id;

                        RgbColor finalPrimary = rawPrimary;
                        if (scrSmooth > 0.02)
                        {
                            if (_smoothedScreenRgb.TryGetValue(smoothKey, out var prev))
                            {
                                double nr = prev.R + (rawPrimary.R - prev.R) * scrAlpha;
                                double ng = prev.G + (rawPrimary.G - prev.G) * scrAlpha;
                                double nb = prev.B + (rawPrimary.B - prev.B) * scrAlpha;
                                if (!useSharedScreenSmooth || sIdx == 0)
                                    _smoothedScreenRgb[smoothKey] = (nr, ng, nb);
                                finalPrimary = new RgbColor(
                                    (byte)Math.Clamp(Math.Round(nr), 0, 255),
                                    (byte)Math.Clamp(Math.Round(ng), 0, 255),
                                    (byte)Math.Clamp(Math.Round(nb), 0, 255));
                            }
                            else
                            {
                                _smoothedScreenRgb[smoothKey] = (rawPrimary.R, rawPrimary.G, rawPrimary.B);
                            }
                        }
                        else
                        {
                            _smoothedScreenRgb[smoothKey] = (rawPrimary.R, rawPrimary.G, rawPrimary.B);
                        }

                        if (isHybrid)
                        {
                            finalPrimary = ApplyAudioModulationToScreen(
                                finalPrimary,
                                segments,
                                state.ScreenSettings,
                                audio,
                                stripScale);
                        }

                        result[strip.Id] = new StripFrame(finalPrimary, segments);
                        break;
                    }

                case ControlMode.DdpNetwork:
                    {
                        RgbColor primary = ComputeDdpNetworkStrip(state.DdpFrame, stripScale, segments);
                        result[strip.Id] = new StripFrame(primary, segments);
                        break;
                    }
            }

            // Apply active Crossfade, snapshot pre-overlay frame, then apply notification overlay & white balance
            if (result.TryGetValue(strip.Id, out var computed))
            {
                StripFrame preOverlay = computed;
                if (crossfadeBlend < 0.999 &&
                    _crossfadeFromFrames != null &&
                    _crossfadeFromFrames.TryGetValue(strip.Id, out var fromFrame))
                {
                    preOverlay = BlendFrames(fromFrame, computed, crossfadeBlend);
                }

                var snapSegs = new RgbColor[preOverlay.SegmentColors.Length];
                Array.Copy(preOverlay.SegmentColors, snapSegs, snapSegs.Length);
                _lastPreOverlayFrames[strip.Id] = new StripFrame(preOverlay.PrimaryColor, snapSegs);

                RgbColor outPrimary = preOverlay.PrimaryColor;
                RgbColor[] outSegments = preOverlay.SegmentColors;

                if (state.NotificationOverlay.IsActive)
                {
                    outPrimary = BlendNotificationOverlay(outPrimary, state.NotificationOverlay, stripScale);
                    for (int i = 0; i < outSegments.Length; i++)
                        outSegments[i] = BlendNotificationOverlay(outSegments[i], state.NotificationOverlay, stripScale);
                }

                outPrimary = strip.ApplyWhiteBalance(outPrimary);
                for (int i = 0; i < outSegments.Length; i++)
                    outSegments[i] = strip.ApplyWhiteBalance(outSegments[i]);

                result[strip.Id] = new StripFrame(outPrimary, outSegments);
            }
        }

        return result;
    }

    private static RgbColor ComputeDdpNetworkStrip(DdpFrame ddp, double stripScale, RgbColor[] segments)
    {
        if (!ddp.IsActive || ddp.Pixels.Length == 0)
        {
            Array.Fill(segments, RgbColor.Black);
            return RgbColor.Black;
        }

        for (int i = 0; i < segments.Length; i++)
        {
            int srcIdx = Math.Clamp((int)((double)i / segments.Length * ddp.Pixels.Length), 0, ddp.Pixels.Length - 1);
            segments[i] = ddp.Pixels[srcIdx].Scale(stripScale);
        }

        return ddp.AverageColor.Scale(stripScale);
    }

    private static RgbColor BlendNotificationOverlay(RgbColor baseColor, NotificationOverlayState overlay, double stripScale)
    {
        double p = Math.Clamp(overlay.Progress0To1, 0.0, 1.0);
        RgbColor flashColor = overlay.Color.Scale(Math.Max(0.45, stripScale));

        if (overlay.Style == NotificationFlashStyle.DoubleBlink)
        {
            // Two crisp flashes across 1.5s, then smooth return to active lighting mode
            if (p < 0.24)
                return flashColor;
            if (p < 0.42)
                return RgbColor.Black;
            if (p < 0.66)
                return flashColor;
            if (p < 0.80)
                return RgbColor.Black;
            double recover = (p - 0.80) / 0.20;
            return RgbColor.Lerp(RgbColor.Black, baseColor, recover);
        }
        else
        {
            // Smooth 1.5s sinusoidal pulse rising cleanly over active mode and fading back
            double blend = Math.Sin(p * Math.PI);
            double curved = Math.Pow(Math.Clamp(blend, 0.0, 1.0), 0.75);
            return RgbColor.Lerp(baseColor, flashColor, curved);
        }
    }

    private static RgbColor ComputeScreenSyncStrip(
        ScreenSyncSettings settings,
        ScreenAnalysisFrame frame,
        int stripIndex,
        int totalStrips,
        double stripScale,
        RgbColor[] segments)
    {
        if (!frame.IsActive)
        {
            Array.Fill(segments, RgbColor.Black);
            return RgbColor.Black;
        }

        double minFloor = Math.Clamp(settings.MinBrightness, 0.0, 0.40);

        RgbColor ApplyMinFloor(RgbColor picked)
        {
            double maxCh = Math.Max(picked.R, Math.Max(picked.G, picked.B)) / 255.0;
            if (maxCh < minFloor && minFloor > 0.005)
            {
                if (maxCh < 0.01)
                {
                    byte v = (byte)Math.Clamp(Math.Round(minFloor * 255.0), 0, 255);
                    return new RgbColor(v, v, v);
                }
                double lift = minFloor / maxCh;
                return new RgbColor(
                    (byte)Math.Clamp(Math.Round(picked.R * lift), 0, 255),
                    (byte)Math.Clamp(Math.Round(picked.G * lift), 0, 255),
                    (byte)Math.Clamp(Math.Round(picked.B * lift), 0, 255));
            }
            return picked;
        }

        if (settings.MappingMode == AmbilightMappingMode.ZonalRgbic &&
            settings.SegmentSides != null &&
            settings.SegmentSides.Count > 0)
        {
            RgbColor[] zonal = ScreenColorAnalyzer.SampleZonalRgbicSegments(frame, settings.SegmentSides);
            if (zonal.Length > 0)
            {
                for (int i = 0; i < segments.Length; i++)
                {
                    int srcIdx = Math.Clamp((int)((double)i / segments.Length * zonal.Length), 0, zonal.Length - 1);
                    RgbColor zc = settings.SegmentSides[srcIdx] == AmbilightSide.Off
                        ? RgbColor.Black
                        : ApplyMinFloor(zonal[srcIdx]).Scale(stripScale);
                    segments[i] = zc;
                }
                return AverageColor(segments);
            }
        }

        RgbColor picked = settings.Mode switch
        {
            ScreenSyncMode.EdgesAmbilight => frame.EdgeColor,
            ScreenSyncMode.FullScreen => frame.FullColor,
            ScreenSyncMode.DominantVivid => frame.VividColor,
            ScreenSyncMode.BottomAction => frame.BottomActionColor,
            ScreenSyncMode.RoomPanorama => totalStrips <= 1
                ? frame.EdgeColor
                : PickPanoramaColor(frame, stripIndex, totalStrips),
            _ => frame.EdgeColor
        };

        RgbColor primary = ApplyMinFloor(picked).Scale(stripScale);

        var preview = frame.HorizontalPreview16;
        if (preview != null && preview.Length > 0 && settings.Mode != ScreenSyncMode.RoomPanorama)
        {
            for (int i = 0; i < segments.Length; i++)
            {
                int srcIdx = Math.Clamp((int)((double)i / segments.Length * preview.Length), 0, preview.Length - 1);
                segments[i] = preview[srcIdx].Scale(stripScale);
            }
        }
        else
        {
            Array.Fill(segments, primary);
        }

        return primary;
    }

    private static RgbColor ApplyAudioModulationToScreen(
        RgbColor smoothedScreenColor,
        RgbColor[] segments,
        ScreenSyncSettings settings,
        AudioAnalysisFrame audio,
        double stripScale)
    {
        double floor = Math.Clamp(settings.MusicFloorBrightness, 0.05, 0.70);
        double depth = Math.Clamp(settings.MusicModulationDepth, 0.0, 1.0);
        double flashBoost = Math.Clamp(settings.BeatFlashBoost, 0.0, 1.0);

        double energy = audio.IsActiveAudio
            ? Math.Clamp(audio.Bass * 0.58 + audio.OverallLevel * 0.42, 0.0, 1.0)
            : 0.0;
        double beat = audio.IsActiveAudio
            ? Math.Clamp(Math.Max(audio.KickPulse, audio.BeatPulse), 0.0, 1.0)
            : 0.0;

        double gain = audio.IsActiveAudio
            ? Math.Clamp(floor + (1.0 - floor) * (energy * depth + beat * flashBoost), floor, 1.35)
            : Math.Max(floor, Math.Clamp(settings.MinBrightness, 0.05, 0.40));

        double beatHighlight = (audio.IsActiveAudio && beat > 0.30 && flashBoost > 0.05)
            ? Math.Clamp((beat - 0.30) * flashBoost * 0.55, 0.0, 0.38)
            : 0.0;

        RgbColor Modulate(RgbColor c)
        {
            RgbColor boosted = beatHighlight > 0.005
                ? RgbColor.Lerp(c, RgbColor.White, beatHighlight)
                : c;
            double finalScale = stripScale * Math.Min(1.0, gain);
            if (gain > 1.0)
            {
                double lift = Math.Min(1.35, gain);
                boosted = new RgbColor(
                    (byte)Math.Clamp(Math.Round(boosted.R * lift), 0, 255),
                    (byte)Math.Clamp(Math.Round(boosted.G * lift), 0, 255),
                    (byte)Math.Clamp(Math.Round(boosted.B * lift), 0, 255));
                finalScale = stripScale;
            }
            return boosted.Scale(finalScale);
        }

        for (int i = 0; i < segments.Length; i++)
            segments[i] = Modulate(segments[i]);

        return Modulate(smoothedScreenColor);
    }

    private static RgbColor PickPanoramaColor(ScreenAnalysisFrame frame, int stripIndex, int totalStrips)
    {
        double t = totalStrips <= 1 ? 0.5 : (double)stripIndex / (totalStrips - 1);
        return t < 0.5
            ? RgbColor.Lerp(frame.LeftColor, frame.CenterColor, t * 2.0)
            : RgbColor.Lerp(frame.CenterColor, frame.RightColor, (t - 0.5) * 2.0);
    }

    private static RgbColor ComputeIcEffectStrip(
        LightEngineState state,
        double stripPhase,
        double elapsedSeconds,
        double stripScale,
        RgbColor[] segments)
    {
        double speed = Math.Clamp(state.EffectSpeed, 0.1, 4.0);
        double t = elapsedSeconds * speed;
        int n = segments.Length;

        switch (state.IcEffect)
        {
            case IcEffectType.Rainbow:
                {
                    for (int i = 0; i < n; i++)
                    {
                        double hue = (t * 60.0 + stripPhase * 180.0 + (double)i / n * 160.0) % 360.0;
                        segments[i] = RgbColor.FromHsv(hue, 1.0, stripScale);
                    }
                    double midHue = (t * 60.0 + stripPhase * 180.0) % 360.0;
                    return RgbColor.FromHsv(midHue, 1.0, stripScale);
                }

            case IcEffectType.NetworkWave:
                {
                    for (int i = 0; i < n; i++)
                    {
                        double pos = stripPhase + ((double)i / n) * 0.45;
                        double wave = 0.5 + 0.5 * Math.Sin((t * 2.4 - pos * 2.2) * Math.PI);
                        double shaped = 0.2 + 0.8 * wave;
                        RgbColor c = RgbColor.Lerp(state.StaticColor, state.SecondaryColor, wave);
                        segments[i] = c.Scale(stripScale * shaped);
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Breathing:
                {
                    double breath = 0.5 + 0.5 * Math.Sin(t * 2.0 - stripPhase * Math.PI * 1.2);
                    double intensity = 0.14 + 0.86 * (breath * breath);
                    RgbColor c = state.StaticColor.Scale(stripScale * intensity);
                    Array.Fill(segments, c);
                    return c;
                }

            case IcEffectType.DualGradient:
                {
                    for (int i = 0; i < n; i++)
                    {
                        double pos = ((double)i / n + stripPhase + t * 0.22) % 1.0;
                        double blend = 0.5 + 0.5 * Math.Sin(pos * Math.PI * 2.0);
                        segments[i] = RgbColor.Lerp(state.StaticColor, state.SecondaryColor, blend).Scale(stripScale);
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Sunset:
                {
                    RgbColor gold = new(255, 190, 60);
                    RgbColor coral = new(255, 92, 65);
                    RgbColor rose = new(215, 45, 125);
                    for (int i = 0; i < n; i++)
                    {
                        double p = (t * 0.22 + stripPhase * 0.65 + (double)i / n * 0.7) % 1.0;
                        RgbColor c = p < 0.33
                            ? RgbColor.Lerp(gold, coral, p / 0.33)
                            : (p < 0.66
                                ? RgbColor.Lerp(coral, rose, (p - 0.33) / 0.33)
                                : RgbColor.Lerp(rose, gold, (p - 0.66) / 0.34));
                        double breath = 0.76 + 0.24 * Math.Sin(t * 1.4 + stripPhase * 3.0 + i * 0.2);
                        segments[i] = c.Scale(stripScale * breath);
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Aurora:
                {
                    RgbColor green = new(16, 255, 160);
                    RgbColor teal = new(0, 180, 255);
                    RgbColor purple = new(140, 70, 255);
                    for (int i = 0; i < n; i++)
                    {
                        double wave1 = 0.5 + 0.5 * Math.Sin(t * 1.1 + (double)i / n * 3.2 + stripPhase * 3.5);
                        double wave2 = 0.5 + 0.5 * Math.Cos(t * 0.7 - (double)i / n * 2.1 + stripPhase * 2.2);
                        RgbColor c = RgbColor.Lerp(green, teal, wave1);
                        c = RgbColor.Lerp(c, purple, wave2 * 0.65);
                        double bright = 0.38 + 0.62 * Math.Max(wave1, wave2);
                        segments[i] = c.Scale(stripScale * bright);
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Cyberpunk:
                {
                    RgbColor pink = new(255, 0, 128);
                    RgbColor cyan = new(0, 240, 255);
                    RgbColor violet = new(138, 43, 226);
                    for (int i = 0; i < n; i++)
                    {
                        double p = (t * 0.45 + stripPhase * 0.8 + (double)i / n * 0.9) % 1.0;
                        RgbColor c = p < 0.33
                            ? RgbColor.Lerp(pink, violet, p / 0.33)
                            : (p < 0.66
                                ? RgbColor.Lerp(violet, cyan, (p - 0.33) / 0.33)
                                : RgbColor.Lerp(cyan, pink, (p - 0.66) / 0.34));
                        double pulse = 0.72 + 0.28 * Math.Sin(t * 3.8 + i * 0.35 + stripPhase * 4.0);
                        segments[i] = c.Scale(stripScale * pulse);
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Fire:
                {
                    for (int i = 0; i < n; i++)
                    {
                        double flicker =
                            0.55 +
                            0.25 * Math.Sin(t * 9.3 + i * 1.7 + stripPhase * 11.0) +
                            0.20 * Math.Sin(t * 17.1 + i * 2.9 + stripPhase * 5.3);
                        flicker = Math.Clamp(flicker, 0.15, 1.0);
                        double hue = 6.0 + flicker * 34.0;
                        segments[i] = RgbColor.FromHsv(hue, 1.0 - flicker * 0.12, stripScale * flicker);
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Ocean:
                {
                    RgbColor deepBlue = new(0, 60, 220);
                    RgbColor aqua = new(0, 220, 255);
                    RgbColor foam = new(140, 255, 245);
                    for (int i = 0; i < n; i++)
                    {
                        double w = 0.5 + 0.5 * Math.Sin(t * 1.5 - (double)i / n * 4.0 + stripPhase * 4.5);
                        RgbColor c = w < 0.7 ? RgbColor.Lerp(deepBlue, aqua, w / 0.7) : RgbColor.Lerp(aqua, foam, (w - 0.7) / 0.3);
                        segments[i] = c.Scale(stripScale * (0.45 + 0.55 * w));
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Sakura:
                {
                    RgbColor pink = new(255, 120, 185);
                    RgbColor blush = new(255, 210, 230);
                    RgbColor lavender = new(195, 145, 255);
                    for (int i = 0; i < n; i++)
                    {
                        double w = 0.5 + 0.5 * Math.Sin(t * 1.2 + (double)i / n * 2.8 + stripPhase * 3.0);
                        RgbColor c = w < 0.5 ? RgbColor.Lerp(pink, blush, w * 2.0) : RgbColor.Lerp(blush, lavender, (w - 0.5) * 2.0);
                        segments[i] = c.Scale(stripScale * (0.62 + 0.38 * w));
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Forest:
                {
                    RgbColor emerald = new(0, 175, 95);
                    RgbColor mint = new(45, 255, 175);
                    RgbColor lime = new(135, 245, 75);
                    for (int i = 0; i < n; i++)
                    {
                        double w = 0.5 + 0.5 * Math.Sin(t * 1.3 + (double)i / n * 3.0 + stripPhase * 4.0);
                        RgbColor c = w < 0.5 ? RgbColor.Lerp(emerald, mint, w * 2.0) : RgbColor.Lerp(mint, lime, (w - 0.5) * 2.0);
                        segments[i] = c.Scale(stripScale * (0.5 + 0.5 * w));
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Pastel:
                {
                    for (int i = 0; i < n; i++)
                    {
                        double hue = (t * 28.0 + stripPhase * 120.0 + (double)i / n * 140.0) % 360.0;
                        segments[i] = RgbColor.FromHsv(hue, 0.42, stripScale * 0.92);
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Comet:
                {
                    double head = (t * 0.55 + stripPhase) % 1.0;
                    for (int i = 0; i < n; i++)
                    {
                        double pos = (double)i / n;
                        double dist = head - pos;
                        if (dist < 0) dist += 1.0;
                        double tail = dist < 0.38 ? Math.Pow(1.0 - dist / 0.38, 2.2) : 0.0;
                        double bright = 0.08 + 0.92 * tail;
                        RgbColor c = RgbColor.Lerp(state.StaticColor, RgbColor.White, Math.Pow(tail, 3.0));
                        segments[i] = c.Scale(stripScale * bright);
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Starlight:
                {
                    RgbColor night = new(22, 30, 80);
                    for (int i = 0; i < n; i++)
                    {
                        double phase = Math.Sin(t * (2.2 + (i % 5) * 0.45) + i * 3.17 + stripPhase * 9.0);
                        double sparkle = phase > 0.72 ? Math.Pow((phase - 0.72) / 0.28, 1.8) : 0.0;
                        RgbColor c = RgbColor.Lerp(night, new RgbColor(225, 245, 255), sparkle);
                        segments[i] = c.Scale(stripScale * (0.35 + 0.65 * sparkle));
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Lava:
                {
                    RgbColor darkRed = new(165, 10, 40);
                    RgbColor orange = new(255, 85, 10);
                    RgbColor amber = new(255, 165, 20);
                    for (int i = 0; i < n; i++)
                    {
                        double w1 = 0.5 + 0.5 * Math.Sin(t * 0.8 + (double)i / n * 4.5 + stripPhase * 5.0);
                        double w2 = 0.5 + 0.5 * Math.Cos(t * 0.5 - (double)i / n * 2.5 + stripPhase * 2.0);
                        double m = Math.Clamp(0.6 * w1 + 0.4 * w2, 0.0, 1.0);
                        RgbColor c = m < 0.55 ? RgbColor.Lerp(darkRed, orange, m / 0.55) : RgbColor.Lerp(orange, amber, (m - 0.55) / 0.45);
                        segments[i] = c.Scale(stripScale * (0.32 + 0.68 * m));
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Kaleidoscope:
                {
                    double half = (n - 1) * 0.5;
                    for (int i = 0; i < n; i++)
                    {
                        double sym = Math.Abs(i - half) / Math.Max(1.0, half);
                        double hue = (t * 85.0 + stripPhase * 150.0 + sym * 260.0) % 360.0;
                        double bright = 0.55 + 0.45 * Math.Sin(t * 3.0 + sym * Math.PI * 3.0);
                        segments[i] = RgbColor.FromHsv(hue, 0.95, stripScale * bright);
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.Plasma:
                {
                    // 3-layer sinusoidal wave interference across vivid neon violet / magenta / cyan
                    RgbColor deepViolet = new(115, 32, 255);
                    RgbColor hotMagenta = new(255, 24, 148);
                    RgbColor electricCyan = new(0, 240, 255);
                    for (int i = 0; i < n; i++)
                    {
                        double p = (double)i / n;
                        double w1 = Math.Sin(p * 6.2 + t * 1.9 + stripPhase * 4.2);
                        double w2 = Math.Sin(p * 11.4 - t * 1.35 + stripPhase * 2.7);
                        double w3 = Math.Cos((p * 4.5 + stripPhase) * 2.1 + t * 0.95);
                        double u = Math.Clamp(0.5 + 0.5 * ((w1 + w2 + w3) / 3.0), 0.0, 1.0);
                        double phaseColor = (u + 0.14 * Math.Sin(t * 0.55 + stripPhase * 2.0) + 1.0) % 1.0;

                        RgbColor c = phaseColor < 0.33
                            ? RgbColor.Lerp(deepViolet, hotMagenta, phaseColor / 0.33)
                            : (phaseColor < 0.66
                                ? RgbColor.Lerp(hotMagenta, electricCyan, (phaseColor - 0.33) / 0.33)
                                : RgbColor.Lerp(electricCyan, deepViolet, (phaseColor - 0.66) / 0.34));

                        double energy = 0.44 + 0.56 * Math.Clamp(0.5 + 0.5 * Math.Sin((w1 - w2) * 1.5), 0.0, 1.0);
                        segments[i] = c.Scale(stripScale * energy);
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.WarmEmbers:
                {
                    // Multi-harmonic organic fireplace ember bed with warm flame tongues and occasional golden sparks
                    RgbColor emberDark = new(115, 20, 4);
                    RgbColor emberRed = new(225, 52, 8);
                    RgbColor flameAmber = new(255, 138, 18);
                    RgbColor sparkGold = new(255, 214, 96);
                    for (int i = 0; i < n; i++)
                    {
                        double bed = 0.5 + 0.5 * Math.Sin(t * 1.2 + i * 0.45 + stripPhase * 3.5);
                        double tongue = 0.5 + 0.5 * Math.Sin(t * 3.7 - i * 1.15 + Math.Sin(t * 0.8 + i * 0.3) * 1.8 + stripPhase * 6.0);
                        double sparkWave = Math.Max(0.0, Math.Sin(t * 5.9 + i * 2.31 + stripPhase * 9.1));
                        double surge = Math.Pow(sparkWave, 6.0);
                        double heat = Math.Clamp(0.26 + 0.32 * bed + 0.30 * tongue + 0.34 * surge, 0.12, 1.0);

                        RgbColor c = heat < 0.38
                            ? RgbColor.Lerp(emberDark, emberRed, heat / 0.38)
                            : (heat < 0.74
                                ? RgbColor.Lerp(emberRed, flameAmber, (heat - 0.38) / 0.36)
                                : RgbColor.Lerp(flameAmber, sparkGold, (heat - 0.74) / 0.26));

                        segments[i] = c.Scale(stripScale * (0.28 + 0.72 * heat));
                    }
                    return AverageColor(segments);
                }

            case IcEffectType.AuroraPulse:
                {
                    // Deep night emerald / cyan / indigo / violet aurora curtain with slow phase-shifted breathing
                    RgbColor nightIndigo = new(24, 30, 112);
                    RgbColor auroraEmerald = new(16, 245, 165);
                    RgbColor auroraCyan = new(0, 198, 255);
                    RgbColor auroraViolet = new(148, 72, 255);
                    double pulse = 0.38 + 0.62 * Math.Pow(0.5 + 0.5 * Math.Sin(t * 0.85 - stripPhase * 1.8), 1.6);

                    for (int i = 0; i < n; i++)
                    {
                        double curtain = 0.5 + 0.5 * Math.Sin(t * 0.62 + (double)i / n * 2.8 + stripPhase * 2.4);
                        double ribbon = 0.5 + 0.5 * Math.Cos(t * 0.44 - (double)i / n * 2.1 + stripPhase * 3.1);

                        RgbColor c = RgbColor.Lerp(nightIndigo, auroraEmerald, curtain * 0.85);
                        c = RgbColor.Lerp(c, auroraCyan, curtain * ribbon * 0.70);
                        c = RgbColor.Lerp(c, auroraViolet, ribbon * 0.55);

                        segments[i] = c.Scale(stripScale * pulse * (0.52 + 0.48 * Math.Max(curtain, ribbon)));
                    }
                    return AverageColor(segments);
                }

            default:
                {
                    RgbColor fallback = state.StaticColor.Scale(stripScale);
                    Array.Fill(segments, fallback);
                    return fallback;
                }
        }
    }

    private RgbColor ComputeStrobeStrip(
        LightEngineState state,
        AudioAnalysisFrame audio,
        int stripIndex,
        int totalStrips,
        double elapsedSeconds,
        double stripScale,
        RgbColor[] segments)
    {
        double requestedHz = Math.Clamp(state.StrobeSpeed, 1.0, 18.0);
        double duty = Math.Clamp(state.StrobeDuty, 0.08, 0.75);

        // Anti-aliasing (Nyquist lock) for real BLE strips:
        // When 2-3 strips share a BLE adapter (~130-220ms broadcast interval), a 15 Hz strobe (66ms period)
        // would alias randomly, leaving strips stuck ON/OFF or skipping strips in NetworkChase!
        // Clamp effective Hz cleanly to what the physical BLE broadcast clock can reproduce without missing edges.
        double hz = requestedHz;
        int bleMs = state.EffectiveBleIntervalMs;
        if (bleMs > 30)
        {
            if (state.StrobeMode == StrobeMode.NetworkChase)
            {
                // Each chase step needs at least 1 full BLE broadcast tick so 0 -> 1 -> 2 never skips a strip
                double maxChaseHz = 1000.0 / (bleMs * 1.15);
                hz = Math.Min(requestedHz, Math.Max(1.0, maxChaseHz));
                if (requestedHz > maxChaseHz * 0.85)
                    duty = Math.Max(duty, 0.70);
            }
            else if (state.StrobeMode is StrobeMode.Police or StrobeMode.DoublePulse)
            {
                // Double-flash sub-pulses need ~4 BLE ticks per full cycle
                double maxDoubleHz = 1000.0 / (bleMs * 2.3);
                hz = Math.Min(requestedHz, Math.Max(1.0, maxDoubleHz));
                duty = Math.Max(duty, 0.50);
            }
            else
            {
                // Standard ON/OFF strobe needs at least 2 BLE ticks per full cycle (1 ON + 1 OFF)
                double maxOnOffHz = 1000.0 / (bleMs * 2.15);
                hz = Math.Min(requestedHz, Math.Max(1.0, maxOnOffHz));
                if (requestedHz >= maxOnOffHz * 0.90)
                    duty = Math.Clamp(duty, 0.45, 0.55);
            }
        }

        double cycle = elapsedSeconds * hz;
        int step = (int)Math.Floor(cycle);
        double phase = cycle - step;
        bool on = phase < duty;

        RgbColor c1 = state.StrobeColor1;
        RgbColor c2 = state.StrobeColor2;
        RgbColor outColor = RgbColor.Black;

        if (state.StrobeMode is StrobeMode.MusicRainbow or StrobeMode.MusicCustomColor)
        {
            double trigger = audio.IsActiveAudio ? Math.Max(audio.KickPulse, audio.BeatPulse * 0.92) : 0.0;
            if (trigger > 0.22)
            {
                double sinceBeat = Math.Max(0.0, elapsedSeconds - _lastBeatElapsedSeconds);
                // When BLE interval is slow (2-3 strips), show a clean synchronized flash on every beat hit instead of sub-aliasing
                bool mOn = bleMs > 90
                    ? (audio.IsBeat || trigger > 0.42 || ((sinceBeat * hz) % 1.0) < Math.Max(duty, 0.55))
                    : ((sinceBeat * hz) - Math.Floor(sinceBeat * hz)) < duty;
                double intensity = stripScale * Math.Clamp(0.45 + 0.55 * trigger, 0.0, 1.0);

                if (mOn)
                {
                    if (state.StrobeMode == StrobeMode.MusicRainbow)
                    {
                        // Keep all strips synchronized in color on every beat flash
                        double baseHue = (elapsedSeconds * 65.0 + _beatHue) % 360.0;
                        outColor = RgbColor.FromHsv(baseHue, 1.0, intensity);
                        for (int i = 0; i < segments.Length; i++)
                        {
                            double segHue = (baseHue + (double)i / segments.Length * 90.0) % 360.0;
                            segments[i] = RgbColor.FromHsv(segHue, 1.0, intensity);
                        }
                        return outColor;
                    }
                    else
                    {
                        outColor = c1.Scale(intensity);
                    }
                }
            }

            Array.Fill(segments, outColor);
            return outColor;
        }

        switch (state.StrobeMode)
        {
            case StrobeMode.ClassicWhite:
                outColor = on ? RgbColor.White.Scale(stripScale) : RgbColor.Black;
                break;

            case StrobeMode.SingleColor:
                outColor = on ? c1.Scale(stripScale) : RgbColor.Black;
                break;

            case StrobeMode.Police:
                {
                    // Alternating Red / Blue (crisp alternating flashes even on 2-3 BLE strips)
                    double pPhase = (elapsedSeconds * hz * 0.5) % 1.0;
                    bool isRedHalf = pPhase < 0.5;
                    double sub = (pPhase % 0.5) / 0.5;
                    bool flash = bleMs > 110
                        ? sub < Math.Max(duty, 0.60)
                        : (sub >= 0.0 && sub < duty * 0.48) || (sub >= 0.32 && sub < 0.32 + duty * 0.48);

                    bool stripSwap = totalStrips > 1 && (stripIndex % 2 == 1);
                    bool showRed = stripSwap ? !isRedHalf : isRedHalf;
                    outColor = flash
                        ? (showRed ? new RgbColor(255, 0, 20) : new RgbColor(0, 80, 255)).Scale(stripScale)
                        : RgbColor.Black;
                    break;
                }

            case StrobeMode.RainbowStrobe:
                // Synchronized rainbow flash across all strips (no chaotic per-strip hue desync!)
                outColor = on ? RgbColor.FromHsv((step * 55.0) % 360.0, 1.0, stripScale) : RgbColor.Black;
                break;

            case StrobeMode.DualNeon:
                outColor = on ? ((step % 2 == 0 ? c1 : c2).Scale(stripScale)) : RgbColor.Black;
                break;

            case StrobeMode.Lightning:
                {
                    // Deterministic pseudo-random thunder bursts with realistic afterglow
                    int slot = (int)Math.Floor(elapsedSeconds * Math.Max(2.0, hz * 0.8));
                    double slotPhase = (elapsedSeconds * Math.Max(2.0, hz * 0.8)) - slot;
                    int hash = Math.Abs((slot * 1103515245 + 12345 + stripIndex * 97) % 1000);
                    if (hash < 240 && slotPhase < 0.55)
                    {
                        double decay = Math.Pow(1.0 - slotPhase / 0.55, 2.6);
                        outColor = RgbColor.Lerp(new RgbColor(135, 195, 255), RgbColor.White, decay).Scale(stripScale * decay);
                    }
                    else if (hash >= 240 && hash < 330 && slotPhase < 0.16)
                    {
                        outColor = RgbColor.White.Scale(stripScale);
                    }
                    else
                    {
                        outColor = RgbColor.Black;
                    }
                    break;
                }

            case StrobeMode.NetworkChase:
                {
                    int activeIdx = step % totalStrips;
                    bool isHit = stripIndex == activeIdx && on;
                    outColor = isHit ? c1.Scale(stripScale) : RgbColor.Black;
                    break;
                }

            case StrobeMode.DoublePulse:
                {
                    double bPhase = (elapsedSeconds * hz * 0.5) % 1.0;
                    bool pulse = (bPhase < duty * 0.42) || (bPhase >= 0.24 && bPhase < 0.24 + duty * 0.42);
                    outColor = pulse ? c1.Scale(stripScale) : RgbColor.Black;
                    break;
                }
        }

        Array.Fill(segments, outColor);
        return outColor;
    }

    private RgbColor ComputeMusicSyncStrip(
        AudioSyncSettings settings,
        AudioAnalysisFrame audio,
        RgbColor baseColor,
        RgbColor peakColor,
        int stripIndex,
        int totalStrips,
        double elapsedSeconds,
        double stripScale,
        RgbColor[] segments)
    {
        double minIdle = Math.Clamp(settings.MinIdleBrightness, 0.0, 0.55);
        bool bassHeavy = settings.FeelPreset == MusicFeelPreset.BassHeavy;
        double rawBeat = Math.Clamp(audio.BeatPulse, 0.0, 1.0);
        double kick = Math.Clamp(audio.KickPulse, 0.0, 1.0);
        double snare = Math.Clamp(audio.SnarePulse, 0.0, 1.0);
        double bass = Math.Clamp(audio.Bass, 0.0, 1.0);
        double beat = bassHeavy ? Math.Clamp(Math.Max(kick, bass * bass * 0.85), 0.0, 1.0) : rawBeat;
        double mid = bassHeavy ? Math.Clamp(audio.Mid * 0.35, 0.0, 1.0) : Math.Clamp(audio.Mid, 0.0, 1.0);
        double high = bassHeavy ? Math.Clamp(audio.High * 0.20, 0.0, 1.0) : Math.Clamp(audio.High, 0.0, 1.0);
        double level = bassHeavy ? Math.Clamp(bass * 0.85 + kick * 0.35, 0.0, 1.0) : Math.Clamp(audio.OverallLevel, 0.0, 1.0);
        // Synchronize all strips together in MusicSync (except NetworkBands which explicitly steps strip-by-strip)
        double stripPhase = 0.0;
        int n = segments.Length;

        switch (settings.Mode)
        {
            // === 7 SMOOTH & PRETTY MUSIC MODES ===

            case MusicSyncMode.SmoothWave:
                {
                    double flow = elapsedSeconds * 0.28 + stripPhase * 0.55;
                    double energy = Math.Clamp(bass * 0.45 + level * 0.35 + beat * 0.25, 0.0, 1.0);
                    double bright = Math.Clamp(Math.Max(minIdle, 0.32 + 0.68 * energy), minIdle, 1.0);
                    if (!audio.IsActiveAudio) bright = Math.Max(minIdle, 0.24);

                    for (int i = 0; i < n; i++)
                    {
                        double w = 0.5 + 0.5 * Math.Sin((flow + (double)i / n * 0.85) * Math.PI * 2.0);
                        double colorBlend = Math.Clamp(w * 0.72 + mid * 0.28, 0.0, 1.0);
                        RgbColor c = RgbColor.Lerp(baseColor, peakColor, colorBlend);
                        double segWave = 0.78 + 0.22 * w;
                        segments[i] = c.Scale(stripScale * bright * segWave);
                    }
                    return AverageColor(segments);
                }

            case MusicSyncMode.WarmLounge:
                {
                    RgbColor amber = new(255, 148, 42);
                    RgbColor sunset = new(255, 78, 80);
                    RgbColor honey = new(255, 210, 118);
                    double sway = 0.5 + 0.5 * Math.Sin(elapsedSeconds * 0.55 + stripPhase * 2.4);
                    double energy = Math.Clamp(bass * 0.4 + level * 0.35 + beat * 0.2, 0.0, 1.0);
                    double bright = audio.IsActiveAudio ? Math.Clamp(Math.Max(minIdle, 0.38 + 0.62 * energy), minIdle, 1.0) : Math.Max(minIdle, 0.28);

                    for (int i = 0; i < n; i++)
                    {
                        double p = (0.5 + 0.5 * Math.Sin(elapsedSeconds * 0.35 + (double)i / n * 2.6 + stripPhase * 3.0)) * 0.65 + sway * 0.35;
                        RgbColor c = p < 0.5 ? RgbColor.Lerp(sunset, amber, p * 2.0) : RgbColor.Lerp(amber, honey, (p - 0.5) * 2.0);
                        segments[i] = c.Scale(stripScale * bright);
                    }
                    return AverageColor(segments);
                }

            case MusicSyncMode.MusicAurora:
                {
                    RgbColor emerald = new(16, 255, 168);
                    RgbColor cyan = new(0, 185, 255);
                    RgbColor violet = new(150, 82, 255);
                    double speedBoost = elapsedSeconds * (0.45 + level * 0.45);
                    double bright = audio.IsActiveAudio ? Math.Clamp(Math.Max(minIdle, 0.34 + 0.46 * level + 0.25 * beat), minIdle, 1.0) : Math.Max(minIdle, 0.25);

                    for (int i = 0; i < n; i++)
                    {
                        double w1 = 0.5 + 0.5 * Math.Sin(speedBoost + (double)i / n * 3.0 + stripPhase * 3.2);
                        double w2 = 0.5 + 0.5 * Math.Cos(speedBoost * 0.65 - (double)i / n * 2.2 + stripPhase * 2.1);
                        RgbColor c = RgbColor.Lerp(emerald, cyan, w1);
                        c = RgbColor.Lerp(c, violet, Math.Clamp(w2 * 0.55 + mid * 0.25, 0.0, 0.85));
                        segments[i] = c.Scale(stripScale * bright * (0.72 + 0.28 * Math.Max(w1, w2)));
                    }
                    return AverageColor(segments);
                }

            case MusicSyncMode.VelvetSpectrum:
                {
                    // Gentle, balanced color blend of Bass / Mid / High without harsh flashing
                    double r = Math.Clamp(0.22 + bass * 0.78, 0.0, 1.0);
                    double g = Math.Clamp(0.18 + mid * 0.72, 0.0, 1.0);
                    double b = Math.Clamp(0.28 + high * 0.72, 0.0, 1.0);
                    double bright = audio.IsActiveAudio ? Math.Clamp(Math.Max(minIdle, 0.35 + 0.65 * level), minIdle, 1.0) : Math.Max(minIdle, 0.22);

                    RgbColor blended = new RgbColor(
                        (byte)Math.Round(r * 255.0),
                        (byte)Math.Round(g * 255.0),
                        (byte)Math.Round(b * 255.0)).Scale(stripScale * bright);

                    for (int i = 0; i < n; i++)
                    {
                        int bandIdx = Math.Clamp((int)((double)i / n * AudioAnalysisFrame.BandCount), 0, AudioAnalysisFrame.BandCount - 1);
                        double e = Math.Max(minIdle, 0.35 + 0.65 * audio.Spectrum32[bandIdx]);
                        double hue = (340.0 - ((double)i / n) * 210.0 + 360.0) % 360.0;
                        segments[i] = RgbColor.FromHsv(hue, 0.82, stripScale * Math.Clamp(e * bright, minIdle, 1.0));
                    }
                    return blended;
                }

            case MusicSyncMode.NeonLounge:
                {
                    RgbColor magenta = new(255, 25, 145);
                    RgbColor purple = new(130, 50, 255);
                    RgbColor cyan = new(0, 232, 255);
                    double energy = Math.Clamp(bass * 0.45 + mid * 0.35 + beat * 0.25, 0.0, 1.0);
                    double bright = audio.IsActiveAudio ? Math.Clamp(Math.Max(minIdle, 0.36 + 0.64 * energy), minIdle, 1.0) : Math.Max(minIdle, 0.26);

                    for (int i = 0; i < n; i++)
                    {
                        double p = (elapsedSeconds * 0.26 + stripPhase * 0.7 + (double)i / n * 0.85) % 1.0;
                        RgbColor c = p < 0.33
                            ? RgbColor.Lerp(magenta, purple, p / 0.33)
                            : (p < 0.66
                                ? RgbColor.Lerp(purple, cyan, (p - 0.33) / 0.33)
                                : RgbColor.Lerp(cyan, magenta, (p - 0.66) / 0.34));
                        segments[i] = c.Scale(stripScale * bright);
                    }
                    return AverageColor(segments);
                }

            case MusicSyncMode.TrackBreathing:
                {
                    double gentleBreath = 0.5 + 0.5 * Math.Sin(elapsedSeconds * 1.1 - stripPhase * 1.8);
                    double energy = audio.IsActiveAudio
                        ? Math.Clamp(0.28 + 0.35 * level + 0.27 * beat + 0.1 * gentleBreath, 0.0, 1.0)
                        : Math.Max(minIdle, 0.20 + 0.18 * gentleBreath);
                    RgbColor c = RgbColor.Lerp(baseColor, peakColor, beat * 0.35).Scale(stripScale * Math.Max(minIdle, energy));
                    Array.Fill(segments, c);
                    return c;
                }

            case MusicSyncMode.SmoothBeatColorGlide:
                {
                    double hue = _glideCurrentHue % 360.0;
                    double bright = audio.IsActiveAudio
                        ? Math.Clamp(Math.Max(minIdle, 0.56 + 0.26 * level + 0.18 * beat), minIdle, 1.0)
                        : Math.Max(minIdle, 0.32);
                    RgbColor primary = RgbColor.FromHsv(hue, 0.92, stripScale * bright);
                    for (int i = 0; i < n; i++)
                    {
                        double segHue = (hue + (double)i / n * 42.0) % 360.0;
                        segments[i] = RgbColor.FromHsv(segHue, 0.90, stripScale * bright);
                    }
                    return primary;
                }

            // === 6 RHYTHMIC & CLUB BEAT MODES ===

            case MusicSyncMode.SoftBeatAccent:
                {
                    double floor = Math.Max(minIdle, 0.34);
                    double bright = audio.IsActiveAudio
                        ? Math.Clamp(floor + (1.0 - floor) * (beat * 0.78 + level * 0.22), floor, 1.0)
                        : floor * 0.75;
                    RgbColor c = RgbColor.Lerp(baseColor, peakColor, beat * 0.65).Scale(stripScale * bright);
                    Array.Fill(segments, c);
                    return c;
                }

            case MusicSyncMode.SpectrumRgb:
                {
                    double dominant = Math.Max(kick, snare);
                    double intensity = minIdle + (1.0 - minIdle) * dominant;
                    double blend = (kick + snare) > 0.01 ? snare / (kick + snare) : 0.0;
                    RgbColor primary = RgbColor.Lerp(baseColor, peakColor, blend).Scale(stripScale * intensity);

                    int midIdx = n / 2;
                    for (int i = 0; i < n; i++)
                    {
                        double segInt = i < midIdx ? (minIdle + (1.0 - minIdle) * kick) : (minIdle + (1.0 - minIdle) * snare);
                        segments[i] = (i < midIdx ? baseColor : peakColor).Scale(stripScale * segInt);
                    }
                    return primary;
                }

            case MusicSyncMode.NetworkBands:
                {
                    if (totalStrips == 1)
                    {
                        double intensity = minIdle + (1.0 - minIdle) * beat;
                        int packetSize = Math.Max(4, n / 4);
                        int startPos = (_beatStepCount * packetSize) % n;
                        RgbColor stripColor = RgbColor.Lerp(baseColor, peakColor, (_beatStepCount % 2) == 0 ? 0.0 : 1.0);
                        for (int i = 0; i < n; i++)
                        {
                            int dist = (i - startPos + n) % n;
                            double segInt = dist < packetSize ? intensity : minIdle * 0.7;
                            segments[i] = stripColor.Scale(stripScale * segInt);
                        }
                        return stripColor.Scale(stripScale * intensity);
                    }

                    bool isActiveStrip = stripIndex == _activeBeatStripIndex;
                    double activeIntensity = isActiveStrip ? (minIdle + (1.0 - minIdle) * beat) : minIdle;
                    RgbColor targetColor = isActiveStrip
                        ? RgbColor.Lerp(baseColor, peakColor, (_activeBeatStripIndex % 2) == 0 ? 0.0 : 1.0)
                        : baseColor;
                    RgbColor resultColor = targetColor.Scale(stripScale * activeIntensity);
                    Array.Fill(segments, resultColor);
                    return resultColor;
                }

            case MusicSyncMode.BeatRainbow:
                {
                    double stripHue = _beatHue % 360.0;
                    double lvl = audio.IsActiveAudio
                        ? Math.Clamp(Math.Max(minIdle + 0.18, beat), 0.0, 1.0)
                        : minIdle;
                    RgbColor primary = RgbColor.FromHsv(stripHue, 1.0, stripScale * lvl);
                    for (int i = 0; i < n; i++)
                    {
                        double segHue = (stripHue + (double)i / n * 48.0) % 360.0;
                        segments[i] = RgbColor.FromHsv(segHue, 0.96, stripScale * Math.Clamp(lvl * (0.8 + 0.2 * beat), minIdle, 1.0));
                    }
                    return primary;
                }

            case MusicSyncMode.BassPulse:
                {
                    double intensity = minIdle + (1.0 - minIdle) * beat;
                    RgbColor primary = RgbColor.Lerp(peakColor.Scale(0.55), baseColor, beat).Scale(stripScale * intensity);
                    double half = (n - 1) * 0.5;
                    for (int i = 0; i < n; i++)
                    {
                        double dist = Math.Abs(i - half) / Math.Max(1.0, half);
                        double reach = beat * 1.15;
                        double segOn = reach >= dist ? 1.0 : Math.Max(0.0, reach - dist + 0.25) / 0.25;
                        double segIntensity = minIdle + (1.0 - minIdle) * (segOn * beat);
                        segments[i] = RgbColor.Lerp(peakColor, baseColor, 1.0 - dist * 0.65).Scale(stripScale * Math.Clamp(segIntensity, minIdle, 1.0));
                    }
                    return primary;
                }

            case MusicSyncMode.DeepBassPump:
                {
                    double subPunch = Math.Clamp(Math.Max(kick, Math.Pow(bass, 1.35)), 0.0, 1.0);
                    double intensity = audio.IsActiveAudio
                        ? Math.Clamp(minIdle + (1.0 - minIdle) * subPunch, minIdle, 1.0)
                        : minIdle * 0.65;
                    RgbColor primary = RgbColor.Lerp(baseColor, peakColor, Math.Pow(subPunch, 1.4)).Scale(stripScale * intensity);
                    double half = (n - 1) * 0.5;
                    for (int i = 0; i < n; i++)
                    {
                        double dist = Math.Abs(i - half) / Math.Max(1.0, half);
                        double wave = Math.Clamp(subPunch * 1.35 - dist * 0.85, 0.0, 1.0);
                        double segInt = Math.Clamp(minIdle + (1.0 - minIdle) * wave, minIdle, 1.0);
                        segments[i] = RgbColor.Lerp(baseColor, peakColor, wave).Scale(stripScale * segInt);
                    }
                    return primary;
                }

            case MusicSyncMode.BeatStrobe:
                {
                    double flash = beat > 0.35 ? beat : 0.0;
                    double idleFloor = minIdle * 0.3;
                    double intensity = flash > 0.0 ? flash : idleFloor;
                    RgbColor c = flash > 0.0
                        ? RgbColor.Lerp(baseColor, RgbColor.White, (flash - 0.35) * 0.5).Scale(stripScale * intensity)
                        : baseColor.Scale(stripScale * idleFloor);
                    Array.Fill(segments, c);
                    return c;
                }

            default:
                {
                    RgbColor fallback = baseColor.Scale(stripScale * Math.Max(minIdle, beat));
                    Array.Fill(segments, fallback);
                    return fallback;
                }
        }
    }

    private static RgbColor AverageColor(RgbColor[] colors)
    {
        if (colors.Length == 0) return RgbColor.Black;
        int r = 0, g = 0, b = 0;
        for (int i = 0; i < colors.Length; i++)
        {
            r += colors[i].R;
            g += colors[i].G;
            b += colors[i].B;
        }
        return new RgbColor((byte)(r / colors.Length), (byte)(g / colors.Length), (byte)(b / colors.Length));
    }
}
