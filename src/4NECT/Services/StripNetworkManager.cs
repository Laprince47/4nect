using System.Collections.Concurrent;
using System.Diagnostics;
using FourNect.Core.Audio;
using FourNect.Core.Effects;
using FourNect.Core.Models;
using FourNect.Core.Network;
using FourNect.Core.Protocols;
using FourNect.Core.Screen;

namespace FourNect.Services;

public sealed record NetworkFrameSnapshot(
    AudioAnalysisFrame Audio,
    ScreenAnalysisFrame Screen,
    DdpFrame Ddp,
    IReadOnlyDictionary<string, StripFrame> StripFrames,
    RgbColor MasterPreviewColor);

public sealed class StripNetworkManager : IDisposable
{
    public const string AllGroupsName = "Все ленты";
    public const int EngineFps = 60;

    private readonly ConfigStore _configStore;
    private readonly WasapiAudioService _audioService;
    private readonly BleStripTransport _bleTransport;
    private readonly ScreenCaptureService _screenService = new();
    private readonly DdpReceiverService _ddpService = new();
    private readonly LightEngine _lightEngine = new();
    private readonly StripColorProcessor _bleOutputProcessor = new();
    private readonly HardwareEffectStateTracker _hardwareEffects = new();
    private readonly ConcurrentDictionary<string, StripConnectionState> _stripStates = new();
    private readonly ConcurrentDictionary<string, string> _stripStatusNotes = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _configLock = new();
    private readonly object _overlayLock = new();

    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private Task? _reconnectTask;
    private double _lastTickSeconds;
    private double _lastInteractiveChangeSeconds;
    private volatile bool _isResettingBluetooth;
    private bool _disposed;
    private readonly ConcurrentDictionary<string, byte> _manuallyDisconnectedIds = new();
    private readonly ConcurrentDictionary<string, byte> _reconnectingIds = new();
    private readonly ConcurrentDictionary<string, long> _stripToggleSeq = new();
    private readonly ConcurrentDictionary<string, byte> _poweringOnStripIds = new();
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);
    private int _forceNextFrameFlag;

    private long _notifStartTickMs;
    private long _notifDurationMs;
    private RgbColor _notifColor = RgbColor.White;
    private NotificationFlashStyle _notifStyle = NotificationFlashStyle.DoubleBlink;

    // Peak beat latch so brief 25ms audio kicks between 150-220ms multi-strip BLE ticks are never missed
    private long _lastConsumedBroadcastSeq;
    private bool _latchedIsBeat;
    private bool _latchedIsKick;
    private float _latchedBeatPulse;
    private float _latchedKickPulse;
    private float _latchedBass;

    public AppConfig Config { get; }
    public WasapiAudioService AudioService => _audioService;
    public BleStripTransport BleTransport => _bleTransport;
    public ScreenCaptureService ScreenService => _screenService;
    public DdpReceiverService DdpService => _ddpService;
    public HardwareEffectStateTracker HardwareEffects => _hardwareEffects;

    public bool IsStripRunningHardwareEffect(string stripId) => _hardwareEffects.IsRunning(stripId);

    public DeviceCapabilities GetStripCapabilities(LedStripConfig strip) => StripDriverRegistry.Resolve(strip);

    public event Action<NetworkFrameSnapshot>? FrameUpdated;
    public event Action? ConfigChanged;
    public event Action? ExternalStateChanged;
    public event Action<string, StripConnectionState, string>? StripStateChanged;

    public StripNetworkManager(ConfigStore configStore, WasapiAudioService audioService, BleStripTransport bleTransport)
    {
        _configStore = configStore;
        _audioService = audioService;
        _bleTransport = bleTransport;
        LedProtocolRegistry.ReloadCustomProtocolsFromDirectory();
        Config = _configStore.Load();

        _audioService.UpdateSettings(Config.AudioSettings);

        foreach (var strip in Config.Strips)
        {
            // Resolve auto-driver capabilities for saved Auto strips without overwriting existing manual settings
            if (!strip.IsVirtual && strip.Protocol == StripProtocol.Auto)
            {
                var caps = StripDriverRegistry.Resolve(strip);
                strip.ResolvedProtocol = caps.ProtocolId;
            }

            _stripStates[strip.Id] = strip.IsVirtual
                ? StripConnectionState.VirtualReady
                : StripConnectionState.Disconnected;
            _stripStatusNotes[strip.Id] = strip.IsVirtual ? "Виртуальная" : "Отключена";
        }

        _bleTransport.StripStateChanged += OnBleStripStateChanged;
        _bleTransport.StripUnexpectedlyDisconnected += OnBleStripUnexpectedlyDisconnected;
    }

    public void Start()
    {
        if (_loopTask != null) return;

        SyncCaptureServicesWithMode();
        if (Config.ControlMode == ControlMode.DdpNetwork && Config.DdpSettings.AutoStartWithMode)
        {
            _ddpService.Start(Config.DdpSettings.Port);
        }

        _lastTickSeconds = _clock.Elapsed.TotalSeconds;
        _lastInteractiveChangeSeconds = _lastTickSeconds;
        _loopCts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunEngineLoopAsync(_loopCts.Token));
        _reconnectTask = Task.Run(() => RunReconnectWatchdogAsync(_loopCts.Token));
    }

    public void SaveConfig(bool immediate = false)
    {
        lock (_configLock)
        {
            Config.TargetFps = EngineFps;
            Config.AudioSettings.TargetFps = EngineFps;
            if (immediate)
                _configStore.Save(Config);
            else
                _configStore.SaveDebounced(Config);
        }
    }

    public void NotifyInteractiveChange(bool resetSmoothing = false, bool saveDebounced = true)
    {
        // Any general network mode/color/brightness change cleanly returns all strips from hardware chip mode
        _hardwareEffects.ClearAll();
        if (resetSmoothing)
            _lightEngine.ResetSmoothing();

        _lastInteractiveChangeSeconds = _clock.Elapsed.TotalSeconds;
        Interlocked.Exchange(ref _forceNextFrameFlag, 1);
        if (_wakeSignal.CurrentCount == 0)
        {
            try { _wakeSignal.Release(); } catch { }
        }

        if (saveDebounced)
            SaveConfig(immediate: false);
    }

    public async Task ReturnStripToNetworkAsync(string stripId)
    {
        _hardwareEffects.Clear(stripId);
        Interlocked.Exchange(ref _forceNextFrameFlag, 1);
        if (_wakeSignal.CurrentCount == 0)
        {
            try { _wakeSignal.Release(); } catch { }
        }

        LedStripConfig? strip;
        bool masterPower;
        ControlMode mode;
        RgbColor staticColor;
        double masterBrightness;
        lock (_configLock)
        {
            strip = Config.Strips.FirstOrDefault(s => s.Id == stripId);
            masterPower = Config.MasterPower;
            mode = Config.ControlMode;
            staticColor = RgbColor.FromHexOrDefault(Config.StaticColorHex, new RgbColor(124, 58, 237));
            masterBrightness = Config.MasterBrightness;
        }

        if (strip != null && masterPower && strip.IsEnabledInSync && !strip.IsVirtual &&
            _bleTransport.IsConnected(strip.Id) && mode == ControlMode.StaticColor)
        {
            double stripScale = Math.Clamp(masterBrightness, 0.0, 1.0) * Math.Clamp(strip.BrightnessScale, 0.05, 1.0);
            RgbColor targetColor = strip.ApplyWhiteBalance(staticColor.Scale(stripScale));
            _bleOutputProcessor.ApplyEma(strip.Id, targetColor, 0.0, 0.03, isStrobeMode: false);
            RgbColor bleColor = strip.GammaCorrectionEnabled
                ? StripColorProcessor.ApplyGamma22(targetColor)
                : targetColor;

            await _bleTransport.SendColorAsync(
                strip.Id,
                bleColor,
                strip.EffectiveProtocol,
                strip.ColorOrder,
                force: true,
                targetFps: EngineFps,
                customProtocolId: strip.CustomProtocolId);
        }
    }

    public void ReturnAllStripsToNetwork()
    {
        NotifyInteractiveChange(resetSmoothing: false, saveDebounced: false);
    }

    public void SetTargetFps(int fps, bool saveDebounced = true)
    {
        lock (_configLock)
        {
            Config.TargetFps = EngineFps;
            Config.AudioSettings.TargetFps = EngineFps;
        }
        NotifyInteractiveChange(resetSmoothing: false, saveDebounced: saveDebounced);
    }

    public StripConnectionState GetStripState(string stripId)
        => _stripStates.TryGetValue(stripId, out var st) ? st : StripConnectionState.Disconnected;

    public string GetStripNote(string stripId)
        => _stripStatusNotes.TryGetValue(stripId, out var note) ? note : string.Empty;

    public IReadOnlyList<LedStripConfig> GetStripsInActiveGroup()
    {
        lock (_configLock)
        {
            var query = Config.Strips.OrderBy(s => s.OrderIndex).AsEnumerable();
            if (!string.Equals(Config.ActiveGroup, AllGroupsName, StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(s => string.Equals(s.GroupName, Config.ActiveGroup, StringComparison.OrdinalIgnoreCase));
            }
            return query.ToList();
        }
    }

    public IReadOnlyList<LedStripConfig> GetSyncTargetStrips()
        => GetStripsInActiveGroup().Where(s => s.IsEnabledInSync).ToList();

    public async Task SetMasterPowerAsync(bool on)
    {
        lock (_configLock)
        {
            Config.MasterPower = on;
        }
        if (!on)
        {
            _hardwareEffects.ClearAll();
            _bleOutputProcessor.Reset();
        }
        SyncCaptureServicesWithMode();
        SaveConfig();

        var targets = GetSyncTargetStrips().Where(s => !s.IsVirtual).ToList();
        var tasks = targets.Select(async s =>
        {
            var packets = LedProtocolRegistry.Get(s.EffectiveProtocol, s.CustomProtocolId).BuildPowerPacket(on);
            bool hasPackets = packets.Any(p => p.Length > 0);
            if (!on)
            {
                await _bleTransport.SendColorAsync(
                    s.Id,
                    RgbColor.Black,
                    s.EffectiveProtocol,
                    s.ColorOrder,
                    force: true,
                    targetFps: EngineFps,
                    customProtocolId: s.CustomProtocolId);
            }
            if (hasPackets)
                await _bleTransport.SendRawPacketsAsync(s.Id, packets);
        });
        await Task.WhenAll(tasks);

        if (on)
        {
            // Force resend current color immediately after power on (only sync-enabled strips not running hardware effects)
            await PushImmediateColorAsync(force: true);
        }

        ConfigChanged?.Invoke();
        ExternalStateChanged?.Invoke();
    }

    /// <summary>
    /// Enables or disables an individual strip in the synchronized network.
    /// Turning OFF immediately removes it from engine dispatch and sends a real power-off command (or black fallback)
    /// without touching other strips' queues or LightEngine phase/time.
    /// Turning ON powers the strip on (when MasterPower is ON) and rejoins the live animation phase seamlessly.
    /// </summary>
    public async Task SetStripEnabledInSyncAsync(string stripId, bool enabled)
    {
        LedStripConfig? strip;
        bool masterPower;
        ControlMode currentMode;
        RgbColor staticColor;
        double masterBrightness;

        long mySeq = _stripToggleSeq.AddOrUpdate(stripId, 1, (_, prev) => prev + 1);

        lock (_configLock)
        {
            strip = Config.Strips.FirstOrDefault(s => s.Id == stripId);
            if (strip == null)
                return;

            strip.IsEnabledInSync = enabled;
            masterPower = Config.MasterPower;
            currentMode = Config.ControlMode;
            staticColor = RgbColor.FromHexOrDefault(Config.StaticColorHex, new RgbColor(124, 58, 237));
            masterBrightness = Config.MasterBrightness;
        }

        SaveConfig(immediate: false);

        if (!enabled)
        {
            _hardwareEffects.Clear(stripId);
            _poweringOnStripIds.TryRemove(stripId, out _);
            _bleOutputProcessor.Reset(stripId);

            if (strip.IsVirtual || !_bleTransport.IsConnected(stripId))
                return;

            var powerOffPackets = LedProtocolRegistry.Get(strip.EffectiveProtocol, strip.CustomProtocolId)
                .BuildPowerPacket(false);
            bool hasPowerOffCmd = powerOffPackets.Any(p => p.Length > 0);

            // Clear any single-slot pending frame on this strip and extinguish LEDs immediately
            await _bleTransport.SendColorAsync(
                strip.Id,
                RgbColor.Black,
                strip.EffectiveProtocol,
                strip.ColorOrder,
                force: true,
                targetFps: EngineFps,
                customProtocolId: strip.CustomProtocolId);

            if (hasPowerOffCmd &&
                _stripToggleSeq.TryGetValue(stripId, out long curOffSeq) &&
                curOffSeq == mySeq)
            {
                await _bleTransport.SendRawPacketsAsync(strip.Id, powerOffPackets);
            }
            return;
        }

        // Turning ON: leave LightEngine phase & clock untouched; only power on when global MasterPower is ON
        if (!masterPower || strip.IsVirtual || !_bleTransport.IsConnected(stripId))
            return;

        _poweringOnStripIds[stripId] = 0;
        try
        {
            var powerOnPackets = LedProtocolRegistry.Get(strip.EffectiveProtocol, strip.CustomProtocolId)
                .BuildPowerPacket(true);
            if (powerOnPackets.Any(p => p.Length > 0))
            {
                await _bleTransport.SendRawPacketsAsync(strip.Id, powerOnPackets);
            }

            if (!_stripToggleSeq.TryGetValue(stripId, out long curOnSeq) || curOnSeq != mySeq)
                return;

            // In static color mode, push the current color immediately to this strip so it lights up at once
            if (currentMode == ControlMode.StaticColor && !_hardwareEffects.IsRunning(strip.Id))
            {
                double stripScale = Math.Clamp(masterBrightness, 0.0, 1.0) * Math.Clamp(strip.BrightnessScale, 0.05, 1.0);
                RgbColor targetColor = strip.ApplyWhiteBalance(staticColor.Scale(stripScale));
                _bleOutputProcessor.ApplyEma(strip.Id, targetColor, 0.0, 0.03, isStrobeMode: false);
                RgbColor bleColor = strip.GammaCorrectionEnabled
                    ? StripColorProcessor.ApplyGamma22(targetColor)
                    : targetColor;

                await _bleTransport.SendColorAsync(
                    strip.Id,
                    bleColor,
                    strip.EffectiveProtocol,
                    strip.ColorOrder,
                    force: true,
                    targetFps: EngineFps,
                    customProtocolId: strip.CustomProtocolId);
            }
        }
        finally
        {
            _poweringOnStripIds.TryRemove(stripId, out _);
        }
    }

    public void EnsureAudioStartedIfNeeded()
    {
        SyncCaptureServicesWithMode();
    }

    private void SyncCaptureServicesWithMode()
    {
        bool masterPower;
        ControlMode mode;
        StrobeMode strobeMode;
        lock (_configLock)
        {
            masterPower = Config.MasterPower;
            mode = Config.ControlMode;
            strobeMode = Config.StrobeMode;
        }

        bool needAudio = masterPower &&
                         (mode is ControlMode.MusicSync or ControlMode.ScreenMusicSync ||
                          (mode == ControlMode.Strobe && strobeMode.IsMusicStrobe()));

        if (needAudio)
        {
            if (!_audioService.IsCapturing && !_audioService.IsWaitingForApp)
                _ = _audioService.StartFromSettingsAsync(Config.AudioSettings);
        }
        else if (_audioService.IsCapturing || _audioService.IsWaitingForApp)
        {
            _ = _audioService.StopAsync();
        }

        bool needScreen = masterPower && mode is ControlMode.ScreenSync or ControlMode.ScreenMusicSync;
        if (needScreen)
        {
            if (!_screenService.IsCapturing)
                _screenService.Start();
        }
        else if (_screenService.IsCapturing)
        {
            _screenService.Stop();
        }
    }

    public void SetControlMode(ControlMode mode, bool notifyExternal = false)
    {
        lock (_configLock)
        {
            Config.ControlMode = mode;
        }

        SyncCaptureServicesWithMode();
        if (mode == ControlMode.DdpNetwork && Config.DdpSettings.AutoStartWithMode && !_ddpService.IsListening)
        {
            _ddpService.Start(Config.DdpSettings.Port);
        }

        if (mode == ControlMode.Strobe)
            _bleOutputProcessor.Reset();

        NotifyInteractiveChange(resetSmoothing: true, saveDebounced: true);
        if (notifyExternal)
            ExternalStateChanged?.Invoke();
    }

    public void TriggerNotificationFlash(RgbColor color, NotificationFlashStyle style, double durationSeconds = 1.5)
    {
        lock (_overlayLock)
        {
            _notifColor = color;
            _notifStyle = style;
            _notifStartTickMs = Environment.TickCount64;
            _notifDurationMs = Math.Clamp((long)Math.Round(durationSeconds * 1000.0), 400, 5000);
        }

        NotifyInteractiveChange(resetSmoothing: false, saveDebounced: false);
    }

    public void RemoveGroup(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, AllGroupsName, StringComparison.OrdinalIgnoreCase))
            return;

        lock (_configLock)
        {
            if (Config.Groups.Count <= 1) return;
            Config.Groups.RemoveAll(g => string.Equals(g, name, StringComparison.OrdinalIgnoreCase));
            string fallback = Config.Groups.FirstOrDefault() ?? "Общая сеть";
            foreach (var s in Config.Strips)
            {
                if (string.Equals(s.GroupName, name, StringComparison.OrdinalIgnoreCase))
                    s.GroupName = fallback;
            }
            if (string.Equals(Config.ActiveGroup, name, StringComparison.OrdinalIgnoreCase))
                Config.ActiveGroup = AllGroupsName;
        }
        SaveConfig();
        ConfigChanged?.Invoke();
    }

    public void SetStripGroup(string stripId, string groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName)) return;
        lock (_configLock)
        {
            var strip = Config.Strips.FirstOrDefault(s => s.Id == stripId);
            if (strip == null) return;
            strip.GroupName = groupName;
            if (!Config.Groups.Any(g => string.Equals(g, groupName, StringComparison.OrdinalIgnoreCase)))
                Config.Groups.Add(groupName);
        }
        SaveConfig();
        ConfigChanged?.Invoke();
    }

    public ControlMode CyclePrimaryControlMode()
    {
        ControlMode next;
        lock (_configLock)
        {
            next = Config.ControlMode switch
            {
                ControlMode.StaticColor => ControlMode.MusicSync,
                ControlMode.MusicSync => ControlMode.ScreenSync,
                ControlMode.ScreenSync => ControlMode.ScreenMusicSync,
                _ => ControlMode.StaticColor
            };
        }

        SetControlMode(next, notifyExternal: true);
        return next;
    }

    public double SetMasterBrightness(double brightness0To1, bool notifyExternal = true)
    {
        double clamped = Math.Clamp(Math.Round(brightness0To1, 2), 0.05, 1.0);
        lock (_configLock)
        {
            Config.MasterBrightness = clamped;
        }
        NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
        if (notifyExternal)
            ExternalStateChanged?.Invoke();
        return clamped;
    }

    public double AdjustMasterBrightness(double delta)
    {
        double current;
        lock (_configLock)
        {
            current = Config.MasterBrightness;
        }
        return SetMasterBrightness(current + delta, notifyExternal: true);
    }

    public bool SetStaticColorHex(string hex, bool switchToStaticMode = false)
    {
        if (!RgbColor.TryParseHex(hex, out var parsed))
            return false;

        lock (_configLock)
        {
            Config.StaticColorHex = parsed.ToHex();
            if (switchToStaticMode)
                Config.ControlMode = ControlMode.StaticColor;
        }
        NotifyInteractiveChange(resetSmoothing: switchToStaticMode, saveDebounced: true);
        ExternalStateChanged?.Invoke();
        return true;
    }

    public void SetActiveGroup(string groupName)
    {
        lock (_configLock)
        {
            Config.ActiveGroup = string.IsNullOrWhiteSpace(groupName) ? AllGroupsName : groupName;
        }
        NotifyInteractiveChange(resetSmoothing: false, saveDebounced: true);
        ConfigChanged?.Invoke();
    }

    public void AddGroup(string name)
    {
        string trimmed = name.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return;
        if (string.Equals(trimmed, AllGroupsName, StringComparison.OrdinalIgnoreCase)) return;

        lock (_configLock)
        {
            if (!Config.Groups.Any(g => string.Equals(g, trimmed, StringComparison.OrdinalIgnoreCase)))
                Config.Groups.Add(trimmed);
        }
        SaveConfig();
        ConfigChanged?.Invoke();
    }

    public async Task<LedStripConfig> AddBleStripAsync(DiscoveredBleDevice device)
    {
        LedStripConfig? existing;
        lock (_configLock)
        {
            existing = Config.Strips.FirstOrDefault(s => !s.IsVirtual && s.BleAddress == device.Address);
        }

        if (existing != null)
        {
            _manuallyDisconnectedIds.TryRemove(existing.Id, out _);
            await ConnectStripAsync(existing.Id);
            return existing;
        }

        string defaultGroup = string.Equals(Config.ActiveGroup, AllGroupsName, StringComparison.OrdinalIgnoreCase)
            ? (Config.Groups.FirstOrDefault() ?? "Общая сеть")
            : Config.ActiveGroup;

        var caps = StripDriverRegistry.Resolve(
            device.DisplayName,
            StripProtocol.Auto,
            device.LikelyProtocol,
            device.GetServiceUuidsSnapshot(),
            customProtocolId: device.LikelyCustomProtocolId);

        var strip = new LedStripConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = device.DisplayName,
            BleAddress = device.Address,
            MacFormatted = device.MacFormatted,
            IsVirtual = false,
            Protocol = StripProtocol.Auto,
            ResolvedProtocol = caps.ProtocolId,
            CustomProtocolId = device.LikelyCustomProtocolId,
            ColorOrder = caps.DefaultChannelOrder,
            GroupName = defaultGroup,
            IsEnabledInSync = true,
            BrightnessScale = 1.0,
            LedCount = 24,
            OrderIndex = Config.Strips.Count
        };
        StripDriverRegistry.ApplyDriverDefaults(strip, caps, forceReset: false);

        lock (_configLock)
        {
            Config.Strips.Add(strip);
        }
        _stripStates[strip.Id] = StripConnectionState.Disconnected;
        _stripStatusNotes[strip.Id] = "Добавлена";
        SaveConfig();
        ConfigChanged?.Invoke();

        await ConnectStripAsync(strip.Id);
        return strip;
    }

    public LedStripConfig AddVirtualStrip(string? customName = null)
    {
        int nextNum = Config.Strips.Count(s => s.IsVirtual) + 1;
        string defaultGroup = string.Equals(Config.ActiveGroup, AllGroupsName, StringComparison.OrdinalIgnoreCase)
            ? (Config.Groups.FirstOrDefault() ?? "Общая сеть")
            : Config.ActiveGroup;

        var strip = new LedStripConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(customName) ? $"Тестовая лента {nextNum} (на экране)" : customName.Trim(),
            MacFormatted = $"ЭКРАН-{nextNum}",
            IsVirtual = true,
            Protocol = StripProtocol.Virtual,
            ResolvedProtocol = StripProtocol.Virtual,
            GroupName = defaultGroup,
            IsEnabledInSync = true,
            BrightnessScale = 1.0,
            LedCount = 24,
            OrderIndex = Config.Strips.Count
        };

        lock (_configLock)
        {
            Config.Strips.Add(strip);
        }
        _stripStates[strip.Id] = StripConnectionState.VirtualReady;
        _stripStatusNotes[strip.Id] = "Виртуальная";
        SaveConfig();
        ConfigChanged?.Invoke();
        return strip;
    }

    public Task RemoveStripAsync(string stripId)
    {
        _bleTransport.DisconnectStrip(stripId);
        _stripStates.TryRemove(stripId, out _);
        _stripStatusNotes.TryRemove(stripId, out _);

        lock (_configLock)
        {
            Config.Strips.RemoveAll(s => s.Id == stripId);
            for (int i = 0; i < Config.Strips.Count; i++)
                Config.Strips[i].OrderIndex = i;
        }
        SaveConfig();
        ConfigChanged?.Invoke();
        return Task.CompletedTask;
    }

    public async Task<StripConnectResult> ConnectStripAsync(string stripId)
    {
        LedStripConfig? strip;
        lock (_configLock)
        {
            strip = Config.Strips.FirstOrDefault(s => s.Id == stripId);
        }

        if (strip == null)
            return new StripConnectResult(false, StripProtocol.Auto, string.Empty, "Лента не найдена");

        if (strip.IsVirtual)
        {
            _stripStates[strip.Id] = StripConnectionState.VirtualReady;
            _stripStatusNotes[strip.Id] = "Виртуальная";
            StripStateChanged?.Invoke(strip.Id, StripConnectionState.VirtualReady, "Виртуальная");
            return new StripConnectResult(true, StripProtocol.Virtual, "Виртуальная лента", "Готова");
        }

        _manuallyDisconnectedIds.TryRemove(strip.Id, out _);
        var result = await _bleTransport.ConnectStripAsync(strip);
        if (result.Success)
        {
            bool appliedDriverDefaults = false;
            BleWriteMode updatedWriteMode = strip.WriteMode;

            lock (_configLock)
            {
                strip.ResolvedProtocol = result.ResolvedProtocol;
                if (result.ResolvedProtocol == StripProtocol.CustomJson && !string.IsNullOrWhiteSpace(result.ResolvedCustomProtocolId))
                    strip.CustomProtocolId = result.ResolvedCustomProtocolId;

                var caps = StripDriverRegistry.Resolve(
                    strip.Name,
                    strip.Protocol,
                    result.ResolvedProtocol,
                    customProtocolId: strip.CustomProtocolId);
                appliedDriverDefaults = StripDriverRegistry.ApplyDriverDefaults(strip, caps, forceReset: false);
                updatedWriteMode = strip.WriteMode;
                strip.HasEverConnected = true;
            }

            if (appliedDriverDefaults)
                _bleTransport.UpdateSessionWriteMode(strip.Id, updatedWriteMode);

            SaveConfig();
            ConfigChanged?.Invoke();

            if (Config.MasterPower && !_hardwareEffects.IsRunning(strip.Id))
            {
                await PushImmediateColorAsync(force: true);
            }
        }
        return result;
    }

    public void DisconnectStrip(string stripId)
    {
        _manuallyDisconnectedIds[stripId] = 0;
        _bleTransport.DisconnectStrip(stripId);
    }

    public async Task<(bool Ok, string Message)> ResetBluetoothAndReconnectAsync(Action<string>? onProgress = null)
    {
        _isResettingBluetooth = true;
        try
        {
            var (ok, msg) = await _bleTransport.ResetBluetoothRadioAsync(onProgress);
            if (!ok) return (false, msg);

            List<LedStripConfig> targets;
            lock (_configLock)
            {
                targets = Config.Strips
                    .Where(s => !s.IsVirtual && s.IsEnabledInSync && !_manuallyDisconnectedIds.ContainsKey(s.Id))
                    .OrderBy(s => s.OrderIndex)
                    .ToList();

                // If user manually reset BT while all strips were marked disconnected, try reconnecting all real sync strips
                if (targets.Count == 0)
                {
                    targets = Config.Strips
                        .Where(s => !s.IsVirtual && s.IsEnabledInSync)
                        .OrderBy(s => s.OrderIndex)
                        .ToList();
                    foreach (var t in targets)
                        _manuallyDisconnectedIds.TryRemove(t.Id, out _);
                }
            }

            int reconnected = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                var s = targets[i];
                onProgress?.Invoke($"4/4 Подключаем {s.Name} ({i + 1}/{targets.Count})...");
                var res = await ConnectStripAsync(s.Id);
                if (res.Success) reconnected++;
                if (i + 1 < targets.Count)
                    await Task.Delay(450);
            }

            return (true, targets.Count > 0
                ? $"Bluetooth перезагружен • подключено лент: {reconnected}/{targets.Count}"
                : "Bluetooth перезагружен и готов к поиску");
        }
        finally
        {
            _isResettingBluetooth = false;
        }
    }

    public async Task FlashIdentifyStripAsync(string stripId)
    {
        LedStripConfig? strip;
        lock (_configLock)
        {
            strip = Config.Strips.FirstOrDefault(s => s.Id == stripId);
        }
        if (strip == null || strip.IsVirtual) return;

        var proto = strip.EffectiveProtocol;
        for (int i = 0; i < 3; i++)
        {
            await _bleTransport.SendColorAsync(strip.Id, new RgbColor(0, 255, 255), proto, strip.ColorOrder, force: true);
            await Task.Delay(180);
            await _bleTransport.SendColorAsync(strip.Id, RgbColor.Black, proto, strip.ColorOrder, force: true);
            await Task.Delay(140);
        }
    }

    public async Task TestRgbOrderAsync(string stripId, StripProtocol protocol, ColorOrder order)
    {
        if (!_bleTransport.IsConnected(stripId)) return;

        RgbColor[] seq = { new(255, 0, 0), new(0, 255, 0), new(0, 0, 255) };
        foreach (var c in seq)
        {
            await _bleTransport.SendColorAsync(stripId, c, protocol, order, force: true);
            await Task.Delay(450);
        }
    }

    public async Task SendTestColorAsync(string stripId, RgbColor color, StripProtocol protocol, ColorOrder order)
    {
        if (!_bleTransport.IsConnected(stripId)) return;
        await _bleTransport.SendColorAsync(stripId, color, protocol, order, force: true);
    }

    public async Task<LedStripConfig?> AddBleStripByMacAsync(string macInput, string? customName = null)
    {
        if (!BleStripTransport.TryParseMacAddress(macInput, out ulong addr))
            return null;

        string formatted = BleStripTransport.FormatMacAddress(addr);
        var dev = new DiscoveredBleDevice
        {
            Address = addr,
            MacFormatted = formatted,
            Name = string.IsNullOrWhiteSpace(customName) ? $"Лента {formatted[^5..]}" : customName.Trim(),
            LikelyProtocol = StripProtocol.ElkBledom,
            IsLikelyLedStrip = true
        };
        return await AddBleStripAsync(dev);
    }

    public async Task AutoCycleProtocolsTestAsync(string stripId, Action<StripProtocol>? onTestingProtocol = null)
    {
        LedStripConfig? strip;
        lock (_configLock)
        {
            strip = Config.Strips.FirstOrDefault(s => s.Id == stripId);
        }
        if (strip == null || strip.IsVirtual || !_bleTransport.IsConnected(stripId))
            return;

        StripProtocol[] candidates =
        {
            StripProtocol.MelkSymphony,
            StripProtocol.ElkBledom,
            StripProtocol.ElkBledomAlt,
            StripProtocol.Triones,
            StripProtocol.QhmFast,
            StripProtocol.QhmDream,
            StripProtocol.BanlanX,
            StripProtocol.MagicHomeZengge,
            StripProtocol.GoveeRgbic,
            StripProtocol.GoveeBle,
            StripProtocol.LedDmx,
            StripProtocol.Sp110e,
            StripProtocol.BjLed,
            StripProtocol.KeepSmile
        };

        foreach (var proto in candidates)
        {
            onTestingProtocol?.Invoke(proto);
            var onPkts = BleProtocolEncoder.BuildPowerPackets(proto, true);
            await _bleTransport.SendRawPacketsAsync(stripId, onPkts);
            await Task.Delay(120);
            await _bleTransport.SendColorAsync(stripId, new RgbColor(0, 255, 100), proto, strip.ColorOrder, force: true);
            if (proto == StripProtocol.QhmDream)
            {
                await Task.Delay(250);
                await _bleTransport.SendRawPacketsAsync(stripId, new[]
                {
                    TrionesProtocol.BuildDreamRgbicModePacket(1, 80, 100, 50)
                });
            }
            await Task.Delay(750);
        }
    }

    public bool HasAnySymphonyStrip()
    {
        lock (_configLock)
        {
            return Config.Strips.Any(s =>
                !s.IsVirtual &&
                StripDriverRegistry.Resolve(s).SupportsSceneDiyFlow);
        }
    }

    public async Task<int> SendHardwareEffectAsync(
        byte modeByte,
        bool symphonyOnly = false,
        string? specificStripId = null,
        byte? speed0To100 = null,
        byte? brightness0To100 = null)
    {
        byte defaultBri;
        lock (_configLock)
        {
            defaultBri = (byte)Math.Clamp(Math.Round(Config.MasterBrightness * 100.0), 10, 100);
        }

        List<LedStripConfig> targets;
        if (!string.IsNullOrWhiteSpace(specificStripId))
        {
            lock (_configLock)
            {
                targets = Config.Strips
                    .Where(s => s.Id == specificStripId && !s.IsVirtual && _bleTransport.IsConnected(s.Id))
                    .ToList();
            }
        }
        else
        {
            targets = GetSyncTargetStrips()
                .Where(s => !s.IsVirtual &&
                            _bleTransport.IsConnected(s.Id) &&
                            (!symphonyOnly || StripDriverRegistry.Resolve(s).ProtocolId == StripProtocol.MelkSymphony))
                .ToList();
        }

        if (targets.Count == 0)
            return 0;

        byte effSpeed = speed0To100 ?? 60;
        byte effBri = brightness0To100 ?? defaultBri;

        var tasks = targets.Select(s =>
        {
            var caps = StripDriverRegistry.Resolve(s);
            StripProtocol proto = symphonyOnly ? StripProtocol.MelkSymphony : caps.ProtocolId;
            _hardwareEffects.SetRunning(s.Id, $"{caps.DriverName} • режим #{modeByte}");

            if (proto == StripProtocol.MelkSymphony &&
                LedProtocolRegistry.Get(StripProtocol.MelkSymphony) is MelkSymphonyProtocol symphony)
            {
                byte stripBri = (byte)Math.Clamp(Math.Round(effBri * s.BrightnessScale), 5, 100);
                var seq = symphony.BuildEffectSequencePackets(modeByte, effSpeed, stripBri);
                return _bleTransport.SendRawPacketsAsync(s.Id, seq);
            }

            var packet = BleProtocolEncoder.BuildHardwareEffectPacket(proto, modeByte);
            return packet.Length > 0 ? _bleTransport.SendRawPacketsAsync(s.Id, new[] { packet }) : Task.CompletedTask;
        });

        await Task.WhenAll(tasks);
        return targets.Count;
    }

    public async Task SendHardwareBrightnessAsync(byte percent0To100, bool symphonyOnly = false, string? specificStripId = null)
    {
        List<LedStripConfig> targets;
        if (!string.IsNullOrWhiteSpace(specificStripId))
        {
            lock (_configLock)
            {
                targets = Config.Strips
                    .Where(s => s.Id == specificStripId && !s.IsVirtual && _bleTransport.IsConnected(s.Id))
                    .ToList();
            }
        }
        else
        {
            targets = GetSyncTargetStrips()
                .Where(s => !s.IsVirtual &&
                            _bleTransport.IsConnected(s.Id) &&
                            (!symphonyOnly || StripDriverRegistry.Resolve(s).ProtocolId == StripProtocol.MelkSymphony))
                .ToList();
        }

        var tasks = targets.Select(s =>
        {
            StripProtocol proto = symphonyOnly ? StripProtocol.MelkSymphony : s.EffectiveProtocol;
            var packet = BleProtocolEncoder.BuildBrightnessPacket(proto, percent0To100);
            return packet.Length > 0 ? _bleTransport.SendRawPacketsAsync(s.Id, new[] { packet }) : Task.CompletedTask;
        });
        await Task.WhenAll(tasks);
    }

    public async Task<(int SentStrips, int PacketCount)> SendSymphonySceneDiyAsync(
        IReadOnlyList<RgbColor> paletteColors,
        byte mode,
        bool gradient,
        byte speed,
        string? specificStripId = null)
    {
        if (paletteColors == null || paletteColors.Count == 0)
            return (0, 0);

        double masterBright;
        lock (_configLock)
        {
            masterBright = Math.Clamp(Config.MasterBrightness, 0.05, 1.0);
        }

        List<LedStripConfig> targets;
        if (!string.IsNullOrWhiteSpace(specificStripId))
        {
            lock (_configLock)
            {
                targets = Config.Strips
                    .Where(s => s.Id == specificStripId &&
                                !s.IsVirtual &&
                                _bleTransport.IsConnected(s.Id) &&
                                StripDriverRegistry.Resolve(s).SupportsSceneDiyFlow)
                    .ToList();
            }
        }
        else
        {
            targets = GetSyncTargetStrips()
                .Where(s => !s.IsVirtual &&
                            _bleTransport.IsConnected(s.Id) &&
                            StripDriverRegistry.Resolve(s).SupportsSceneDiyFlow)
                .ToList();
        }

        if (targets.Count == 0)
            return (0, 0);

        bool flowMode = mode == MelkSymphonyProtocol.SceneDiyModeFlow;
        int maxPackets = 0;
        var tasks = new List<Task>(targets.Count);
        foreach (var strip in targets)
        {
            _hardwareEffects.SetRunning(strip.Id, flowMode ? "Плавная дорога (DIY Flow)" : "Многоцветный градиент (DIY)");

            double stripBright = Math.Clamp(masterBright * strip.BrightnessScale, 0.05, 1.0);
            var packets = MelkSymphonyProtocol.BuildSceneDiyFlowPackets(
                paletteColors,
                flowMode: flowMode,
                gradient: gradient,
                speed: speed,
                brightnessScale: stripBright,
                applyGamma: strip.GammaCorrectionEnabled,
                colorOrder: strip.ColorOrder,
                targetPoints: 10);
            if (packets.Length > maxPackets)
                maxPackets = packets.Length;
            tasks.Add(_bleTransport.SendRawPacketsAsync(strip.Id, packets));
        }

        await Task.WhenAll(tasks);
        return (targets.Count, maxPackets);
    }

    public async Task SendHardwareSpeedAsync(byte speed0To100)
    {
        var targets = GetSyncTargetStrips().Where(s => !s.IsVirtual && _bleTransport.IsConnected(s.Id)).ToList();
        var tasks = targets.Select(s =>
        {
            var packet = BleProtocolEncoder.BuildHardwareSpeedPacket(s.EffectiveProtocol, speed0To100);
            return packet.Length > 0 ? _bleTransport.SendRawPacketsAsync(s.Id, new[] { packet }) : Task.CompletedTask;
        });
        await Task.WhenAll(tasks);
    }

    public async Task SendHardwareEffectLengthAsync(ushort ledCount)
    {
        var targets = GetSyncTargetStrips().Where(s => !s.IsVirtual && _bleTransport.IsConnected(s.Id)).ToList();
        var tasks = targets.Select(s =>
        {
            var packet = BleProtocolEncoder.BuildHardwareEffectLengthPacket(s.EffectiveProtocol, ledCount);
            return packet.Length > 0 ? _bleTransport.SendRawPacketsAsync(s.Id, new[] { packet }) : Task.CompletedTask;
        });
        await Task.WhenAll(tasks);
    }

    public void AddColorPreset(string name, string hexColor)
    {
        if (!RgbColor.TryParseHex(hexColor, out var parsed)) return;
        lock (_configLock)
        {
            Config.Presets.Add(new ColorPreset
            {
                Name = string.IsNullOrWhiteSpace(name) ? parsed.ToHex() : name.Trim(),
                HexColor = parsed.ToHex()
            });
        }
        SaveConfig();
        ConfigChanged?.Invoke();
    }

    public void RemoveColorPreset(ColorPreset preset)
    {
        lock (_configLock)
        {
            Config.Presets.Remove(preset);
        }
        SaveConfig();
        ConfigChanged?.Invoke();
    }

    private async Task PushImmediateColorAsync(bool force)
    {
        var snapshot = BuildStateSnapshot();
        var audio = _audioService.GetCurrentFrame();
        var strips = GetSyncTargetStrips();
        var frames = _lightEngine.ComputeFrame(snapshot, audio, strips, _clock.Elapsed.TotalSeconds, 0.03);

        var tasks = new List<Task>();
        foreach (var strip in strips)
        {
            if (strip.IsVirtual ||
                _hardwareEffects.IsRunning(strip.Id) ||
                !_bleTransport.IsConnected(strip.Id))
                continue;
            if (frames.TryGetValue(strip.Id, out var frame))
            {
                // Keep per-strip EMA aligned with forced immediate color push and apply optional Gamma 2.2 LUT
                _bleOutputProcessor.ApplyEma(strip.Id, frame.PrimaryColor, 0.0, 0.03, isStrobeMode: false);
                RgbColor bleColor = strip.GammaCorrectionEnabled
                    ? StripColorProcessor.ApplyGamma22(frame.PrimaryColor)
                    : frame.PrimaryColor;

                tasks.Add(_bleTransport.SendColorAsync(
                    strip.Id,
                    bleColor,
                    strip.EffectiveProtocol,
                    strip.ColorOrder,
                    force,
                    targetFps: EngineFps,
                    customProtocolId: strip.CustomProtocolId));
            }
        }

        if (tasks.Count > 0)
            await Task.WhenAll(tasks);
    }

    private LightEngineState BuildStateSnapshot(ScreenAnalysisFrame? screenFrame = null)
    {
        lock (_configLock)
        {
            return new LightEngineState
            {
                MasterPower = Config.MasterPower,
                ControlMode = Config.ControlMode,
                MasterBrightness = Config.MasterBrightness,
                StaticColor = RgbColor.FromHexOrDefault(Config.StaticColorHex, new RgbColor(124, 58, 237)),
                SecondaryColor = RgbColor.FromHexOrDefault(Config.SecondaryColorHex, new RgbColor(6, 182, 212)),
                IcEffect = Config.IcEffect,
                EffectSpeed = Config.EffectSpeed,
                NetworkPhaseSpread = Config.NetworkPhaseSpread,
                StrobeMode = Config.StrobeMode,
                StrobeSpeed = Config.StrobeSpeed,
                StrobeDuty = Config.StrobeDuty,
                StrobeColor1 = RgbColor.FromHexOrDefault(Config.StrobeColor1Hex, RgbColor.White),
                StrobeColor2 = RgbColor.FromHexOrDefault(Config.StrobeColor2Hex, new RgbColor(0, 85, 255)),
                AudioSettings = Config.AudioSettings,
                ScreenSettings = Config.ScreenSettings,
                ScreenFrame = screenFrame ?? ScreenAnalysisFrame.Empty
            };
        }
    }

    private async Task RunEngineLoopAsync(CancellationToken ct)
    {
        const int delayMs = 16; // Fixed 60 FPS internal engine; BleFlowController auto-paces each strip with ~15-20% radio headroom
        while (!ct.IsCancellationRequested)
        {
            bool forceBle = Interlocked.Exchange(ref _forceNextFrameFlag, 0) == 1;

            int nextWaitMs = delayMs;
            try
            {
                double now = _clock.Elapsed.TotalSeconds;
                double dt = Math.Clamp(now - _lastTickSeconds, 0.005, 0.25);
                _lastTickSeconds = now;

                var state = BuildStateSnapshot();
                bool isSettledStaticOrOff = !state.NotificationOverlay.IsActive &&
                                            (now - _lastInteractiveChangeSeconds) > 2.0 &&
                                            (!state.MasterPower || state.ControlMode == ControlMode.StaticColor);
                if (isSettledStaticOrOff)
                {
                    nextWaitMs = state.MasterPower ? 120 : 200;
                }
                state.EffectiveBleIntervalMs = _bleTransport.GetEffectiveNetworkIntervalMs();
                _audioService.UpdateSettings(state.AudioSettings);
                var rawAudio = _audioService.GetCurrentFrame();

                // Latch peak beat pulses until the synchronized BLE broadcaster actually dispatches the frame
                // so short 25ms audio kicks are never missed on 2-3 BLE strip networks (~150-220ms tick)!
                long curBroadcastSeq = _bleTransport.BroadcastSequenceId;
                if (curBroadcastSeq != _lastConsumedBroadcastSeq)
                {
                    _lastConsumedBroadcastSeq = curBroadcastSeq;
                    _latchedIsBeat = false;
                    _latchedIsKick = false;
                    _latchedBeatPulse = 0f;
                    _latchedKickPulse = 0f;
                    _latchedBass = 0f;
                }

                AudioAnalysisFrame audio = rawAudio;
                if (state.EffectiveBleIntervalMs > 60 && rawAudio.IsActiveAudio)
                {
                    if (rawAudio.IsBeat) _latchedIsBeat = true;
                    if (rawAudio.IsKickBeat) _latchedIsKick = true;
                    if (rawAudio.BeatPulse > _latchedBeatPulse) _latchedBeatPulse = rawAudio.BeatPulse;
                    if (rawAudio.KickPulse > _latchedKickPulse) _latchedKickPulse = rawAudio.KickPulse;
                    if (rawAudio.Bass > _latchedBass) _latchedBass = rawAudio.Bass;

                    if (_latchedIsBeat != rawAudio.IsBeat ||
                        _latchedBeatPulse > rawAudio.BeatPulse + 0.02f ||
                        _latchedKickPulse > rawAudio.KickPulse + 0.02f)
                    {
                        audio = new AudioAnalysisFrame
                        {
                            Spectrum32 = rawAudio.Spectrum32,
                            Bass = Math.Max(rawAudio.Bass, _latchedBass * 0.92f),
                            Mid = rawAudio.Mid,
                            High = rawAudio.High,
                            OverallLevel = rawAudio.OverallLevel,
                            IsBeat = rawAudio.IsBeat || _latchedIsBeat,
                            IsKickBeat = rawAudio.IsKickBeat || _latchedIsKick,
                            IsSnareBeat = rawAudio.IsSnareBeat,
                            BeatIntensity = rawAudio.BeatIntensity,
                            BeatPulse = Math.Max(rawAudio.BeatPulse, _latchedBeatPulse),
                            KickPulse = Math.Max(rawAudio.KickPulse, _latchedKickPulse),
                            SnarePulse = rawAudio.SnarePulse,
                            EstimatedBpm = rawAudio.EstimatedBpm,
                            IsActiveAudio = rawAudio.IsActiveAudio
                        };
                    }
                }

                var screen = state.ControlMode is ControlMode.ScreenSync or ControlMode.ScreenMusicSync && _screenService.IsCapturing
                    ? _screenService.CaptureFrame(state.ScreenSettings)
                    : ScreenAnalysisFrame.Empty;
                state.ScreenFrame = screen;

                var ddp = state.ControlMode == ControlMode.DdpNetwork && _ddpService.IsListening
                    ? _ddpService.GetCurrentFrame()
                    : DdpFrame.Empty;
                state.DdpFrame = ddp;

                state.NotificationOverlay = GetActiveNotificationOverlay();

                IReadOnlyList<LedStripConfig> allStrips;
                lock (_configLock)
                {
                    allStrips = Config.Strips.OrderBy(s => s.OrderIndex).ToList();
                }

                var syncTargets = allStrips
                    .Where(s => s.IsEnabledInSync &&
                                (string.Equals(Config.ActiveGroup, AllGroupsName, StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(s.GroupName, Config.ActiveGroup, StringComparison.OrdinalIgnoreCase)))
                    .ToList();

                var frames = _lightEngine.ComputeFrame(state, audio, syncTargets, now, dt);

                // Include disabled/other-group strips as black in UI snapshot
                foreach (var strip in allStrips)
                {
                    if (!frames.ContainsKey(strip.Id))
                    {
                        frames[strip.Id] = new StripFrame(RgbColor.Black, new RgbColor[Math.Clamp(strip.LedCount, 4, 60)]);
                    }
                }

                // Atomic synchronized multi-strip broadcast enqueue (1 strip -> fast single loop; 2+ strips -> lockstep master broadcast)
                // Strips currently running an onboard hardware effect (IsRunningHardwareEffect) are safely skipped so commands never collide.
                {
                    bool isStrobeMode = state.ControlMode == ControlMode.Strobe;
                    var bleBatch = new List<StripFrameCommand>(syncTargets.Count);
                    foreach (var strip in syncTargets)
                    {
                        if (strip.IsVirtual ||
                            !strip.IsEnabledInSync ||
                            _poweringOnStripIds.ContainsKey(strip.Id) ||
                            _hardwareEffects.IsRunning(strip.Id) ||
                            !_bleTransport.IsConnected(strip.Id))
                            continue;
                        if (frames.TryGetValue(strip.Id, out var stripFrame))
                        {
                            RgbColor blePrimary = _bleOutputProcessor.ProcessForBleOutput(
                                strip.Id,
                                stripFrame.PrimaryColor,
                                strip,
                                dt,
                                isStrobeMode);
                            RgbColor[] bleSegments = StripColorProcessor.ApplyGamma22ToSegments(
                                stripFrame.SegmentColors,
                                strip.GammaCorrectionEnabled);

                            bleBatch.Add(new StripFrameCommand(
                                strip.Id,
                                blePrimary,
                                strip.EffectiveProtocol,
                                strip.ColorOrder,
                                bleSegments,
                                strip.CustomProtocolId));
                        }
                    }

                    if (bleBatch.Count > 0)
                        _bleTransport.QueueNetworkFrames(bleBatch, force: forceBle);
                }

                RgbColor masterColor = syncTargets.Count > 0 && frames.TryGetValue(syncTargets[0].Id, out var firstFrame)
                    ? firstFrame.PrimaryColor
                    : (state.MasterPower ? state.StaticColor.Scale(state.MasterBrightness) : RgbColor.Black);

                FrameUpdated?.Invoke(new NetworkFrameSnapshot(audio, screen, ddp, frames, masterColor));
            }
            catch
            {
                // Keep engine loop resilient
            }

            try
            {
                await _wakeSignal.WaitAsync(nextWaitMs, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private NotificationOverlayState GetActiveNotificationOverlay()
    {
        lock (_overlayLock)
        {
            if (_notifDurationMs <= 0)
                return NotificationOverlayState.Inactive;

            long elapsed = Environment.TickCount64 - _notifStartTickMs;
            if (elapsed < 0 || elapsed >= _notifDurationMs)
            {
                _notifDurationMs = 0;
                return NotificationOverlayState.Inactive;
            }

            return new NotificationOverlayState(
                IsActive: true,
                Color: _notifColor,
                Style: _notifStyle,
                Progress0To1: (double)elapsed / _notifDurationMs);
        }
    }

    private void OnBleStripStateChanged(string stripId, StripConnectionState state, string note)
    {
        _stripStates[stripId] = state;
        _stripStatusNotes[stripId] = note;
        StripStateChanged?.Invoke(stripId, state, note);
    }

    private void OnBleStripUnexpectedlyDisconnected(string stripId)
    {
        if (_disposed || _bleTransport.IsScanning) return;
        if (_manuallyDisconnectedIds.ContainsKey(stripId)) return;

        if (!_reconnectingIds.TryAdd(stripId, 0)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1200);
                if (_disposed || _bleTransport.IsScanning) return;
                if (_manuallyDisconnectedIds.ContainsKey(stripId) || _bleTransport.IsConnected(stripId)) return;
                await ConnectStripAsync(stripId);
            }
            catch { }
            finally
            {
                _reconnectingIds.TryRemove(stripId, out _);
            }
        });
    }

    private async Task RunReconnectWatchdogAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(600, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_bleTransport.IsScanning && !_isResettingBluetooth)
                {
                    List<LedStripConfig> targets;
                    lock (_configLock)
                    {
                        targets = Config.Strips
                            .Where(s => !s.IsVirtual &&
                                        s.IsEnabledInSync &&
                                        !_manuallyDisconnectedIds.ContainsKey(s.Id) &&
                                        !_bleTransport.IsConnected(s.Id) &&
                                        (s.HasEverConnected || BleProtocolEncoder.IsLikelyLedStrip(s.Name, Array.Empty<Guid>())))
                            .ToList();
                    }

                    foreach (var s in targets)
                    {
                        if (ct.IsCancellationRequested || _bleTransport.IsScanning)
                            break;

                        if (_reconnectingIds.TryAdd(s.Id, 0))
                        {
                            try
                            {
                                await ConnectStripAsync(s.Id);
                                await Task.Delay(250, ct);
                            }
                            finally
                            {
                                _reconnectingIds.TryRemove(s.Id, out _);
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch { }

            try
            {
                await Task.Delay(5000, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _bleTransport.StripStateChanged -= OnBleStripStateChanged;
        _bleTransport.StripUnexpectedlyDisconnected -= OnBleStripUnexpectedlyDisconnected;

        try { _loopCts?.Cancel(); } catch { }
        SaveConfig(immediate: true);

        // Dispose WinRT BLE / WASAPI COM objects off the caller/UI thread so svchost RPC stalls never trigger AppHangXProcB1
        _ = Task.Run(() =>
        {
            try { _loopTask?.Wait(250); } catch { }
            try { _reconnectTask?.Wait(250); } catch { }
            try { _loopCts?.Dispose(); } catch { }
            try { _wakeSignal.Dispose(); } catch { }
            try { _configStore.Dispose(); } catch { }
            try { _audioService.Dispose(); } catch { }
            try { _screenService.Dispose(); } catch { }
            try { _ddpService.Dispose(); } catch { }
            try { _bleTransport.Dispose(); } catch { }
        });
    }
}
