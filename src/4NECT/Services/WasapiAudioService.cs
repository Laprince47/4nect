using NAudio.CoreAudioApi;
using NAudio.Wave;
using FourNect.Core.Audio;
using FourNect.Core.Models;

namespace FourNect.Services;

public sealed record AudioDeviceOption(string Id, string Name)
{
    public override string ToString() => Name;
}

public sealed class WasapiAudioService : IDisposable
{
    private readonly FftAnalyzer _analyzer = new();
    private readonly object _lock = new();
    private readonly SemaphoreSlim _startGate = new(1, 1);
    private WasapiLoopbackCapture? _systemCapture;
    private ProcessLoopbackCapture? _processCapture;
    private float[] _monoScratch = new float[4096];
    private DateTime _lastAudioDataUtc = DateTime.MinValue;
    private DateTime _lastSilenceTickUtc = DateTime.UtcNow;
    private DateTime _lastProcessRetryUtc = DateTime.MinValue;
    private volatile AudioSyncSettings _settings = new();
    private volatile bool _waitingForTargetProcess;
    private volatile string _waitingProcessName = string.Empty;
    private volatile bool _disposed;

    public bool IsCapturing { get; private set; }
    public bool IsProcessCapture { get; private set; }
    public bool IsWaitingForApp => _waitingForTargetProcess;
    public string StatusMessage { get; private set; } = "Звук выключен";
    public string ActiveDeviceName { get; private set; } = string.Empty;

    public event Action<string>? StatusChanged;

    public void UpdateSettings(AudioSyncSettings settings)
    {
        _settings = settings;
    }

    public IReadOnlyList<AudioDeviceOption> GetPlaybackDevices()
    {
        var list = new List<AudioDeviceOption>
        {
            new(string.Empty, "По умолчанию (системный вывод ПК)")
        };

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            foreach (var device in devices)
            {
                try
                {
                    list.Add(new AudioDeviceOption(device.ID, device.FriendlyName));
                }
                finally
                {
                    device.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Ошибка списка устройств: {ex.Message}");
        }

        return list;
    }

    public async Task<bool> StartFromSettingsAsync(AudioSyncSettings settings)
    {
        if (_disposed) return false;
        var snapshot = new AudioSyncSettings
        {
            SelectedDeviceId = settings.SelectedDeviceId,
            CaptureTargetMode = settings.CaptureTargetMode,
            TargetProcessName = settings.TargetProcessName,
            TargetProcessId = settings.TargetProcessId,
            Mode = settings.Mode,
            FeelPreset = settings.FeelPreset,
            TransitionSmoothness = settings.TransitionSmoothness,
            Sensitivity = settings.Sensitivity,
            AutoGain = settings.AutoGain,
            Smoothing = settings.Smoothing,
            BeatThreshold = settings.BeatThreshold,
            BeatSensitivity = settings.BeatSensitivity,
            BeatDecay = settings.BeatDecay,
            TargetFps = settings.TargetFps,
            MinIdleBrightness = settings.MinIdleBrightness,
            BaseColorHex = settings.BaseColorHex,
            PeakColorHex = settings.PeakColorHex
        };

        return await Task.Run(async () =>
        {
            if (!await _startGate.WaitAsync(TimeSpan.FromSeconds(3)))
                return IsCapturing;
            try
            {
                if (_disposed) return false;
                return StartFromSettings(snapshot);
            }
            finally
            {
                try { _startGate.Release(); } catch { }
            }
        });
    }

    public bool StartFromSettings(AudioSyncSettings settings)
    {
        UpdateSettings(settings);

        if (string.Equals(settings.CaptureTargetMode, "Process", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(settings.TargetProcessName))
        {
            int rootPid = AudioAppDiscovery.FindRootPidByProcessName(settings.TargetProcessName);
            if (rootPid <= 0 && settings.TargetProcessId > 0)
                rootPid = settings.TargetProcessId;

            string friendly = AudioAppDiscovery.GetFriendlyNameForProcess(settings.TargetProcessName);
            if (rootPid <= 0)
            {
                lock (_lock)
                {
                    StopInternal();
                    _waitingForTargetProcess = true;
                    _waitingProcessName = settings.TargetProcessName;
                    _lastProcessRetryUtc = DateTime.UtcNow;
                }
                SetStatus($"Программа «{friendly}» не запущена — откройте её");
                return false;
            }

            return StartProcessCapture(rootPid, friendly, settings.TargetProcessName);
        }

        return StartSystemCapture(settings.SelectedDeviceId);
    }

    public bool Start(string? deviceId = null) => StartSystemCapture(deviceId);

    public bool StartSystemCapture(string? deviceId = null)
    {
        if (_disposed) return false;

        lock (_lock)
        {
            StopInternal();

            try
            {
                WasapiLoopbackCapture capture;
                string deviceLabel = "Весь звук компьютера";

                if (!string.IsNullOrWhiteSpace(deviceId))
                {
                    using var enumerator = new MMDeviceEnumerator();
                    using var device = enumerator.GetDevice(deviceId);
                    deviceLabel = $"Весь звук ПК ({device.FriendlyName})";
                    capture = new WasapiLoopbackCapture(device);
                }
                else
                {
                    try
                    {
                        using var enumerator = new MMDeviceEnumerator();
                        using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                        deviceLabel = "Весь звук компьютера";
                        capture = new WasapiLoopbackCapture(def);
                    }
                    catch
                    {
                        capture = new WasapiLoopbackCapture();
                    }
                }

                capture.DataAvailable += OnSystemDataAvailable;
                capture.RecordingStopped += OnRecordingStopped;
                capture.StartRecording();

                _systemCapture = capture;
                IsCapturing = true;
                IsProcessCapture = false;
                _waitingForTargetProcess = false;
                _waitingProcessName = string.Empty;
                ActiveDeviceName = deviceLabel;
                _lastAudioDataUtc = DateTime.UtcNow;
                _lastSilenceTickUtc = DateTime.UtcNow;
                SetStatus("Слушаем весь звук ПК");
                return true;
            }
            catch (Exception ex)
            {
                IsCapturing = false;
                IsProcessCapture = false;
                ActiveDeviceName = string.Empty;
                SetStatus($"Не удалось включить звук: {ex.Message}");
                return false;
            }
        }
    }

    public bool StartProcessCapture(int rootPid, string friendlyAppName, string processName)
    {
        if (_disposed) return false;

        lock (_lock)
        {
            StopInternal();

            try
            {
                var procCap = new ProcessLoopbackCapture(
                    (buf, bytes, fmt) => ProcessRawBuffer(buf, bytes, fmt),
                    ex =>
                    {
                        if (ex != null && !_disposed)
                        {
                            lock (_lock)
                            {
                                IsCapturing = false;
                                IsProcessCapture = false;
                                _waitingForTargetProcess = true;
                                _waitingProcessName = processName;
                            }
                            SetStatus($"Связь с «{friendlyAppName}» прервана — ждём перезапуск");
                        }
                    });

                procCap.Start(rootPid);

                _processCapture = procCap;
                IsCapturing = true;
                IsProcessCapture = true;
                _waitingForTargetProcess = false;
                _waitingProcessName = processName;
                ActiveDeviceName = friendlyAppName;
                _lastAudioDataUtc = DateTime.UtcNow;
                _lastSilenceTickUtc = DateTime.UtcNow;
                SetStatus($"Слушаем только: {friendlyAppName}");
                return true;
            }
            catch (Exception ex)
            {
                IsCapturing = false;
                IsProcessCapture = false;
                _waitingForTargetProcess = true;
                _waitingProcessName = processName;
                ActiveDeviceName = string.Empty;
                SetStatus($"Не удалось захватить «{friendlyAppName}»: {ex.Message}");
                return false;
            }
        }
    }

    public void Stop()
    {
        _waitingForTargetProcess = false;
        _waitingProcessName = string.Empty;
        SetStatus("Захват звука остановлен");
        _ = Task.Run(() =>
        {
            lock (_lock)
            {
                StopInternal();
            }
        });
    }

    public Task StopAsync()
    {
        _waitingForTargetProcess = false;
        _waitingProcessName = string.Empty;
        SetStatus("Захват звука остановлен");
        return Task.Run(() =>
        {
            lock (_lock)
            {
                StopInternal();
            }
        });
    }

    public AudioAnalysisFrame GetCurrentFrame()
    {
        var now = DateTime.UtcNow;
        double dtSinceSilence = Math.Clamp((now - _lastSilenceTickUtc).TotalSeconds, 0.0, 0.25);
        _lastSilenceTickUtc = now;

        AudioSyncSettings settings = _settings;
        string retryName = _waitingProcessName;
        if (_waitingForTargetProcess &&
            !string.IsNullOrWhiteSpace(retryName) &&
            (now - _lastProcessRetryUtc).TotalSeconds >= 2.5)
        {
            _lastProcessRetryUtc = now;
            _ = Task.Run(() =>
            {
                if (_disposed || !_waitingForTargetProcess) return;
                int pid = AudioAppDiscovery.FindRootPidByProcessName(retryName);
                if (pid > 0 && !_disposed && _waitingForTargetProcess)
                {
                    string friendly = AudioAppDiscovery.GetFriendlyNameForProcess(retryName);
                    StartProcessCapture(pid, friendly, retryName);
                }
            });
        }

        if (!IsCapturing || (now - _lastAudioDataUtc).TotalMilliseconds > 110)
        {
            return _analyzer.DecayOnSilence(dtSinceSilence, settings);
        }

        return _analyzer.GetLatestFrame();
    }

    private void OnSystemDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || sender is not WasapiLoopbackCapture capture)
            return;

        ProcessRawBuffer(e.Buffer, e.BytesRecorded, capture.WaveFormat);
    }

    private void ProcessRawBuffer(byte[] buffer, int bytesRecorded, WaveFormat fmt)
    {
        if (bytesRecorded <= 0) return;

        int channels = Math.Max(1, fmt.Channels);
        int bytesPerSample = fmt.BitsPerSample / 8;
        if (bytesPerSample <= 0) return;

        int frameSize = bytesPerSample * channels;
        int frameCount = bytesRecorded / frameSize;
        if (frameCount <= 0) return;

        if (_monoScratch.Length < frameCount)
            _monoScratch = new float[frameCount * 2];

        ReadOnlySpan<byte> buf = buffer.AsSpan(0, bytesRecorded);
        bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (fmt.Encoding == WaveFormatEncoding.Extensible && fmt.BitsPerSample == 32);

        for (int i = 0; i < frameCount; i++)
        {
            float sum = 0f;
            int frameOffset = i * frameSize;

            for (int ch = 0; ch < channels; ch++)
            {
                int offset = frameOffset + ch * bytesPerSample;
                float sample = 0f;

                if (isFloat && bytesPerSample == 4)
                {
                    sample = BitConverter.ToSingle(buf.Slice(offset, 4));
                }
                else if (bytesPerSample == 2)
                {
                    sample = BitConverter.ToInt16(buf.Slice(offset, 2)) / 32768f;
                }
                else if (bytesPerSample == 3)
                {
                    int val = buf[offset] | (buf[offset + 1] << 8) | ((sbyte)buf[offset + 2] << 16);
                    sample = val / 8388608f;
                }
                else if (bytesPerSample == 4)
                {
                    sample = BitConverter.ToInt32(buf.Slice(offset, 4)) / 2147483648f;
                }

                sum += sample;
            }

            _monoScratch[i] = sum / channels;
        }

        AudioSyncSettings settings = _settings;

        _lastAudioDataUtc = DateTime.UtcNow;
        _analyzer.PushSamples(_monoScratch.AsSpan(0, frameCount), fmt.SampleRate, settings);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception != null)
        {
            IsCapturing = false;
            IsProcessCapture = false;
            SetStatus($"Аудиопоток прерван: {e.Exception.Message}");
        }
    }

    private void StopInternal()
    {
        if (_processCapture != null)
        {
            var pcap = _processCapture;
            _processCapture = null;
            try { pcap.Dispose(); } catch { }
        }

        if (_systemCapture != null)
        {
            var cap = _systemCapture;
            _systemCapture = null;
            cap.DataAvailable -= OnSystemDataAvailable;
            cap.RecordingStopped -= OnRecordingStopped;

            try { cap.StopRecording(); } catch { }
            try { cap.Dispose(); } catch { }
        }

        IsCapturing = false;
        IsProcessCapture = false;
        ActiveDeviceName = string.Empty;
    }

    private void SetStatus(string message)
    {
        StatusMessage = message;
        StatusChanged?.Invoke(message);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _waitingForTargetProcess = false;
        _ = Task.Run(() =>
        {
            lock (_lock)
            {
                StopInternal();
            }
        });
    }
}
