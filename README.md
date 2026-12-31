<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="src/4NECT/Assets/logo_mark_white.png" />
    <source media="(prefers-color-scheme: light)" srcset="src/4NECT/Assets/logo_mark_black.png" />
    <img src="src/4NECT/Assets/logo_mark_white.png" alt="4NECT Logo" width="84" height="84" />
  </picture>
  <h1>4NECT — Приложение для RGB / RGBIC Bluetooth-лент на ПК (Windows)</h1>
  <p>
    <strong>Единая синхронная сеть для BLE RGB / RGBIC-лент • Цветомузыка от любого приложения • Ambilight с экрана • Авто-драйверы RGBIC • OpenRGB DDP</strong>
  </p>

  <p>
    <a href="https://github.com/Laprince47/4nect/releases/latest">
      <img src="https://img.shields.io/badge/Релиз-v0.3.0-7C3AED?style=for-the-badge" alt="Version v0.3.0" />
    </a>
    <a href="https://github.com/Laprince47/4nect/releases/latest">
      <img src="https://img.shields.io/badge/Скачать-Windows%20.exe-22C55E?style=for-the-badge&logo=windows&logoColor=white" alt="Download 4NECT" />
    </a>
    <a href="https://laprince47.github.io/4nect/">
      <img src="https://img.shields.io/badge/Сайт-GitHub%20Pages-0EA5E9?style=for-the-badge" alt="Website" />
    </a>
    <a href="https://t.me/fournect">
      <img src="https://img.shields.io/badge/Telegram-@fournect-26A5E4?style=for-the-badge&logo=telegram&logoColor=white" alt="Telegram" />
    </a>
  </p>

  <p>
    <img src="https://img.shields.io/badge/OS-Windows%2010%20%2F%2011-1E293B?style=flat-square" alt="Windows 10/11" />
    <img src="https://img.shields.io/badge/Stack-.NET%208%20WPF-512BD4?style=flat-square" alt=".NET 8 WPF" />
    <img src="https://img.shields.io/badge/Тесты-137%20%2F%20137%20xUnit-16A34A?style=flat-square" alt="137 tests passing" />
    <img src="https://img.shields.io/badge/Языки-RU%20%2F%20EN-0EA5E9?style=flat-square" alt="Russian and English UI" />
    <img src="https://img.shields.io/badge/Дизайн-Material%20Design%203-A855F7?style=flat-square" alt="Material Design 3" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-3B82F6?style=flat-square" alt="MIT License" /></a>
  </p>
</div>

---

## Что такое 4NECT?

**4NECT** — бесплатное нативное приложение для Windows 10/11, созданное как полноценная альтернатива мобильным приложениям **Lotus Lantern**, **Lotus Lamp X**, **HappyLighting**, **DuoCo Strip**, **Magic Home**, **BanlanX** и **Govee Home** прямо на компьютере — без телефона, без эмуляторов Android и без облака.

Подключайте к ПК сразу **несколько разных Bluetooth LE (BLE) лент** (с Ozon, Wildberries, AliExpress) и управляйте ими как **одной синхронной сетью**:
- Любой статичный цвет и пресеты.
- **19 плавных эффектов** + аппаратная **«дорога от края к краю»** и **234 Symphony-режима** для `MELK-OA10 / Lotus Lamp X`.
- **Цветомузыка по биту и басу** с выбором конкретного приложения (Spotify, браузер, игра или весь звук ПК).
- **Ambilight (синхронизация с экраном)** и гибридный режим **«Экран + Звук»**.
- **Стробоскоп** (обычный и музыкальный), **OpenRGB / SignalRGB (UDP DDP)**, глобальные хоткеи, автозапуск в трей и вспышки на уведомления Windows.

> 👉 **[Скачать 4NECT v0.3.0 (`standalone` и `lite`)](https://github.com/Laprince47/4nect/releases/latest)** · **[Открыть страницу проекта](https://laprince47.github.io/4nect/)** · **[Новости в Telegram](https://t.me/fournect)**

---

## 📸 Скриншоты интерфейса

<p align="center">
  <img src="docs/screenshots/4nect-color-network.jpg" alt="4NECT — Главный экран, выбор цвета и панель Мои ленты" width="100%" />
  <br />
  <em><strong>Главный экран (Цвет и сеть лент):</strong> Material Design 3 без системной рамки, панель «Мои ленты» с группами и кнопкой «Сброс BT», интерактивная палитра, HEX, белые оттенки и каналы R / G / B.</em>
</p>

<p align="center">
  <img src="docs/screenshots/4nect-music-sync.jpg" alt="4NECT — Цветомузыка с выбором конкретного приложения (WASAPI)" width="100%" />
  <br />
  <em><strong>Цветомузыка (WASAPI):</strong> живой FFT-спектроанализатор, выбор источника звука прямо из шапки (весь ПК, браузер, Discord, Spotify или игра), 5 характеров отклика и 14 режимов под бас и бит.</em>
</p>

---

## ✨ Ключевые возможности v0.3.0

### 🌐 Единая синхронная сеть и авто-драйверы (`DeviceCapabilities`)
- **Система авто-драйверов (`StripDriverRegistry`)**: при подключении каждая лента автоматически определяет свой профиль возможностей (`MELK-OA10 / Symphony RGBIC`, `ELK-BLEDOM`, `Govee RGBIC` 15 зон, `BanlanX`, `Triones Dream`, `LEDDMX`, `Magic Home`, `SP110E`, `BJ_LED`, `KeepSmile`) и подбирает оптимальные параметры сглаживания, гаммы и режима записи BLE.
- **Группы и индивидуальные тумблеры**: объединяйте ленты в зоны (*Стол*, *Комната*, *Все ленты*). Выключение тумблера конкретной ленты реально гасит её свет, а включение бесшовно возвращает её в такт анимации без сброса фазы.
- **Стабильный BLE-движок (`BleFlowController`)**: внутренний цикл 60 FPS + однослотовый отправитель последнего кадра + барьеры Sync Fence и 3-зонная авто-калибровка с запасом ~15% от потолка адаптера — никакого «залипания» очереди даже после часов стробоскопа.
- **Кнопка `↻ Сброс BT` в 1 клик**: перезагружает зависший Bluetooth-адаптер Windows (HCI Reset), прогревает кэш BLE-адресов и последовательно переподключает все ленты.
- **Индивидуальная плавность и калибровка**: для каждой ленты настраивается **EMA-плавность переходов (`0–100%`)**, **Гамма-коррекция (Gamma 2.2 LUT)**, баланс белого (`R / G / B`), порядок каналов (`RGB`, `GRB`, `BRG`, `BGR`, `RBG`, `GBR`) и масштаб яркости.

### 🌈 Эксклюзивные RGBIC-возможности и «дорога от края к краю» (`MELK-OA10`)
- Выделенный протокол **`MelkSymphonyProtocol`** для `MELK-OA10`, `MELK-OA21`, `MELK-OF21`, `MELK-OC10`, `MELK-OF10`, `MELK-OG10`:
  - Все **234 встроенных Symphony-эффекта (`0–233`)** с фильтрацией по категориям, управлением скоростью (`7E 04 02`) и яркостью чипа (`7E 07 01`).
  - **Суперплавная «дорога от края к краю» (Scene DIY Flow)** (`7E 32/33/34`) — загрузка многоцветного 10-точечного градиента прямо на чип (`Статика` или `Течение по ленте`) и подборка готовых дорожных пресетов (*Плавная дорога*, *Раскрытие шторкой*, *Бегущая вода*, *Комета с хвостом*, *Плавный поток*, *Наполнение*).
  - **Чистый интерфейс по возможностям**: RGBIC-секции показываются только у адресных лент и полностью скрыты для обычных 1-зонных RGB-лент (`ELK-BLEDDM`, `ELK-BLEDOB`).
  - **Защита от рассинхрона**: поленточный флаг `IsRunningHardwareEffect` не даёт PC-кадрам мешать эффекту чипа и мгновенно возвращает всю сеть в синхронную работу при смене общего режима.

### 🎨 Режимы подсветки (с плавным Crossfade 350 мс)
1. **Цвет** — интерактивная палитра, `HEX` с копированием в 1 клик, слайдеры `R / G / B`, белые оттенки (`2000K–6500K`) и сохранённые пресеты.
2. **Переливы (19 эффектов)** — *Радуга*, *Волна по лентам*, *Спокойное дыхание*, *Плавный градиент*, *Тёплый закат*, *Северное сияние*, *Киберпанк*, *Живой огонь*, *Океан и бирюза*, *Цветущая сакура*, *Весенний лес*, *Пастельные мечты*, *Бегущая комета*, *Звёздное мерцание*, *Лавовая лампа*, *Калейдоскоп*, **Плазма (Неон)**, **Тёплые угли (Камин)**, **Аврора Пульс**.
3. **Стробоскоп (10 режимов)** — классический белый, свой цвет, полицейская мигалка, радужный, двойной неон, гроза и молнии, бегущий по лентам, двойной импульс + **2 музыкальных стробоскопа под бас и бит**.
4. **Светомузыка (14 режимов + WASAPI захват окна)** — выбор источника звука прямо из верхней полосы (`Весь ПК`, `Spotify`, браузер, любая игра), 2048-pt FFT с адаптивным **Auto-Gain (AGC)**, огибающей **Attack / Release**, оценкой `BPM` и 5 характерами свечения (включая **«Под басс»** `32–130 Гц`).
5. **Экран (Ambilight) + гибрид «Экран + Звук»** — захват монитора с отсечением чёрных полос, режим **«Весь экран»** и **«Зональный RGBIC»** (привязка сегментов `S1–S15` к сторонам монитора), плюс модуляция яркости и вспышек под бит.
6. **Сеть (UDP DDP :4048)** — прямое подключение к **OpenRGB Effects**, **SignalRGB** и **LedFx**.

### 🪟 Нативный интерфейс Windows 10/11 и автоматизация
- **Material Design 3** без белой системной рамки Windows, компактная шапка в одну строку и двухколоночные «Настройки приложения».
- **Язык интерфейса (Русский / English + Системный)**: в `Настройки → Основные` можно переключить весь интерфейс (вкладки, диалоги, режимы и меню в трее) на русский или английский язык на лету; по умолчанию язык подбирается автоматически по локали Windows (русский для `ru-*`, английский для всех остальных стран).
- **Системная тема Windows** (`Системная` / `Тёмная` / `Светлая`) + **акцентный цвет Windows** с автоматической защитой контрастности текста и кнопок по WCAG AA.
- **Автозапуск с Windows** без прав администратора + **тихий старт свёрнутым в трей** (`--minimized`).
- **Глобальные горячие клавиши** (поверх полноэкранных игр), автовыключение при блокировке/сне Windows, профили подсветки под запуск `.exe`, **вспышки на уведомления Windows** (`Discord`, `Telegram`, `Steam`), **локальный HTTP API (`127.0.0.1`)**, **CLI** и **HEX-лаборатория** с экспортом кастомных JSON-протоколов.

---

## 🔌 Поддерживаемые контроллеры и приложения-аналоги

| Драйвер / Протокол | Примеры BLE-имён и мобильных приложений | Тип | Основные UUID |
| :--- | :--- | :--- | :--- |
| **MELK-OA10 / Symphony RGBIC** | `MELK-OA10`, `MELK-OA21`, `MELK-OF21`, `MELK-OC10`, `MELK-OF10`, `MELK-OG10` *(Lotus Lamp X)* | **RGBIC** (234 режима + DIY Flow) | `0xFFF0` / `0xFFF3` |
| **ELK-BLEDOM / MELK** | `ELK-BLEDOM`, `ELK-BLEDDM`, `ELK-BLEDOB`, `LEDBLE`, `XROCKER`, `SKYLED` *(Lotus Lantern / DuoCo)* | RGB (19 режимов) | `0xFFF0` / `0xFFF3` |
| **Govee RGBIC** | `Govee_H618F`, `H617A`, `H6127`, `ihoment_*` *(Govee Home)* | **RGBIC** (15 живых сегментов) | `…1910` / `…2b11` |
| **BanlanX** | `SP611E`, `SP617E`, `SP613E`, `SP620E`, `SP621E` *(BanlanX)* | **RGBIC** (18 режимов + длина) | `0xFFE0` / `0xFFE1` |
| **Triones Dream RGBIC** | `Dream=`, `Dream~`, `Dream#`, `QLAMP` *(HappyLighting)* | **RGBIC** (20 IC-режимов) | `0xFFD5` / `0xFFD9` |
| **Triones / HappyLighting** | `Triones-`, `QHM-`, `BRGlight`, `LEDBlue`, `Dream-` *(HappyLighting)* | RGB (23 режима + PIN-разблокировка) | `0xFFD5` / `0xFFD9` |
| **Govee BLE** | `Govee_H6159`, `GBK_*` | RGB | `…1910` / `…2b11` |
| **LEDDMX** | `LEDDMX-00-`, `LEDDMX-03-` *(LED LAMP)* | RGB | `0xFFE0` / `0xFFE1` |
| **Magic Home / Zengge** | `MagicHome`, `Zengge`, `LEDNET`, `Surplife` | RGB | `0xFFFF` / `0xFF01` |
| **SP110E / BJ_LED / KeepSmile** | `SP110E`, `BJ_LED`, `KS03`, `KeepSmile` | RGB | `0xFFE0` / `0xEE01` / `0xAFD0` |
| **Custom JSON (`HEX-лаборатория`)** | Любые кастомные BLE-контроллеры без пересборки | Настраиваемый | Любые UUID |

---

## 🚀 Быстрый старт (Установка не требуется)

1. Откройте раздел **[Releases](https://github.com/Laprince47/4nect/releases/latest)** и скачайте нужную сборку для Windows 10/11 (x64):
   - **`4NECT-vX.Y.Z-win-x64-standalone.exe`** *(рекомендуется)* — полностью автономная версия «всё включено», запускается сразу без установки .NET 8.
   - **`4NECT-vX.Y.Z-win-x64-lite.exe`** — компактная версия для ПК, где уже установлен [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).
   - Проверить целостность файлов можно по файлу `SHA256SUMS.txt` из релиза.
2. **Если Windows SmartScreen покажет предупреждение:** проект открытый и собирается автоматически на серверах GitHub Actions напрямую из этого репозитория, но пока распространяется без платного EV-сертификата подписи. Нажмите **«Подробнее» → «Выполнить в любом случае»**.
3. **Выключите Bluetooth на телефоне** (если лента раньше управлялась со смартфона — пока телефон держит соединение, ПК её не увидит).
4. Запустите скачанный `.exe`, нажмите **«Найти ленты»** и подключите найденные контроллеры.
5. Если ленты видны, но Bluetooth-адаптер Windows завис и не подключается — нажмите кнопку **`↻ Сброс BT`** прямо рядом с «Найти ленты».

---

## ❓ Частые вопросы (FAQ)

- **Как подключить ленту Lotus Lantern / ELK-BLEDOM / MELK-OA10 к ПК без телефона?**
  Отключите Bluetooth на смартфоне, удалите ленту из системного списка `Параметры Windows → Bluetooth` (если добавляли вручную — 4NECT подключается напрямую через GATT), запустите скачанный файл `4NECT` и нажмите «Найти ленты».
- **Перепутаны цвета (включаю красный — горит зелёный)?**
  Нажмите на иконку настроек (ползунки) у карточки ленты и выберите порядок каналов `GRB` или `BRG` (часто встречается на лентах 3535 / WS2812).
- **Работает ли 4NECT с OpenRGB и SignalRGB?**
  Да! Откройте `Настройки → Сеть (DDP / OpenRGB)`, запустите UDP-приёмник на порту `4048` и добавьте в OpenRGB/SignalRGB устройство WLED/DDP на `127.0.0.1:4048`.

---

## 🛠 Сборка из исходников

```powershell
# Модульные тесты (137 тестов xUnit)
dotnet test tests\4NECT.Tests\4NECT.Tests.csproj -c Release -v minimal

# Сборка Release
dotnet build src\4NECT\4NECT.csproj -c Release -v minimal

# Публикация автономного файла (standalone, без установки .NET 8)
dotnet publish src\4NECT\4NECT.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false

# Публикация компактного файла (lite, требует .NET 8 Desktop Runtime)
dotnet publish src\4NECT\4NECT.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false
```

---

## 🌍 English Summary

**4NECT** is a free, open-source native **Windows 10/11 (.NET 8 WPF)** desktop app to control and synchronize **Bluetooth LE (BLE) RGB & RGBIC LED strips** — a PC replacement for **Lotus Lantern**, **Lotus Lamp X**, **HappyLighting**, **DuoCo Strip**, **BanlanX**, **Magic Home**, and **Govee**.

- **Supported BLE controllers:** `ELK-BLEDOM` / `ELK-BLEDDM` / `ELK-BLEDOB`, `MELK-OA10` / `MELK-OF21` (234 Symphony IC effects + Scene DIY multi-color road flow), `Govee RGBIC` (15 live segments), `BanlanX` (`SP611E` / `SP617E`), `Triones` / `QHM` / `Dream RGBIC`, `LEDDMX`, `Magic Home BLE`, `SP110E`, `BJ_LED`, `KeepSmile`, plus custom JSON BLE protocols via the built-in **HEX Lab**.
- **Features:** Multi-strip synchronized network, full **English & Russian UI** (auto-detects OS language + live switcher in Settings), per-app WASAPI **Music Sync** (Spotify, browser, games, AGC + beat/bass detection), **Ambilight** screen sync + Zonal RGBIC + hybrid Screen+Music mode, **OpenRGB / SignalRGB UDP DDP receiver** (`:4048`), per-strip EMA smoothing & Gamma 2.2 LUT, Windows system theme & accent color, global hotkeys, Windows autostart (`--minimized` to tray), local HTTP API, and 1-click **Bluetooth HCI Reset**.
- **Download:** [Latest Release (`standalone` & `lite`)](https://github.com/Laprince47/4nect/releases/latest) · [Project Website](https://laprince47.github.io/4nect/)

---

## 📄 Лицензия

Проект распространяется под открытой лицензией **[MIT License](LICENSE)** (Copyright © 2026 Laprince47).
