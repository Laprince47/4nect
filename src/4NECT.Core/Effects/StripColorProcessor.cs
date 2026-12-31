using FourNect.Core.Models;

namespace FourNect.Core.Effects;

/// <summary>
/// Per-strip physical LED output processor:
/// 1) dt-aware per-strip Exponential Moving Average (EMA) with smart Strobe bypass.
/// 2) Precomputed Gamma 2.2 LUT (byte[256]) with dark-end floor protection (>=3 -> at least 1)
///    so linear-PWM strips (MELK-OA10, ELK-BLEDOM) transition smoothly through dark shades.
/// </summary>
public sealed class StripColorProcessor
{
    public const int DarkFloorInputThreshold = 3;

    public static readonly byte[] Gamma22Lut = BuildGamma22Lut();

    private readonly Dictionary<string, (double R, double G, double B)> _emaState = new();

    private static byte[] BuildGamma22Lut()
    {
        var lut = new byte[256];
        lut[0] = 0;
        lut[255] = 255;
        for (int i = 1; i < 255; i++)
        {
            int g = (int)Math.Round(Math.Pow(i / 255.0, 2.2) * 255.0);
            if (g == 0 && i >= DarkFloorInputThreshold)
                g = 1;
            lut[i] = (byte)Math.Clamp(g, 0, 255);
        }
        return lut;
    }

    public static byte ApplyGamma22(byte channel) => Gamma22Lut[channel];

    public static RgbColor ApplyGamma22(RgbColor color)
        => new(Gamma22Lut[color.R], Gamma22Lut[color.G], Gamma22Lut[color.B]);

    public void Reset(string? stripId = null)
    {
        if (string.IsNullOrEmpty(stripId))
            _emaState.Clear();
        else
            _emaState.Remove(stripId);
    }

    /// <summary>
    /// Applies dt-aware EMA smoothing for a single strip: alpha = 1 - exp(-dt / tau).
    /// When colorSmoothing == 0.0, returns target immediately with zero lag.
    /// In Strobe mode, sharp flash edges pass through cleanly so flashes never blur into mush.
    /// </summary>
    public RgbColor ApplyEma(
        string stripId,
        RgbColor target,
        double colorSmoothing,
        double deltaSeconds,
        bool isStrobeMode = false)
    {
        double smooth = Math.Clamp(colorSmoothing, 0.0, 1.0);
        if (smooth <= 0.001)
        {
            _emaState[stripId] = (target.R, target.G, target.B);
            return target;
        }

        if (!_emaState.TryGetValue(stripId, out var prev))
        {
            _emaState[stripId] = (target.R, target.G, target.B);
            return target;
        }

        // Smart exception for Strobe mode: never blur crisp ON/OFF strobe edges
        if (isStrobeMode)
        {
            double maxJump = Math.Max(
                Math.Abs(target.R - prev.R),
                Math.Max(Math.Abs(target.G - prev.G), Math.Abs(target.B - prev.B)));

            if (target == RgbColor.Black || maxJump >= 70.0)
            {
                _emaState[stripId] = (target.R, target.G, target.B);
                return target;
            }

            smooth *= 0.12;
        }

        double dt = Math.Clamp(deltaSeconds, 0.001, 0.5);
        double tau = 0.015 + Math.Pow(smooth, 1.65) * 0.45;
        double alpha = Math.Clamp(1.0 - Math.Exp(-dt / tau), 0.01, 1.0);

        double nr = prev.R + (target.R - prev.R) * alpha;
        double ng = prev.G + (target.G - prev.G) * alpha;
        double nb = prev.B + (target.B - prev.B) * alpha;
        _emaState[stripId] = (nr, ng, nb);

        return new RgbColor(
            (byte)Math.Clamp(Math.Round(nr), 0, 255),
            (byte)Math.Clamp(Math.Round(ng), 0, 255),
            (byte)Math.Clamp(Math.Round(nb), 0, 255));
    }

    /// <summary>
    /// Full physical BLE output pipeline for a strip:
    /// per-strip EMA smoothing (perceptual space) -> optional Gamma 2.2 LUT (linear LED PWM).
    /// </summary>
    public RgbColor ProcessForBleOutput(
        string stripId,
        RgbColor target,
        LedStripConfig strip,
        double deltaSeconds,
        bool isStrobeMode)
    {
        RgbColor smoothed = ApplyEma(stripId, target, strip.ColorSmoothing, deltaSeconds, isStrobeMode);
        return strip.GammaCorrectionEnabled ? ApplyGamma22(smoothed) : smoothed;
    }

    public static RgbColor[] ApplyGamma22ToSegments(RgbColor[] segments, bool gammaEnabled)
    {
        if (!gammaEnabled || segments.Length == 0)
            return segments;

        var output = new RgbColor[segments.Length];
        for (int i = 0; i < segments.Length; i++)
            output[i] = ApplyGamma22(segments[i]);
        return output;
    }
}
