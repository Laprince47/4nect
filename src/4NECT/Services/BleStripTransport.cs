using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using FourNect.Core.Models;
using FourNect.Core.Protocols;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Radios;
using Windows.Storage.Streams;

namespace FourNect.Services;

public sealed record GattCharacteristicInfo(
    Guid ServiceUuid,
    Guid CharacteristicUuid,
    bool SupportsWriteWithoutResponse,
    bool SupportsWrite,
    string PropertiesSummary)
{
    public override string ToString()
        => $"{FormatShort(ServiceUuid)} / {FormatShort(CharacteristicUuid)} [{PropertiesSummary}]";

    private static string FormatShort(Guid g)
    {
        string s = g.ToString("D");
        return s.StartsWith("0000", StringComparison.OrdinalIgnoreCase) &&
               s.EndsWith("-0000-1000-8000-00805f9b34fb", StringComparison.OrdinalIgnoreCase)
            ? $"0x{s.Substring(4, 4).ToUpperInvariant()}"
            : s;
    }
}

public sealed class DiscoveredBleDevice
{
    private readonly object _uuidsLock = new();
    private readonly List<Guid> _serviceUuids = new();

    public required ulong Address { get; init; }
    public required string MacFormatted { get; init; }
    public string Name { get; set; } = string.Empty;
    public short Rssi { get; set; } = -60;
    public bool IsConnectable { get; set; } = true;
    public string LastAdvType { get; set; } = string.Empty;
    public StripProtocol LikelyProtocol { get; set; } = StripProtocol.ElkBledom;
    public string LikelyCustomProtocolId { get; set; } = string.Empty;
    public bool IsLikelyLedStrip { get; set; }
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;

    public IReadOnlyList<Guid> GetServiceUuidsSnapshot()
    {
        lock (_uuidsLock)
        {
            return _serviceUuids.ToArray();
        }
    }

    public bool AddServiceUuids(IEnumerable<Guid> uuids)
    {
        bool addedAny = false;
        lock (_uuidsLock)
        {
            foreach (var uuid in uuids)
            {
                if (uuid != Guid.Empty && !_serviceUuids.Contains(uuid))
                {
                    _serviceUuids.Add(uuid);
                    addedAny = true;
                }
            }
        }
        return addedAny;
    }

    public string FormatShortUuids()
    {
        var snapshot = GetServiceUuidsSnapshot();
        if (snapshot.Count == 0)
            return "—";

        var parts = new List<string>(snapshot.Count);
        foreach (var g in snapshot)
        {
            string s = g.ToString("D");
            if (s.StartsWith("0000", StringComparison.OrdinalIgnoreCase) &&
                s.EndsWith("-0000-1000-8000-00805f9b34fb", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(s.Substring(4, 4).ToUpperInvariant());
            }
            else
            {
                parts.Add(s[..8].ToUpperInvariant() + "…");
            }
        }
        return string.Join(", ", parts);
    }

    public string DisplayName => !string.IsNullOrWhiteSpace(Name)
        ? Name
        : $"БЕЗ ИМЕНИ ({MacFormatted})";
}

public sealed record BluetoothAdapterStatus(bool IsAvailable, bool IsEnabled, string Message);

public sealed record StripConnectResult(
    bool Success,
    StripProtocol ResolvedProtocol,
    string DiagnosticSummary,
    string Message,
    string ResolvedCustomProtocolId = "");

public sealed record StripFrameCommand(
    string StripId,
    RgbColor Color,
    StripProtocol Protocol,
    ColorOrder Order,
    RgbColor[]? Segments,
    string CustomProtocolId);

public sealed class BleStripTransport : IDisposable
{
    private static readonly TimeSpan GattConnectTimeout = TimeSpan.FromSeconds(18);
    private static readonly TimeSpan GattWriteNoRespTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan GattWriteWithRespTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan GattReadFenceTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan GattMultiReadFenceTimeout = TimeSpan.FromMilliseconds(2200);

    private sealed class ConnectedStripSession : IDisposable
    {
        public required string StripId { get; init; }
        public required string DeviceName { get; init; }
        public required BluetoothLEDevice Device { get; init; }
        public required ILedProtocol Protocol { get; set; }
        public required GattCharacteristic WriteChar { get; init; }
        public required bool SupportsWriteWithoutResponse { get; init; }
        public required bool SupportsWrite { get; init; }
        public required bool SupportsRead { get; init; }
        public required List<GattDeviceService> Services { get; init; }
        public required Dictionary<Guid, GattCharacteristic> WritableCharByUuid { get; init; }
        public required IReadOnlyList<GattCharacteristicInfo> GattWritableInfos { get; init; }
        public required IReadOnlyList<string> GattTreeLines { get; init; }
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public object PendingLock { get; } = new();
        public bool HasPendingFrame { get; set; }
        public RgbColor PendingColor { get; set; }
        public RgbColor[]? PendingSegments { get; set; }
        public StripProtocol PendingProtocol { get; set; }
        public string PendingCustomProtocolId { get; set; } = string.Empty;
        public ColorOrder PendingOrder { get; set; }
        public bool PendingForce { get; set; }
        public int PendingTargetFps { get; set; } = 60;
        public BleFlowController Flow { get; } = new();
        public CancellationTokenSource SenderCts { get; } = new();
        public SemaphoreSlim SenderSignal { get; } = new(0, 1);
        public SemaphoreSlim ForceSignal { get; } = new(0, 1);
        public Task? SenderTask { get; set; }
        public volatile bool IsClosing;
        public RgbColor? LastSentColor { get; set; }
        public RgbColor[]? LastSentSegments { get; set; }
        public long LastSuccessfulWriteTickMs { get; set; } = Environment.TickCount64;
        public int ConsecutiveFailures { get; set; }
        public BleWriteMode WriteMode { get; set; } = BleWriteMode.Auto;
        public string DiagnosticSummary { get; init; } = string.Empty;

        public void BeginShutdown()
        {
            IsClosing = true;
            try { SenderCts.Cancel(); } catch { }
            try
            {
                if (SenderSignal.CurrentCount == 0)
                    SenderSignal.Release();
            }
            catch { }
            try
            {
                if (ForceSignal.CurrentCount == 0)
                    ForceSignal.Release();
            }
            catch { }
        }

        public void Dispose()
        {
            BeginShutdown();
            foreach (var svc in Services)
            {
                try { svc.Dispose(); } catch { }
            }
            Services.Clear();
            try { Device.Dispose(); } catch { }
            try { Gate.Dispose(); } catch { }
            try { SenderSignal.Dispose(); } catch { }
            try { ForceSignal.Dispose(); } catch { }
            try { SenderCts.Dispose(); } catch { }
        }
    }

    private readonly ConcurrentDictionary<string, ConnectedStripSession> _sessions = new();
    private readonly SemaphoreSlim _globalConnectGate = new(1, 1);
    private readonly ConcurrentDictionary<ulong, DiscoveredBleDevice> _discovered = new();
    private readonly SemaphoreSlim _adapterFenceGate = new(1, 1);
    private readonly CancellationTokenSource _transportCts = new();
    private readonly object _networkBatchLock = new();
    private readonly SemaphoreSlim _networkSignal = new(0, 1);
    private readonly SemaphoreSlim _networkForceSignal = new(0, 1);
    private IReadOnlyList<StripFrameCommand>? _pendingNetworkBatch;
    private bool _pendingNetworkForce;
    private long _lastNetworkBroadcastTickMs;
    private long _networkBackoffUntilTickMs;
    private long _lastNetworkFenceTickMs;
    private int _networkBroadcastCount;
    private int _rrFenceIndex;
    private bool _recentMultiFenceTimeout;
    private int _effectiveMultiIntervalMs = 150;
    private long _broadcastSequenceId;
    private int _activeConnectCount;
    private int _consecutiveInstantUnreachable;
    private long _lastAutoRadioResetTickMs = -60_000;
    private Task? _networkBroadcastTask;

    private BluetoothLEAdvertisementWatcher? _advWatcher;
    private bool _isScanning;
    private bool _disposed;

    public BleStripTransport()
    {
        _networkBroadcastTask = Task.Run(() => RunNetworkBroadcastLoopAsync(_transportCts.Token));
    }

    public long BroadcastSequenceId => Interlocked.Read(ref _broadcastSequenceId);

    public int GetEffectiveNetworkIntervalMs()
    {
        int count = _sessions.Count;
        if (count <= 0) return 0;
        if (count == 1)
        {
            foreach (var s in _sessions.Values)
            {
                return s.Flow.ComputeAdaptiveIntervalMs(
                    60, 1, s.WriteMode, s.SupportsWriteWithoutResponse, s.SupportsWrite, Environment.TickCount64, s.SupportsRead);
            }
            return 45;
        }
        return Math.Clamp(Volatile.Read(ref _effectiveMultiIntervalMs), 100, 380);
    }

    private static readonly HashSet<Guid> NonLedServiceUuids = new()
    {
        BleProtocolEncoder.MakeBluetoothGuid(0x1800), // Generic Access
        BleProtocolEncoder.MakeBluetoothGuid(0x1801), // Generic Attribute
        BleProtocolEncoder.MakeBluetoothGuid(0x180A), // Device Information
        BleProtocolEncoder.MakeBluetoothGuid(0x180F), // Battery Service
        BleProtocolEncoder.MakeBluetoothGuid(0x1812), // HID
        BleProtocolEncoder.MakeBluetoothGuid(0xFCF1), // Google Fast Pair / Nearby
        BleProtocolEncoder.MakeBluetoothGuid(0xFEF3), // Google Nearby
        BleProtocolEncoder.MakeBluetoothGuid(0xFE2C), // Google Fast Pair
        BleProtocolEncoder.MakeBluetoothGuid(0xFE9F), // Google Nearby Share
        BleProtocolEncoder.MakeBluetoothGuid(0xFD6F), // Exposure Notification
    };

    private static readonly string[] ApplePhoneServicePrefixes =
    {
        "594a30", "d0611e78-", "9fa480e0-", "7905f431-", "89d3502b-"
    };

    public bool IsScanning => _isScanning;

    public event Action<DiscoveredBleDevice, bool>? DeviceDiscovered;
    public event Action<string, StripConnectionState, string>? StripStateChanged;
    public event Action<string>? StripUnexpectedlyDisconnected;

    public IReadOnlyList<string> GetConnectedStripIds() => _sessions.Keys.ToList();

    public double? GetAverageEwmaPingMs(string stripId)
        => _sessions.TryGetValue(stripId, out var session) ? session.Flow.EwmaAirMs : null;

    public (long PacketsSent, long StaleDropped, long SyncFences, long MaxFenceDrainMs, double EwmaAirMs, int UnackedInFlight)? GetFlowTelemetry(string stripId)
    {
        if (!_sessions.TryGetValue(stripId, out var session))
            return null;
        return (
            session.Flow.PacketsSent,
            session.Flow.StaleFramesDropped,
            session.Flow.SyncFencesCompleted,
            session.Flow.MaxFenceDrainMs,
            session.Flow.EwmaAirMs,
            session.Flow.UnackedNoRespCount);
    }

    public IReadOnlyList<GattCharacteristicInfo> GetWritableCharacteristics(string stripId)
        => _sessions.TryGetValue(stripId, out var session)
            ? session.GattWritableInfos
            : Array.Empty<GattCharacteristicInfo>();

    public async Task<(bool Ok, string Message)> SendRawToCharacteristicAsync(string stripId, Guid charUuid, byte[] payload)
    {
        if (payload.Length == 0)
            return (false, "Пустой пакет байтов.");

        if (!_sessions.TryGetValue(stripId, out var session) || session.IsClosing)
            return (false, "Лента не подключена по Bluetooth.");

        if (!session.WritableCharByUuid.TryGetValue(charUuid, out var targetChar))
            targetChar = session.WriteChar;

        if (!await session.Gate.WaitAsync(TimeSpan.FromSeconds(1.5)))
            return (false, "Канал записи занят.");

        try
        {
            var props = targetChar.CharacteristicProperties;
            bool canNoResp = props.HasFlag(GattCharacteristicProperties.WriteWithoutResponse);
            bool canWrite = props.HasFlag(GattCharacteristicProperties.Write);
            GattWriteOption option = session.WriteMode switch
            {
                BleWriteMode.WriteWithResponse => canWrite ? GattWriteOption.WriteWithResponse : GattWriteOption.WriteWithoutResponse,
                BleWriteMode.WriteWithoutResponse => canNoResp ? GattWriteOption.WriteWithoutResponse : GattWriteOption.WriteWithResponse,
                _ => canNoResp ? GattWriteOption.WriteWithoutResponse : GattWriteOption.WriteWithResponse
            };

            var (ok, timedOut) = await TryWriteWithOptionAsync(targetChar, payload, option);
            if (!ok && session.WriteMode == BleWriteMode.Auto && !timedOut)
            {
                var fallback = option == GattWriteOption.WriteWithoutResponse && canWrite
                    ? GattWriteOption.WriteWithResponse
                    : (option == GattWriteOption.WriteWithResponse && canNoResp ? GattWriteOption.WriteWithoutResponse : option);
                if (fallback != option)
                {
                    (ok, timedOut) = await TryWriteWithOptionAsync(targetChar, payload, fallback);
                    option = fallback;
                }
            }

            if (ok)
            {
                session.LastSentColor = null;
                session.LastSentSegments = null;
                session.LastSuccessfulWriteTickMs = Environment.TickCount64;
                return (true, $"Отправлено {payload.Length} байт ({option}): {HexTemplateEngine.FormatHex(payload)}");
            }

            return (false, timedOut ? "Таймаут записи GATT" : $"Ошибка записи GATT ({option})");
        }
        finally
        {
            try { session.Gate.Release(); } catch { }
        }
    }

    public async Task<BluetoothAdapterStatus> CheckBluetoothStatusAsync()
    {
        try
        {
            var adapter = await BluetoothAdapter.GetDefaultAsync();
            if (adapter == null)
                return new BluetoothAdapterStatus(false, false, "Bluetooth-адаптер не найден");

            if (!adapter.IsLowEnergySupported)
                return new BluetoothAdapterStatus(false, false, "Адаптер не поддерживает BLE");

            try
            {
                var radio = await adapter.GetRadioAsync();
                if (radio != null)
                {
                    return radio.State == RadioState.On
                        ? new BluetoothAdapterStatus(true, true, "Bluetooth активен")
                        : new BluetoothAdapterStatus(true, false, "Bluetooth выключен");
                }
            }
            catch
            {
                // Ignore uncertain radio status and allow scanning attempt
            }

            return new BluetoothAdapterStatus(true, true, "Bluetooth готов");
        }
        catch (Exception ex)
        {
            return new BluetoothAdapterStatus(false, false, $"Bluetooth недоступен: {ex.Message}");
        }
    }

    public void UpdateSessionWriteMode(string stripId, BleWriteMode writeMode)
    {
        if (_sessions.TryGetValue(stripId, out var session))
        {
            session.WriteMode = writeMode;
        }
    }

    public void UpdateSessionProtocol(string stripId, StripProtocol protocol, string? customProtocolId = null)
    {
        if (_sessions.TryGetValue(stripId, out var session) &&
            protocol is not StripProtocol.Auto and not StripProtocol.Virtual)
        {
            session.Protocol = LedProtocolRegistry.Get(protocol, customProtocolId);
            session.LastSentColor = null;
            session.LastSentSegments = null;
        }
    }

    public async Task<BluetoothAdapterStatus> StartScanAsync()
    {
        StopScan();
        _discovered.Clear();

        var adapterStatus = await CheckBluetoothStatusAsync();
        if (!adapterStatus.IsAvailable || !adapterStatus.IsEnabled)
            return adapterStatus;

        bool supportsExtendedAdv = false;
        try
        {
            var adapter = await BluetoothAdapter.GetDefaultAsync();
            supportsExtendedAdv = adapter?.IsExtendedAdvertisingSupported == true;
        }
        catch { }

        try
        {
            var watcher = new BluetoothLEAdvertisementWatcher
            {
                ScanningMode = BluetoothLEScanningMode.Active
            };

            if (supportsExtendedAdv)
            {
                try { watcher.AllowExtendedAdvertisements = true; } catch { }
            }

            watcher.Received += OnAdvertisementReceived;
            watcher.Stopped += OnWatcherStopped;
            watcher.Start();

            _advWatcher = watcher;
            _isScanning = true;
            return new BluetoothAdapterStatus(true, true, "Поиск BLE активен");
        }
        catch (Exception ex)
        {
            _advWatcher = null;
            _isScanning = false;
            return new BluetoothAdapterStatus(false, false, $"Ошибка поиска BLE: {ex.Message}");
        }
    }

    public void StopScan()
    {
        _isScanning = false;

        var adv = _advWatcher;
        _advWatcher = null;
        if (adv != null)
        {
            adv.Received -= OnAdvertisementReceived;
            adv.Stopped -= OnWatcherStopped;
            try { adv.Stop(); } catch { }
        }
    }

    public IReadOnlyList<DiscoveredBleDevice> GetDiscoveredDevices()
        => _discovered.Values
            .OrderByDescending(d => d.IsLikelyLedStrip)
            .ThenByDescending(d => d.IsConnectable)
            .ThenByDescending(d => d.Rssi)
            .ToList();

    private void OnAdvertisementReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        ulong addr = args.BluetoothAddress;
        var advType = args.AdvertisementType;
        bool advConnectable = advType != BluetoothLEAdvertisementType.NonConnectableUndirected;
        bool isScanResponse = advType == BluetoothLEAdvertisementType.ScanResponse;

        string localName = BleProtocolEncoder.SanitizeBleName(args.Advertisement.LocalName);
        var uuids = new List<Guid>(args.Advertisement.ServiceUuids);

        try
        {
            foreach (var section in args.Advertisement.DataSections)
            {
                if (section.Data == null || section.Data.Length == 0) continue;
                byte[] data = new byte[section.Data.Length];
                using var reader = DataReader.FromBuffer(section.Data);
                reader.ReadBytes(data);

                if ((section.DataType == 0x08 || section.DataType == 0x09) && string.IsNullOrWhiteSpace(localName))
                {
                    string decoded = BleProtocolEncoder.SanitizeBleName(Encoding.UTF8.GetString(data));
                    if (!string.IsNullOrWhiteSpace(decoded))
                        localName = decoded;
                }
                else if (section.DataType == 0x02 || section.DataType == 0x03)
                {
                    for (int i = 0; i + 1 < data.Length; i += 2)
                    {
                        ushort shortUuid = (ushort)(data[i] | (data[i + 1] << 8));
                        if (shortUuid != 0)
                        {
                            var full = BleProtocolEncoder.MakeBluetoothGuid(shortUuid);
                            if (!uuids.Contains(full))
                                uuids.Add(full);
                        }
                    }
                }
                else if (section.DataType == 0x04 || section.DataType == 0x05)
                {
                    for (int i = 0; i + 3 < data.Length; i += 4)
                    {
                        uint id32 = BitConverter.ToUInt32(data, i);
                        if (id32 != 0)
                        {
                            var full = new Guid($"{id32:x8}-0000-1000-8000-00805f9b34fb");
                            if (!uuids.Contains(full))
                                uuids.Add(full);
                        }
                    }
                }
                else if (section.DataType == 0x06 || section.DataType == 0x07)
                {
                    for (int i = 0; i + 15 < data.Length; i += 16)
                    {
                        var guidBytes = new byte[16];
                        Array.Copy(data, i, guidBytes, 0, 16);
                        var full = new Guid(guidBytes);
                        if (full != Guid.Empty && !uuids.Contains(full))
                            uuids.Add(full);
                    }
                }
                else if (section.DataType == 0x16 && data.Length >= 2)
                {
                    ushort svcId = (ushort)(data[0] | (data[1] << 8));
                    if (svcId != 0)
                    {
                        var full = BleProtocolEncoder.MakeBluetoothGuid(svcId);
                        if (!uuids.Contains(full))
                            uuids.Add(full);
                    }
                }
            }
        }
        catch { }

        bool? connectableFlag = isScanResponse ? null : advConnectable;

        UpsertDiscoveredDevice(
            addr,
            localName,
            args.RawSignalStrengthInDBm,
            uuids,
            isConnectable: connectableFlag,
            advType: advType.ToString());
    }

    private void UpsertDiscoveredDevice(
        ulong addr,
        string name,
        short rssi,
        IReadOnlyCollection<Guid>? serviceUuids,
        bool? isConnectable,
        string advType)
    {
        bool isNew = false;
        string mac = FormatMacAddress(addr);
        var dev = _discovered.GetOrAdd(addr, _ =>
        {
            isNew = true;
            return new DiscoveredBleDevice
            {
                Address = addr,
                MacFormatted = mac,
                Name = name,
                Rssi = rssi,
                IsConnectable = isConnectable ?? true,
                LastAdvType = advType
            };
        });

        bool structuralChange = isNew;

        if (!string.IsNullOrWhiteSpace(name) && !string.Equals(dev.Name, name, StringComparison.Ordinal))
        {
            dev.Name = name;
            structuralChange = true;
        }

        dev.Rssi = rssi;

        if (isConnectable.HasValue && isConnectable.Value && !dev.IsConnectable)
        {
            dev.IsConnectable = true;
            structuralChange = true;
        }

        if (!string.IsNullOrWhiteSpace(advType))
            dev.LastAdvType = advType;

        if (serviceUuids != null && dev.AddServiceUuids(serviceUuids))
            structuralChange = true;

        var uuidSnapshot = dev.GetServiceUuidsSnapshot();
        bool prevLed = dev.IsLikelyLedStrip;
        dev.IsLikelyLedStrip = LedProtocolRegistry.IsLikelyLedStrip(dev.Name, uuidSnapshot);
        var resolved = LedProtocolRegistry.Resolve(StripProtocol.Auto, dev.Name, uuidSnapshot, Array.Empty<Guid>());
        dev.LikelyProtocol = resolved.ProtocolId;
        dev.LikelyCustomProtocolId = resolved.ProtocolId == StripProtocol.CustomJson ? resolved.CustomId : string.Empty;

        if (dev.IsLikelyLedStrip != prevLed)
            structuralChange = true;

        dev.LastSeenUtc = DateTime.UtcNow;
        DeviceDiscovered?.Invoke(dev, structuralChange);
    }

    private static bool IsPossibleLedWriteChannel(Guid serviceUuid, Guid charUuid)
    {
        if (NonLedServiceUuids.Contains(serviceUuid))
            return false;

        string svcStr = serviceUuid.ToString("D");
        foreach (var prefix in ApplePhoneServicePrefixes)
        {
            if (svcStr.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        string charStr = charUuid.ToString("D");
        if (charStr.EndsWith("-0000-1000-8000-00805f9b34fb", StringComparison.OrdinalIgnoreCase) &&
            (charStr.StartsWith("00002a", StringComparison.OrdinalIgnoreCase) ||
             charStr.StartsWith("00002b", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return true;
    }

    private void OnWatcherStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args)
    {
        if (ReferenceEquals(sender, _advWatcher))
            _isScanning = false;
    }

    public async Task<(bool Ok, string Message)> ResetBluetoothRadioAsync(Action<string>? onProgress = null)
    {
        if (_globalConnectGate.CurrentCount == 0)
            onProgress?.Invoke("Ожидаем завершения текущего BLE-подключения...");

        if (!await _globalConnectGate.WaitAsync(TimeSpan.FromSeconds(20)))
            return (false, "Bluetooth занят другим подключением...");

        Interlocked.Increment(ref _activeConnectCount);
        try
        {
            onProgress?.Invoke("1/4 Закрываем зависшие BLE-сессии...");
            StopScan();
            foreach (var key in _sessions.Keys.ToList())
                DisconnectStrip(key);
            _discovered.Clear();

            await Task.Delay(350);
            var (ok, msg) = await ResetBluetoothRadioCoreAsync(onProgress);
            if (ok)
                _consecutiveInstantUnreachable = 0;
            return (ok, msg);
        }
        finally
        {
            Interlocked.Decrement(ref _activeConnectCount);
            try { _globalConnectGate.Release(); } catch { }
        }
    }

    private static async Task<(bool Ok, string Message)> ResetBluetoothRadioCoreAsync(Action<string>? onProgress = null)
    {
        try
        {
            var adapter = await BluetoothAdapter.GetDefaultAsync();
            if (adapter == null)
                return (false, "Bluetooth-адаптер не найден");

            var radio = await adapter.GetRadioAsync();
            if (radio == null)
                return (false, "Не удалось получить доступ к радиомодулю Bluetooth");

            var access = await Radio.RequestAccessAsync();
            if (access != RadioAccessStatus.Allowed)
                return (false, $"Нет прав на перезапуск Bluetooth ({access})");

            onProgress?.Invoke("1/4 Отключаем Bluetooth-адаптер (HCI Reset)...");
            await radio.SetStateAsync(RadioState.Off);

            for (int i = 0; i < 14 && radio.State != RadioState.Off; i++)
                await Task.Delay(250);
            await Task.Delay(1800);

            onProgress?.Invoke("2/4 Включаем Bluetooth-адаптер...");
            await radio.SetStateAsync(RadioState.On);

            for (int i = 0; i < 20 && radio.State != RadioState.On; i++)
                await Task.Delay(250);

            // CSR8510 / Windows BT dongles need ~4 seconds after Radio On before LE Create Connection stabilizes
            await Task.Delay(4000);

            // Short active BLE advertisement warmup repopulates Windows BLE address-type cache (Public vs Random)
            // so FromBluetoothAddressAsync succeeds on the first try instead of failing with Unreachable
            onProgress?.Invoke("3/4 Обновляем кэш BLE-адресов лент...");
            try
            {
                var warmup = new BluetoothLEAdvertisementWatcher
                {
                    ScanningMode = BluetoothLEScanningMode.Active
                };
                warmup.Start();
                await Task.Delay(1600);
                warmup.Stop();
                await Task.Delay(300);
            }
            catch
            {
                // Warmup is best-effort; continue with reconnect
            }

            return (true, "Bluetooth-адаптер перезапущен (HCI Reset + кэш BLE)");
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка сброса Bluetooth: {ex.Message}");
        }
    }

    public async Task<StripConnectResult> ConnectStripAsync(LedStripConfig strip)
    {
        if (strip.IsVirtual)
            return new StripConnectResult(true, StripProtocol.Virtual, "Тестовая лента на экране", "Готова");

        // Strictly serialize BLE connections across the single PC Bluetooth adapter so 2-3 strips
        // never collide in CSR8510 HCI_LE_Create_Connection!
        if (!await _globalConnectGate.WaitAsync(TimeSpan.FromSeconds(45)))
            return new StripConnectResult(false, strip.ResolvedProtocol, "Занято", "Очередь подключений Bluetooth занята...");

        Interlocked.Increment(ref _activeConnectCount);
        try
        {
            if (_isScanning)
            {
                StopScan();
                await Task.Delay(250);
            }

            var result = await ConnectStripCoreAsync(strip);
            if (!result.Success &&
                _consecutiveInstantUnreachable >= 2 &&
                _sessions.IsEmpty &&
                (Environment.TickCount64 - _lastAutoRadioResetTickMs) > 45_000)
            {
                // Auto-heal wedged CSR8510 HCI state (instant <600ms Unreachable on all strips) via Radio Off -> On
                _lastAutoRadioResetTickMs = Environment.TickCount64;
                StripStateChanged?.Invoke(strip.Id, StripConnectionState.Connecting, "Сброс зависшего Bluetooth...");
                var (resetOk, _) = await ResetBluetoothRadioCoreAsync();
                if (resetOk)
                {
                    _consecutiveInstantUnreachable = 0;
                    result = await ConnectStripCoreAsync(strip);
                }
            }
            return result;
        }
        finally
        {
            Interlocked.Decrement(ref _activeConnectCount);
            try { _globalConnectGate.Release(); } catch { }
        }
    }

    private async Task<StripConnectResult> ConnectStripCoreAsync(LedStripConfig strip)
    {
        bool hadSession = _sessions.ContainsKey(strip.Id);
        DisconnectStrip(strip.Id);
        if (hadSession)
            await Task.Delay(250);

        StripStateChanged?.Invoke(strip.Id, StripConnectionState.Connecting, "Подключаем...");

        ILedProtocol? hintedProtocol = null;
        if (strip.Protocol is not StripProtocol.Auto and not StripProtocol.Virtual)
            hintedProtocol = LedProtocolRegistry.Get(strip.Protocol, strip.CustomProtocolId);
        else if (strip.ResolvedProtocol is not StripProtocol.Auto and not StripProtocol.Virtual)
            hintedProtocol = LedProtocolRegistry.Get(strip.ResolvedProtocol, strip.CustomProtocolId);
        else if (!string.IsNullOrWhiteSpace(strip.Name))
        {
            var byName = LedProtocolRegistry.Resolve(StripProtocol.Auto, strip.Name, Array.Empty<Guid>(), Array.Empty<Guid>());
            if (byName.ProtocolId is not StripProtocol.Auto and not StripProtocol.Virtual)
                hintedProtocol = byName;
        }

        string lastErrorMsg = "Лента не ответила по Bluetooth";
        string lastDiag = string.Empty;

        // 2-attempt connect loop: on CSR8510 + Windows, Attempt 1 often wakes the ACL link while Attempt 2 completes GATT in <1s
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            BluetoothLEDevice? device = null;
            var openedServices = new List<GattDeviceService>();
            using var connectCts = new CancellationTokenSource(GattConnectTimeout);
            long attemptStartMs = Environment.TickCount64;

            try
            {
                device = await BluetoothLEDevice.FromBluetoothAddressAsync(strip.BleAddress).AsTask(connectCts.Token);
                if (device == null)
                {
                    lastErrorMsg = "Лента не найдена по Bluetooth-адресу";
                    break;
                }

                IReadOnlyList<GattDeviceService>? resolvedServices = null;
                GattCommunicationStatus lastSvcStatus = GattCommunicationStatus.Unreachable;

                if (hintedProtocol != null && hintedProtocol.ServiceUuids.Count > 0)
                {
                    try
                    {
                        var fastSvc = await device.GetGattServicesForUuidAsync(hintedProtocol.ServiceUuids[0], BluetoothCacheMode.Uncached).AsTask(connectCts.Token);
                        lastSvcStatus = fastSvc.Status;
                        if (fastSvc.Status == GattCommunicationStatus.Success &&
                            fastSvc.Services.Count > 0 &&
                            device.ConnectionStatus == BluetoothConnectionStatus.Connected)
                        {
                            resolvedServices = fastSvc.Services;
                        }
                        else
                        {
                            foreach (var s in fastSvc.Services) { try { s.Dispose(); } catch { } }
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { }
                }

                if (resolvedServices == null)
                {
                    var servicesResult = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(connectCts.Token);
                    lastSvcStatus = servicesResult.Status;
                    if ((servicesResult.Status != GattCommunicationStatus.Success || servicesResult.Services.Count == 0) &&
                        device.ConnectionStatus == BluetoothConnectionStatus.Connected)
                    {
                        servicesResult = await device.GetGattServicesAsync(BluetoothCacheMode.Cached).AsTask(connectCts.Token);
                        lastSvcStatus = servicesResult.Status;
                    }

                    if (servicesResult.Status == GattCommunicationStatus.Success &&
                        servicesResult.Services.Count > 0 &&
                        device.ConnectionStatus == BluetoothConnectionStatus.Connected)
                    {
                        resolvedServices = servicesResult.Services;
                    }
                    else
                    {
                        foreach (var s in servicesResult.Services) { try { s.Dispose(); } catch { } }
                    }
                }

                if (resolvedServices == null || resolvedServices.Count == 0 || device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                {
                    long failMs = Environment.TickCount64 - attemptStartMs;
                    bool instantUnreachable = lastSvcStatus == GattCommunicationStatus.Unreachable && failMs < 600;
                    if (instantUnreachable)
                        Interlocked.Increment(ref _consecutiveInstantUnreachable);

                    lastErrorMsg = device.ConnectionStatus != BluetoothConnectionStatus.Connected
                        ? $"Лента не ответила по Bluetooth ({lastSvcStatus})"
                        : $"Ошибка чтения GATT-сервисов: {lastSvcStatus}";
                    lastDiag = lastErrorMsg;
                    device.Dispose();

                    if (instantUnreachable)
                        break; // Wedged HCI: no point wasting a 2nd instant attempt; let ConnectStripAsync trigger Radio Reset

                    if (attempt < 2)
                    {
                        await Task.Delay(500);
                        continue;
                    }
                    break;
                }

                _consecutiveInstantUnreachable = 0;

                var gattTreeLines = new List<string>();
                var diag = new StringBuilder();
                string deviceName = string.IsNullOrWhiteSpace(device.Name) ? strip.Name : device.Name;
                diag.AppendLine($"Устройство: {deviceName} ({strip.MacFormatted})");
                diag.AppendLine($"Статус Windows: {device.ConnectionStatus}");
                diag.AppendLine($"Сервисов GATT: {resolvedServices.Count}");

                var allServiceUuids = new List<Guid>();
                var allCharUuids = new List<Guid>();
                var writableMap = new Dictionary<(Guid Svc, Guid Ch), GattCharacteristic>();
                var writableByCharUuid = new Dictionary<Guid, GattCharacteristic>();
                var writableInfos = new List<GattCharacteristicInfo>();
                var writableCandidates = new List<GattChannelCandidate>();

                foreach (var service in resolvedServices)
                {
                    openedServices.Add(service);
                    allServiceUuids.Add(service.Uuid);
                    string svcLine = $"Service: {service.Uuid}";
                    gattTreeLines.Add(svcLine);
                    diag.AppendLine($"• {svcLine}");

                    if (NonLedServiceUuids.Contains(service.Uuid))
                    {
                        diag.AppendLine("  (системный GATT-сервис пропущен)");
                        continue;
                    }

                    try
                    {
                        var charsResult = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(connectCts.Token);
                        if ((charsResult.Status != GattCommunicationStatus.Success || charsResult.Characteristics.Count == 0) &&
                            device.ConnectionStatus == BluetoothConnectionStatus.Connected)
                        {
                            charsResult = await service.GetCharacteristicsAsync(BluetoothCacheMode.Cached).AsTask(connectCts.Token);
                        }

                        if (charsResult.Status != GattCommunicationStatus.Success)
                        {
                            string errLine = $"  (ошибка чтения характеристик: {charsResult.Status})";
                            gattTreeLines.Add(errLine);
                            diag.AppendLine($"  {errLine}");
                            continue;
                        }

                        foreach (var ch in charsResult.Characteristics)
                        {
                            allCharUuids.Add(ch.Uuid);
                            var props = ch.CharacteristicProperties;
                            bool canNoResp = props.HasFlag(GattCharacteristicProperties.WriteWithoutResponse);
                            bool canWrite = props.HasFlag(GattCharacteristicProperties.Write);
                            string chLine = $"  Characteristic: {ch.Uuid} [{props}]";
                            gattTreeLines.Add(chLine);
                            diag.AppendLine($"  - {ch.Uuid} [{props}]");

                            if (canNoResp || canWrite)
                            {
                                writableByCharUuid.TryAdd(ch.Uuid, ch);
                                writableInfos.Add(new GattCharacteristicInfo(service.Uuid, ch.Uuid, canNoResp, canWrite, props.ToString()));

                                if (IsPossibleLedWriteChannel(service.Uuid, ch.Uuid))
                                {
                                    writableMap[(service.Uuid, ch.Uuid)] = ch;
                                    writableCandidates.Add(new GattChannelCandidate(service.Uuid, ch.Uuid, canNoResp, canWrite));
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        string exLine = $"  (исключение: {ex.Message})";
                        gattTreeLines.Add(exLine);
                        diag.AppendLine($"  {exLine}");
                    }
                }

                if (writableCandidates.Count == 0)
                {
                    foreach (var s in openedServices) { try { s.Dispose(); } catch { } }
                    device.Dispose();
                    lastErrorMsg = "Не найден LED-канал записи (Write) в ленту";
                    lastDiag = diag.ToString();
                    if (attempt < 2)
                    {
                        await Task.Delay(500);
                        continue;
                    }
                    break;
                }

                string effectiveName = !string.IsNullOrWhiteSpace(strip.Name) ? strip.Name : device.Name;
                ILedProtocol resolvedProtocol = LedProtocolRegistry.Resolve(
                    strip.Protocol,
                    effectiveName,
                    allServiceUuids,
                    allCharUuids,
                    strip.CustomProtocolId);

                GattChannelCandidate chosenCandidate = LedProtocolRegistry.SelectBestWriteCharacteristic(resolvedProtocol, writableCandidates);
                GattCharacteristic chosenChar = writableMap[(chosenCandidate.ServiceUuid, chosenCandidate.CharacteristicUuid)];

                bool chosenSupportsRead = chosenChar.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read);
                diag.AppendLine($"Протокол: {resolvedProtocol.DisplayName}{(resolvedProtocol.SupportsSegments ? $" (RGBIC до {resolvedProtocol.MaxSegments} сегм.)" : "")}");
                diag.AppendLine($"Активный канал записи: {chosenChar.Uuid} (NoResp={chosenCandidate.SupportsWriteWithoutResponse}, Write={chosenCandidate.SupportsWrite}, Read={chosenSupportsRead})");

                var session = new ConnectedStripSession
                {
                    StripId = strip.Id,
                    DeviceName = deviceName,
                    Device = device,
                    Protocol = resolvedProtocol,
                    WriteChar = chosenChar,
                    SupportsWriteWithoutResponse = chosenCandidate.SupportsWriteWithoutResponse,
                    SupportsWrite = chosenCandidate.SupportsWrite,
                    SupportsRead = chosenSupportsRead,
                    WriteMode = strip.WriteMode,
                    Services = openedServices,
                    WritableCharByUuid = writableByCharUuid,
                    GattWritableInfos = writableInfos,
                    GattTreeLines = gattTreeLines,
                    DiagnosticSummary = diag.ToString()
                };

                string stripId = strip.Id;
                device.ConnectionStatusChanged += (sender, _) =>
                {
                    if (_disposed || session.IsClosing) return;
                    if (sender.ConnectionStatus == BluetoothConnectionStatus.Disconnected)
                    {
                        if (_sessions.TryGetValue(stripId, out var current) && ReferenceEquals(current.Device, sender))
                        {
                            HandleUnexpectedDisconnect(stripId, "Связь потеряна — переподключение...");
                        }
                    }
                    else
                    {
                        StripStateChanged?.Invoke(stripId, StripConnectionState.Connected, "Подключена");
                    }
                };

                _sessions[strip.Id] = session;
                session.SenderTask = Task.Run(() => RunSessionSenderLoopAsync(session));

                var initPackets = resolvedProtocol.GetInitPackets();
                if (initPackets.Length > 0)
                {
                    await SendRawPacketsAsync(strip.Id, initPackets);
                    await Task.Delay(50);
                }

                var powerOnPackets = resolvedProtocol.BuildPowerPacket(true);
                if (powerOnPackets.Length > 0)
                    await SendRawPacketsAsync(strip.Id, powerOnPackets);

                string resolvedCustomId = resolvedProtocol.ProtocolId == StripProtocol.CustomJson ? resolvedProtocol.CustomId : string.Empty;
                StripStateChanged?.Invoke(strip.Id, StripConnectionState.Connected, $"Подключена ({resolvedProtocol.ProtocolId.ToShortName()})");
                return new StripConnectResult(true, resolvedProtocol.ProtocolId, session.DiagnosticSummary, "Подключено", resolvedCustomId);
            }
            catch (OperationCanceledException)
            {
                foreach (var s in openedServices) { try { s.Dispose(); } catch { } }
                try { device?.Dispose(); } catch { }
                lastErrorMsg = "Таймаут подключения к Bluetooth-ленте";
                lastDiag = lastErrorMsg;
                if (attempt < 2)
                {
                    await Task.Delay(500);
                    continue;
                }
            }
            catch (Exception ex)
            {
                foreach (var s in openedServices) { try { s.Dispose(); } catch { } }
                try { device?.Dispose(); } catch { }
                lastErrorMsg = $"Ошибка подключения: {ex.Message}";
                lastDiag = lastErrorMsg;
                if (attempt < 2)
                {
                    await Task.Delay(500);
                    continue;
                }
            }
        }

        StripStateChanged?.Invoke(strip.Id, StripConnectionState.Error, lastErrorMsg);
        return new StripConnectResult(false, strip.ResolvedProtocol, lastDiag, lastErrorMsg);
    }

    private void HandleUnexpectedDisconnect(string stripId, string reason)
    {
        if (_sessions.TryRemove(stripId, out var stale))
        {
            DisposeSessionInBackground(stale);
            StripStateChanged?.Invoke(stripId, StripConnectionState.Disconnected, reason);
            StripUnexpectedlyDisconnected?.Invoke(stripId);
        }
    }

    public void DisconnectStrip(string stripId)
    {
        if (_sessions.TryRemove(stripId, out var session))
        {
            DisposeSessionInBackground(session);
            StripStateChanged?.Invoke(stripId, StripConnectionState.Disconnected, "Отключена");
        }
    }

    private static void DisposeSessionInBackground(ConnectedStripSession session)
    {
        session.BeginShutdown();
        _ = Task.Run(() =>
        {
            try { session.Dispose(); } catch { }
        });
    }

    public string GetDiagnostics(string stripId)
    {
        if (_sessions.TryGetValue(stripId, out var session))
        {
            bool hasWriteFence = session.SupportsWrite && session.Flow.SyncFenceSupported;
            bool hasReadFence = session.SupportsRead && session.Flow.ReadFenceSupported;
            string fenceState;
            if (session.WriteMode == BleWriteMode.WriteWithoutResponse || (!hasWriteFence && !hasReadFence))
            {
                fenceState = "выключен (безопасный лимит NoResp)";
            }
            else if (hasReadFence && (!hasWriteFence || _sessions.Count > 1))
            {
                int limit = _sessions.Count > 1 ? BleFlowController.MaxUnackedNoRespFramesMultiStrip : BleFlowController.MaxUnackedNoRespFrames;
                fenceState = $"активен Read-Fence (макс. {limit} пакета в буфере ОС, барьеров: {session.Flow.SyncFencesCompleted})";
            }
            else
            {
                fenceState = $"активен WriteWithResponse (макс. {BleFlowController.MaxUnackedNoRespFrames} пакета в буфере ОС, барьеров: {session.Flow.SyncFencesCompleted})";
            }

            return session.DiagnosticSummary +
                   $"Режим записи (Write Mode): {session.WriteMode} (эффективный: {ResolveDisplayWriteOption(session)})\n" +
                   $"Sync Fence (защита очереди BLE): {fenceState}\n" +
                   $"Реальный пинг эфира EWMA: {session.Flow.EwmaAirMs:F1} мс (макс. дрейн: {session.Flow.MaxFenceDrainMs} мс)\n" +
                   $"Пакеты: отправлено {session.Flow.PacketsSent}, отброшено устаревших {session.Flow.StaleFramesDropped}";
        }
        return "Лента сейчас не подключена по Bluetooth. Подключите её, чтобы увидеть техническую информацию.";
    }

    public string BuildDiagnosticsExportReport(LedStripConfig strip)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== 4NECT BLE Strip Diagnostics ===");
        sb.AppendLine($"Generated (UTC): {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Strip Label: {strip.Name}");
        sb.AppendLine($"Configured Protocol: {strip.Protocol} ({strip.Protocol.ToDisplayName()})");
        if (!string.IsNullOrWhiteSpace(strip.CustomProtocolId))
            sb.AppendLine($"Custom JSON Protocol ID: {strip.CustomProtocolId}");
        sb.AppendLine($"Resolved Protocol: {strip.EffectiveProtocol} ({strip.EffectiveProtocol.ToDisplayName()})");
        sb.AppendLine($"Color Order: {strip.ColorOrder} | White Balance: R={strip.WhiteBalanceR:0.00}, G={strip.WhiteBalanceG:0.00}, B={strip.WhiteBalanceB:0.00}");
        sb.AppendLine($"Configured Write Mode: {strip.WriteMode}");

        if (_sessions.TryGetValue(strip.Id, out var session))
        {
            sb.AppendLine($"Bluetooth Device Name: {session.DeviceName}");
            sb.AppendLine($"Connection Status: Connected");
            sb.AppendLine($"Active Protocol Impl: {session.Protocol.DisplayName} (SupportsSegments={session.Protocol.SupportsSegments}, MaxSegments={session.Protocol.MaxSegments})");
            sb.AppendLine($"Active Write Characteristic: {session.WriteChar.Uuid}");
            sb.AppendLine($"Write Capabilities: WriteWithoutResponse={session.SupportsWriteWithoutResponse}, WriteWithResponse={session.SupportsWrite}, Read={session.SupportsRead}");
            sb.AppendLine($"Effective GATT Write Option: {ResolveDisplayWriteOption(session)}");
            sb.AppendLine($"Sync Fence Queue Guard: WriteFence={session.SupportsWrite && session.Flow.SyncFenceSupported}, ReadFence={session.SupportsRead && session.Flow.ReadFenceSupported}, Completed={session.Flow.SyncFencesCompleted}, MaxDrainMs={session.Flow.MaxFenceDrainMs}");
            sb.AppendLine($"Average EWMA Air Ping: {session.Flow.EwmaAirMs:F1} ms");
            sb.AppendLine($"Packets Sent: {session.Flow.PacketsSent} | Stale Frames Coalesced/Dropped: {session.Flow.StaleFramesDropped}");
            sb.AppendLine();
            sb.AppendLine("--- Discovered GATT Services & Characteristics ---");
            foreach (var line in session.GattTreeLines)
                sb.AppendLine(line);
        }
        else
        {
            sb.AppendLine("Connection Status: Disconnected");
            sb.AppendLine("Average EWMA Air Ping: N/A (not connected)");
            sb.AppendLine();
            sb.AppendLine("--- Discovered GATT Services & Characteristics ---");
            sb.AppendLine("(Connect the strip first to populate GATT UUIDs.)");
        }

        return sb.ToString();
    }

    public bool IsConnected(string stripId) => _sessions.ContainsKey(stripId);

    /// <summary>
    /// Enqueues an atomic multi-strip network frame batch computed at a single LightEngine timestamp.
    /// - 1 strip connected: routes directly into that strip's fast single-slot sender.
    /// - 2+ strips connected: routes into ONE synchronized master broadcast loop so all strips change color,
    ///   flash strobe, pulse to music, or mirror the screen in lockstep (&lt;2 ms skew) with round-robin Read-Fence.
    /// </summary>
    public void QueueNetworkFrames(IReadOnlyList<StripFrameCommand> batch, bool force = false)
    {
        if (_disposed || batch.Count == 0)
            return;

        if (_sessions.Count <= 1)
        {
            foreach (var cmd in batch)
            {
                QueueColorFrame(cmd.StripId, cmd.Color, cmd.Protocol, cmd.Order, force, 60, cmd.Segments, cmd.CustomProtocolId);
            }
            return;
        }

        lock (_networkBatchLock)
        {
            if (_pendingNetworkBatch != null)
            {
                foreach (var old in _pendingNetworkBatch)
                {
                    if (_sessions.TryGetValue(old.StripId, out var sess))
                        sess.Flow.RecordStaleFrameDropped();
                }
            }
            _pendingNetworkBatch = batch;
            _pendingNetworkForce |= force;
        }

        if (_networkSignal.CurrentCount == 0)
        {
            try { _networkSignal.Release(); } catch { }
        }
        if (force && _networkForceSignal.CurrentCount == 0)
        {
            try { _networkForceSignal.Release(); } catch { }
        }
    }

    private async Task RunNetworkBroadcastLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && !_disposed)
            {
                await _networkSignal.WaitAsync(ct);

                while (!ct.IsCancellationRequested && !_disposed)
                {
                    IReadOnlyList<StripFrameCommand>? batch;
                    bool force;
                    lock (_networkBatchLock)
                    {
                        batch = _pendingNetworkBatch;
                        force = _pendingNetworkForce;
                        _pendingNetworkBatch = null;
                        _pendingNetworkForce = false;
                    }

                    if (batch == null || batch.Count == 0)
                        break;

                    if (_sessions.Count <= 1)
                    {
                        foreach (var cmd in batch)
                            QueueColorFrame(cmd.StripId, cmd.Color, cmd.Protocol, cmd.Order, force, 60, cmd.Segments, cmd.CustomProtocolId);
                        continue;
                    }

                    // Pause non-forced animations while another strip is negotiating BLE GATT on the shared adapter
                    if (!force && Volatile.Read(ref _activeConnectCount) > 0)
                    {
                        await _networkForceSignal.WaitAsync(150, ct);
                        continue;
                    }

                    long nowMs = Environment.TickCount64;
                    var ewmas = _sessions.Values.Select(s => s.Flow.EwmaAirMs).OrderBy(v => v).ToArray();
                    double medianEwma = ewmas.Length > 0 ? ewmas[ewmas.Length / 2] : 80.0;
                    int intervalMs = BleFlowController.ComputeSyncedNetworkIntervalMs(
                        _sessions.Count,
                        medianEwma,
                        _recentMultiFenceTimeout,
                        nowMs,
                        _networkBackoffUntilTickMs);
                    Volatile.Write(ref _effectiveMultiIntervalMs, intervalMs);

                    long elapsed = nowMs - _lastNetworkBroadcastTickMs;
                    int waitMs = force
                        ? (elapsed < 35 ? (int)(35 - elapsed) : 0)
                        : (elapsed < intervalMs ? Math.Min((int)(intervalMs - elapsed), 380) : 0);

                    if (waitMs > 0)
                    {
                        if (!force)
                        {
                            while (_networkForceSignal.CurrentCount > 0)
                                _networkForceSignal.Wait(0);
                            await _networkForceSignal.WaitAsync(waitMs, ct);
                        }
                        else
                        {
                            await Task.Delay(waitMs, ct);
                        }

                        // Grab the freshest atomic batch that arrived while pacing!
                        lock (_networkBatchLock)
                        {
                            if (_pendingNetworkBatch != null)
                            {
                                foreach (var old in batch)
                                {
                                    if (_sessions.TryGetValue(old.StripId, out var sess))
                                        sess.Flow.RecordStaleFrameDropped();
                                }
                                batch = _pendingNetworkBatch;
                                force |= _pendingNetworkForce;
                                _pendingNetworkBatch = null;
                                _pendingNetworkForce = false;
                            }
                        }
                    }

                    await ExecuteSyncedNetworkBatchAsync(batch, force, intervalMs, ct);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private async Task ExecuteSyncedNetworkBatchAsync(
        IReadOnlyList<StripFrameCommand> batch,
        bool force,
        int intervalMs,
        CancellationToken ct)
    {
        long tickNow = Environment.TickCount64;
        var prepared = new List<(ConnectedStripSession Session, StripFrameCommand Cmd, byte[][] Packets, bool UseSegments)>(batch.Count);

        foreach (var cmd in batch)
        {
            if (!_sessions.TryGetValue(cmd.StripId, out var session) || session.IsClosing)
                continue;

            ILedProtocol protoImpl = cmd.Protocol is StripProtocol.Auto or StripProtocol.Virtual
                ? session.Protocol
                : LedProtocolRegistry.Get(cmd.Protocol, cmd.CustomProtocolId);

            bool useSegments = protoImpl.SupportsSegments && cmd.Segments != null && cmd.Segments.Length > 1;
            bool keepAliveDue = (tickNow - session.LastSuccessfulWriteTickMs) >= protoImpl.KeepAliveIntervalMs;

            if (!force && !keepAliveDue)
            {
                if (useSegments)
                {
                    if (AreSegmentsVisuallyEqual(session.LastSentSegments, cmd.Segments!))
                        continue;
                }
                else if (session.LastSentColor.HasValue)
                {
                    var last = session.LastSentColor.Value;
                    if (last == cmd.Color)
                        continue;
                    // Preserve exact 1-step dark Gamma 2.2 transitions on MELK-OA10 Symphony strips
                    if (cmd.Color != RgbColor.Black && protoImpl.ProtocolId != StripProtocol.MelkSymphony)
                    {
                        int diff = Math.Abs(cmd.Color.R - last.R) + Math.Abs(cmd.Color.G - last.G) + Math.Abs(cmd.Color.B - last.B);
                        if (diff < 2)
                            continue;
                    }
                }
            }

            byte[][] pkts;
            if (useSegments)
            {
                var ordered = new RgbColor[cmd.Segments!.Length];
                for (int i = 0; i < cmd.Segments.Length; i++)
                {
                    (byte sc1, byte sc2, byte sc3) = cmd.Segments[i].ApplyColorOrder(cmd.Order);
                    ordered[i] = new RgbColor(sc1, sc2, sc3);
                }
                pkts = protoImpl.BuildSegmentColorsPackets(ordered);
            }
            else
            {
                (byte c1, byte c2, byte c3) = cmd.Color.ApplyColorOrder(cmd.Order);
                byte[] single = protoImpl.BuildColorPacket(c1, c2, c3, 255);
                pkts = single.Length > 0 ? new[] { single } : Array.Empty<byte[]>();
            }

            if (pkts.Length > 0)
                prepared.Add((session, cmd, pkts, useSegments));
        }

        if (prepared.Count == 0)
            return;

        _lastNetworkBroadcastTickMs = Environment.TickCount64;
        int sessionCount = Math.Max(2, _sessions.Count);
        var disconnectedIds = new ConcurrentBag<string>();

        // STEP 1: Simultaneous parallel WriteWithoutResponse across ALL strips (<2ms skew -> dead-synced visually!)
        var broadcastTasks = prepared.Select(item => Task.Run(async () =>
        {
            var s = item.Session;
            if (s.IsClosing || _disposed) return;
            if (!await s.Gate.WaitAsync(force ? 350 : 100, ct))
                return;

            try
            {
                if (s.IsClosing || _disposed) return;
                long startMs = Environment.TickCount64;
                s.Flow.MarkWriteAttempt(startMs);
                bool wantWithResp = s.WriteMode == BleWriteMode.WriteWithResponse || !s.SupportsWriteWithoutResponse;

                bool allOk = true;
                for (int p = 0; p < item.Packets.Length; p++)
                {
                    var (ok, _) = await WritePacketWithFlowAsync(s, item.Packets[p], wantWithResp);
                    if (!ok) { allOk = false; break; }
                }

                long finMs = Environment.TickCount64;
                s.Flow.RecordWriteResult(wantWithResp, allOk, finMs - startMs, item.Packets.Length, intervalMs, startMs, finMs, sessionCount);

                if (allOk)
                {
                    s.LastSentColor = item.Cmd.Color;
                    s.LastSentSegments = item.UseSegments ? item.Cmd.Segments!.ToArray() : null;
                    s.LastSuccessfulWriteTickMs = finMs;
                    s.ConsecutiveFailures = 0;
                }
                else
                {
                    s.ConsecutiveFailures++;
                    int limit = s.Device.ConnectionStatus == BluetoothConnectionStatus.Connected ? 8 : 4;
                    if (s.ConsecutiveFailures >= limit)
                        disconnectedIds.Add(s.StripId);
                }
            }
            finally
            {
                try { s.Gate.Release(); } catch { }
            }
        }, ct)).ToArray();

        await Task.WhenAll(broadcastTasks);
        Interlocked.Increment(ref _broadcastSequenceId);
        _networkBroadcastCount++;

        foreach (var deadId in disconnectedIds)
            HandleUnexpectedDisconnect(deadId, "Лента перестала отвечать — переподключение...");

        // STEP 2: One staggered round-robin Read-Fence every 4 network ticks (or on forced switch >= 450ms apart)
        // Drains Windows kernel TX buffer cleanly on each strip in turn without blocking all strips simultaneously!
        long afterWriteMs = Environment.TickCount64;
        bool fenceDue = (_networkBroadcastCount % 4 == 0) ||
                        (force && (afterWriteMs - _lastNetworkFenceTickMs) >= 450);

        if (fenceDue && prepared.Count > 0)
        {
            var fenceCandidates = prepared
                .Select(x => x.Session)
                .Where(s => !s.IsClosing && s.SupportsRead && s.Flow.ReadFenceSupported && s.WriteMode != BleWriteMode.WriteWithoutResponse)
                .ToList();

            if (fenceCandidates.Count > 0)
            {
                var target = fenceCandidates[_rrFenceIndex % fenceCandidates.Count];
                _rrFenceIndex++;
                _lastNetworkFenceTickMs = afterWriteMs;

                if (await target.Gate.WaitAsync(150, ct))
                {
                    try
                    {
                        if (!target.IsClosing && !_disposed)
                        {
                            long fStart = Environment.TickCount64;
                            var (readOk, readMs, readRejected) = await TryReadFenceAsync(target.WriteChar, GattMultiReadFenceTimeout);
                            long fEnd = Environment.TickCount64;

                            if (readOk)
                            {
                                _recentMultiFenceTimeout = false;
                                target.Flow.RecordWriteResult(true, true, readMs, 1, intervalMs, fStart, fEnd, sessionCount);
                            }
                            else if (readRejected)
                            {
                                target.Flow.DisableReadFence();
                            }
                            else
                            {
                                // Slow Read-Fence on a busy 3-strip CSR8510 slot: ease network pacing briefly without dropping live strip!
                                _recentMultiFenceTimeout = true;
                                _networkBackoffUntilTickMs = fEnd + 1500;
                                target.Flow.RecordWriteResult(true, false, readMs, 1, intervalMs, fStart, fEnd, sessionCount);
                            }
                        }
                    }
                    finally
                    {
                        try { target.Gate.Release(); } catch { }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Non-blocking single-slot latest-frame enqueue (solid RGB + optional addressable segments).
    /// Safely drops stale intermediate frames even at 120+ FPS DDP/Ambilight without latency buildup.
    /// </summary>
    public void QueueColorFrame(
        string stripId,
        RgbColor color,
        StripProtocol protocol,
        ColorOrder order,
        bool force = false,
        int targetFps = 60,
        RgbColor[]? segments = null,
        string? customProtocolId = null)
    {
        if (_disposed || !_sessions.TryGetValue(stripId, out var session) || session.IsClosing)
            return;

        lock (session.PendingLock)
        {
            if (session.HasPendingFrame)
                session.Flow.RecordStaleFrameDropped();
            session.PendingColor = color;
            session.PendingSegments = segments;
            session.PendingProtocol = protocol;
            session.PendingCustomProtocolId = customProtocolId ?? string.Empty;
            session.PendingOrder = order;
            session.PendingForce |= force;
            session.PendingTargetFps = targetFps;
            session.HasPendingFrame = true;
        }

        if (session.SenderSignal.CurrentCount == 0)
        {
            try { session.SenderSignal.Release(); } catch { }
        }

        if (force && session.ForceSignal.CurrentCount == 0)
        {
            try { session.ForceSignal.Release(); } catch { }
        }
    }

    private async Task RunSessionSenderLoopAsync(ConnectedStripSession session)
    {
        var ct = session.SenderCts.Token;
        try
        {
            while (!ct.IsCancellationRequested && !_disposed && !session.IsClosing)
            {
                byte[]? heartbeatPacket = session.Protocol.BuildKeepAlivePacket();
                int keepAliveMs = Math.Clamp(session.Protocol.KeepAliveIntervalMs, 1500, 10000);

                bool signaled;
                if (heartbeatPacket != null)
                {
                    signaled = await session.SenderSignal.WaitAsync(keepAliveMs, ct);
                }
                else
                {
                    await session.SenderSignal.WaitAsync(ct);
                    signaled = true;
                }

                if (!signaled && heartbeatPacket != null && !ct.IsCancellationRequested && !session.IsClosing)
                {
                    long idleMs = Environment.TickCount64 - session.LastSuccessfulWriteTickMs;
                    if (idleMs >= keepAliveMs - 150)
                    {
                        await ExecuteKeepAliveWriteAsync(session, heartbeatPacket, ct);
                    }
                    continue;
                }

                while (!ct.IsCancellationRequested && !_disposed && !session.IsClosing)
                {
                    RgbColor color;
                    RgbColor[]? segments;
                    StripProtocol protocol;
                    string customProtocolId;
                    ColorOrder order;
                    bool force;
                    int targetFps;

                    lock (session.PendingLock)
                    {
                        if (!session.HasPendingFrame)
                            break;
                        color = session.PendingColor;
                        segments = session.PendingSegments;
                        protocol = session.PendingProtocol;
                        customProtocolId = session.PendingCustomProtocolId;
                        order = session.PendingOrder;
                        force = session.PendingForce;
                        targetFps = session.PendingTargetFps;
                        session.HasPendingFrame = false;
                        session.PendingForce = false;
                    }

                    // While another strip is establishing a BLE GATT connection, pause non-forced animation writes
                    // so the shared USB Bluetooth dongle finishes connecting fast without timing out.
                    if (!force && Volatile.Read(ref _activeConnectCount) > 0)
                    {
                        await session.ForceSignal.WaitAsync(140, ct);
                        lock (session.PendingLock)
                        {
                            if (session.HasPendingFrame)
                            {
                                session.Flow.RecordStaleFrameDropped();
                                color = session.PendingColor;
                                segments = session.PendingSegments;
                                protocol = session.PendingProtocol;
                                customProtocolId = session.PendingCustomProtocolId;
                                order = session.PendingOrder;
                                force |= session.PendingForce;
                                targetFps = session.PendingTargetFps;
                                session.HasPendingFrame = false;
                                session.PendingForce = false;
                            }
                        }
                        if (!force && Volatile.Read(ref _activeConnectCount) > 0)
                            continue;
                    }

                    long nowMs = Environment.TickCount64;
                    int effectiveIntervalMs = session.Flow.ComputeAdaptiveIntervalMs(
                        targetFps,
                        _sessions.Count,
                        session.WriteMode,
                        session.SupportsWriteWithoutResponse,
                        session.SupportsWrite,
                        nowMs,
                        session.SupportsRead);
                    long elapsedSinceAttempt = nowMs - session.Flow.LastWriteAttemptTickMs;

                    int waitMs = 0;
                    if (force)
                    {
                        // Give BLE connection interval minimal breathing room so back-to-back ATT packets don't collide
                        if (elapsedSinceAttempt < 24)
                            waitMs = (int)(24 - elapsedSinceAttempt);
                    }
                    else if (elapsedSinceAttempt < effectiveIntervalMs)
                    {
                        // Never bypass pacing on strobe black edges and never cap below real EWMA drain floor!
                        waitMs = Math.Min((int)(effectiveIntervalMs - elapsedSinceAttempt), 380);
                    }

                    if (waitMs > 0)
                    {
                        if (!force)
                        {
                            // Drain any stale force token before sleeping so only a new interactive force wakes us early
                            while (session.ForceSignal.CurrentCount > 0)
                                session.ForceSignal.Wait(0);
                            await session.ForceSignal.WaitAsync(waitMs, ct);
                        }
                        else
                        {
                            await Task.Delay(waitMs, ct);
                        }

                        lock (session.PendingLock)
                        {
                            if (session.HasPendingFrame)
                            {
                                session.Flow.RecordStaleFrameDropped();
                                color = session.PendingColor;
                                segments = session.PendingSegments;
                                protocol = session.PendingProtocol;
                                customProtocolId = session.PendingCustomProtocolId;
                                order = session.PendingOrder;
                                force |= session.PendingForce;
                                targetFps = session.PendingTargetFps;
                                session.HasPendingFrame = false;
                                session.PendingForce = false;
                            }
                        }
                    }

                    await ExecuteSingleColorWriteAsync(session, color, segments, protocol, customProtocolId, order, force, effectiveIntervalMs, ct);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private async Task ExecuteKeepAliveWriteAsync(ConnectedStripSession session, byte[] keepAlivePacket, CancellationToken ct)
    {
        if (session.IsClosing || _disposed) return;
        if (!await session.Gate.WaitAsync(150, ct))
            return;

        try
        {
            if (session.IsClosing || _disposed) return;
            session.Flow.MarkWriteAttempt(Environment.TickCount64);
            var (ok, _) = await WritePacketWithFlowAsync(session, keepAlivePacket, wantWithResponse: false);
            if (ok)
            {
                session.LastSuccessfulWriteTickMs = Environment.TickCount64;
                session.ConsecutiveFailures = 0;
            }
        }
        finally
        {
            try { session.Gate.Release(); } catch { }
        }
    }

    private async Task ExecuteSingleColorWriteAsync(
        ConnectedStripSession session,
        RgbColor color,
        RgbColor[]? segments,
        StripProtocol protocol,
        string customProtocolId,
        ColorOrder order,
        bool force,
        int currentIntervalMs,
        CancellationToken ct)
    {
        if (session.IsClosing || _disposed) return;

        ILedProtocol protoImpl = protocol is StripProtocol.Auto or StripProtocol.Virtual
            ? session.Protocol
            : LedProtocolRegistry.Get(protocol, customProtocolId);

        bool useSegments = protoImpl.SupportsSegments && segments != null && segments.Length > 1;
        long nowMs = Environment.TickCount64;
        bool keepAliveDue = (nowMs - session.LastSuccessfulWriteTickMs) >= protoImpl.KeepAliveIntervalMs;

        if (!force && !keepAliveDue)
        {
            if (useSegments)
            {
                if (AreSegmentsVisuallyEqual(session.LastSentSegments, segments!))
                    return;
            }
            else if (session.LastSentColor.HasValue)
            {
                var last = session.LastSentColor.Value;
                if (last == color)
                    return;

                // Preserve exact 1-step dark Gamma 2.2 transitions on MELK-OA10 Symphony strips
                if (color != RgbColor.Black && protoImpl.ProtocolId != StripProtocol.MelkSymphony)
                {
                    int diff = Math.Abs(color.R - last.R) + Math.Abs(color.G - last.G) + Math.Abs(color.B - last.B);
                    if (diff < 2)
                        return;
                }
            }
        }

        if (!await session.Gate.WaitAsync(force ? 600 : 120, ct))
            return;

        bool failedTooManyTimes = false;
        try
        {
            if (session.IsClosing || _disposed) return;
            session.Flow.MarkWriteAttempt(Environment.TickCount64);

            byte[][] packetsToSend;
            if (useSegments)
            {
                var orderedSegments = new RgbColor[segments!.Length];
                for (int i = 0; i < segments.Length; i++)
                {
                    (byte sc1, byte sc2, byte sc3) = segments[i].ApplyColorOrder(order);
                    orderedSegments[i] = new RgbColor(sc1, sc2, sc3);
                }
                packetsToSend = protoImpl.BuildSegmentColorsPackets(orderedSegments);
            }
            else
            {
                (byte c1, byte c2, byte c3) = color.ApplyColorOrder(order);
                byte[] single = protoImpl.BuildColorPacket(c1, c2, c3, 255);
                packetsToSend = single.Length > 0 ? new[] { single } : Array.Empty<byte[]>();
            }

            if (packetsToSend.Length == 0) return;

            // Decide Sync Fence strategy:
            // - Single-strip with Write: WriteWithResponse Sync Fence
            // - NoResp+Read-only strips (e.g. ELK-BLEDOB) OR multi-strip Auto mode:
            //   WriteWithoutResponse for simultaneous color delivery across all strips + serialized ReadCharacteristic Sync Fence!
            int sessionCount = Math.Max(1, _sessions.Count);
            long writeStartMs = Environment.TickCount64;
            BleSyncFenceKind fenceKind = session.Flow.ChooseSyncFence(
                session.WriteMode,
                protoImpl.PreferredWriteMode,
                session.SupportsWriteWithoutResponse,
                session.SupportsWrite,
                session.SupportsRead,
                sessionCount,
                isForcedInteractiveChange: force,
                nowTickMs: writeStartMs);

            bool allOk = true;
            bool syncFenceExecuted = false;
            long fenceElapsedMs = 0;

            for (int p = 0; p < packetsToSend.Length; p++)
            {
                if (packetsToSend[p].Length == 0) continue;
                bool isLast = p == packetsToSend.Length - 1;
                bool wantWithResp = isLast && fenceKind == BleSyncFenceKind.WriteWithResponse;

                bool ok;
                bool usedWithResp;
                if (wantWithResp && sessionCount > 1)
                {
                    bool gotAdapter = await _adapterFenceGate.WaitAsync(1500, ct);
                    try
                    {
                        (ok, usedWithResp) = await WritePacketWithFlowAsync(session, packetsToSend[p], wantWithResponse: true);
                    }
                    finally
                    {
                        if (gotAdapter) { try { _adapterFenceGate.Release(); } catch { } }
                    }
                }
                else
                {
                    (ok, usedWithResp) = await WritePacketWithFlowAsync(session, packetsToSend[p], wantWithResp);
                }

                if (isLast && usedWithResp)
                    syncFenceExecuted = true;
                if (!ok)
                {
                    allOk = false;
                    break;
                }
            }

            if (allOk && fenceKind == BleSyncFenceKind.ReadCharacteristic)
            {
                // Run ReadValueAsync(Uncached) Sync Fence serialized across the shared Bluetooth adapter
                // so multiple strips drain cleanly without colliding on CSR8510 while their colors already snapped together!
                bool gotAdapter = await _adapterFenceGate.WaitAsync(force ? 2500 : 1200, ct);
                if (gotAdapter)
                {
                    try
                    {
                        var (readOk, readMs, readRejected) = await TryReadFenceAsync(session.WriteChar);
                        fenceElapsedMs = readMs;
                        if (readOk)
                        {
                            syncFenceExecuted = true;
                        }
                        else if (readRejected)
                        {
                            session.Flow.DisableReadFence();
                        }
                        else
                        {
                            // Slow ReadFence timeout on a busy shared dongle: count as congestion backoff,
                            // NOT as a fatal write failure if the BLE link itself is still Connected!
                            session.Flow.RecordWriteResult(usedSyncFence: true, ok: false, elapsedMs: readMs, packetCountInFrame: 1, currentIntervalMs: currentIntervalMs, writeStartTickMs: writeStartMs, finishTickMs: Environment.TickCount64, activeSessionCount: sessionCount);
                        }
                    }
                    finally
                    {
                        try { _adapterFenceGate.Release(); } catch { }
                    }
                }
            }

            long finishMs = Environment.TickCount64;
            long measuredElapsedMs = fenceKind == BleSyncFenceKind.ReadCharacteristic && syncFenceExecuted
                ? fenceElapsedMs
                : (finishMs - writeStartMs);
            session.Flow.RecordWriteResult(syncFenceExecuted, allOk, measuredElapsedMs, packetsToSend.Length, currentIntervalMs, writeStartMs, finishMs, sessionCount);

            if (allOk)
            {
                session.LastSentColor = color;
                session.LastSentSegments = useSegments ? segments!.ToArray() : null;
                session.LastSuccessfulWriteTickMs = finishMs;
                session.ConsecutiveFailures = 0;
                Interlocked.Increment(ref _broadcastSequenceId);
            }
            else
            {
                session.ConsecutiveFailures++;
                int failLimit = sessionCount > 1 && session.Device.ConnectionStatus == BluetoothConnectionStatus.Connected ? 8 : 5;
                if (session.ConsecutiveFailures >= failLimit)
                    failedTooManyTimes = true;
            }
        }
        finally
        {
            try { session.Gate.Release(); } catch { }
        }

        if (failedTooManyTimes && !session.IsClosing)
        {
            HandleUnexpectedDisconnect(session.StripId, "Лента перестала отвечать — переподключение...");
        }
    }

    private static bool AreSegmentsVisuallyEqual(RgbColor[]? prev, RgbColor[] next)
    {
        if (prev == null || prev.Length != next.Length)
            return false;

        for (int i = 0; i < next.Length; i++)
        {
            int diff = Math.Abs(prev[i].R - next[i].R) + Math.Abs(prev[i].G - next[i].G) + Math.Abs(prev[i].B - next[i].B);
            if (diff >= 3)
                return false;
        }
        return true;
    }

    public async Task SendColorAsync(
        string stripId,
        RgbColor color,
        StripProtocol protocol,
        ColorOrder order,
        bool force = false,
        int targetFps = 60,
        string? customProtocolId = null)
    {
        if (!_sessions.TryGetValue(stripId, out var session) || session.IsClosing)
            return;

        if (!force)
        {
            QueueColorFrame(stripId, color, protocol, order, force: false, targetFps: targetFps, segments: null, customProtocolId: customProtocolId);
            return;
        }

        lock (session.PendingLock)
        {
            session.HasPendingFrame = false;
            session.PendingForce = false;
        }

        int intervalMs = session.Flow.ComputeAdaptiveIntervalMs(
            targetFps,
            _sessions.Count,
            session.WriteMode,
            session.SupportsWriteWithoutResponse,
            session.SupportsWrite,
            Environment.TickCount64,
            session.SupportsRead);
        await ExecuteSingleColorWriteAsync(session, color, null, protocol, customProtocolId ?? string.Empty, order, force: true, intervalMs, CancellationToken.None);
    }

    public async Task SendRawPacketsAsync(string stripId, IReadOnlyList<byte[]> packets)
    {
        if (packets.Count == 0 || !_sessions.TryGetValue(stripId, out var session))
            return;

        if (!await session.Gate.WaitAsync(TimeSpan.FromSeconds(1.5)))
            return;

        bool failedTooManyTimes = false;
        try
        {
            bool useWithResp = session.WriteMode == BleWriteMode.WriteWithResponse ||
                               (session.WriteMode == BleWriteMode.Auto && _sessions.Count <= 1 && session.SupportsWrite && session.Flow.SyncFenceSupported);
            foreach (var packet in packets)
            {
                if (packet.Length == 0) continue;
                session.Flow.MarkWriteAttempt(Environment.TickCount64);
                var (ok, usedWithResp) = await WritePacketWithFlowAsync(session, packet, useWithResp);
                if (ok)
                {
                    if (usedWithResp) session.Flow.ResetWindow();
                    session.LastSuccessfulWriteTickMs = Environment.TickCount64;
                    session.ConsecutiveFailures = 0;
                }
                else
                {
                    session.ConsecutiveFailures++;
                    if (session.ConsecutiveFailures >= 5)
                    {
                        failedTooManyTimes = true;
                        break;
                    }
                }
                if (packets.Count > 1)
                    await Task.Delay(35);
            }
            session.LastSentColor = null;
            session.LastSentSegments = null;
        }
        finally
        {
            try { session.Gate.Release(); } catch { }
        }

        if (failedTooManyTimes)
        {
            HandleUnexpectedDisconnect(stripId, "Лента перестала отвечать — переподключение...");
        }
    }

    private string ResolveDisplayWriteOption(ConnectedStripSession session)
    {
        if (session.WriteMode == BleWriteMode.WriteWithResponse && session.SupportsWrite)
            return "WriteWithResponse";
        if (session.WriteMode == BleWriteMode.WriteWithoutResponse && session.SupportsWriteWithoutResponse)
            return "WriteWithoutResponse";
        if (session.SupportsWriteWithoutResponse && session.SupportsRead && session.Flow.ReadFenceSupported &&
            (!session.SupportsWrite || !session.Flow.SyncFenceSupported || _sessions.Count > 1))
            return "Hybrid (NoResp + Read Sync Fence)";
        if (session.SupportsWrite && session.SupportsWriteWithoutResponse && session.Flow.SyncFenceSupported)
            return "Hybrid (NoResp + WithResp Sync Fence)";
        return session.SupportsWriteWithoutResponse ? "WriteWithoutResponse" : "WriteWithResponse";
    }

    private static async Task<(bool Ok, bool UsedWithResponse)> WritePacketWithFlowAsync(
        ConnectedStripSession session,
        byte[] packet,
        bool wantWithResponse)
    {
        GattWriteOption primary = wantWithResponse
            ? (session.SupportsWrite ? GattWriteOption.WriteWithResponse : GattWriteOption.WriteWithoutResponse)
            : (session.SupportsWriteWithoutResponse ? GattWriteOption.WriteWithoutResponse : GattWriteOption.WriteWithResponse);

        var (ok, timedOut, protocolRejected) = await TryWriteWithOptionDetailedAsync(session.WriteChar, packet, primary);
        if (ok)
            return (true, primary == GattWriteOption.WriteWithResponse);

        if (primary == GattWriteOption.WriteWithResponse &&
            protocolRejected &&
            session.WriteMode == BleWriteMode.Auto &&
            session.SupportsWriteWithoutResponse)
        {
            // Firmware explicitly rejected ATT Write Request (0x12); fall back gracefully to safe-paced NoResp
            session.Flow.DisableSyncFence();
            var fallback = await TryWriteWithOptionDetailedAsync(session.WriteChar, packet, GattWriteOption.WriteWithoutResponse);
            return (fallback.Ok, false);
        }

        if (session.WriteMode == BleWriteMode.Auto && !timedOut)
        {
            if (primary == GattWriteOption.WriteWithoutResponse && session.SupportsWrite)
            {
                var fb = await TryWriteWithOptionDetailedAsync(session.WriteChar, packet, GattWriteOption.WriteWithResponse);
                return (fb.Ok, true);
            }
            if (primary == GattWriteOption.WriteWithResponse && session.SupportsWriteWithoutResponse)
            {
                var fb = await TryWriteWithOptionDetailedAsync(session.WriteChar, packet, GattWriteOption.WriteWithoutResponse);
                return (fb.Ok, false);
            }
        }

        return (false, primary == GattWriteOption.WriteWithResponse);
    }

    private static async Task<(bool Ok, bool TimedOut)> TryWriteWithOptionAsync(GattCharacteristic ch, byte[] packet, GattWriteOption option)
    {
        var (ok, timedOut, _) = await TryWriteWithOptionDetailedAsync(ch, packet, option);
        return (ok, timedOut);
    }

    private static async Task<(bool Ok, long ElapsedMs, bool ProtocolRejected)> TryReadFenceAsync(
        GattCharacteristic ch,
        TimeSpan? customTimeout = null)
    {
        long start = Environment.TickCount64;
        try
        {
            using var cts = new CancellationTokenSource(customTimeout ?? GattReadFenceTimeout);
            var result = await ch.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(cts.Token);
            long elapsed = Environment.TickCount64 - start;
            bool rejected = result.Status is GattCommunicationStatus.ProtocolError or GattCommunicationStatus.AccessDenied;
            return (result.Status == GattCommunicationStatus.Success, elapsed, rejected);
        }
        catch (OperationCanceledException)
        {
            return (false, Environment.TickCount64 - start, false);
        }
        catch
        {
            return (false, Environment.TickCount64 - start, false);
        }
    }

    private static async Task<(bool Ok, bool TimedOut, bool ProtocolRejected)> TryWriteWithOptionDetailedAsync(
        GattCharacteristic ch,
        byte[] packet,
        GattWriteOption option)
    {
        try
        {
            using var writer = new DataWriter();
            writer.WriteBytes(packet);
            var buffer = writer.DetachBuffer();

            TimeSpan timeout = option == GattWriteOption.WriteWithResponse
                ? GattWriteWithRespTimeout
                : GattWriteNoRespTimeout;
            using var cts = new CancellationTokenSource(timeout);
            var status = await ch.WriteValueAsync(buffer, option).AsTask(cts.Token);
            bool rejected = status is GattCommunicationStatus.ProtocolError or GattCommunicationStatus.AccessDenied;
            return (status == GattCommunicationStatus.Success, false, rejected);
        }
        catch (OperationCanceledException)
        {
            return (false, true, false);
        }
        catch
        {
            return (false, false, false);
        }
    }

    public static bool TryParseMacAddress(string? text, out ulong address)
    {
        address = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var hex = new string(text.Where(c =>
            (c >= '0' && c <= '9') ||
            (c >= 'a' && c <= 'f') ||
            (c >= 'A' && c <= 'F')).ToArray());

        if (hex.Length != 12) return false;
        return ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address) && address != 0;
    }

    public static string FormatMacAddress(ulong address)
    {
        var bytes = BitConverter.GetBytes(address);
        return $"{bytes[5]:X2}:{bytes[4]:X2}:{bytes[3]:X2}:{bytes[2]:X2}:{bytes[1]:X2}:{bytes[0]:X2}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopScan();
        try { _transportCts.Cancel(); } catch { }
        try { if (_networkSignal.CurrentCount == 0) _networkSignal.Release(); } catch { }
        try { if (_networkForceSignal.CurrentCount == 0) _networkForceSignal.Release(); } catch { }

        foreach (var key in _sessions.Keys.ToList())
        {
            DisconnectStrip(key);
        }
    }
}
