using FourNect.Core.Effects;
using FourNect.Core.Localization;
using FourNect.Core.Models;

namespace FourNect.Core.Protocols;

public sealed record SymphonyHardwareEffect(string Category, string Name, byte ModeIndex);

public sealed record SymphonyRoadPreset(
    string Name,
    string Description,
    byte ModeIndex,
    bool IsSceneDiyFlow = false,
    byte RecommendedSpeed = 60,
    string? NameEn = null,
    string? DescriptionEn = null)
{
    public string DisplayName => AppLocalizer.Pick(Name, NameEn ?? Name);
    public string DisplayDescription => AppLocalizer.Pick(Description, DescriptionEn ?? Description);
}

/// <summary>
/// Dedicated BLE protocol for MELK-OA10 / MELK-OA21 / MELK-OF21 / MELK-OC10 / MELK-OF10 / MELK-OG10
/// (Lotus Lamp X Symphony RGBIC controllers, Service 0xFFF0, Write Characteristic 0xFFF3).
/// Supports verified 9-byte commands, 234 built-in Symphony IC animations (0..233),
/// and multi-color Scene DIY frames (7E 32 / 7E 33 / 7E 34 with 16-bit big-endian checksum).
/// </summary>
public sealed class MelkSymphonyProtocol : ILedProtocol
{
    public const byte MaxSymphonyMode = 233;
    public const byte SceneDiyModeStatic = 0x00;
    public const byte SceneDiyModeFlow = 0x03;

    public static readonly Guid PrimaryServiceUuid = LedProtocolHelpers.MakeBluetoothGuid(0xFFF0);
    public static readonly Guid PrimaryWriteCharUuid = LedProtocolHelpers.MakeBluetoothGuid(0xFFF3);

    public static readonly IReadOnlyList<string> NamePrefixes = new[]
    {
        "MELK-OA10",
        "MELK-OA21",
        "MELK-OF21",
        "MELK-OC10",
        "MELK-OF10",
        "MELK-OG10"
    };

    /// <summary>
    /// Curated edge-to-edge ultra-smooth onboard road/flow presets specifically tailored for MELK-OA10 Symphony chips.
    /// </summary>
    public static readonly IReadOnlyList<SymphonyRoadPreset> CuratedRoadPresets = new[]
    {
        new SymphonyRoadPreset("Плавная дорога (свои цвета)", "Непрерывное течение вашего многоцветного градиента от края к краю (DIY Flow)", 0, IsSceneDiyFlow: true, RecommendedSpeed: 55, NameEn: "Smooth Road (Custom Colors)", DescriptionEn: "Continuous edge-to-edge multi-color gradient flow directly on chip (DIY Flow)"),
        new SymphonyRoadPreset("Раскрытие шторкой", "Плавное раскрытие цвета от центра к краям ленты (Curtain #57)", 57, RecommendedSpeed: 62, NameEn: "Curtain Open", DescriptionEn: "Smooth color curtain opening from center to edges (Curtain #57)"),
        new SymphonyRoadPreset("Бегущая вода", "Шёлковый поток цвета вдоль всей ленты (Water #45)", 45, RecommendedSpeed: 60, NameEn: "Flowing Water", DescriptionEn: "Silky color stream flowing along the strip (Water #45)"),
        new SymphonyRoadPreset("Комета с мягким хвостом", "Яркая комета с плавно затухающим шлейфом (Tail #23)", 23, RecommendedSpeed: 64, NameEn: "Soft-Tail Comet", DescriptionEn: "Bright comet with a smooth trailing tail (Tail #23)"),
        new SymphonyRoadPreset("Плавный поток (Flow)", "Мягкие перетекающие волны от конца к концу (Flow #143)", 143, RecommendedSpeed: 55, NameEn: "Smooth Flow", DescriptionEn: "Soft overlapping waves flowing end to end (Flow #143)"),
        new SymphonyRoadPreset("Наполнение от конца к концу", "Плавное пошаговое наполнение ленты светом (Stacking #226)", 226, RecommendedSpeed: 58, NameEn: "Edge-to-Edge Stacking", DescriptionEn: "Smooth progressive filling from one end to the other (Stacking #226)")
    };

    public static string GetLocalizedCategoryName(string categoryRu) => categoryRu switch
    {
        "Все" => AppLocalizer.Pick("Все", "All"),
        "Авто и базовые" => AppLocalizer.Pick("Авто и базовые", "Auto & Basic"),
        "Переходы" => AppLocalizer.Pick("Переходы", "Transitions"),
        "Кометы и хвосты" => AppLocalizer.Pick("Кометы и хвосты", "Comets & Tails"),
        "Бегущая вода" => AppLocalizer.Pick("Бегущая вода", "Flowing Water"),
        "Шторки" => AppLocalizer.Pick("Шторки", "Curtains"),
        "Бегущие" => AppLocalizer.Pick("Бегущие", "Running"),
        "Потоки и дыхание" => AppLocalizer.Pick("Потоки и дыхание", "Flow & Breathing"),
        "Накопление" => AppLocalizer.Pick("Накопление", "Stacking"),
        _ => categoryRu
    };

    private static readonly Guid[] Services =
    {
        PrimaryServiceUuid,
        ElkBledomProtocol.LotusCustomService1,
        ElkBledomProtocol.LotusCustomService2
    };

    private static readonly Guid[] WriteChars =
    {
        PrimaryWriteCharUuid,
        LedProtocolHelpers.MakeBluetoothGuid(0xFFF4),
        ElkBledomProtocol.LotusCustomChar1,
        ElkBledomProtocol.LotusCustomChar2
    };

    public static readonly IReadOnlyList<string> Categories = new[]
    {
        "Все",
        "Авто и базовые",
        "Переходы",
        "Кометы и хвосты",
        "Бегущая вода",
        "Шторки",
        "Бегущие",
        "Потоки и дыхание",
        "Накопление"
    };

    public static readonly IReadOnlyList<SymphonyHardwareEffect> SymphonyCatalog = new[]
    {
        // Авто и базовые (0, 1, 77–88, 181–212)
        new SymphonyHardwareEffect("Авто и базовые", "Авто-цикл всех режимов", 0),
        new SymphonyHardwareEffect("Авто и базовые", "Магический перелив", 1),
        new SymphonyHardwareEffect("Авто и базовые", "Красный бегущий огонь", 77),
        new SymphonyHardwareEffect("Авто и базовые", "Синий бегущий огонь", 79),
        new SymphonyHardwareEffect("Авто и базовые", "Радужный бегущий огонь", 83),
        new SymphonyHardwareEffect("Авто и базовые", "7-цветный Marquee", 88),
        new SymphonyHardwareEffect("Авто и базовые", "Marquee красный", 181),
        new SymphonyHardwareEffect("Авто и базовые", "Marquee циан-розовый", 195),
        new SymphonyHardwareEffect("Авто и базовые", "Marquee радуга", 205),
        new SymphonyHardwareEffect("Авто и базовые", "Неоновый Marquee", 212),

        // Переходы (Trans, 3–22)
        new SymphonyHardwareEffect("Переходы", "Свет и тень (тёплый)", 3),
        new SymphonyHardwareEffect("Переходы", "Зелёно-бирюзовый переход", 6),
        new SymphonyHardwareEffect("Переходы", "Сине-фиолетовый переход", 10),
        new SymphonyHardwareEffect("Переходы", "Закатный переход", 14),
        new SymphonyHardwareEffect("Переходы", "Радужный свет и тень", 18),
        new SymphonyHardwareEffect("Переходы", "7-цветный переход", 22),

        // Кометы и хвосты (Tail, 23–38)
        new SymphonyHardwareEffect("Кометы и хвосты", "Радужный хвост", 23),
        new SymphonyHardwareEffect("Кометы и хвосты", "Красная комета", 25),
        new SymphonyHardwareEffect("Кометы и хвосты", "Зелёная комета", 27),
        new SymphonyHardwareEffect("Кометы и хвосты", "Синяя комета", 29),
        new SymphonyHardwareEffect("Кометы и хвосты", "Пурпурная комета", 32),
        new SymphonyHardwareEffect("Кометы и хвосты", "Циан комета", 35),
        new SymphonyHardwareEffect("Кометы и хвосты", "Двойной неоновый хвост", 38),

        // Бегущая вода (Water, 39–56)
        new SymphonyHardwareEffect("Бегущая вода", "Радужная вода", 39),
        new SymphonyHardwareEffect("Бегущая вода", "Синяя волна", 42),
        new SymphonyHardwareEffect("Бегущая вода", "Красно-зелёная вода", 45),
        new SymphonyHardwareEffect("Бегущая вода", "Обратная вода", 48),
        new SymphonyHardwareEffect("Бегущая вода", "Бирюзовый поток", 51),
        new SymphonyHardwareEffect("Бегущая вода", "7-цветная река", 56),

        // Шторки (Curtain, 57–76)
        new SymphonyHardwareEffect("Шторки", "Раскрытие от центра (радуга)", 57),
        new SymphonyHardwareEffect("Шторки", "Красная шторка", 60),
        new SymphonyHardwareEffect("Шторки", "Синяя шторка", 64),
        new SymphonyHardwareEffect("Шторки", "Схлопывание к центру", 68),
        new SymphonyHardwareEffect("Шторки", "Двойная шторка", 72),
        new SymphonyHardwareEffect("Шторки", "7-цветная шторка", 76),

        // Бегущие вперёд / назад (Run, 89–142)
        new SymphonyHardwareEffect("Бегущие", "Радуга вперёд", 89),
        new SymphonyHardwareEffect("Бегущие", "Красно-синий вперёд", 96),
        new SymphonyHardwareEffect("Бегущие", "Неон вперёд", 108),
        new SymphonyHardwareEffect("Бегущие", "Радуга назад", 120),
        new SymphonyHardwareEffect("Бегущие", "Фиолетовый назад", 130),
        new SymphonyHardwareEffect("Бегущие", "7-цветный циан назад", 138),
        new SymphonyHardwareEffect("Бегущие", "Встречный бег", 142),

        // Потоки и дыхание (Flow, 143–166)
        new SymphonyHardwareEffect("Потоки и дыхание", "Белый-Красный-Белый поток", 143),
        new SymphonyHardwareEffect("Потоки и дыхание", "Зелёно-белый поток", 148),
        new SymphonyHardwareEffect("Потоки и дыхание", "Сине-белый поток", 152),
        new SymphonyHardwareEffect("Потоки и дыхание", "Неоновое дыхание", 158),
        new SymphonyHardwareEffect("Потоки и дыхание", "7-цветный поток", 162),
        new SymphonyHardwareEffect("Потоки и дыхание", "Глубокий ночной поток", 166),

        // Накопление (Stacking, 213–233)
        new SymphonyHardwareEffect("Накопление", "Радужное накопление", 213),
        new SymphonyHardwareEffect("Накопление", "Красное накопление", 218),
        new SymphonyHardwareEffect("Накопление", "Зелёное накопление", 222),
        new SymphonyHardwareEffect("Накопление", "Синее накопление", 226),
        new SymphonyHardwareEffect("Накопление", "Пурпурное накопление", 230),
        new SymphonyHardwareEffect("Накопление", "7-цветное накопление", 233)
    };

    private static readonly IReadOnlyList<HardwareIcMode> FlatModes = SymphonyCatalog
        .Select(e => new HardwareIcMode($"#{e.ModeIndex} {e.Name}", e.ModeIndex))
        .ToArray();

    public StripProtocol ProtocolId => StripProtocol.MelkSymphony;
    public string DisplayName => "MELK-OA10 / Symphony RGBIC (Lotus Lamp X)";
    public IReadOnlyList<Guid> ServiceUuids => Services;
    public IReadOnlyList<Guid> WriteCharacteristicUuids => WriteChars;
    public BleWriteMode PreferredWriteMode => BleWriteMode.WriteWithoutResponse;
    public int KeepAliveIntervalMs => 7500;

    public static bool MatchesName(string? deviceName)
    {
        string upper = LedProtocolHelpers.NormalizeUpperName(deviceName);
        if (string.IsNullOrEmpty(upper))
            return false;

        foreach (var prefix in NamePrefixes)
        {
            if (upper.StartsWith(prefix, StringComparison.Ordinal) ||
                upper.Contains(prefix, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public bool CanHandle(string? deviceName, IReadOnlyCollection<Guid> serviceUuids)
        => MatchesName(deviceName);

    public bool MatchesGatt(IReadOnlyCollection<Guid> serviceUuids, IReadOnlyCollection<Guid> characteristicUuids)
        => characteristicUuids.Contains(PrimaryWriteCharUuid) ||
           characteristicUuids.Contains(ElkBledomProtocol.LotusCustomChar1) ||
           characteristicUuids.Contains(ElkBledomProtocol.LotusCustomChar2);

    public GattChannelCandidate? SelectWriteCharacteristic(IReadOnlyList<GattChannelCandidate> candidates)
        => LedProtocolHelpers.SelectByUuidLists(candidates, WriteChars, Services);

    public byte[][] GetInitPackets() => Array.Empty<byte[]>();

    public byte[][] BuildPowerPacket(bool isOn) => isOn
        ? new[] { new byte[] { 0x7E, 0x07, 0x04, 0xFF, 0x00, 0x01, 0x02, 0x01, 0xEF } }
        : new[] { new byte[] { 0x7E, 0x07, 0x04, 0x00, 0x00, 0x00, 0x02, 0x01, 0xEF } };

    public byte[] BuildColorPacket(byte r, byte g, byte b, byte brightness = 255)
    {
        var (cr, cg, cb) = LedProtocolHelpers.ScaleRgbByBrightness(r, g, b, brightness);
        return new byte[] { 0x7E, 0x07, 0x05, 0x03, cr, cg, cb, 0x10, 0xEF };
    }

    public byte[] BuildBrightnessPacket(byte percent0To100)
    {
        byte bri = Math.Clamp(percent0To100, (byte)0, (byte)100);
        return new byte[] { 0x7E, 0x07, 0x01, bri, 0xFF, 0xFF, 0xFF, 0x00, 0xEF };
    }

    public byte[] BuildEffectPacket(byte modeIndex, byte speed0To100 = 80, byte brightness0To100 = 100, byte effectLength = 50)
    {
        byte mode = Math.Clamp(modeIndex, (byte)0, MaxSymphonyMode);
        return new byte[] { 0x7E, 0x07, 0x03, mode, 0x06, 0xFF, 0xFF, 0x00, 0xEF };
    }

    public byte[] BuildSpeedPacket(byte speed0To100)
    {
        byte spd = Math.Clamp(speed0To100, (byte)0, (byte)100);
        // Critical MELK-Ox quirk: speed command uses length byte 0x04 (not 0x07)
        return new byte[] { 0x7E, 0x04, 0x02, spd, 0xFF, 0xFF, 0xFF, 0x00, 0xEF };
    }

    public byte[] BuildEffectLengthPacket(ushort ledCount) => Array.Empty<byte>();

    /// <summary>
    /// Builds the complete 3-packet Symphony hardware effect launch sequence (effect + speed + brightness)
    /// to be sent with ~35 ms inter-packet spacing via SendRawPacketsAsync.
    /// </summary>
    public byte[][] BuildEffectSequencePackets(byte modeIndex, byte speed0To100, byte brightness0To100) => new[]
    {
        BuildEffectPacket(modeIndex),
        BuildSpeedPacket(speed0To100),
        BuildBrightnessPacket(brightness0To100)
    };

    /// <summary>
    /// Smoothly expands 2..N anchor colors into 6..12 interpolated control points so long MELK-OA10 strips
    /// render a silky edge-to-edge road gradient without harsh color seams.
    /// </summary>
    public static RgbColor[] GenerateSmoothGradientPalette(
        IReadOnlyList<RgbColor> keyColors,
        int targetPoints = 10,
        bool seamlessLoop = true)
    {
        if (keyColors == null || keyColors.Count == 0)
            return Array.Empty<RgbColor>();

        int points = Math.Clamp(targetPoints, 6, 12);
        if (keyColors.Count == 1)
            return Enumerable.Repeat(keyColors[0], points).ToArray();

        var result = new RgbColor[points];
        int segments = seamlessLoop ? keyColors.Count : keyColors.Count - 1;

        for (int i = 0; i < points; i++)
        {
            double u = seamlessLoop
                ? (double)i / points * segments
                : (double)i / Math.Max(1, points - 1) * segments;

            int idxA = (int)Math.Floor(u) % keyColors.Count;
            int idxB = seamlessLoop
                ? (idxA + 1) % keyColors.Count
                : Math.Min(idxA + 1, keyColors.Count - 1);

            double frac = u - Math.Floor(u);
            // Smooth cosine interpolation for ultra-silky transitions along long LED strips
            double smoothFrac = 0.5 - 0.5 * Math.Cos(frac * Math.PI);
            result[i] = RgbColor.Lerp(keyColors[idxA], keyColors[idxB], smoothFrac);
        }

        return result;
    }

    /// <summary>
    /// High-level helper for MELK-OA10 hardware "Road Flow" (mode 0x03) or Static Multi-Color Gradient (mode 0x00)
    /// with automatic smooth palette expansion (6..12 points), brightness pre-multiplication, and optional Gamma 2.2.
    /// </summary>
    public static byte[][] BuildSceneDiyFlowPackets(
        IReadOnlyList<RgbColor> keyColors,
        bool flowMode = true,
        bool gradient = true,
        byte speed = 55,
        double brightnessScale = 1.0,
        bool applyGamma = true,
        ColorOrder colorOrder = ColorOrder.RGB,
        int targetPoints = 10)
    {
        if (keyColors == null || keyColors.Count == 0)
            return Array.Empty<byte[]>();

        IReadOnlyList<RgbColor> expanded = gradient
            ? GenerateSmoothGradientPalette(keyColors, targetPoints, seamlessLoop: flowMode)
            : keyColors;

        byte mode = flowMode ? SceneDiyModeFlow : SceneDiyModeStatic;
        return BuildSceneDiyPackets(expanded, mode, gradient, speed, brightnessScale, applyGamma, colorOrder);
    }

    public byte[]? BuildKeepAlivePacket() => null;

    public IReadOnlyList<HardwareIcMode> GetHardwareModes() => FlatModes;

    public static IReadOnlyList<SymphonyHardwareEffect> GetEffectsByCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category) || string.Equals(category, "Все", StringComparison.OrdinalIgnoreCase))
            return SymphonyCatalog;

        return SymphonyCatalog
            .Where(e => string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    /// <summary>
    /// Builds the full MELK-OA10 Scene DIY multi-color packet sequence:
    ///   1) Setup: 7E 07 37 countLo countHi countLo 01 00 EF (NOT included in checksum)
    ///   2) Start: 7E 32 lenLo lenHi csumHi csumLo FF FF EF (16-bit big-endian sum of Start(0,0) + Color frames + End)
    ///   3) Color pairs (1-based pairIdx): 7E 33 R1 G1 B1 R2 G2 B2 pairIdx (odd trailing slot filled with FF FF FF)
    ///   4) End: 7E 34 mode gradient speed FF FF FF EF (mode 0x00=static/gradient, 0x03=flowing on chip)
    /// Pre-multiplies RGB by brightnessScale (and optional Gamma 2.2) because MELK-Ox hardware ignores
    /// separate brightness commands during Scene DIY playback.
    /// </summary>
    public static byte[][] BuildSceneDiyPackets(
        IReadOnlyList<RgbColor> colors,
        byte mode = 0x00,
        bool gradient = true,
        byte speed = 50,
        double brightnessScale = 1.0,
        bool applyGamma = true,
        ColorOrder colorOrder = ColorOrder.RGB)
    {
        if (colors == null || colors.Count == 0)
            return Array.Empty<byte[]>();

        int count = Math.Min(colors.Count, 510);
        double scale = Math.Clamp(brightnessScale, 0.0, 1.0);

        var processed = new RgbColor[count];
        for (int i = 0; i < count; i++)
        {
            RgbColor scaled = scale >= 0.999 ? colors[i] : colors[i].Scale(scale);
            RgbColor gammaed = applyGamma ? StripColorProcessor.ApplyGamma22(scaled) : scaled;
            (byte c1, byte c2, byte c3) = gammaed.ApplyColorOrder(colorOrder);
            processed[i] = new RgbColor(c1, c2, c3);
        }

        byte countLo = (byte)(count & 0xFF);
        byte countHi = (byte)((count >> 8) & 0xFF);
        byte[] setupPacket = { 0x7E, 0x07, 0x37, countLo, countHi, countLo, 0x01, 0x00, 0xEF };

        int pairCount = (count + 1) / 2;
        var colorPackets = new List<byte[]>(pairCount);
        for (int i = 0; i < count; i += 2)
        {
            byte pairIdx = (byte)((i / 2) + 1);
            RgbColor first = processed[i];
            byte r2, g2, b2;
            if (i + 1 < count)
            {
                RgbColor second = processed[i + 1];
                r2 = second.R;
                g2 = second.G;
                b2 = second.B;
            }
            else
            {
                r2 = 0xFF;
                g2 = 0xFF;
                b2 = 0xFF;
            }

            colorPackets.Add(new byte[]
            {
                0x7E, 0x33,
                first.R, first.G, first.B,
                r2, g2, b2,
                pairIdx
            });
        }

        byte spd = Math.Clamp(speed, (byte)0, (byte)100);
        byte[] endPacket =
        {
            0x7E, 0x34,
            mode,
            (byte)(gradient ? 0x01 : 0x00),
            spd,
            0xFF, 0xFF, 0xFF, 0xEF
        };

        int dataLen = count * 3;
        byte lenLo = (byte)(dataLen & 0xFF);
        byte lenHi = (byte)((dataLen >> 8) & 0xFF);
        byte[] startPacket = { 0x7E, 0x32, lenLo, lenHi, 0x00, 0x00, 0xFF, 0xFF, 0xEF };

        uint sum = 0;
        for (int k = 0; k < startPacket.Length; k++)
            sum += startPacket[k];
        foreach (var cp in colorPackets)
        {
            for (int k = 0; k < cp.Length; k++)
                sum += cp[k];
        }
        for (int k = 0; k < endPacket.Length; k++)
            sum += endPacket[k];

        ushort csum = (ushort)(sum & 0xFFFF);
        startPacket[4] = (byte)(csum >> 8);
        startPacket[5] = (byte)(csum & 0xFF);

        var result = new byte[2 + colorPackets.Count + 1][];
        result[0] = setupPacket;
        result[1] = startPacket;
        for (int i = 0; i < colorPackets.Count; i++)
            result[2 + i] = colorPackets[i];
        result[^1] = endPacket;

        return result;
    }
}
