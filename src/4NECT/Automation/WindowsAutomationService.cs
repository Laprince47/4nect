using System.IO;
using Microsoft.Win32;
using FourNect.Core.Models;
using FourNect.Services;

namespace FourNect.Automation;

/// <summary>
/// Handles Windows automation routines: auto-off/restore on Windows Lock/Sleep (SessionSwitch / PowerModeChanged)
/// and automatic lighting profile switching when configured .exe processes launch or exit.
/// </summary>
public sealed class WindowsAutomationService : IDisposable
{
    private readonly StripNetworkManager _manager;
    private readonly object _stateLock = new();
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;
    private bool _systemEventsAttached;
    private bool _turnedOffBySystemEvent;
    private string? _activeRuleId;
    private ControlMode? _modeBeforeRule;
    private bool _disposed;

    public string ActiveRuleStatus { get; private set; } = "Ожидание запуска правил процессов";

    public event Action<string>? StatusChanged;

    public WindowsAutomationService(StripNetworkManager manager)
    {
        _manager = manager;
    }

    public void Start()
    {
        if (_disposed) return;

        if (!_systemEventsAttached)
        {
            try
            {
                SystemEvents.SessionSwitch += OnSessionSwitch;
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
                _systemEventsAttached = true;
            }
            catch { }
        }

        if (_pollTask == null)
        {
            _pollCts = new CancellationTokenSource();
            _pollTask = Task.Run(() => RunProcessWatcherLoopAsync(_pollCts.Token));
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (_disposed) return;
        var auto = _manager.Config.Automation;

        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect)
        {
            HandleSystemAway(auto, "Блокировка Windows");
        }
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect)
        {
            HandleSystemReturn(auto, "Разблокировка Windows");
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (_disposed) return;
        var auto = _manager.Config.Automation;

        if (e.Mode == PowerModes.Suspend)
        {
            HandleSystemAway(auto, "Сон Windows");
        }
        else if (e.Mode == PowerModes.Resume)
        {
            HandleSystemReturn(auto, "Выход из сна");
        }
    }

    private void HandleSystemAway(AutomationSettings auto, string reason)
    {
        if (!auto.TurnOffOnLockOrSleep) return;

        bool shouldTurnOff;
        lock (_stateLock)
        {
            shouldTurnOff = _manager.Config.MasterPower;
            if (shouldTurnOff)
                _turnedOffBySystemEvent = true;
        }

        if (shouldTurnOff)
        {
            SetStatus($"{reason}: ленты выключены автоматически");
            _ = _manager.SetMasterPowerAsync(false);
        }
    }

    private void HandleSystemReturn(AutomationSettings auto, string reason)
    {
        bool shouldRestore;
        lock (_stateLock)
        {
            shouldRestore = auto.RestorePowerOnUnlock && _turnedOffBySystemEvent;
            _turnedOffBySystemEvent = false;
        }

        if (shouldRestore)
        {
            SetStatus($"{reason}: ленты включены обратно");
            _ = _manager.SetMasterPowerAsync(true);
        }
    }

    private async Task RunProcessWatcherLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2.5));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                EvaluateProcessRulesOnce();
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    public void EvaluateProcessRulesOnce()
    {
        if (_disposed) return;

        var auto = _manager.Config.Automation;
        var enabledRules = auto.ProcessRules
            .Where(r => r.IsEnabled && !string.IsNullOrWhiteSpace(r.ProcessName))
            .ToList();

        if (enabledRules.Count == 0)
        {
            lock (_stateLock)
            {
                if (_activeRuleId != null)
                {
                    _activeRuleId = null;
                    _modeBeforeRule = null;
                    SetStatus("Правила процессов не заданы");
                }
            }
            return;
        }

        HashSet<string> running;
        try
        {
            running = AudioAppDiscovery.GetRunningProcessNamesSnapshot();
        }
        catch
        {
            return;
        }

        ProcessLightRule? matched = null;
        foreach (var rule in enabledRules)
        {
            string normalized = NormalizeProcessName(rule.ProcessName);
            if (!string.IsNullOrEmpty(normalized) && running.Contains(normalized))
            {
                matched = rule;
                break;
            }
        }

        if (matched != null)
        {
            bool applyNow = false;
            lock (_stateLock)
            {
                if (!string.Equals(_activeRuleId, matched.Id, StringComparison.Ordinal))
                {
                    if (_activeRuleId == null)
                        _modeBeforeRule = _manager.Config.ControlMode;
                    _activeRuleId = matched.Id;
                    applyNow = true;
                }
            }

            if (applyNow)
            {
                _manager.SetControlMode(matched.TargetMode, notifyExternal: true);
                SetStatus($"Активно правило: {matched.ProcessName} → {matched.TargetMode.ToDisplayName()}");
            }
        }
        else
        {
            ControlMode? restoreMode = null;
            bool cleared = false;
            lock (_stateLock)
            {
                if (_activeRuleId != null)
                {
                    _activeRuleId = null;
                    cleared = true;
                    if (auto.RestoreModeWhenProcessExits && _modeBeforeRule.HasValue)
                        restoreMode = _modeBeforeRule.Value;
                    _modeBeforeRule = null;
                }
            }

            if (restoreMode.HasValue)
            {
                _manager.SetControlMode(restoreMode.Value, notifyExternal: true);
                SetStatus($"Процесс закрыт — возвращён режим «{restoreMode.Value.ToDisplayName()}»");
            }
            else if (cleared)
            {
                SetStatus("Ожидание запуска правил процессов");
            }
        }
    }

    public static string NormalizeProcessName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        string trimmed = name.Trim().Trim('"');
        string file = Path.GetFileName(trimmed);
        return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(file)
            : file;
    }

    private void SetStatus(string status)
    {
        ActiveRuleStatus = status;
        StatusChanged?.Invoke(status);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_systemEventsAttached)
        {
            try { SystemEvents.SessionSwitch -= OnSessionSwitch; } catch { }
            try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
            _systemEventsAttached = false;
        }

        try { _pollCts?.Cancel(); } catch { }
        try { _pollCts?.Dispose(); } catch { }
    }
}
