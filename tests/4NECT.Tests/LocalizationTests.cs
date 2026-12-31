using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FourNect.Core.Localization;
using FourNect.Core.Models;
using FourNect.Core.Protocols;
using Xunit;

namespace FourNect.Tests;

public sealed class LocalizationTests
{
    [Theory]
    [InlineData("ru-RU", "ru")]
    [InlineData("ru-KZ", "ru")]
    [InlineData("en-US", "en")]
    [InlineData("en-GB", "en")]
    [InlineData("de-DE", "en")]
    [InlineData("fr-FR", "en")]
    [InlineData("es-ES", "en")]
    [InlineData("ja-JP", "en")]
    [InlineData("zh-CN", "en")]
    [InlineData("pl-PL", "en")]
    public void SystemLanguage_FollowsWindowsCulture_RussianForRuAndEnglishForAllOtherCountries(string osCultureName, string expected)
    {
        var osCulture = CultureInfo.GetCultureInfo(osCultureName);
        Assert.Equal(expected, AppLocalizer.ResolveEffectiveCulture(AppLanguage.System, osCulture));
    }

    [Fact]
    public void ExplicitLanguageOverridesSystemCulture_AndLocalizesCoreEnumsAndDrivers()
    {
        var prevLang = AppLocalizer.CurrentLanguage;
        try
        {
            AppLocalizer.SetLanguage(AppLanguage.English, CultureInfo.GetCultureInfo("ru-RU"));
            Assert.True(AppLocalizer.IsEnglish);
            Assert.Equal("Color", ControlMode.StaticColor.ToDisplayName());
            Assert.Equal("Effects", ControlMode.IcEffect.ToDisplayName());
            Assert.Equal("Music", ControlMode.MusicSync.ToDisplayName());
            Assert.Equal("ELK-BLEDOM • Basic RGB", StripDriverRegistry.ElkBledomProfile.GetLocalizedDriverName());
            Assert.Contains("Smooth Road", StripDriverRegistry.MelkSymphonyProfile.BuildCapabilitySummary());
            Assert.Equal("Find strips", AppLocalizer.TranslateExact("Найти ленты"));
            Assert.Equal("Reset BT", AppLocalizer.TranslateExact("Сброс BT"));

            AppLocalizer.SetLanguage(AppLanguage.Russian, CultureInfo.GetCultureInfo("en-US"));
            Assert.True(AppLocalizer.IsRussian);
            Assert.Equal("Цвет", ControlMode.StaticColor.ToDisplayName());
            Assert.Equal("Переливы", ControlMode.IcEffect.ToDisplayName());
            Assert.Equal("Светомузыка", ControlMode.MusicSync.ToDisplayName());
            Assert.Equal("ELK-BLEDOM • Базовый RGB", StripDriverRegistry.ElkBledomProfile.GetLocalizedDriverName());
        }
        finally
        {
            AppLocalizer.SetLanguage(prevLang);
        }
    }

    [Fact]
    public void AppConfig_Language_DefaultsToSystemAndRoundTrips()
    {
        var opts = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };

        // Legacy config without Language property defaults cleanly to AppLanguage.System
        var legacy = JsonSerializer.Deserialize<AppConfig>("{\"Theme\":\"Dark\"}", opts);
        Assert.NotNull(legacy);
        Assert.Equal(AppLanguage.System, legacy!.Language);

        // Round-trip English & Russian
        var cfg = AppConfig.CreateDefault();
        cfg.Language = AppLanguage.English;
        string json = JsonSerializer.Serialize(cfg, opts);
        var loaded = JsonSerializer.Deserialize<AppConfig>(json, opts);
        Assert.NotNull(loaded);
        Assert.Equal(AppLanguage.English, loaded!.Language);
    }
}
