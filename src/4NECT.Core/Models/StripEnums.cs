using FourNect.Core.Localization;

namespace FourNect.Core.Models;

public enum AppTheme
{
    Dark,
    Light,
    System
}

public enum AppLanguage
{
    System,
    Russian,
    English
}

public enum StripProtocol
{
    Auto,
    MelkSymphony,
    ElkBledom,
    ElkBledomAlt,
    Triones,
    QhmFast,
    QhmDream,
    BanlanX,
    MagicHomeZengge,
    GoveeBle,
    GoveeRgbic,
    LedDmx,
    Sp110e,
    BjLed,
    KeepSmile,
    CustomJson,
    Virtual
}

public enum ControlMode
{
    StaticColor,
    IcEffect,
    Strobe,
    MusicSync,
    ScreenSync,
    ScreenMusicSync,
    DdpNetwork
}

public enum AmbilightMappingMode
{
    SingleZone,
    ZonalRgbic
}

public enum AmbilightSide
{
    Off,
    Left,
    Top,
    Right,
    Bottom
}

public enum NotificationFlashStyle
{
    DoubleBlink,
    SmoothPulse
}

public enum ScreenSyncMode
{
    EdgesAmbilight,
    FullScreen,
    DominantVivid,
    BottomAction,
    RoomPanorama
}

public enum IcEffectType
{
    Rainbow,
    NetworkWave,
    Breathing,
    DualGradient,
    Sunset,
    Aurora,
    Cyberpunk,
    Fire,
    Ocean,
    Sakura,
    Forest,
    Pastel,
    Comet,
    Starlight,
    Lava,
    Kaleidoscope,
    Plasma,
    WarmEmbers,
    AuroraPulse
}

public enum StrobeMode
{
    ClassicWhite,
    SingleColor,
    Police,
    RainbowStrobe,
    DualNeon,
    Lightning,
    NetworkChase,
    DoublePulse,
    MusicRainbow,
    MusicCustomColor
}

public enum MusicSyncMode
{
    // Smooth & pretty modes (don't hurt eyes in real life)
    SmoothWave,
    WarmLounge,
    MusicAurora,
    VelvetSpectrum,
    NeonLounge,
    TrackBreathing,
    SmoothBeatColorGlide,

    // Rhythmic & club beat modes
    SoftBeatAccent,
    SpectrumRgb,
    NetworkBands,
    BeatRainbow,
    BassPulse,
    DeepBassPump,
    BeatStrobe
}

public enum MusicFeelPreset
{
    CozySmooth,
    BalancedPretty,
    EnergeticParty,
    BassHeavy,
    SharpClub
}

public enum StripConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    VirtualReady,
    Error
}

public enum BleWriteMode
{
    Auto,
    WriteWithoutResponse,
    WriteWithResponse
}

public static class StripEnumLabels
{
    private static string L(string ru, string en) => AppLocalizer.Pick(ru, en);

    public static string ToDisplayName(this StripProtocol protocol) => protocol switch
    {
        StripProtocol.Auto => L("Авто (рекомендуется)", "Auto (recommended)"),
        StripProtocol.MelkSymphony => "MELK-OA10 / Symphony RGBIC (Lotus Lamp X)",
        StripProtocol.ElkBledom => "ELK-BLEDOM / MELK (LEDBLE, XROCKER, DuoCo)",
        StripProtocol.Triones => "Triones / HappyLighting (0x56)",
        StripProtocol.BanlanX => "BanlanX (SP611E / SP617E / SP613E)",
        StripProtocol.MagicHomeZengge => "Magic Home BLE (Zengge)",
        StripProtocol.GoveeRgbic => L("Govee RGBIC (H618F / H617A / H6127 · сегменты)", "Govee RGBIC (H618F / H617A / H6127 · segments)"),
        StripProtocol.GoveeBle => L("Govee BLE (базовый RGB)", "Govee BLE (basic RGB)"),
        StripProtocol.LedDmx => "LEDDMX (LEDDMX-00 / LEDDMX-03)",
        StripProtocol.QhmFast => L("Triones / HappyLighting Быстрый поток (0x78...EE)", "Triones / HappyLighting Fast stream (0x78...EE)"),
        StripProtocol.QhmDream => "Triones / Dream RGBIC (0x57...75 + FF...FE)",
        StripProtocol.ElkBledomAlt => L("ELK-BLEDOM Альтернативный (0x07)", "ELK-BLEDOM Alternative (0x07)"),
        StripProtocol.Sp110e => "SP110E (LED Hue / Magic LED)",
        StripProtocol.BjLed => "BJ_LED / HiLighting",
        StripProtocol.KeepSmile => "KeepSmile / KS03",
        StripProtocol.CustomJson => L("Кастомный JSON-протокол", "Custom JSON protocol"),
        StripProtocol.Virtual => L("Тестовая лента на экране", "Virtual on-screen strip"),
        _ => protocol.ToString()
    };

    public static string ToShortName(this StripProtocol protocol) => protocol switch
    {
        StripProtocol.Auto => L("Авто", "Auto"),
        StripProtocol.MelkSymphony => "MELK-Symphony",
        StripProtocol.ElkBledom => "ELK-BLEDOM",
        StripProtocol.ElkBledomAlt => "ELK-Alt",
        StripProtocol.Triones => "Triones",
        StripProtocol.QhmFast => "Triones-Fast",
        StripProtocol.QhmDream => "Triones-Dream",
        StripProtocol.BanlanX => "BanlanX",
        StripProtocol.MagicHomeZengge => "MagicHome",
        StripProtocol.GoveeRgbic => "Govee-IC",
        StripProtocol.GoveeBle => "Govee",
        StripProtocol.LedDmx => "LEDDMX",
        StripProtocol.Sp110e => "SP110E",
        StripProtocol.BjLed => "BJ_LED",
        StripProtocol.KeepSmile => "KeepSmile",
        StripProtocol.CustomJson => "JSON",
        StripProtocol.Virtual => L("Экран", "Screen"),
        _ => protocol.ToString()
    };

    public static string ToDisplayName(this ControlMode mode) => mode switch
    {
        ControlMode.StaticColor => L("Цвет", "Color"),
        ControlMode.IcEffect => L("Переливы", "Effects"),
        ControlMode.Strobe => L("Стробоскоп", "Strobe"),
        ControlMode.MusicSync => L("Светомузыка", "Music"),
        ControlMode.ScreenSync => L("Экран (Ambilight)", "Screen (Ambilight)"),
        ControlMode.ScreenMusicSync => L("Экран + Звук", "Screen + Audio"),
        ControlMode.DdpNetwork => L("Сетевой приёмник (DDP / OpenRGB)", "Network Receiver (DDP / OpenRGB)"),
        _ => mode.ToString()
    };

    public static string ToShortLabel(this AmbilightSide side) => side switch
    {
        AmbilightSide.Left => L("Лево", "Left"),
        AmbilightSide.Top => L("Верх", "Top"),
        AmbilightSide.Right => L("Право", "Right"),
        AmbilightSide.Bottom => L("Низ", "Bottom"),
        _ => L("Выкл", "Off")
    };

    public static string ToDisplayName(this NotificationFlashStyle style) => style switch
    {
        NotificationFlashStyle.DoubleBlink => L("Двойное мигание", "Double blink"),
        NotificationFlashStyle.SmoothPulse => L("Плавный пульс (1.5с)", "Smooth pulse (1.5s)"),
        _ => style.ToString()
    };

    public static string ToDisplayName(this ColorOrder order) => order switch
    {
        ColorOrder.RGB => L("Обычный порядок (RGB) — цвета совпадают", "Standard order (RGB) — colors match"),
        ColorOrder.GRB => L("Красный и зелёный поменяны (GRB) — часто на лентах 3535/WS2812", "Red & Green swapped (GRB) — common on WS2812/3535"),
        ColorOrder.BRG => L("Синий, красный, зелёный (BRG)", "Blue, Red, Green (BRG)"),
        ColorOrder.BGR => L("Синий, зелёный, красный (BGR)", "Blue, Green, Red (BGR)"),
        ColorOrder.RBG => L("Красный, синий, зелёный (RBG)", "Red, Blue, Green (RBG)"),
        ColorOrder.GBR => L("Зелёный, синий, красный (GBR)", "Green, Blue, Red (GBR)"),
        _ => order.ToString()
    };

    public static string ToDisplayName(this IcEffectType effect) => effect switch
    {
        IcEffectType.Rainbow => L("🌈 Радуга", "🌈 Rainbow"),
        IcEffectType.NetworkWave => L("🌊 Волна по лентам", "🌊 Network Wave"),
        IcEffectType.Breathing => L("🌬 Спокойное дыхание", "🌬 Calm Breathing"),
        IcEffectType.DualGradient => L("🎨 Плавный градиент", "🎨 Smooth Gradient"),
        IcEffectType.Sunset => L("🌅 Тёплый закат", "🌅 Warm Sunset"),
        IcEffectType.Aurora => L("🌌 Северное сияние", "🌌 Northern Lights"),
        IcEffectType.Cyberpunk => L("💜 Киберпанк", "💜 Cyberpunk"),
        IcEffectType.Fire => L("🔥 Живой огонь", "🔥 Live Fire"),
        IcEffectType.Ocean => L("🐬 Океан и бирюза", "🐬 Ocean & Teal"),
        IcEffectType.Sakura => L("🌸 Цветущая сакура", "🌸 Cherry Blossom"),
        IcEffectType.Forest => L("🌲 Весенний лес", "🌲 Spring Forest"),
        IcEffectType.Pastel => L("🍬 Пастельные мечты", "🍬 Pastel Dreams"),
        IcEffectType.Comet => L("☄ Бегущая комета", "☄ Running Comet"),
        IcEffectType.Starlight => L("✨ Звёздное мерцание", "✨ Starlight Twinkle"),
        IcEffectType.Lava => L("🌋 Лавовая лампа", "🌋 Lava Lamp"),
        IcEffectType.Kaleidoscope => L("🔮 Калейдоскоп", "🔮 Kaleidoscope"),
        IcEffectType.Plasma => L("⚡ Плазма (Неон)", "⚡ Neon Plasma"),
        IcEffectType.WarmEmbers => L("🔥 Тёплые угли (Камин)", "🔥 Warm Embers"),
        IcEffectType.AuroraPulse => L("🌌 Аврора Пульс", "🌌 Aurora Pulse"),
        _ => effect.ToString()
    };

    public static string ToDescription(this IcEffectType effect) => effect switch
    {
        IcEffectType.Rainbow => L("Плавный перелив всех цветов радуги по всей длине", "Smooth full-spectrum rainbow flowing across your strips"),
        IcEffectType.NetworkWave => L("Мягкая волна из двух цветов бежит от одной ленты к другой", "Soft dual-color wave flowing smoothly from strip to strip"),
        IcEffectType.Breathing => L("Выбранный цвет медленно разгорается и мягко затухает", "Selected color gently rises and fades like a calm breath"),
        IcEffectType.DualGradient => L("Два любимых цвета красиво смешиваются между собой", "Seamless blend cycling between your two favorite colors"),
        IcEffectType.Sunset => L("Уютные персиковые, розовые и золотые оттенки заката", "Warm peach, rose, and golden sunset hues"),
        IcEffectType.Aurora => L("Медленные волны зелёного, бирюзового и синего света", "Slow waves of emerald, teal, and deep blue light"),
        IcEffectType.Cyberpunk => L("Неоновые переходы розового, фиолетового и голубого", "Vibrant neon transitions of pink, violet, and electric cyan"),
        IcEffectType.Fire => L("Тёплое живое мерцание как от камина или свечи", "Warm organic flicker like a fireplace or candlelight"),
        IcEffectType.Ocean => L("Глубокий синий мягко перетекает в морскую волну", "Deep ocean blue drifting into bright aqua waves"),
        IcEffectType.Sakura => L("Нежно-розовые, белые и лавандовые оттенки", "Soft sakura pink, blush white, and lavender tones"),
        IcEffectType.Forest => L("Спокойная листва: изумрудный, мятный и салатовый", "Relaxing forest greens: emerald, mint, and fresh lime"),
        IcEffectType.Pastel => L("Очень мягкие светлые цвета для отдыха и уюта", "Soft pastel tones for relaxing ambient light"),
        IcEffectType.Comet => L("Яркий светлячок с хвостом пролетает по лентам", "Bright comet head with a softly fading tail"),
        IcEffectType.Starlight => L("Деликатные вспышки звёзд на мягком тёмном фоне", "Delicate star sparkles against a deep night backdrop"),
        IcEffectType.Lava => L("Густые медленные волны малинового и оранжевого", "Slow, rich waves of crimson and warm orange"),
        IcEffectType.Kaleidoscope => L("Симметричные переливы контрастных неоновых оттенков", "Symmetrical shifting bursts of contrasting neon colors"),
        IcEffectType.Plasma => L("Многослойная синус-интерференция с богатыми плавными переливами оттенков", "Multi-layer sine wave interference with rich neon color flow"),
        IcEffectType.WarmEmbers => L("Живое неравномерное тление углей и мягкие тёплые вспышки пламени", "Organic glowing hearth embers with soft flame surges"),
        IcEffectType.AuroraPulse => L("Глубокий ночной градиент с медленным дыханием яркости и сдвигом фазы между лентами", "Deep night aurora gradient with slow phase-shifted breathing"),
        _ => string.Empty
    };

    public static bool IsMusicStrobe(this StrobeMode mode)
        => mode is StrobeMode.MusicRainbow or StrobeMode.MusicCustomColor;

    public static string ToDisplayName(this StrobeMode mode) => mode switch
    {
        StrobeMode.ClassicWhite => L("⚡ Белый клубный строб", "⚡ Classic White Strobe"),
        StrobeMode.SingleColor => L("🎨 Цветной строб", "🎨 Single Color Strobe"),
        StrobeMode.Police => L("🚓 Полицейская мигалка", "🚓 Police Lights"),
        StrobeMode.RainbowStrobe => L("🌈 Радужный строб", "🌈 Rainbow Strobe"),
        StrobeMode.DualNeon => L("💥 Двойной неон", "💥 Dual Neon"),
        StrobeMode.Lightning => L("🌩 Гроза и молнии", "🌩 Thunder & Lightning"),
        StrobeMode.NetworkChase => L("🏃 Бегущий строб по лентам", "🏃 Network Chase"),
        StrobeMode.DoublePulse => L("💓 Двойной импульс (Маяк)", "💓 Double Pulse (Beacon)"),
        StrobeMode.MusicRainbow => L("🎵 Под музыку: цветной перелив", "🎵 Music: Rainbow Flash"),
        StrobeMode.MusicCustomColor => L("🎵 Под музыку: свой цвет", "🎵 Music: Custom Color"),
        _ => mode.ToString()
    };

    public static string ToDescription(this StrobeMode mode) => mode switch
    {
        StrobeMode.ClassicWhite => L("Классические яркие белые вспышки с заданной частотой", "Classic bright white club flashes at your chosen rate"),
        StrobeMode.SingleColor => L("Стробоскоп выбранным цветом (например, красным или фиолетовым)", "Crisp strobe flashes using your selected color"),
        StrobeMode.Police => L("Чередование двойных красных и синих вспышек", "Alternating double red and blue emergency flashes"),
        StrobeMode.RainbowStrobe => L("Каждая новая вспышка загорается новым цветом радуги", "Every flash jumps to a new vivid rainbow hue"),
        StrobeMode.DualNeon => L("Быстрое чередование двух выбранных цветов строба", "Fast alternation between your two selected strobe colors"),
        StrobeMode.Lightning => L("Реалистичные вспышки молнии с коротким затуханием", "Realistic storm lightning bursts with quick afterglow"),
        StrobeMode.NetworkChase => L("Вспышки по очереди прыгают с одной ленты на следующую", "Flashes chase sequentially from one strip to the next"),
        StrobeMode.DoublePulse => L("Два быстрых импульса подряд, затем короткая пауза", "Two quick flashes in a row followed by a short pause"),
        StrobeMode.MusicRainbow => L("Стробоскоп вспыхивает в бит и басс музыки, переливаясь яркими цветами радуги", "Flashes on every beat and bass hit cycling through vivid rainbow colors"),
        StrobeMode.MusicCustomColor => L("Стробоскоп вспыхивает строго под музыку тем цветом, который вы выберете ниже", "Flashes tightly to the beat using your custom chosen color below"),
        _ => string.Empty
    };

    public static bool IsSmoothMode(this MusicSyncMode mode) => mode switch
    {
        MusicSyncMode.SmoothWave => true,
        MusicSyncMode.WarmLounge => true,
        MusicSyncMode.MusicAurora => true,
        MusicSyncMode.VelvetSpectrum => true,
        MusicSyncMode.NeonLounge => true,
        MusicSyncMode.TrackBreathing => true,
        MusicSyncMode.SmoothBeatColorGlide => true,
        _ => false
    };

    public static string ToDisplayName(this MusicSyncMode mode) => mode switch
    {
        MusicSyncMode.SmoothWave => L("🌊 Плавная музыкальная волна", "🌊 Smooth Music Wave"),
        MusicSyncMode.WarmLounge => L("🌅 Тёплый ламповый вечер", "🌅 Warm Lounge"),
        MusicSyncMode.MusicAurora => L("🌌 Музыкальное сияние", "🌌 Musical Aurora"),
        MusicSyncMode.VelvetSpectrum => L("🎨 Бархатный спектр", "🎨 Velvet Spectrum"),
        MusicSyncMode.NeonLounge => L("🔮 Неоновый лаунж", "🔮 Neon Lounge"),
        MusicSyncMode.TrackBreathing => L("🕯 Живое дыхание трека", "🕯 Track Breathing"),
        MusicSyncMode.SmoothBeatColorGlide => L("🌈 Плавная смена цвета на бит", "🌈 Smooth Beat Color Glide"),
        MusicSyncMode.SoftBeatAccent => L("✨ Мягкий акцент на бит", "✨ Soft Beat Accent"),
        MusicSyncMode.SpectrumRgb => L("🥁 Бочка и ударные (2 цвета)", "🥁 Kick & Snare (2 Colors)"),
        MusicSyncMode.NetworkBands => L("🏃 Волна бита по лентам", "🏃 Beat Wave Across Strips"),
        MusicSyncMode.BeatRainbow => L("🎉 Яркая радуга на бит", "🎉 Beat Rainbow"),
        MusicSyncMode.BassPulse => L("💥 Клубная вспышка в бит", "💥 Club Beat Pulse"),
        MusicSyncMode.DeepBassPump => L("🔊 Качающий басс", "🔊 Deep Bass Pump"),
        MusicSyncMode.BeatStrobe => L("⚡ Музыкальный стробоскоп", "⚡ Beat Strobe"),
        _ => mode.ToString()
    };

    public static string ToDescription(this MusicSyncMode mode) => mode switch
    {
        MusicSyncMode.SmoothWave => L("Мягкие переливы оттенков под мелодию и плавный подъём яркости на басах", "Smooth color drift with gentle brightness swells on bass"),
        MusicSyncMode.WarmLounge => L("Уютные янтарно-закатные тона мягко дышат под музыку без резких вспышек", "Cozy amber and sunset tones breathing softly without harsh flashes"),
        MusicSyncMode.MusicAurora => L("Изумрудно-фиолетовые волны плавно качаются под бас и вокал", "Emerald and violet aurora waves swaying with bass and vocals"),
        MusicSyncMode.VelvetSpectrum => L("Бас, голос и высокие ноты плавно смешивают цвета без скачков", "Bass, mids, and highs blend smoothly into rich colors"),
        MusicSyncMode.NeonLounge => L("Розово-голубой неон мягко перетекает в такт песне", "Pink and cyan neon smoothly flowing in time with the track"),
        MusicSyncMode.TrackBreathing => L("Выбранный цвет не гаснет в ноль, а мягко дышит вместе с музыкой", "Your chosen color stays lit and gently breathes with the music"),
        MusicSyncMode.SmoothBeatColorGlide => L("Лента не мигает, а на каждый удар мягко перетекает в новый цвет", "Glides effortlessly into a new hue on each beat without flashing"),
        MusicSyncMode.SoftBeatAccent => L("Красивый постоянный фон с сочным наплывом яркости на удар", "Steady ambient base with a rich brightness accent on each hit"),
        MusicSyncMode.SpectrumRgb => L("Переход от первого цвета на басах ко второму на звонких ударах", "Transitions between base color on kicks and accent color on snares"),
        MusicSyncMode.NetworkBands => L("Каждый удар по очереди перебегает со следующей ленты на следующую", "Each beat steps sequentially from one strip to the next"),
        MusicSyncMode.BeatRainbow => L("Смена цвета радуги с бодрым импульсом на каждый удар", "Shifts through rainbow colors with a lively pulse on every beat"),
        MusicSyncMode.BassPulse => L("Энергичная пульсация строго на каждый удар барабана", "Energetic brightness pulse synced tightly to drum hits"),
        MusicSyncMode.DeepBassPump => L("Мощные плотные удары и волны строго на низком басу и бочке", "Deep punchy waves driven strictly by sub-bass and kick drums"),
        MusicSyncMode.BeatStrobe => L("Резкие клубные вспышки только в момент удара", "Sharp club strobe flashes triggered only on beat hits"),
        _ => string.Empty
    };

    public static string ToDisplayName(this MusicFeelPreset preset) => preset switch
    {
        MusicFeelPreset.CozySmooth => L("🛋 Мягко и уютно", "🛋 Cozy & Smooth"),
        MusicFeelPreset.BalancedPretty => L("✨ Красиво и живо", "✨ Balanced"),
        MusicFeelPreset.EnergeticParty => L("💃 Вечеринка", "💃 Party"),
        MusicFeelPreset.BassHeavy => L("🔊 Под басс", "🔊 Bass Heavy"),
        MusicFeelPreset.SharpClub => L("⚡ Резко в бит", "⚡ Sharp Club"),
        _ => preset.ToString()
    };

    public static string ToDescription(this MusicFeelPreset preset) => preset switch
    {
        MusicFeelPreset.CozySmooth => L("Плавные переливы без вспышек — приятно для глаз", "Silky transitions with no harsh flashes — easy on the eyes"),
        MusicFeelPreset.BalancedPretty => L("Мягкие волны + аккуратный ритм (рекомендуется)", "Smooth waves with subtle beat highlights (recommended)"),
        MusicFeelPreset.EnergeticParty => L("Бодрая реакция на бит с плавными переходами", "Lively beat response with smooth color motion"),
        MusicFeelPreset.BassHeavy => L("Глубокий кач строго от низких частот и бочки (32–130 Гц) без реакции на голос и верх", "Deep punch driven strictly by sub-bass & kicks (32–130 Hz)"),
        MusicFeelPreset.SharpClub => L("Чёткие вспышки строго под удары", "Crisp high-energy flashes locked to every beat"),
        _ => string.Empty
    };

    public static string ToDisplayName(this StripConnectionState state) => state switch
    {
        StripConnectionState.Disconnected => L("Не подключена", "Disconnected"),
        StripConnectionState.Connecting => L("Подключаем...", "Connecting..."),
        StripConnectionState.Connected => L("Подключена по Bluetooth", "Connected via Bluetooth"),
        StripConnectionState.VirtualReady => L("Макет на экране (для проверки)", "Virtual preview strip"),
        StripConnectionState.Error => L("Нет связи с лентой", "Connection error"),
        _ => state.ToString()
    };

    public static string ToDisplayName(this BleWriteMode mode) => mode switch
    {
        BleWriteMode.Auto => L("Автоматически (рекомендуется)", "Auto (recommended)"),
        BleWriteMode.WriteWithoutResponse => L("Быстрый режим (Write Without Response)", "Fast mode (Write Without Response)"),
        BleWriteMode.WriteWithResponse => L("Надёжный режим (Write With Response)", "Reliable mode (Write With Response)"),
        _ => mode.ToString()
    };

    public static string ToDisplayName(this ScreenSyncMode mode) => mode switch
    {
        ScreenSyncMode.EdgesAmbilight => L("Края экрана (Ambilight)", "Screen Edges (Ambilight)"),
        ScreenSyncMode.FullScreen => L("Атмосфера всего экрана", "Full Screen Ambient"),
        ScreenSyncMode.DominantVivid => L("Сочный акцент кадра", "Vivid Accent"),
        ScreenSyncMode.BottomAction => L("Игры и экшен", "Games & Action"),
        ScreenSyncMode.RoomPanorama => L("Панорама по лентам", "Room Panorama"),
        _ => mode.ToString()
    };

    public static string ToDescription(this ScreenSyncMode mode) => mode switch
    {
        ScreenSyncMode.EdgesAmbilight => L("Цвета по краям монитора мягко продолжают картинку на стены комнаты", "Samples colors around the screen edges to extend your display"),
        ScreenSyncMode.FullScreen => L("Плавный общий тон всей сцены на экране — отлично подходит для кино и видео", "Smooth overall scene tone — ideal for movies and videos"),
        ScreenSyncMode.DominantVivid => L("Выбирает самый насыщенный яркий оттенок сцены, игнорируя серый фон и чёрные полосы", "Picks the richest vivid accent color while ignoring dark/gray borders"),
        ScreenSyncMode.BottomAction => L("Быстрая реакция на вспышки, трассу и спецэффекты в центре и внизу экрана", "Fast reaction to flashes and action in the center & lower screen"),
        ScreenSyncMode.RoomPanorama => L("Распределяет левую, центральную и правую части экрана по разным лентам в комнате", "Maps left, center, and right sides of the monitor across your strips"),
        _ => string.Empty
    };
}
