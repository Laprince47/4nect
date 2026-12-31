namespace FourNect.Core.Models;

public enum ColorOrder
{
    RGB,
    GRB,
    BRG,
    BGR,
    RBG,
    GBR
}

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public static readonly RgbColor Black = new(0, 0, 0);
    public static readonly RgbColor White = new(255, 255, 255);

    public (byte C1, byte C2, byte C3) ApplyColorOrder(ColorOrder order) => order switch
    {
        ColorOrder.RGB => (R, G, B),
        ColorOrder.GRB => (G, R, B),
        ColorOrder.BRG => (B, R, G),
        ColorOrder.BGR => (B, G, R),
        ColorOrder.RBG => (R, B, G),
        ColorOrder.GBR => (G, B, R),
        _ => (R, G, B)
    };

    public static RgbColor FromHsv(double hueDeg, double saturation, double value)
    {
        double h = hueDeg % 360.0;
        if (h < 0) h += 360.0;
        double s = Math.Clamp(saturation, 0.0, 1.0);
        double v = Math.Clamp(value, 0.0, 1.0);

        if (s <= 0.0001)
        {
            byte gray = (byte)Math.Round(v * 255.0);
            return new RgbColor(gray, gray, gray);
        }

        double c = v * s;
        double sector = h / 60.0;
        double x = c * (1.0 - Math.Abs(sector % 2.0 - 1.0));
        double m = v - c;

        double r1, g1, b1;
        if (sector < 1) { r1 = c; g1 = x; b1 = 0; }
        else if (sector < 2) { r1 = x; g1 = c; b1 = 0; }
        else if (sector < 3) { r1 = 0; g1 = c; b1 = x; }
        else if (sector < 4) { r1 = 0; g1 = x; b1 = c; }
        else if (sector < 5) { r1 = x; g1 = 0; b1 = c; }
        else { r1 = c; g1 = 0; b1 = x; }

        return new RgbColor(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255)
        );
    }

    public (double H, double S, double V) ToHsv()
    {
        double r = R / 255.0;
        double g = G / 255.0;
        double b = B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        double h = 0.0;
        if (delta > 0.00001)
        {
            if (Math.Abs(max - r) < 0.00001)
                h = 60.0 * (((g - b) / delta) % 6.0);
            else if (Math.Abs(max - g) < 0.00001)
                h = 60.0 * (((b - r) / delta) + 2.0);
            else
                h = 60.0 * (((r - g) / delta) + 4.0);

            if (h < 0) h += 360.0;
        }

        double s = max <= 0.00001 ? 0.0 : delta / max;
        double v = max;
        return (h, s, v);
    }

    public static bool TryParseHex(string? hex, out RgbColor color)
    {
        color = Black;
        if (string.IsNullOrWhiteSpace(hex))
            return false;

        string cleaned = hex.Trim();
        if (cleaned.StartsWith('#'))
            cleaned = cleaned[1..];

        if (cleaned.Length == 3)
        {
            cleaned = string.Create(6, cleaned, static (span, src) =>
            {
                span[0] = src[0];
                span[1] = src[0];
                span[2] = src[1];
                span[3] = src[1];
                span[4] = src[2];
                span[5] = src[2];
            });
        }

        if (cleaned.Length != 6)
            return false;

        if (!byte.TryParse(cleaned.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte r) ||
            !byte.TryParse(cleaned.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g) ||
            !byte.TryParse(cleaned.AsSpan(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
        {
            return false;
        }

        color = new RgbColor(r, g, b);
        return true;
    }

    public static RgbColor FromHexOrDefault(string? hex, RgbColor fallback)
        => TryParseHex(hex, out RgbColor c) ? c : fallback;

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public RgbColor Scale(double factor)
    {
        double f = Math.Clamp(factor, 0.0, 1.0);
        return new RgbColor(
            (byte)Math.Clamp(Math.Round(R * f), 0, 255),
            (byte)Math.Clamp(Math.Round(G * f), 0, 255),
            (byte)Math.Clamp(Math.Round(B * f), 0, 255)
        );
    }

    public static RgbColor Lerp(RgbColor a, RgbColor b, double t)
    {
        double k = Math.Clamp(t, 0.0, 1.0);
        return new RgbColor(
            (byte)Math.Clamp(Math.Round(a.R + (b.R - a.R) * k), 0, 255),
            (byte)Math.Clamp(Math.Round(a.G + (b.G - a.G) * k), 0, 255),
            (byte)Math.Clamp(Math.Round(a.B + (b.B - a.B) * k), 0, 255)
        );
    }

    public RgbColor ApplyGamma(double gamma = 1.8)
    {
        if (gamma <= 0.01) return this;
        double g = gamma;
        return new RgbColor(
            (byte)Math.Clamp(Math.Round(Math.Pow(R / 255.0, g) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(Math.Pow(G / 255.0, g) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(Math.Pow(B / 255.0, g) * 255.0), 0, 255)
        );
    }
}
