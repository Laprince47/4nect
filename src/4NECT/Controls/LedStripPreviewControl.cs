using System.Windows;
using System.Windows.Media;
using FourNect.Core.Models;

namespace FourNect.Controls;

public sealed class LedStripPreviewControl : FrameworkElement
{
    private readonly record struct LedBrushPair(RadialGradientBrush Halo, SolidColorBrush Core);

    // Bounded UI-thread cache of frozen brushes keyed by 5-bit quantized RGB (eliminates ~5,760 unfrozen allocations/sec)
    private static readonly Dictionary<int, LedBrushPair> BrushCache = new(256);
    private const int MaxBrushCacheEntries = 512;

    private RgbColor[] _segments = Array.Empty<RgbColor>();
    private Brush _pcbBrush = null!;
    private Pen _pcbBorderPen = null!;
    private Brush _offDiodeBrush = null!;

    public bool ShowBorder { get; set; } = true;

    public LedStripPreviewControl()
    {
        Height = 20;
        SetLightTheme(false);
    }

    public void SetLightTheme(bool isLight)
    {
        _pcbBrush = new SolidColorBrush(isLight ? Color.FromRgb(236, 230, 240) : Color.FromRgb(15, 13, 19));
        _pcbBrush.Freeze();

        var borderBrush = new SolidColorBrush(isLight ? Color.FromRgb(202, 196, 208) : Color.FromRgb(73, 69, 79));
        borderBrush.Freeze();
        _pcbBorderPen = new Pen(borderBrush, 1.0);
        _pcbBorderPen.Freeze();

        _offDiodeBrush = new SolidColorBrush(isLight ? Color.FromRgb(202, 196, 208) : Color.FromRgb(54, 52, 59));
        _offDiodeBrush.Freeze();

        InvalidateVisual();
    }

    public void UpdateSegments(RgbColor[] segments)
    {
        if (segments == null)
            return;

        bool changed = _segments.Length != segments.Length;
        if (!changed)
        {
            for (int i = 0; i < segments.Length; i++)
            {
                if (_segments[i] != segments[i])
                {
                    changed = true;
                    break;
                }
            }
        }

        if (!changed)
            return;

        if (_segments.Length != segments.Length)
            _segments = new RgbColor[segments.Length];
        Array.Copy(segments, _segments, segments.Length);
        InvalidateVisual();
    }

    public void UpdateSolid(RgbColor color, int count = 24)
    {
        bool changed = _segments.Length != count;
        if (!changed)
        {
            for (int i = 0; i < count; i++)
            {
                if (_segments[i] != color)
                {
                    changed = true;
                    break;
                }
            }
        }

        if (!changed)
            return;

        if (_segments.Length != count)
            _segments = new RgbColor[count];
        Array.Fill(_segments, color);
        InvalidateVisual();
    }

    private static LedBrushPair GetOrCreateFrozenBrushes(RgbColor c)
    {
        byte qr = c.R >= 248 ? (byte)255 : (byte)(c.R & 0xF8);
        byte qg = c.G >= 248 ? (byte)255 : (byte)(c.G & 0xF8);
        byte qb = c.B >= 248 ? (byte)255 : (byte)(c.B & 0xF8);
        int key = (qr << 16) | (qg << 8) | qb;

        if (BrushCache.TryGetValue(key, out var cached))
            return cached;

        if (BrushCache.Count >= MaxBrushCacheEntries)
            BrushCache.Clear();

        var halo = new RadialGradientBrush(
            Color.FromArgb(145, qr, qg, qb),
            Color.FromArgb(0, qr, qg, qb));
        halo.Freeze();

        var core = new SolidColorBrush(Color.FromRgb(qr, qg, qb));
        core.Freeze();

        var pair = new LedBrushPair(halo, core);
        BrushCache[key] = pair;
        return pair;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 4 || h <= 4) return;

        // PCB base strip (M3 rounded corners; borderless sleek track when ShowBorder=false)
        double radius = ShowBorder ? 10.0 : Math.Max(4.0, (h - 2.0) * 0.5);
        var trackRect = ShowBorder ? new Rect(0, 2, w, h - 4) : new Rect(0, 1, w, h - 2);
        dc.DrawRoundedRectangle(_pcbBrush, ShowBorder ? _pcbBorderPen : null, trackRect, radius, radius);

        int count = _segments.Length > 0 ? _segments.Length : 24;
        double padX = ShowBorder ? 6.0 : 5.0;
        double usableW = Math.Max(1.0, w - padX * 2.0);
        double step = usableW / count;
        double diodeSize = ShowBorder
            ? Math.Clamp(Math.Min(step * 0.62, h - 8.0), 3.0, 9.0)
            : Math.Clamp(Math.Min(step * 0.66, h - 5.0), 3.0, 7.0);
        double cy = h * 0.5;
        double haloRadius = Math.Max(diodeSize * 1.45, 7.5);
        double haloRadiusY = haloRadius * 0.85;

        int lastKey = -1;
        LedBrushPair lastPair = default;

        for (int i = 0; i < count; i++)
        {
            double cx = padX + (i + 0.5) * step;
            RgbColor c = i < _segments.Length ? _segments[i] : RgbColor.Black;
            bool lit = c.R > 4 || c.G > 4 || c.B > 4;

            if (lit)
            {
                int key = (c.R << 16) | (c.G << 8) | c.B;
                if (key != lastKey)
                {
                    lastPair = GetOrCreateFrozenBrushes(c);
                    lastKey = key;
                }

                // Soft radial halo around lit SMD 3535 LED
                dc.DrawEllipse(lastPair.Halo, null, new Point(cx, cy), haloRadius, haloRadiusY);

                // Bright diode core
                dc.DrawRoundedRectangle(
                    lastPair.Core,
                    null,
                    new Rect(cx - diodeSize * 0.5, cy - diodeSize * 0.5, diodeSize, diodeSize),
                    1.6, 1.6);
            }
            else
            {
                dc.DrawRoundedRectangle(
                    _offDiodeBrush,
                    null,
                    new Rect(cx - diodeSize * 0.45, cy - diodeSize * 0.45, diodeSize * 0.9, diodeSize * 0.9),
                    1.4, 1.4);
            }
        }
    }
}
