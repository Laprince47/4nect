using FourNect.Core.Models;

namespace FourNect.Core.Theming;

public sealed record DerivedAccentPalette(
    RgbColor Accent,
    RgbColor OnAccent,
    RgbColor PrimaryContainer,
    RgbColor OnPrimaryContainer,
    RgbColor SecondaryContainer,
    RgbColor OnSecondaryContainer,
    RgbColor AudioPillActiveBg,
    RgbColor AudioPillActiveBorder,
    RgbColor AudioPopupItemSelected,
    RgbColor GroupChipActiveBg,
    RgbColor GroupChipActiveFg,
    RgbColor ModeCardSelectedBg,
    RgbColor CardConnectAccentBg,
    RgbColor CardConnectAccentFg);

/// <summary>
/// Pure, platform-independent Windows DWM accent parsing (0xAABBGGRR),
/// HSL lightness clamping for dark/light readability, and WCAG 2.1 contrast calculation.
/// </summary>
public static class WindowsAccentPalette
{
    public const double DarkThemeMinLightness = 0.65;
    public const double DarkThemeMaxLightness = 0.82;
    public const double LightThemeMinLightness = 0.28;
    public const double LightThemeMaxLightness = 0.48;

    public static readonly RgbColor DarkOnAccent = new(0x11, 0x11, 0x16);
    public static readonly RgbColor LightOnAccent = new(0xFF, 0xFF, 0xFF);

    /// <summary>
    /// Parses HKCU\Software\Microsoft\Windows\DWM\AccentColor DWORD stored in 0xAABBGGRR byte order.
    /// </summary>
    public static RgbColor ParseDwmAccentAbgr(uint abgr)
    {
        byte r = (byte)(abgr & 0xFF);
        byte g = (byte)((abgr >> 8) & 0xFF);
        byte b = (byte)((abgr >> 16) & 0xFF);
        return new RgbColor(r, g, b);
    }

    public static RgbColor ParseDwmAccentAbgr(int abgr)
        => ParseDwmAccentAbgr(unchecked((uint)abgr));

    /// <summary>
    /// Converts RGB (0..255) to HSL: H in [0, 360), S in [0, 1], L in [0, 1].
    /// </summary>
    public static (double H, double S, double L) RgbToHsl(RgbColor color)
    {
        double r = color.R / 255.0;
        double g = color.G / 255.0;
        double b = color.B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) * 0.5;

        double delta = max - min;
        if (delta < 1e-6)
            return (0.0, 0.0, l);

        double s = l > 0.5
            ? delta / (2.0 - max - min)
            : delta / (max + min);

        double h;
        if (Math.Abs(max - r) < 1e-6)
            h = ((g - b) / delta) + (g < b ? 6.0 : 0.0);
        else if (Math.Abs(max - g) < 1e-6)
            h = ((b - r) / delta) + 2.0;
        else
            h = ((r - g) / delta) + 4.0;

        h = (h * 60.0) % 360.0;
        if (h < 0.0) h += 360.0;
        return (h, Math.Clamp(s, 0.0, 1.0), Math.Clamp(l, 0.0, 1.0));
    }

    /// <summary>
    /// Converts HSL (H in [0, 360), S in [0, 1], L in [0, 1]) back to RGB (0..255).
    /// </summary>
    public static RgbColor HslToRgb(double h, double s, double l)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        l = Math.Clamp(l, 0.0, 1.0);

        if (s < 1e-6)
        {
            byte gray = (byte)Math.Clamp(Math.Round(l * 255.0), 0, 255);
            return new RgbColor(gray, gray, gray);
        }

        double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        double p = 2.0 * l - q;
        double hk = h / 360.0;

        static double HueToChannel(double pVal, double qVal, double t)
        {
            if (t < 0.0) t += 1.0;
            if (t > 1.0) t -= 1.0;
            if (t < 1.0 / 6.0) return pVal + (qVal - pVal) * 6.0 * t;
            if (t < 0.5) return qVal;
            if (t < 2.0 / 3.0) return pVal + (qVal - pVal) * (2.0 / 3.0 - t) * 6.0;
            return pVal;
        }

        double r = HueToChannel(p, q, hk + 1.0 / 3.0);
        double g = HueToChannel(p, q, hk);
        double b = HueToChannel(p, q, hk - 1.0 / 3.0);

        return new RgbColor(
            (byte)Math.Clamp(Math.Round(r * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(g * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(b * 255.0), 0, 255));
    }

    /// <summary>
    /// WCAG 2.1 relative luminance in [0, 1].
    /// </summary>
    public static double ComputeRelativeLuminance(RgbColor color)
    {
        static double Linearize(byte ch)
        {
            double s = ch / 255.0;
            return s <= 0.03928
                ? s / 12.92
                : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(color.R)
             + 0.7152 * Linearize(color.G)
             + 0.0722 * Linearize(color.B);
    }

    /// <summary>
    /// WCAG 2.1 contrast ratio in [1, 21].
    /// </summary>
    public static double ComputeContrastRatio(RgbColor a, RgbColor b)
    {
        double la = ComputeRelativeLuminance(a);
        double lb = ComputeRelativeLuminance(b);
        double lighter = Math.Max(la, lb);
        double darker = Math.Min(la, lb);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>
    /// Chooses dark (#111116) or white (#FFFFFF) foreground text/icon color with the highest WCAG contrast ratio.
    /// </summary>
    public static RgbColor ChooseContrastingForeground(RgbColor background)
    {
        double contrastDark = ComputeContrastRatio(background, DarkOnAccent);
        double contrastLight = ComputeContrastRatio(background, LightOnAccent);
        return contrastDark >= contrastLight ? DarkOnAccent : LightOnAccent;
    }

    /// <summary>
    /// Clamps raw Windows accent lightness by HSL so accents glow cleanly on dark theme (L >= 0.65)
    /// and never look washed out on light theme (L <= 0.48), then nudges lightness if needed so
    /// the resulting accent always achieves >= 4.5:1 WCAG AA contrast against its chosen foreground.
    /// </summary>
    public static RgbColor ClampAccentForTheme(RgbColor rawAccent, bool isLightTheme)
    {
        var (h, s, l) = RgbToHsl(rawAccent);
        double tunedS = s < 0.08 ? s : Math.Clamp(s, 0.36, 0.88);
        double tunedL = isLightTheme
            ? Math.Clamp(l, LightThemeMinLightness, LightThemeMaxLightness)
            : Math.Clamp(l, DarkThemeMinLightness, DarkThemeMaxLightness);

        RgbColor candidate = HslToRgb(h, tunedS, tunedL);

        // Guarantee >= 4.5:1 WCAG AA contrast even for mid-luminance greens / cyans / yellows
        for (int step = 0; step < 12; step++)
        {
            RgbColor fg = ChooseContrastingForeground(candidate);
            if (ComputeContrastRatio(candidate, fg) >= 4.5)
                break;

            tunedL = isLightTheme
                ? Math.Max(0.18, tunedL - 0.025)
                : Math.Min(0.90, tunedL + 0.025);
            candidate = HslToRgb(h, tunedS, tunedL);
        }

        return candidate;
    }

    /// <summary>
    /// Builds a complete Material 3-inspired semantic accent token set from a raw Windows accent color.
    /// </summary>
    public static DerivedAccentPalette BuildDerivedPalette(RgbColor rawAccent, bool isLightTheme)
    {
        RgbColor accent = ClampAccentForTheme(rawAccent, isLightTheme);
        RgbColor onAccent = ChooseContrastingForeground(accent);
        var (h, s, _) = RgbToHsl(accent);
        double chroma = s < 0.08 ? s : Math.Clamp(s, 0.32, 0.85);

        if (!isLightTheme)
        {
            RgbColor primaryContainer = HslToRgb(h, chroma * 0.58, 0.28);
            RgbColor onPrimaryContainer = HslToRgb(h, Math.Min(0.75, chroma * 0.65), 0.92);
            RgbColor secondaryContainer = HslToRgb(h, chroma * 0.32, 0.26);
            RgbColor onSecondaryContainer = HslToRgb(h, chroma * 0.40, 0.93);
            RgbColor audioPillBg = HslToRgb(h, chroma * 0.46, 0.21);
            RgbColor audioPillBorder = HslToRgb(h, chroma * 0.78, 0.66);
            RgbColor popupSelected = HslToRgb(h, chroma * 0.42, 0.25);
            RgbColor chipActiveBg = HslToRgb(h, chroma * 0.44, 0.27);
            RgbColor chipActiveFg = HslToRgb(h, Math.Min(0.75, chroma * 0.60), 0.93);
            RgbColor modeSelectedBg = HslToRgb(h, chroma * 0.40, 0.20);
            RgbColor connectBg = HslToRgb(h, chroma * 0.42, 0.22);

            return new DerivedAccentPalette(
                Accent: accent,
                OnAccent: onAccent,
                PrimaryContainer: primaryContainer,
                OnPrimaryContainer: onPrimaryContainer,
                SecondaryContainer: secondaryContainer,
                OnSecondaryContainer: onSecondaryContainer,
                AudioPillActiveBg: audioPillBg,
                AudioPillActiveBorder: audioPillBorder,
                AudioPopupItemSelected: popupSelected,
                GroupChipActiveBg: chipActiveBg,
                GroupChipActiveFg: chipActiveFg,
                ModeCardSelectedBg: modeSelectedBg,
                CardConnectAccentBg: connectBg,
                CardConnectAccentFg: accent);
        }
        else
        {
            RgbColor primaryContainer = HslToRgb(h, chroma * 0.72, 0.90);
            RgbColor onPrimaryContainer = HslToRgb(h, Math.Min(0.85, chroma * 0.75), 0.16);
            RgbColor secondaryContainer = HslToRgb(h, chroma * 0.42, 0.89);
            RgbColor onSecondaryContainer = HslToRgb(h, chroma * 0.45, 0.15);
            RgbColor audioPillBg = HslToRgb(h, chroma * 0.56, 0.92);
            RgbColor audioPillBorder = accent;
            RgbColor popupSelected = HslToRgb(h, chroma * 0.54, 0.89);
            RgbColor chipActiveBg = HslToRgb(h, chroma * 0.56, 0.88);
            RgbColor chipActiveFg = HslToRgb(h, Math.Min(0.85, chroma * 0.72), 0.19);
            RgbColor modeSelectedBg = HslToRgb(h, chroma * 0.48, 0.92);
            RgbColor connectBg = HslToRgb(h, chroma * 0.54, 0.91);
            RgbColor connectFg = HslToRgb(h, chroma * 0.85, 0.36);

            return new DerivedAccentPalette(
                Accent: accent,
                OnAccent: onAccent,
                PrimaryContainer: primaryContainer,
                OnPrimaryContainer: onPrimaryContainer,
                SecondaryContainer: secondaryContainer,
                OnSecondaryContainer: onSecondaryContainer,
                AudioPillActiveBg: audioPillBg,
                AudioPillActiveBorder: audioPillBorder,
                AudioPopupItemSelected: popupSelected,
                GroupChipActiveBg: chipActiveBg,
                GroupChipActiveFg: chipActiveFg,
                ModeCardSelectedBg: modeSelectedBg,
                CardConnectAccentBg: connectBg,
                CardConnectAccentFg: connectFg);
        }
    }
}
