using System.Windows;
using System.Windows.Media;
using FourNect.Core.Models;
using FourNect.Core.Theming;
using Microsoft.Win32;

namespace FourNect.Services;

/// <summary>
/// Integrates 4NECT with Windows 10/11 system theme (AppsUseLightTheme) and DWM AccentColor,
/// subscribing safely to SystemEvents.UserPreferenceChanged with clean disposal.
/// </summary>
public sealed class WindowsThemeService : IDisposable
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmKeyPath = @"Software\Microsoft\Windows\DWM";
    private static readonly RgbColor DefaultFallbackAccent = new(0x7C, 0x3A, 0xED);

    private bool _disposed;

    public event Action? SystemAppearanceChanged;

    public WindowsThemeService()
    {
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public static bool IsWindowsLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, writable: false);
            if (key?.GetValue("AppsUseLightTheme") is int val)
                return val != 0;
        }
        catch
        {
            // Fall back to dark theme if registry access is unavailable
        }
        return false;
    }

    public static bool ResolveEffectiveIsLightTheme(AppTheme theme) => theme switch
    {
        AppTheme.Light => true,
        AppTheme.Dark => false,
        AppTheme.System => IsWindowsLightTheme(),
        _ => false
    };

    public static RgbColor GetWindowsAccentColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(DwmKeyPath, writable: false);
            object? raw = key?.GetValue("AccentColor");
            if (raw is int abgrInt)
                return WindowsAccentPalette.ParseDwmAccentAbgr(abgrInt);
            if (raw is uint abgrUint)
                return WindowsAccentPalette.ParseDwmAccentAbgr(abgrUint);
        }
        catch
        {
            // Fall through to SystemParameters.WindowGlassColor
        }

        try
        {
            Color glass = SystemParameters.WindowGlassColor;
            return new RgbColor(glass.R, glass.G, glass.B);
        }
        catch
        {
            return DefaultFallbackAccent;
        }
    }

    /// <summary>
    /// Overlays contrast-safe Windows accent brushes onto the active theme ResourceDictionary.
    /// </summary>
    public static void ApplyAccentOverrides(ResourceDictionary themeDict, RgbColor rawAccent, bool isLightTheme)
    {
        var p = WindowsAccentPalette.BuildDerivedPalette(rawAccent, isLightTheme);

        static Color ToMediaColor(RgbColor c) => Color.FromRgb(c.R, c.G, c.B);
        static SolidColorBrush MakeBrush(RgbColor c)
        {
            var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        themeDict["CtaBgColor"] = ToMediaColor(p.Accent);
        themeDict["CtaFgColor"] = ToMediaColor(p.OnAccent);
        themeDict["BorderStrongColor"] = ToMediaColor(p.Accent);
        themeDict["AccentIndigoColor"] = ToMediaColor(p.Accent);
        themeDict["AccentBlueColor"] = ToMediaColor(p.Accent);
        themeDict["BeatActiveBgColor"] = ToMediaColor(p.Accent);
        themeDict["BeatActiveBorderColor"] = ToMediaColor(p.Accent);

        var accentBrush = MakeBrush(p.Accent);
        var onAccentBrush = MakeBrush(p.OnAccent);

        themeDict["CtaBgBrush"] = accentBrush;
        themeDict["CtaFgBrush"] = onAccentBrush;
        themeDict["BorderStrongBrush"] = accentBrush;
        themeDict["AccentIndigoBrush"] = accentBrush;
        themeDict["AccentBlueBrush"] = accentBrush;
        themeDict["BeatActiveBgBrush"] = accentBrush;
        themeDict["BeatActiveBorderBrush"] = accentBrush;
        themeDict["AccentGradientBrush"] = accentBrush;

        themeDict["ToggleSwitchOnTrackBrush"] = accentBrush;
        themeDict["ToggleSwitchOnThumbBrush"] = onAccentBrush;

        themeDict["M3PrimaryContainerBrush"] = MakeBrush(p.PrimaryContainer);
        themeDict["M3OnPrimaryContainerBrush"] = MakeBrush(p.OnPrimaryContainer);
        themeDict["M3SecondaryContainerBrush"] = MakeBrush(p.SecondaryContainer);
        themeDict["M3OnSecondaryContainerBrush"] = MakeBrush(p.OnSecondaryContainer);

        themeDict["AudioPillActiveBgBrush"] = MakeBrush(p.AudioPillActiveBg);
        themeDict["AudioPillActiveBorderBrush"] = MakeBrush(p.AudioPillActiveBorder);
        themeDict["AudioPopupItemSelectedBrush"] = MakeBrush(p.AudioPopupItemSelected);

        themeDict["GroupChipActiveBgBrush"] = MakeBrush(p.GroupChipActiveBg);
        themeDict["GroupChipActiveFgBrush"] = MakeBrush(p.GroupChipActiveFg);
        themeDict["ModeCardSelectedBgBrush"] = MakeBrush(p.ModeCardSelectedBg);
        themeDict["CardConnectAccentBgBrush"] = MakeBrush(p.CardConnectAccentBg);
        themeDict["CardConnectAccentFgBrush"] = MakeBrush(p.CardConnectAccentFg);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_disposed) return;
        if (e.Category is UserPreferenceCategory.General
            or UserPreferenceCategory.Color
            or UserPreferenceCategory.VisualStyle
            or UserPreferenceCategory.Desktop)
        {
            SystemAppearanceChanged?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}
