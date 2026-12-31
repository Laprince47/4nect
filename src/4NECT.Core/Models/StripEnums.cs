namespace FourNect.Core.Models;

public enum AppTheme
{
    Dark,
    Light,
    System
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
    public static string ToDisplayName(this StripProtocol protocol) => protocol switch
    {
        StripProtocol.Auto => "Авто (рекомендуется)",
        StripProtocol.MelkSymphony => "MELK-OA10 / Symphony RGBIC (Lotus Lamp X)",
        StripProtocol.ElkBledom => "ELK-BLEDOM / MELK (LEDBLE, XROCKER, DuoCo)",
        StripProtocol.Triones => "Triones / HappyLighting (0x56)",
        StripProtocol.BanlanX => "BanlanX (SP611E / SP617E / SP613E)",
        StripProtocol.MagicHomeZengge => "Magic Home BLE (Zengge)",
        StripProtocol.GoveeRgbic => "Govee RGBIC (H618F / H617A / H6127 · сегменты)",
        StripProtocol.GoveeBle => "Govee BLE (базовый RGB)",
        StripProtocol.LedDmx => "LEDDMX (LEDDMX-00 / LEDDMX-03)",
        StripProtocol.QhmFast => "Triones / HappyLighting Быстрый поток (0x78...EE)",
        StripProtocol.QhmDream => "Triones / Dream RGBIC (0x57...75 + FF...FE)",
        StripProtocol.ElkBledomAlt => "ELK-BLEDOM Альтернативный (0x07)",
        StripProtocol.Sp110e => "SP110E (LED Hue / Magic LED)",
        StripProtocol.BjLed => "BJ_LED / HiLighting",
        StripProtocol.KeepSmile => "KeepSmile / KS03",
        StripProtocol.CustomJson => "Кастомный JSON-протокол",
        StripProtocol.Virtual => "Тестовая лента на экране",
        _ => protocol.ToString()
    };

    public static string ToShortName(this StripProtocol protocol) => protocol switch
    {
        StripProtocol.Auto => "Авто",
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
        StripProtocol.Virtual => "Экран",
        _ => protocol.ToString()
    };

    public static string ToDisplayName(this ControlMode mode) => mode switch
    {
        ControlMode.StaticColor => "Цвет",
        ControlMode.IcEffect => "Переливы",
        ControlMode.Strobe => "Стробоскоп",
        ControlMode.MusicSync => "Светомузыка",
        ControlMode.ScreenSync => "Экран (Ambilight)",
        ControlMode.ScreenMusicSync => "Экран + Звук",
        ControlMode.DdpNetwork => "Сетевой приёмник (DDP / OpenRGB)",
        _ => mode.ToString()
    };

    public static string ToShortLabel(this AmbilightSide side) => side switch
    {
        AmbilightSide.Left => "Лево",
        AmbilightSide.Top => "Верх",
        AmbilightSide.Right => "Право",
        AmbilightSide.Bottom => "Низ",
        _ => "Выкл"
    };

    public static string ToDisplayName(this NotificationFlashStyle style) => style switch
    {
        NotificationFlashStyle.DoubleBlink => "Двойное мигание",
        NotificationFlashStyle.SmoothPulse => "Плавный пульс (1.5с)",
        _ => style.ToString()
    };

    public static string ToDisplayName(this ColorOrder order) => order switch
    {
        ColorOrder.RGB => "Обычный порядок (RGB) — цвета совпадают",
        ColorOrder.GRB => "Красный и зелёный поменяны (GRB) — часто на лентах 3535/WS2812",
        ColorOrder.BRG => "Синий, красный, зелёный (BRG)",
        ColorOrder.BGR => "Синий, зелёный, красный (BGR)",
        ColorOrder.RBG => "Красный, синий, зелёный (RBG)",
        ColorOrder.GBR => "Зелёный, синий, красный (GBR)",
        _ => order.ToString()
    };

    public static string ToDisplayName(this IcEffectType effect) => effect switch
    {
        IcEffectType.Rainbow => "🌈 Радуга",
        IcEffectType.NetworkWave => "🌊 Волна по лентам",
        IcEffectType.Breathing => "🌬 Спокойное дыхание",
        IcEffectType.DualGradient => "🎨 Плавный градиент",
        IcEffectType.Sunset => "🌅 Тёплый закат",
        IcEffectType.Aurora => "🌌 Северное сияние",
        IcEffectType.Cyberpunk => "💜 Киберпанк",
        IcEffectType.Fire => "🔥 Живой огонь",
        IcEffectType.Ocean => "🐬 Океан и бирюза",
        IcEffectType.Sakura => "🌸 Цветущая сакура",
        IcEffectType.Forest => "🌲 Весенний лес",
        IcEffectType.Pastel => "🍬 Пастельные мечты",
        IcEffectType.Comet => "☄ Бегущая комета",
        IcEffectType.Starlight => "✨ Звёздное мерцание",
        IcEffectType.Lava => "🌋 Лавовая лампа",
        IcEffectType.Kaleidoscope => "🔮 Калейдоскоп",
        IcEffectType.Plasma => "⚡ Плазма (Неон)",
        IcEffectType.WarmEmbers => "🔥 Тёплые угли (Камин)",
        IcEffectType.AuroraPulse => "🌌 Аврора Пульс",
        _ => effect.ToString()
    };

    public static string ToDescription(this IcEffectType effect) => effect switch
    {
        IcEffectType.Rainbow => "Плавный перелив всех цветов радуги по всей длине",
        IcEffectType.NetworkWave => "Мягкая волна из двух цветов бежит от одной ленты к другой",
        IcEffectType.Breathing => "Выбранный цвет медленно разгорается и мягко затухает",
        IcEffectType.DualGradient => "Два любимых цвета красиво смешиваются между собой",
        IcEffectType.Sunset => "Уютные персиковые, розовые и золотые оттенки заката",
        IcEffectType.Aurora => "Медленные волны зелёного, бирюзового и синего света",
        IcEffectType.Cyberpunk => "Неоновые переходы розового, фиолетового и голубого",
        IcEffectType.Fire => "Тёплое живое мерцание как от камина или свечи",
        IcEffectType.Ocean => "Глубокий синий мягко перетекает в морскую волну",
        IcEffectType.Sakura => "Нежно-розовые, белые и лавандовые оттенки",
        IcEffectType.Forest => "Спокойная листва: изумрудный, мятный и салатовый",
        IcEffectType.Pastel => "Очень мягкие светлые цвета для отдыха и уюта",
        IcEffectType.Comet => "Яркий светлячок с хвостом пролетает по лентам",
        IcEffectType.Starlight => "Деликатные вспышки звёзд на мягком тёмном фоне",
        IcEffectType.Lava => "Густые медленные волны малинового и оранжевого",
        IcEffectType.Kaleidoscope => "Симметричные переливы контрастных неоновых оттенков",
        IcEffectType.Plasma => "Многослойная синус-интерференция с богатыми плавными переливами оттенков",
        IcEffectType.WarmEmbers => "Живое неравномерное тление углей и мягкие тёплые вспышки пламени",
        IcEffectType.AuroraPulse => "Глубокий ночной градиент с медленным дыханием яркости и сдвигом фазы между лентами",
        _ => string.Empty
    };

    public static bool IsMusicStrobe(this StrobeMode mode)
        => mode is StrobeMode.MusicRainbow or StrobeMode.MusicCustomColor;

    public static string ToDisplayName(this StrobeMode mode) => mode switch
    {
        StrobeMode.ClassicWhite => "⚡ Белый клубный строб",
        StrobeMode.SingleColor => "🎨 Цветной строб",
        StrobeMode.Police => "🚓 Полицейская мигалка",
        StrobeMode.RainbowStrobe => "🌈 Радужный строб",
        StrobeMode.DualNeon => "💥 Двойной неон",
        StrobeMode.Lightning => "🌩 Гроза и молнии",
        StrobeMode.NetworkChase => "🏃 Бегущий строб по лентам",
        StrobeMode.DoublePulse => "💓 Двойной импульс (Маяк)",
        StrobeMode.MusicRainbow => "🎵 Под музыку: цветной перелив",
        StrobeMode.MusicCustomColor => "🎵 Под музыку: свой цвет",
        _ => mode.ToString()
    };

    public static string ToDescription(this StrobeMode mode) => mode switch
    {
        StrobeMode.ClassicWhite => "Классические яркие белые вспышки с заданной частотой",
        StrobeMode.SingleColor => "Стробоскоп выбранным цветом (например, красным или фиолетовым)",
        StrobeMode.Police => "Чередование двойных красных и синих вспышек",
        StrobeMode.RainbowStrobe => "Каждая новая вспышка загорается новым цветом радуги",
        StrobeMode.DualNeon => "Быстрое чередование двух выбранных цветов строба",
        StrobeMode.Lightning => "Реалистичные вспышки молнии с коротким затуханием",
        StrobeMode.NetworkChase => "Вспышки по очереди прыгают с одной ленты на следующую",
        StrobeMode.DoublePulse => "Два быстрых импульса подряд, затем короткая пауза",
        StrobeMode.MusicRainbow => "Стробоскоп вспыхивает в бит и басс музыки, переливаясь яркими цветами радуги",
        StrobeMode.MusicCustomColor => "Стробоскоп вспыхивает строго под музыку тем цветом, который вы выберете ниже",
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
        MusicSyncMode.SmoothWave => "🌊 Плавная музыкальная волна",
        MusicSyncMode.WarmLounge => "🌅 Тёплый ламповый вечер",
        MusicSyncMode.MusicAurora => "🌌 Музыкальное сияние",
        MusicSyncMode.VelvetSpectrum => "🎨 Бархатный спектр",
        MusicSyncMode.NeonLounge => "🔮 Неоновый лаунж",
        MusicSyncMode.TrackBreathing => "🕯 Живое дыхание трека",
        MusicSyncMode.SmoothBeatColorGlide => "🌈 Плавная смена цвета на бит",
        MusicSyncMode.SoftBeatAccent => "✨ Мягкий акцент на бит",
        MusicSyncMode.SpectrumRgb => "🥁 Бочка и ударные (2 цвета)",
        MusicSyncMode.NetworkBands => "🏃 Волна бита по лентам",
        MusicSyncMode.BeatRainbow => "🎉 Яркая радуга на бит",
        MusicSyncMode.BassPulse => "💥 Клубная вспышка в бит",
        MusicSyncMode.DeepBassPump => "🔊 Качающий басс",
        MusicSyncMode.BeatStrobe => "⚡ Музыкальный стробоскоп",
        _ => mode.ToString()
    };

    public static string ToDescription(this MusicSyncMode mode) => mode switch
    {
        MusicSyncMode.SmoothWave => "Мягкие переливы оттенков под мелодию и плавный подъём яркости на басах",
        MusicSyncMode.WarmLounge => "Уютные янтарно-закатные тона мягко дышат под музыку без резких вспышек",
        MusicSyncMode.MusicAurora => "Изумрудно-фиолетовые волны плавно качаются под бас и вокал",
        MusicSyncMode.VelvetSpectrum => "Бас, голос и высокие ноты плавно смешивают цвета без скачков",
        MusicSyncMode.NeonLounge => "Розово-голубой неон мягко перетекает в такт песне",
        MusicSyncMode.TrackBreathing => "Выбранный цвет не гаснет в ноль, а мягко дышит вместе с музыкой",
        MusicSyncMode.SmoothBeatColorGlide => "Лента не мигает, а на каждый удар мягко перетекает в новый цвет",
        MusicSyncMode.SoftBeatAccent => "Красивый постоянный фон с сочным наплывом яркости на удар",
        MusicSyncMode.SpectrumRgb => "Переход от первого цвета на басах ко второму на звонких ударах",
        MusicSyncMode.NetworkBands => "Каждый удар по очереди перебегает со следующей ленты на следующую",
        MusicSyncMode.BeatRainbow => "Смена цвета радуги с бодрым импульсом на каждый удар",
        MusicSyncMode.BassPulse => "Энергичная пульсация строго на каждый удар барабана",
        MusicSyncMode.DeepBassPump => "Мощные плотные удары и волны строго на низком басу и бочке",
        MusicSyncMode.BeatStrobe => "Резкие клубные вспышки только в момент удара",
        _ => string.Empty
    };

    public static string ToDisplayName(this MusicFeelPreset preset) => preset switch
    {
        MusicFeelPreset.CozySmooth => "🛋 Мягко и уютно",
        MusicFeelPreset.BalancedPretty => "✨ Красиво и живо",
        MusicFeelPreset.EnergeticParty => "💃 Вечеринка",
        MusicFeelPreset.BassHeavy => "🔊 Под басс",
        MusicFeelPreset.SharpClub => "⚡ Резко в бит",
        _ => preset.ToString()
    };

    public static string ToDescription(this MusicFeelPreset preset) => preset switch
    {
        MusicFeelPreset.CozySmooth => "Плавные переливы без вспышек — приятно для глаз",
        MusicFeelPreset.BalancedPretty => "Мягкие волны + аккуратный ритм (рекомендуется)",
        MusicFeelPreset.EnergeticParty => "Бодрая реакция на бит с плавными переходами",
        MusicFeelPreset.BassHeavy => "Глубокий кач строго от низких частот и бочки (32–130 Гц) без реакции на голос и верх",
        MusicFeelPreset.SharpClub => "Чёткие вспышки строго под удары",
        _ => string.Empty
    };

    public static string ToDisplayName(this StripConnectionState state) => state switch
    {
        StripConnectionState.Disconnected => "Не подключена",
        StripConnectionState.Connecting => "Подключаем...",
        StripConnectionState.Connected => "Подключена по Bluetooth",
        StripConnectionState.VirtualReady => "Макет на экране (для проверки)",
        StripConnectionState.Error => "Нет связи с лентой",
        _ => state.ToString()
    };

    public static string ToDisplayName(this BleWriteMode mode) => mode switch
    {
        BleWriteMode.Auto => "Автоматически (рекомендуется)",
        BleWriteMode.WriteWithoutResponse => "Быстрый режим (Write Without Response)",
        BleWriteMode.WriteWithResponse => "Надёжный режим (Write With Response)",
        _ => mode.ToString()
    };

    public static string ToDisplayName(this ScreenSyncMode mode) => mode switch
    {
        ScreenSyncMode.EdgesAmbilight => "Края экрана (Ambilight)",
        ScreenSyncMode.FullScreen => "Атмосфера всего экрана",
        ScreenSyncMode.DominantVivid => "Сочный акцент кадра",
        ScreenSyncMode.BottomAction => "Игры и экшен",
        ScreenSyncMode.RoomPanorama => "Панорама по лентам",
        _ => mode.ToString()
    };

    public static string ToDescription(this ScreenSyncMode mode) => mode switch
    {
        ScreenSyncMode.EdgesAmbilight => "Цвета по краям монитора мягко продолжают картинку на стены комнаты",
        ScreenSyncMode.FullScreen => "Плавный общий тон всей сцены на экране — отлично подходит для кино и видео",
        ScreenSyncMode.DominantVivid => "Выбирает самый насыщенный яркий оттенок сцены, игнорируя серый фон и чёрные полосы",
        ScreenSyncMode.BottomAction => "Быстрая реакция на вспышки, трассу и спецэффекты в центре и внизу экрана",
        ScreenSyncMode.RoomPanorama => "Распределяет левую, центральную и правую части экрана по разным лентам в комнате",
        _ => string.Empty
    };
}
