using System.Text.Json;
using System.Text.Json.Serialization;
using FourNect.Core.Models;
using FourNect.Core.Theming;
using Xunit;

namespace FourNect.Tests;

public sealed class V030ThemingAndConfigTests
{
    [Theory]
    [InlineData(0xFFD47800u, 0x00, 0x78, 0xD4)] // Windows default blue #0078D4
    [InlineData(0xFF2311E8u, 0xE8, 0x11, 0x23)] // Windows crimson #E81123
    [InlineData(0xFF3E8910u, 0x10, 0x89, 0x3E)] // Windows emerald #10893E
    [InlineData(0xFF00B9FFu, 0xFF, 0xB9, 0x00)] // Windows gold #FFB900
    public void ParseDwmAccentAbgr_ExtractsExactRgbBytes(uint abgr, byte expectedR, byte expectedG, byte expectedB)
    {
        RgbColor fromUint = WindowsAccentPalette.ParseDwmAccentAbgr(abgr);
        RgbColor fromSignedInt = WindowsAccentPalette.ParseDwmAccentAbgr(unchecked((int)abgr));

        Assert.Equal(new RgbColor(expectedR, expectedG, expectedB), fromUint);
        Assert.Equal(fromUint, fromSignedInt);
    }

    [Fact]
    public void ClampAccentForTheme_EnforcesReadabilityBoundsForDarkAndLight()
    {
        // Very dark purple on dark theme must be lifted to >= 0.65 lightness
        var veryDark = new RgbColor(20, 8, 40);
        var darkClamped = WindowsAccentPalette.ClampAccentForTheme(veryDark, isLightTheme: false);
        var (_, _, darkL) = WindowsAccentPalette.RgbToHsl(darkClamped);
        Assert.InRange(darkL, 0.64, 0.83);

        // Very bright pastel cyan on light theme must be darkened to <= 0.48 lightness
        var veryPale = new RgbColor(232, 248, 255);
        var lightClamped = WindowsAccentPalette.ClampAccentForTheme(veryPale, isLightTheme: true);
        var (_, _, lightL) = WindowsAccentPalette.RgbToHsl(lightClamped);
        Assert.InRange(lightL, 0.27, 0.49);
    }

    [Fact]
    public void ChooseContrastingForeground_FollowsWcagRelativeLuminance()
    {
        // Bright yellow / light lavender -> dark foreground (#111116)
        Assert.Equal(WindowsAccentPalette.DarkOnAccent, WindowsAccentPalette.ChooseContrastingForeground(new RgbColor(255, 230, 0)));
        Assert.Equal(WindowsAccentPalette.DarkOnAccent, WindowsAccentPalette.ChooseContrastingForeground(new RgbColor(208, 188, 255)));

        // Deep blue / deep crimson -> white foreground (#FFFFFF)
        Assert.Equal(WindowsAccentPalette.LightOnAccent, WindowsAccentPalette.ChooseContrastingForeground(new RgbColor(0, 90, 158)));
        Assert.Equal(WindowsAccentPalette.LightOnAccent, WindowsAccentPalette.ChooseContrastingForeground(new RgbColor(139, 16, 36)));

        // Pure black vs pure white WCAG contrast ratio must be 21:1
        double bwRatio = WindowsAccentPalette.ComputeContrastRatio(RgbColor.Black, RgbColor.White);
        Assert.InRange(bwRatio, 20.99, 21.01);
    }

    [Fact]
    public void BuildDerivedPalette_GuaranteesWcagContrastAcrossDiverseAccents()
    {
        RgbColor[] accents =
        {
            new(0x00, 0x78, 0xD4), // Windows Blue
            new(0xE8, 0x11, 0x23), // Red
            new(0xFF, 0xB9, 0x00), // Yellow/Gold
            new(0x10, 0x89, 0x3E), // Green
            new(0x88, 0x17, 0x98), // Purple
            new(0x00, 0xB7, 0xC3), // Teal
            new(0x1F, 0x1F, 0x1F), // Near-black gray
            new(0xF0, 0xF0, 0xF0), // Near-white gray
        };

        foreach (bool isLight in new[] { false, true })
        {
            foreach (var raw in accents)
            {
                var palette = WindowsAccentPalette.BuildDerivedPalette(raw, isLight);
                double ratio = WindowsAccentPalette.ComputeContrastRatio(palette.Accent, palette.OnAccent);
                Assert.True(
                    ratio >= 4.5,
                    $"Accent {raw.ToHex()} (isLight={isLight}) produced low contrast {ratio:F2} for {palette.Accent.ToHex()} / {palette.OnAccent.ToHex()}");
            }
        }
    }

    [Fact]
    public void AppConfig_V030Fields_AreBackwardCompatibleAndRoundTripSystemTheme()
    {
        var opts = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };

        // Legacy v0.2.0 JSON missing v0.3.0 optional properties
        const string legacyJson = "{\"Theme\":\"Dark\",\"MasterBrightness\":0.85}";
        var legacy = JsonSerializer.Deserialize<AppConfig>(legacyJson, opts);
        Assert.NotNull(legacy);
        Assert.Equal(AppTheme.Dark, legacy!.Theme);
        Assert.False(legacy.UseWindowsAccent);
        Assert.False(legacy.StartWithWindows);
        Assert.False(legacy.StartMinimizedToTray);

        // Full v0.3.0 round-trip
        var cfg = AppConfig.CreateDefault();
        cfg.Theme = AppTheme.System;
        cfg.UseWindowsAccent = true;
        cfg.StartWithWindows = true;
        cfg.StartMinimizedToTray = true;

        string json = JsonSerializer.Serialize(cfg, opts);
        var loaded = JsonSerializer.Deserialize<AppConfig>(json, opts);
        Assert.NotNull(loaded);
        Assert.Equal(AppTheme.System, loaded!.Theme);
        Assert.True(loaded.UseWindowsAccent);
        Assert.True(loaded.StartWithWindows);
        Assert.True(loaded.StartMinimizedToTray);
    }
}
