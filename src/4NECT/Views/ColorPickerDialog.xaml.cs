using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using FourNect.Core.Models;
using FourNect.Services;

namespace FourNect.Views;

public partial class ColorPickerDialog : Window
{
    private static readonly string[] QuickPalette =
    {
        "#FFFFFF", "#FF0000", "#FF4500", "#FF9900", "#FACC15", "#A3E635", "#00E676",
        "#00E5FF", "#2563EB", "#6366F1", "#8B5CF6", "#FF0080", "#FB7185", "#FFD296"
    };

    private readonly Action<RgbColor>? _onColorPreview;
    private bool _suppressEvents = true;

    public RgbColor SelectedColor { get; private set; }

    public ColorPickerDialog(string title, RgbColor initialColor, Action<RgbColor>? onColorPreview = null)
    {
        InitializeComponent();
        WpfUiLocalizer.Apply(this);
        DialogTitleText.Text = title.ToUpperInvariant();
        _onColorPreview = onColorPreview;
        SelectedColor = initialColor;

        PickerCanvas.ColorChanged += OnCanvasColorChanged;
        BuildQuickCircles();
        ApplyColor(initialColor, updateCanvas: true, notifyPreview: false);
        _suppressEvents = false;
    }

    private void BuildQuickCircles()
    {
        QuickCirclesPanel.Children.Clear();
        foreach (string hex in QuickPalette)
        {
            var c = RgbColor.FromHexOrDefault(hex, RgbColor.White);
            var ring = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Margin = new Thickness(0, 0, 6, 6),
                BorderThickness = new Thickness(1.5),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)),
                ToolTip = hex
            };
            ring.SetResourceReference(Border.BorderBrushProperty, "BorderHoverBrush");
            ring.MouseLeftButtonUp += (_, _) =>
            {
                ApplyColor(c, updateCanvas: true, notifyPreview: true);
            };
            QuickCirclesPanel.Children.Add(ring);
        }
    }

    private void OnCanvasColorChanged(RgbColor color)
    {
        if (_suppressEvents) return;
        ApplyColor(color, updateCanvas: false, notifyPreview: true);
    }

    private void ApplyColor(RgbColor color, bool updateCanvas, bool notifyPreview)
    {
        _suppressEvents = true;
        SelectedColor = color;
        if (updateCanvas)
            PickerCanvas.SelectedColor = color;

        HexBox.Text = color.ToHex();
        RedSlider.Value = color.R;
        GreenSlider.Value = color.G;
        BlueSlider.Value = color.B;
        RedText.Text = color.R.ToString();
        GreenText.Text = color.G.ToString();
        BlueText.Text = color.B.ToString();
        PreviewCircle.Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        _suppressEvents = false;

        if (notifyPreview)
            _onColorPreview?.Invoke(color);
    }

    private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEvents || RedSlider == null || GreenSlider == null || BlueSlider == null) return;
        if (RgbColor.TryParseHex(HexBox.Text, out var parsed))
        {
            ApplyColor(parsed, updateCanvas: true, notifyPreview: true);
        }
    }

    private void RgbSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || RedSlider == null || GreenSlider == null || BlueSlider == null) return;
        var c = new RgbColor(
            (byte)Math.Round(RedSlider.Value),
            (byte)Math.Round(GreenSlider.Value),
            (byte)Math.Round(BlueSlider.Value));
        ApplyColor(c, updateCanvas: true, notifyPreview: true);
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
