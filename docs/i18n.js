(function () {
  'use strict';

  var STORAGE_KEY = '4nect_lang';

  var EN_TITLES = {
    index: '4NECT — Windows App for Bluetooth RGB & RGBIC LED Strips',
    elk: 'ELK-BLEDOM & Lotus Lantern on PC (Windows) — Connect RGB Strip Without Phone | 4NECT',
    melk: 'MELK-OA10 & Lotus Lamp X on PC (Windows) — 234 Symphony Modes & RGBIC Road Flow | 4NECT',
    happy: 'HappyLighting & Triones on PC (Windows) Without Emulator — QHM & Dream | 4NECT',
    ambi: 'Spotify Music Sync & Screen Ambilight on Regular Bluetooth RGB Strips for PC | 4NECT'
  };

  var EN_DESCRIPTIONS = {
    index: 'Free open-source Windows 10/11 app to control Bluetooth LE RGB and RGBIC LED strips (ELK-BLEDOM, MELK-OA10, Lotus Lantern, HappyLighting, Govee, BanlanX) with per-app Music Sync, Screen Ambilight & OpenRGB DDP.',
    elk: 'Step-by-step guide to connect ELK-BLEDOM, ELK-BLEDDM, ELK-BLEDOB, and LEDBLE (Lotus Lantern / DuoCo) Bluetooth RGB strips directly to Windows 10/11 with 4NECT.',
    melk: 'Dedicated MELK-OA10 / Symphony RGBIC (Lotus Lamp X) driver for Windows 10/11 in 4NECT: all 234 built-in Symphony modes, smooth edge-to-edge Scene DIY road flow, Music Sync & Ambilight.',
    happy: 'Native Windows 10/11 alternative to HappyLighting: connect Triones, QHM, BRGlight, LEDBlue, and Dream RGBIC Bluetooth LED strips directly without Android emulators.',
    ambi: 'Turn any regular Bluetooth RGB or RGBIC strip into Spotify per-app Music Sync, Screen Ambilight, and an OpenRGB / SignalRGB UDP DDP receiver on Windows 10/11.'
  };

  var EN_TEXT = {
    // Shared navigation, buttons & footer
    'nav.home': 'Home',
    'nav.download': 'Download',
    'nav.features': 'Features',
    'nav.controllers': 'Strips & Chips',
    'nav.faq': 'FAQ',
    'nav.ambilight': 'Ambilight & Music',
    'cta.chooseDownload': '⬇ Download 4NECT (v0.3.0)',
    'cta.downloadStd': '⬇ Download Standalone (v0.3.0)',
    'cta.downloadLite': '⬇ Download Lite',
    'cta.githubReleases': 'GitHub Releases',
    'cta.githubSource': 'Source code on GitHub',
    'cta.githubOpen': 'Open on GitHub',
    'cta.githubRepo': 'GitHub Repository',
    'cta.telegram': 'Telegram channel',
    'guides.moreHeading': 'More 4NECT Guides',
    'guide.elk.desc': 'Connect standard RGB strips to Windows without a phone',
    'guide.melk.desc': '234 Symphony effects and edge-to-edge road flow on PC',
    'guide.happy.title': 'HappyLighting / Triones on PC',
    'guide.happy.desc': 'Connect QHM, Triones & Dream RGBIC strips to Windows',
    'guide.ambi.title': 'Music Sync & Ambilight',
    'guide.ambi.desc': 'Spotify, games, screen sync & OpenRGB DDP bridge',
    'footer.home': 'Home',
    'footer.download': 'Download release',
    'footer.appSub': '<strong>4NECT</strong> v0.3.0 — Windows 10/11 (MIT License)',

    // index.html
    'idx.hero.title': 'Control Bluetooth RGB & RGBIC LED Strips from Your PC',
    'idx.hero.lead': 'Free native app for <strong>Windows 10/11</strong> — a desktop replacement for <strong>Lotus Lantern</strong>, <strong>Lotus Lamp X</strong>, and <strong>HappyLighting</strong>. Unites multiple BLE strips into one synchronized network with per-app Music Sync (Spotify &amp; games), Screen Ambilight, and OpenRGB DDP.',
    'idx.hero.meta': 'Windows 10 / 11 (x64) • Self-contained standalone .exe (no .NET 8 needed) & lite build • ~0% idle CPU • MIT License • Bluetooth 4.0+ (BLE)',
    'idx.dl.h2': 'Choose Your Version to Download',
    'idx.dl.sub': 'Both builds include 100% of features, require no installer, and are compiled automatically by GitHub Actions directly from the public source code.',
    'idx.dl.std.title': 'Standalone (All-in-One)',
    'idx.dl.std.sub': 'Download and run right away — nothing extra to install',
    'idx.dl.std.badge': 'Recommended',
    'idx.dl.std.b1': '<strong>Everything included:</strong> runs immediately on any Windows 10/11 (x64) PC without installing .NET 8.',
    'idx.dl.std.b2': '<strong>Single .exe file:</strong> no installer, no admin rights required; settings are stored in <code>%AppData%\\4NECT</code>.',
    'idx.dl.std.b3': '<strong>Footprint:</strong> ~0% idle CPU, ~170 MB RAM (~3–4 s first-launch startup while unpacking bundled runtime).',
    'idx.dl.std.btn': '⬇ Download Standalone (.exe)',
    'idx.dl.ghRelease': 'Open on GitHub ↗',
    'idx.dl.lite.title': 'Lite (Compact)',
    'idx.dl.lite.sub': 'Smaller file, faster launch & ~110 MB less RAM',
    'idx.dl.lite.badge': 'Low RAM',
    'idx.dl.lite.b1': '<strong>3× smaller:</strong> shares the system .NET 8 Runtime — starts faster and stays lighter on your PC.',
    'idx.dl.lite.b2': '<strong>Requirement:</strong> needs <a href="https://dotnet.microsoft.com/en-us/download/dotnet/8.0" target="_blank" rel="noopener">.NET 8 Desktop Runtime (x64)</a> installed.',
    'idx.dl.lite.b3': '<strong>Footprint:</strong> the exact same 100% feature set, ~0% idle CPU, and only ~111 MB RAM.',
    'idx.dl.lite.btn': '⬇ Download Lite (.exe)',
    'idx.dl.dotnetBtn': '.NET 8 Runtime ↗',
    'idx.dl.sha': '🔐 SHA256SUMS.txt',
    'idx.dl.allReleases': '📦 All GitHub Releases',
    'idx.dl.source': '💻 Source Code (MIT)',
    'idx.dl.smartscreen': '🛡️ SmartScreen? Click <strong>More info → Run anyway</strong> (<a href="#faq">why?</a>)',
    'idx.shots.h2': '4NECT Interface in Action',
    'idx.shots.sub': 'Native Material Design 3 layout with zero clutter — click any screenshot to view it in full resolution.',
    'idx.shots.s1.h': '🎨 Synchronized Strip Network & Color Picker',
    'idx.shots.s1.p': 'My Strips sidebar with groups and 1-click Reset BT, live color canvas, 1-click HEX copy, warm/cool white tones, saved presets, and precise R / G / B sliders.',
    'idx.shots.s2.h': '🎵 Per-App Music Sync & Audio Source Picker (WASAPI)',
    'idx.shots.s2.p': 'Live FFT spectrum monitor, instant audio source selector in the header (All PC, browser, Discord, Spotify, games), 5 response feels, and 14 beat/bass-reactive modes.',
    'idx.feat.h2': 'Everything you need for room lighting from your PC',
    'idx.feat.sub': 'Built with C# (.NET 8 WPF) in Material Design 3 with Windows system theme & accent sync, near-zero idle CPU (~0%), low memory footprint, and automatic capture pause outside active modes.',
    'idx.feat.c1.h': '🌐 Synchronized Network & Auto-Drivers',
    'idx.feat.c1.p': 'Connect 2–3 or more Bluetooth LED strips from different controllers simultaneously. The <code>DeviceCapabilities</code> engine automatically selects protocol, EMA smoothing, and Gamma 2.2 correction.',
    'idx.feat.c2.h': '🎵 Per-App Music Sync (WASAPI)',
    'idx.feat.c2.p': 'Capture audio exclusively from Spotify, your browser, a game, or all PC audio. 2048-pt FFT with adaptive Auto-Gain (AGC), BPM detection, and dedicated Sub-Bass mode (32–130 Hz).',
    'idx.feat.c3.h': '🖥️ Screen Ambilight + Screen & Music',
    'idx.feat.c3.p': 'Sync room lighting to your monitor (single-zone or 15-zone RGBIC) and use the hybrid mode where bass kicks and volume dynamically modulate Ambilight brightness and flashes.',
    'idx.feat.c4.h': '🌈 MELK-OA10 Symphony & RGBIC Road Flow',
    'idx.feat.c4.p': 'All 234 built-in Symphony chip effects, hardware speed/brightness control, and ultra-smooth edge-to-edge multi-color road flow right on the chip (Scene DIY Flow).',
    'idx.feat.c5.h': '⚡ 19 Smooth Effects, Strobe & OpenRGB DDP',
    'idx.feat.c5.p': 'Smooth 350 ms crossfade between modes, 10 strobe modes (including music-synced strobe), and UDP DDP receiver (:4048) for OpenRGB, SignalRGB, and LedFx.',
    'idx.feat.c6.h': '🪟 Windows Integration, RU/EN & BT Reset',
    'idx.feat.c6.p': 'Full English &amp; Russian UI (auto-detected from Windows + live switcher), Windows theme &amp; accent sync, Run at Startup (<code>--minimized</code> to tray), hotkeys, Discord/Telegram flashes, near-zero idle CPU, and 1-click <strong>Reset BT</strong>.',
    'idx.ctrl.h2': 'Supported Bluetooth RGB / RGBIC Controllers',
    'idx.ctrl.sub': 'Works with most budget Bluetooth LED strips from AliExpress, Amazon, Ozon & Wildberries — plus add any custom controller via the built-in HEX Lab (JSON).',
    'idx.ctrl.pill.govee': 'Govee RGBIC (15 zones)',
    'idx.ctrl.th1': 'Controller / Driver',
    'idx.ctrl.th2': 'Mobile App Equivalents',
    'idx.ctrl.th3': 'Capabilities in 4NECT',
    'idx.ctrl.r1': 'RGBIC: 234 Symphony effects, Scene DIY road flow, hardware speed & Gamma 2.2',
    'idx.ctrl.r2': 'Synchronized RGB, 19 chip effects, EMA smoothing & Gamma 2.2',
    'idx.ctrl.r3': 'RGBIC: 15 live zones for zonal Ambilight & OpenRGB DDP',
    'idx.ctrl.r4': 'RGBIC: 18 effects (including chip music modes), strip length & speed',
    'idx.ctrl.r5': 'RGB & Dream RGBIC (210 modes), automatic PIN unlock handshake',
    'idx.guides.h2': 'Step-by-Step Guides & Tutorials',
    'idx.guides.sub': 'Detailed setup guides for popular Bluetooth LED controllers on Windows 10/11, Music Sync, and Ambilight.',
    'idx.guides.g1.h': '🔌 ELK-BLEDOM & Lotus Lantern on PC',
    'idx.guides.g1.p': 'Connect ELK-BLEDOM, ELK-BLEDDM, ELK-BLEDOB, and DuoCo strips to Windows without a phone and troubleshoot common issues.',
    'idx.guides.g2.h': '🌈 MELK-OA10 / Lotus Lamp X (RGBIC)',
    'idx.guides.g2.p': 'All 234 built-in Symphony effects and smooth multi-color edge-to-edge road flow (Scene DIY Flow).',
    'idx.guides.g3.h': '⚡ HappyLighting & Triones on Windows',
    'idx.guides.g3.p': 'Control QHM, Triones, BRGlight, and Dream RGBIC controllers directly over BLE without Android emulators.',
    'idx.guides.g4.h': '🎵 Spotify Music Sync & Ambilight',
    'idx.guides.g4.p': 'Per-app music lighting, screen-synced room lighting on regular RGB strips, and OpenRGB DDP bridge.',
    'idx.faq.h2': 'Frequently Asked Questions',
    'idx.faq.q1': 'How do I connect a Bluetooth RGB strip to my Windows PC?',
    'idx.faq.a1': 'First turn Bluetooth completely OFF on your smartphone (otherwise the phone holds the controller), do not pair the strip in Windows Settings, launch the downloaded <code>4NECT</code> executable (the self-contained <code>standalone</code> build works without installing .NET 8), and click <strong>Find strips</strong>.',
    'idx.faq.q2': 'Why does Windows SmartScreen show a warning on first launch?',
    'idx.faq.a2': '4NECT is fully open-source (MIT) and release executables are built automatically by GitHub Actions directly from the public repository (with <code>SHA256SUMS.txt</code> checksums). Because the app is not EV code-signed yet, click <strong>More info → Run anyway</strong> on first run.',
    'idx.faq.q3': 'Strips appear in the scan list, but fail to connect — what should I do?',
    'idx.faq.a3': 'Click the <strong>↻ Reset BT</strong> button next to Find strips: 4NECT performs a 4-step Bluetooth adapter HCI Reset, refreshes the BLE address cache, and reconnects your strips.',
    'idx.faq.q4': 'Which build should I download: standalone or lite?',
    'idx.faq.a4': '<strong>standalone</strong> (~75 MB) includes everything needed and runs immediately on any Windows 10/11 (x64) PC without installing .NET 8. <strong>lite</strong> (~26 MB) uses ~110 MB less RAM and starts faster if you already have <a href="https://dotnet.microsoft.com/en-us/download/dotnet/8.0" target="_blank" rel="noopener">.NET 8 Desktop Runtime (x64)</a> installed. Both builds idle at ~0% CPU.',
    'idx.footer.left': '<strong>4NECT</strong> v0.3.0 — Open-source Windows app (MIT License)',

    // elk-bledom-windows.html
    'elk.crumb': '<a href="./">4NECT</a> → ELK-BLEDOM / Lotus Lantern PC Guide',
    'elk.h1': 'How to Connect ELK-BLEDOM & Lotus Lantern RGB Strips to Windows PC',
    'elk.lead': 'Popular Bluetooth LED strips advertising as <code>ELK-BLEDOM</code>, <code>ELK-BLEDDM</code>, <code>ELK-BLEDOB</code>, <code>LEDBLE</code>, and <code>XROCKER</code> usually require a phone running <strong>Lotus Lantern</strong> or <strong>DuoCo Strip</strong>. The free <strong>4NECT</strong> app lets you control them natively on Windows 10/11 — no phone, no Android emulator, no cloud account.',
    'elk.h2.steps': 'Step-by-step ELK-BLEDOM PC connection',
    'elk.s1': '<strong>Turn off Bluetooth on your smartphone.</strong> The <code>ELK-BLEDOM</code> controller accepts only one BLE connection at a time — if your phone stays connected in the background, Windows cannot discover it.',
    'elk.s2': '<strong>Do not pair the strip in Windows Bluetooth Settings.</strong> If you paired it previously, click Remove Device. 4NECT connects directly via GATT service <code>0xFFF0 / 0xFFF3</code>.',
    'elk.s3': '<strong>Launch <code>4NECT</code></strong> (the <code>standalone</code> build runs on Windows 10/11 without installing .NET 8; the compact <code>lite</code> build requires <a href="https://dotnet.microsoft.com/en-us/download/dotnet/8.0" target="_blank" rel="noopener">.NET 8 Desktop Runtime</a>) and click <strong>Find strips</strong> in the left sidebar.',
    'elk.s4': '<strong>Click Connect</strong> next to your strip (<code>ELK-BLEDOM</code>, <code>ELK-BLEDDM</code>, <code>ELK-BLEDOB</code>, etc.). The auto-driver automatically configures protocol, Gamma 2.2 correction, and optimal smoothing.',
    'elk.h2.feat': 'What 4NECT unlocks on ELK-BLEDOM strips',
    'elk.f1': '<strong>Sync 2–3+ strips into one network:</strong> change colors, pulse to the beat, or mirror your monitor in lockstep across all strips.',
    'elk.f2': '<strong>Silky dark transitions (Gamma 2.2 + EMA):</strong> eliminates stepped PWM flicker on budget LED controllers.',
    'elk.f3': '<strong>19 built-in chip modes + 19 smooth PC effects + strobe.</strong>',
    'elk.f4': '<strong>Per-app Music Sync:</strong> capture audio from Spotify, browser, games, or all PC sound via WASAPI.',
    'elk.f5': '<strong>1-click Reset BT button:</strong> if a Windows Bluetooth dongle (like CSR8510) stalls and refuses connections to visible strips, 1 click runs an HCI Reset, warms up the BLE cache, and reconnects the network.',
    'elk.h2.trouble': 'Common issues & quick fixes',
    'elk.t1.h': 'Colors are swapped (red shows as green or blue)',
    'elk.t1.p': 'Click the settings sliders icon on your strip card → change <strong>Channel Order</strong> (typically <code>GRB</code> or <code>BRG</code>) and verify with the Red / Green / Blue test buttons.',
    'elk.t2.h': 'Strip is visible in scan results, but won\'t connect',
    'elk.t2.p': 'Click <strong>↻ Reset BT</strong> next to Find strips. 4NECT restarts the Bluetooth radio, refreshes the BLE address cache, and reconnects all strips automatically.',
    'elk.shot.cap': '4NECT on Windows: ELK-BLEDDM and ELK-BLEDOB strips synced in one group, 1-click Reset BT, and live network-wide color picker.',

    // melk-oa10-pc.html
    'melk.crumb': '<a href="./">4NECT</a> → MELK-OA10 / Lotus Lamp X Driver',
    'melk.tag': 'RGBIC • 234 Symphony Modes • Scene DIY Flow',
    'melk.h1': 'Control MELK-OA10 & Lotus Lamp X RGBIC Strips from Windows PC',
    'melk.lead': 'Most PC apps misdetect <code>MELK-OA10</code>, <code>MELK-OA21</code>, <code>MELK-OF21</code>, <code>MELK-OC10</code>, <code>MELK-OF10</code>, and <code>MELK-OG10</code> as basic single-color RGB strips. <strong>4NECT v0.3.0</strong> includes a dedicated <strong>MELK-OA10 / Symphony RGBIC</strong> driver that unlocks the full hardware capabilities of Lotus Lamp X on Windows 10/11.',
    'melk.h2.feat': 'Exclusive MELK-OA10 features in 4NECT',
    'melk.f1': '<strong>Auto-driver on connect:</strong> 4NECT automatically recognizes <code>MELK-OA10</code>, adds the <strong>RGBIC</strong> badge to its card, and enables Gamma 2.2 plus step-free transition smoothing.',
    'melk.f2': '<strong>Ultra-smooth edge-to-edge road flow (Scene DIY Flow):</strong> uploads a 10-point multi-color gradient directly to the strip microcontroller (<code>7E 32 / 7E 33 / 7E 34</code>) in Static or continuous Flowing mode.',
    'melk.f3': '<strong>All 234 built-in Symphony effects (0–233):</strong> category filters (Curtains, Flowing Water, Comets, Streams, Stacking, Transitions) plus curated road presets inside Strip Settings and Effects.',
    'melk.f4': '<strong>True hardware speed &amp; brightness:</strong> uses proper chip speed (<code>7E 04 02</code>) and brightness (<code>7E 07 01</code>) commands without breaking onboard effects.',
    'melk.f5': '<strong>Instant return to synchronized network:</strong> switch any global mode (Color, Music Sync, Screen) or click Return to Network — <code>MELK-OA10</code> immediately rejoins the rest of your strips in sync.',
    'melk.h2.models': 'Supported MELK-Ox series models',
    'melk.models.p': 'Auto-detected models: <code>MELK-OA10</code>, <code>MELK-OA21</code>, <code>MELK-OF21</code>, <code>MELK-OC10</code>, <code>MELK-OF10</code>, <code>MELK-OG10</code>. If your <strong>Lotus Lamp X</strong> strip advertises under a different name, select <em>"MELK-OA10 / Symphony RGBIC (Lotus Lamp X)"</em> manually in Strip Settings.',

    // happylighting-pc.html
    'happy.crumb': '<a href="./">4NECT</a> → HappyLighting / Triones on PC',
    'happy.h1': 'HappyLighting on Windows PC Without an Emulator — Control Triones, QHM & Dream',
    'happy.lead': 'The <strong>HappyLighting</strong> mobile app has no official Windows client, and Android emulators do not pass through Bluetooth LE. <strong>4NECT</strong> natively supports the HappyLighting protocol family on Windows 10/11 over direct BLE GATT — no system pairing and no phone needed.',
    'happy.h2.ctrl': 'Supported HappyLighting controllers',
    'happy.c1': '<strong>Standard RGB (<code>0x56</code> &amp; fast stream <code>0x78</code>):</strong> <code>Triones-</code>, <code>QHM-</code>, <code>BRGlight</code>, <code>LEDBlue</code>, <code>Dream-</code> (services <code>0xFFD5 / 0xFFD9</code>, <code>0xFFE5 / 0xFFE9</code>).',
    'happy.c2': '<strong>Addressable Dream RGBIC:</strong> <code>Dream=</code>, <code>Dream~</code>, <code>Dream#</code>, <code>QLAMP</code> — with 210 onboard IC modes.',
    'happy.c3': '<strong>Automatic PIN unlock:</strong> 4NECT sends the <code>CF 01 02 03 04 FC</code> unlock handshake automatically upon connecting.',
    'happy.h2.steps': 'How to connect a HappyLighting / QHM strip to Windows',
    'happy.s1': 'Turn Bluetooth completely off on your smartphone (otherwise your phone keeps a background connection and <code>QHM-</code> / <code>Triones-</code> stops advertising).',
    'happy.s2': 'Make sure the strip is not paired in Windows Settings → Bluetooth &amp; devices (if listed, remove it).',
    'happy.s3': 'Launch <code>4NECT</code> (the <code>standalone</code> build runs on Windows 10/11 without installing .NET 8) and click <strong>Find strips</strong> — 4NECT uses Active BLE Scanning to capture device names from Scan Response packets.',
    'happy.s4': 'If the controller doesn\'t react to colors, open Strip Settings and click <strong>Auto-detect protocol</strong> (tests <code>Triones</code>, <code>Triones Fast</code>, <code>Triones Dream</code>, and all other profiles).',

    // ambilight-music-rgb.html
    'ambi.crumb': '<a href="./">4NECT</a> → Music Sync &amp; Ambilight',
    'ambi.h1': 'Spotify Music Sync & Screen Ambilight on Any Bluetooth RGB Strip (No Arduino)',
    'ambi.lead': 'No need to buy expensive monitor-camera kits or solder an Arduino controller. <strong>4NECT</strong> turns an ordinary Bluetooth LED strip (<code>ELK-BLEDOM</code>, <code>MELK-OA10</code>, <code>Govee</code>, <code>Triones</code>, <code>BanlanX</code>) into live room Ambilight and smart Music Sync directly on Windows 10/11.',
    'ambi.h2.music': 'Per-app Music Sync (Spotify, browser, games)',
    'ambi.m1': '<strong>Single-window audio capture (WASAPI Process Loopback):</strong> click <code>♫ All PC ▾</code> at the top of the Light Monitor and pick only <strong>Spotify</strong>, <strong>Chrome</strong>, or a specific game — Discord voices and Windows pings won\'t interfere with the beat.',
    'ambi.m2': '<strong>Adaptive Auto-Gain (AGC) + 2048-pt FFT:</strong> reacts evenly at 15% volume at night and 100% volume at a party, without flickering in silence. Automatically pauses capture outside Music modes to keep idle CPU near 0%.',
    'ambi.m3': '<strong>Sub-Bass mode (32–130 Hz) &amp; 14 music scenarios:</strong> from cozy ambient evening waves to punchy club bass and music-reactive strobe.',
    'ambi.h2.screen': 'Screen Ambilight & Screen + Music hybrid',
    'ambi.s1': '<strong>For standard RGB strips:</strong> edge sampling, full-frame mood, vibrant accent, or multi-strip room panorama with automatic black-bar letterboxing removal.',
    'ambi.s2': '<strong>For Govee RGBIC (15 zones):</strong> visual mapper assigning segments <code>S1–S15</code> to the Left, Top, Right, and Bottom edges of your monitor.',
    'ambi.s3': '<strong>Screen + Music hybrid:</strong> takes colors from your monitor while audio volume and bass hits dynamically modulate brightness and beat flashes.',
    'ambi.h2.ddp': 'OpenRGB & SignalRGB Bridge (UDP DDP :4048)',
    'ambi.ddp.p': 'If you use <strong>OpenRGB Effects</strong>, <strong>SignalRGB</strong>, or <strong>LedFx</strong> for PC lighting, enable the UDP receiver on port <code>4048</code> in <code>Settings → Network (DDP)</code> and add a WLED/DDP device at <code>127.0.0.1:4048</code> — your Bluetooth strips will sync right alongside your fans and keyboard.',
    'ambi.shot.cap': 'Music Sync tab in 4NECT: per-app audio source selector (All PC, browser, Discord, games), 5 response feels, 14 music modes, and smoothness / beat-reactivity sliders.'
  };

  var ruTitle = document.title;
  var metaDesc = document.querySelector('meta[name="description"]');
  var ruMetaDesc = metaDesc ? metaDesc.getAttribute('content') : '';

  function readSavedLang() {
    try {
      var v = window.localStorage.getItem(STORAGE_KEY);
      if (v === 'ru' || v === 'en') return v;
    } catch (_) {}
    return null;
  }

  function saveLang(lang) {
    try {
      window.localStorage.setItem(STORAGE_KEY, lang);
    } catch (_) {}
  }

  function detectInitialLang() {
    try {
      var params = new URLSearchParams(window.location.search);
      var q = (params.get('lang') || '').toLowerCase();
      if (q === 'ru' || q === 'en') {
        saveLang(q);
        return q;
      }
    } catch (_) {}

    var saved = readSavedLang();
    if (saved) return saved;

    var navLang = (navigator.language || navigator.userLanguage || 'ru').toLowerCase();
    return navLang.indexOf('ru') === 0 ? 'ru' : 'en';
  }

  function applyLanguage(lang, persist) {
    if (lang !== 'ru' && lang !== 'en') lang = 'ru';
    if (persist) saveLang(lang);

    document.documentElement.lang = lang;

    var page = (document.body && document.body.getAttribute('data-page')) || '';
    if (lang === 'en' && EN_TITLES[page]) {
      document.title = EN_TITLES[page];
    } else {
      document.title = ruTitle;
    }

    if (metaDesc) {
      metaDesc.setAttribute('content', (lang === 'en' && EN_DESCRIPTIONS[page]) ? EN_DESCRIPTIONS[page] : ruMetaDesc);
    }

    var textEls = document.querySelectorAll('[data-i18n]');
    for (var i = 0; i < textEls.length; i++) {
      var el = textEls[i];
      if (!el.hasAttribute('data-ru-orig')) {
        el.setAttribute('data-ru-orig', el.textContent);
      }
      var key = el.getAttribute('data-i18n');
      if (lang === 'en' && Object.prototype.hasOwnProperty.call(EN_TEXT, key)) {
        el.textContent = EN_TEXT[key];
      } else {
        el.textContent = el.getAttribute('data-ru-orig');
      }
    }

    var htmlEls = document.querySelectorAll('[data-i18n-html]');
    for (var j = 0; j < htmlEls.length; j++) {
      var hel = htmlEls[j];
      if (!hel.hasAttribute('data-ru-orig-html')) {
        hel.setAttribute('data-ru-orig-html', hel.innerHTML);
      }
      var hkey = hel.getAttribute('data-i18n-html');
      if (lang === 'en' && Object.prototype.hasOwnProperty.call(EN_TEXT, hkey)) {
        hel.innerHTML = EN_TEXT[hkey];
      } else {
        hel.innerHTML = hel.getAttribute('data-ru-orig-html');
      }
    }

    var btns = document.querySelectorAll('[data-set-lang]');
    for (var k = 0; k < btns.length; k++) {
      var btn = btns[k];
      var isActive = btn.getAttribute('data-set-lang') === lang;
      btn.classList.toggle('active', isActive);
      btn.setAttribute('aria-pressed', isActive ? 'true' : 'false');
    }
  }

  function syncLatestReleaseAssets() {
    if (typeof window.fetch !== 'function') return;
    if (!document.querySelector('[data-release-asset]')) return;

    window.fetch('https://api.github.com/repos/Laprince47/4nect/releases/latest', {
      headers: { Accept: 'application/vnd.github+json' }
    })
      .then(function (r) { return r.ok ? r.json() : null; })
      .then(function (rel) {
        if (!rel || !Array.isArray(rel.assets)) return;
        var map = {};
        for (var i = 0; i < rel.assets.length; i++) {
          var a = rel.assets[i];
          var n = (a.name || '').toLowerCase();
          if (n.indexOf('standalone') !== -1 && n.slice(-4) === '.exe') map.standalone = a;
          else if (n.indexOf('lite') !== -1 && n.slice(-4) === '.exe') map.lite = a;
          else if (n === 'sha256sums.txt') map.sha256 = a;
        }

        var links = document.querySelectorAll('[data-release-asset]');
        for (var j = 0; j < links.length; j++) {
          var el = links[j];
          var kind = el.getAttribute('data-release-asset');
          if (map[kind] && map[kind].browser_download_url) {
            el.setAttribute('href', map[kind].browser_download_url);
          }
        }

        var names = document.querySelectorAll('[data-release-filename]');
        for (var m = 0; m < names.length; m++) {
          var nel = names[m];
          var nkind = nel.getAttribute('data-release-filename');
          if (map[nkind] && map[nkind].name) {
            nel.textContent = map[nkind].name;
          }
        }

        var sizes = document.querySelectorAll('[data-release-size]');
        for (var s = 0; s < sizes.length; s++) {
          var sel = sizes[s];
          var skind = sel.getAttribute('data-release-size');
          if (map[skind] && map[skind].size > 0) {
            var mb = (map[skind].size / (1024 * 1024)).toFixed(1);
            sel.textContent = mb + ' MB';
          }
        }
      })
      .catch(function () {});
  }

  function init() {
    var btns = document.querySelectorAll('[data-set-lang]');
    for (var i = 0; i < btns.length; i++) {
      btns[i].addEventListener('click', function (e) {
        var targetLang = e.currentTarget.getAttribute('data-set-lang');
        applyLanguage(targetLang, true);
      });
    }
    applyLanguage(detectInitialLang(), false);
    syncLatestReleaseAssets();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
})();
