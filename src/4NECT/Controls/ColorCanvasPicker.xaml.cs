using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FourNect.Core.Models;

namespace FourNect.Controls;

public partial class ColorCanvasPicker : UserControl
{
    private double _hue = 265.0;
    private double _sat = 0.75;
    private double _val = 0.93;
    private bool _draggingSv;
    private bool _draggingHue;
    private bool _suppressEvent;

    public event Action<RgbColor>? ColorChanged;

    public ColorCanvasPicker()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateVisuals();
    }

    public RgbColor SelectedColor
    {
        get => RgbColor.FromHsv(_hue, _sat, _val);
        set
        {
            var (h, s, v) = value.ToHsv();
            if (s > 0.01) _hue = h;
            _sat = s;
            _val = v;
            _suppressEvent = true;
            UpdateVisuals();
            _suppressEvent = false;
        }
    }

    private void Surface_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateVisuals();

    private void SvSurface_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingSv = true;
        SvSurface.CaptureMouse();
        UpdateSvFromPoint(e.GetPosition(SvSurface));
    }

    private void SvSurface_MouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingSv)
            UpdateSvFromPoint(e.GetPosition(SvSurface));
    }

    private void SvSurface_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingSv)
        {
            _draggingSv = false;
            SvSurface.ReleaseMouseCapture();
        }
    }

    private void HueSurface_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingHue = true;
        HueSurface.CaptureMouse();
        UpdateHueFromPoint(e.GetPosition(HueSurface));
    }

    private void HueSurface_MouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingHue)
            UpdateHueFromPoint(e.GetPosition(HueSurface));
    }

    private void HueSurface_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingHue)
        {
            _draggingHue = false;
            HueSurface.ReleaseMouseCapture();
        }
    }

    private void UpdateSvFromPoint(Point p)
    {
        double w = Math.Max(1.0, SvSurface.ActualWidth);
        double h = Math.Max(1.0, SvSurface.ActualHeight);
        _sat = Math.Clamp(p.X / w, 0.0, 1.0);
        _val = Math.Clamp(1.0 - p.Y / h, 0.0, 1.0);
        UpdateVisuals();
        if (!_suppressEvent)
            ColorChanged?.Invoke(SelectedColor);
    }

    private void UpdateHueFromPoint(Point p)
    {
        double w = Math.Max(1.0, HueSurface.ActualWidth);
        _hue = Math.Clamp(p.X / w, 0.0, 0.9999) * 360.0;
        UpdateVisuals();
        if (!_suppressEvent)
            ColorChanged?.Invoke(SelectedColor);
    }

    private void UpdateVisuals()
    {
        var pureHue = RgbColor.FromHsv(_hue, 1.0, 1.0);
        SvSurface.Background = new SolidColorBrush(Color.FromRgb(pureHue.R, pureHue.G, pureHue.B));

        var cur = SelectedColor;
        SvThumb.Background = new SolidColorBrush(Color.FromRgb(cur.R, cur.G, cur.B));

        double svW = SvSurface.ActualWidth;
        double svH = SvSurface.ActualHeight;
        if (svW > 0 && svH > 0)
        {
            Canvas.SetLeft(SvThumb, _sat * svW - SvThumb.Width / 2.0);
            Canvas.SetTop(SvThumb, (1.0 - _val) * svH - SvThumb.Height / 2.0);
        }

        double hueW = HueSurface.ActualWidth;
        if (hueW > 0)
        {
            double x = Math.Clamp((_hue / 360.0) * hueW - HueThumb.Width / 2.0, 0, Math.Max(0, hueW - HueThumb.Width));
            Canvas.SetLeft(HueThumb, x);
            Canvas.SetTop(HueThumb, 0);
        }
    }
}
