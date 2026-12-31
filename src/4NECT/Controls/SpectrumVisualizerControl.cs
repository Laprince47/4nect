using System.Windows;
using System.Windows.Media;
using FourNect.Core.Audio;
using FourNect.Core.Models;

namespace FourNect.Controls;

public sealed class SpectrumVisualizerControl : FrameworkElement
{
    private readonly float[] _bars = new float[AudioAnalysisFrame.BandCount];
    private readonly float[] _peaks = new float[AudioAnalysisFrame.BandCount];
    private readonly Brush[] _barBrushes = new Brush[AudioAnalysisFrame.BandCount];
    private readonly Brush?[] _darkBeatBrushes = new Brush?[39];
    private readonly Brush?[] _lightBeatBrushes = new Brush?[39];
    private Brush _bgBrush = null!;
    private Brush _gridBrush = null!;
    private Brush _peakBrush = null!;
    private Pen _gridPen = null!;
    private bool _isLightTheme;
    private float _beatFlash;

    public SpectrumVisualizerControl()
    {
        for (int i = 0; i < AudioAnalysisFrame.BandCount; i++)
        {
            double hue = (340.0 - (double)i / AudioAnalysisFrame.BandCount * 220.0 + 360.0) % 360.0;
            RgbColor top = RgbColor.FromHsv(hue, 0.88, 0.98);
            RgbColor bottom = RgbColor.FromHsv(hue, 0.95, 0.56);

            var grad = new LinearGradientBrush(
                Color.FromRgb(top.R, top.G, top.B),
                Color.FromRgb(bottom.R, bottom.G, bottom.B),
                new Point(0.5, 0),
                new Point(0.5, 1));
            grad.Freeze();
            _barBrushes[i] = grad;
        }

        SetLightTheme(false);
    }

    public void SetLightTheme(bool isLight)
    {
        _isLightTheme = isLight;

        _bgBrush = new SolidColorBrush(isLight ? Color.FromRgb(255, 255, 255) : Color.FromRgb(15, 13, 19));
        _bgBrush.Freeze();

        _gridBrush = new SolidColorBrush(isLight ? Color.FromRgb(202, 196, 208) : Color.FromRgb(73, 69, 79));
        _gridBrush.Freeze();

        _gridPen = new Pen(_gridBrush, 1.0);
        _gridPen.Freeze();

        _peakBrush = new SolidColorBrush(isLight ? Color.FromRgb(103, 80, 164) : Color.FromRgb(208, 188, 255));
        _peakBrush.Freeze();

        InvalidateVisual();
    }

    public void UpdateFrame(AudioAnalysisFrame frame)
    {
        bool changed = false;
        for (int i = 0; i < AudioAnalysisFrame.BandCount; i++)
        {
            float v = i < frame.Spectrum32.Length ? Math.Clamp(frame.Spectrum32[i], 0f, 1f) : 0f;
            if (MathF.Abs(v - _bars[i]) > 0.004f)
            {
                _bars[i] = v;
                changed = true;
            }

            float nextPeak = v >= _peaks[i] ? v : Math.Max(0f, _peaks[i] - 0.022f);
            if (MathF.Abs(nextPeak - _peaks[i]) > 0.004f)
            {
                _peaks[i] = nextPeak;
                changed = true;
            }
        }

        float nextBeat = Math.Clamp(frame.BeatIntensity, 0f, 1f);
        if (MathF.Abs(nextBeat - _beatFlash) > 0.01f)
        {
            _beatFlash = nextBeat;
            changed = true;
        }

        if (changed)
            InvalidateVisual();
    }

    private Brush GetBeatBrush(byte alpha)
    {
        var table = _isLightTheme ? _lightBeatBrushes : _darkBeatBrushes;
        var brush = table[alpha];
        if (brush != null)
            return brush;

        var created = new SolidColorBrush(_isLightTheme
            ? Color.FromArgb(alpha, 103, 80, 164)
            : Color.FromArgb(alpha, 208, 188, 255));
        created.Freeze();
        table[alpha] = created;
        return created;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 2 || h <= 2) return;

        var rect = new Rect(0, 0, w, h);
        dc.DrawRoundedRectangle(_bgBrush, _gridPen, rect, 12, 12);

        if (_beatFlash > 0.05f)
        {
            byte a = (byte)Math.Clamp((int)(_beatFlash * 28), 0, 38);
            dc.DrawRoundedRectangle(GetBeatBrush(a), null, rect, 12, 12);
        }

        // Subtle horizontal guide lines
        for (int g = 1; g <= 3; g++)
        {
            double gy = h * g / 4.0;
            dc.DrawLine(_gridPen, new Point(10, gy), new Point(w - 10, gy));
        }

        int count = AudioAnalysisFrame.BandCount;
        double padX = 10.0;
        double padY = 8.0;
        double usableW = Math.Max(1.0, w - padX * 2.0);
        double usableH = Math.Max(1.0, h - padY * 2.0);
        double slot = usableW / count;
        double gap = Math.Max(1.5, slot * 0.22);
        double barW = Math.Max(2.0, slot - gap);

        for (int i = 0; i < count; i++)
        {
            double x = padX + i * slot + gap * 0.5;
            double barH = Math.Max(3.0, _bars[i] * usableH);
            double y = h - padY - barH;

            dc.DrawRoundedRectangle(_barBrushes[i], null, new Rect(x, y, barW, barH), 2, 2);

            if (_peaks[i] > 0.04f)
            {
                double py = h - padY - _peaks[i] * usableH;
                dc.DrawRoundedRectangle(_peakBrush, null, new Rect(x, py - 2.0, barW, 2.0), 1, 1);
            }
        }
    }
}
