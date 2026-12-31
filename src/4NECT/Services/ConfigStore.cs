using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FourNect.Core.Models;

namespace FourNect.Services;

public sealed class ConfigStore : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _configDirectory;
    private readonly string _configPath;
    private readonly string _legacyConfigPath;
    private readonly object _saveLock = new();
    private CancellationTokenSource? _debounceCts;
    private string? _pendingJson;
    private bool _disposed;

    public ConfigStore()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _configDirectory = Path.Combine(appData, "4NECT");
        _configPath = Path.Combine(_configDirectory, "config.json");
        _legacyConfigPath = Path.Combine(appData, "RgbLentaHub", "config.json");
        MigrateLegacyConfigIfNeeded();
    }

    public string ConfigPath => _configPath;

    private void MigrateLegacyConfigIfNeeded()
    {
        try
        {
            if (!File.Exists(_configPath) && File.Exists(_legacyConfigPath))
            {
                Directory.CreateDirectory(_configDirectory);
                File.Copy(_legacyConfigPath, _configPath, overwrite: false);
            }
        }
        catch
        {
            // Non-fatal: continue with default config if migration fails
        }
    }

    public AppConfig Load()
    {
        try
        {
            MigrateLegacyConfigIfNeeded();
            if (File.Exists(_configPath))
            {
                string json = File.ReadAllText(_configPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (cfg != null)
                {
                    if (cfg.Groups.Count == 0)
                        cfg.Groups.Add("Общая сеть");
                    if (cfg.Presets.Count == 0)
                        cfg.Presets.AddRange(AppConfig.CreateDefault().Presets);
                    if (string.IsNullOrWhiteSpace(cfg.ActiveGroup))
                        cfg.ActiveGroup = "Все ленты";
                    cfg.AudioSettings ??= new AudioSyncSettings();
                    cfg.ScreenSettings ??= new ScreenSyncSettings();
                    if (cfg.ScreenSettings.SegmentSides == null || cfg.ScreenSettings.SegmentSides.Count == 0)
                        cfg.ScreenSettings.SegmentSides = ScreenSyncSettings.CreateDefaultSegmentSides();
                    cfg.DdpSettings ??= new DdpReceiverSettings();
                    cfg.DdpSettings.Port = Math.Clamp(cfg.DdpSettings.Port <= 0 ? 4048 : cfg.DdpSettings.Port, 1024, 65535);
                    cfg.Automation ??= new AutomationSettings();
                    cfg.Automation.Hotkeys ??= new HotkeySettings();
                    cfg.Automation.ProcessRules ??= new List<ProcessLightRule>();
                    cfg.Automation.LocalApi ??= new LocalApiSettings();
                    cfg.Automation.Notifications ??= new NotificationFlashSettings();
                    cfg.Automation.Notifications.Rules ??= NotificationFlashSettings.CreateDefaultRules();
                    foreach (var s in cfg.Strips)
                    {
                        s.WhiteBalanceR = Math.Clamp(s.WhiteBalanceR <= 0 ? 1.0 : s.WhiteBalanceR, 0.2, 1.0);
                        s.WhiteBalanceG = Math.Clamp(s.WhiteBalanceG <= 0 ? 1.0 : s.WhiteBalanceG, 0.2, 1.0);
                        s.WhiteBalanceB = Math.Clamp(s.WhiteBalanceB <= 0 ? 1.0 : s.WhiteBalanceB, 0.2, 1.0);
                    }
                    cfg.Automation.LocalApi.Port = Math.Clamp(cfg.Automation.LocalApi.Port <= 0 ? 4789 : cfg.Automation.LocalApi.Port, 1024, 65535);
                    if (string.IsNullOrWhiteSpace(cfg.Automation.LocalApi.BearerToken))
                        cfg.Automation.LocalApi.BearerToken = GenerateApiToken();

                    // Internal engine always ticks at 60 FPS; BLE transport self-paces each strip with ~15-20% radio headroom
                    cfg.TargetFps = 60;
                    cfg.AudioSettings.TargetFps = 60;

                    cfg.SidebarWidth = cfg.SidebarWidth <= 0 ? 365.0 : Math.Clamp(cfg.SidebarWidth, 230.0, 620.0);
                    cfg.WindowWidth = cfg.WindowWidth < 480 ? 1360.0 : Math.Clamp(cfg.WindowWidth, 480.0, 3840.0);
                    cfg.WindowHeight = cfg.WindowHeight < 380 ? 870.0 : Math.Clamp(cfg.WindowHeight, 380.0, 2160.0);
                    return cfg;
                }
            }
        }
        catch
        {
            // Fall back to default config if file is corrupted
        }

        var defaultCfg = AppConfig.CreateDefault();
        defaultCfg.Automation.LocalApi.BearerToken = GenerateApiToken();
        Save(defaultCfg);
        return defaultCfg;
    }

    public static string GenerateApiToken()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();

    public void SaveDebounced(AppConfig config)
    {
        if (_disposed) return;

        string json;
        try
        {
            json = JsonSerializer.Serialize(config, JsonOptions);
        }
        catch
        {
            return;
        }

        CancellationTokenSource cts;
        lock (_saveLock)
        {
            _pendingJson = json;
            try { _debounceCts?.Cancel(); } catch { }
            try { _debounceCts?.Dispose(); } catch { }
            cts = new CancellationTokenSource();
            _debounceCts = cts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(250, cts.Token);
                FlushPendingJson();
            }
            catch (OperationCanceledException)
            {
                // Replaced by a newer SaveDebounced call
            }
            catch
            {
                // Non-fatal
            }
        });
    }

    public void Save(AppConfig config)
    {
        try
        {
            string json = JsonSerializer.Serialize(config, JsonOptions);
            lock (_saveLock)
            {
                try { _debounceCts?.Cancel(); } catch { }
                try { _debounceCts?.Dispose(); } catch { }
                _debounceCts = null;
                _pendingJson = null;
                WriteJsonAtomic(json);
            }
        }
        catch
        {
            // Non-fatal: avoid crashing UI if config save fails
        }
    }

    private void FlushPendingJson()
    {
        lock (_saveLock)
        {
            if (_pendingJson == null) return;
            string json = _pendingJson;
            _pendingJson = null;
            WriteJsonAtomic(json);
        }
    }

    private void WriteJsonAtomic(string json)
    {
        try
        {
            Directory.CreateDirectory(_configDirectory);
            string tempPath = _configPath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _configPath, overwrite: true);
        }
        catch
        {
            // Non-fatal
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_saveLock)
        {
            try { _debounceCts?.Cancel(); } catch { }
            try { _debounceCts?.Dispose(); } catch { }
            _debounceCts = null;
        }
        FlushPendingJson();
    }
}
