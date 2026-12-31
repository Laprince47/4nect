using FourNect.Core.Models;
using FourNect.Services;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace FourNect.Automation;

/// <summary>
/// Watches Windows toast notifications via UserNotificationListener and triggers timed 1.5s
/// color flash overlays for configured apps (Discord, Telegram, Steam, etc.) with automatic restore.
/// </summary>
public sealed class NotificationFlashService : IDisposable
{
    private readonly StripNetworkManager _manager;
    private readonly object _lock = new();
    private readonly HashSet<uint> _seenNotificationIds = new();
    private CancellationTokenSource? _cts;
    private Task? _watchTask;
    private bool _seededInitialIds;
    private bool _disposed;

    public bool IsActive { get; private set; }
    public string StatusMessage { get; private set; } = "Выключено";

    public event Action<string>? StatusChanged;

    public NotificationFlashService(StripNetworkManager manager)
    {
        _manager = manager;
    }

    public async Task ApplySettingsAsync(NotificationFlashSettings settings)
    {
        StopInternal();

        if (!settings.Enabled)
        {
            SetStatus("Выключено");
            return;
        }

        try
        {
            var listener = UserNotificationListener.Current;
            if (listener == null)
            {
                SetStatus("Недоступно на этой версии Windows");
                return;
            }

            var access = await listener.RequestAccessAsync();
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                SetStatus("Нет доступа к уведомлениям Windows (разрешите в Параметрах Windows → Конфиденциальность → Уведомления)");
                return;
            }

            // Seed currently existing notifications so startup doesn't replay old toasts
            try
            {
                var existing = await listener.GetNotificationsAsync(NotificationKinds.Toast);
                lock (_lock)
                {
                    _seenNotificationIds.Clear();
                    foreach (var n in existing)
                        _seenNotificationIds.Add(n.Id);
                    _seededInitialIds = true;
                }
            }
            catch { }

            lock (_lock)
            {
                if (_disposed) return;
                _cts = new CancellationTokenSource();
                IsActive = true;
                _watchTask = Task.Run(() => PollLoopAsync(listener, _cts.Token));
            }

            SetStatus("Активно — слушаем уведомления Windows");
        }
        catch (Exception ex)
        {
            SetStatus($"Доступ к уведомлениям ограничен ({ex.GetType().Name}) — тест вспышек доступен вручную");
        }
    }

    public void TriggerTestFlash(NotificationRule rule)
    {
        var color = RgbColor.FromHexOrDefault(rule.ColorHex, new RgbColor(88, 101, 242));
        _manager.TriggerNotificationFlash(color, rule.FlashStyle, durationSeconds: 1.5);
        SetStatus($"Тестовая вспышка: {rule.AppKeyword} ({rule.FlashStyle.ToDisplayName()})");
    }

    private async Task PollLoopAsync(UserNotificationListener listener, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(900));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                var cfg = _manager.Config.Automation.Notifications;
                if (!cfg.Enabled) continue;

                IReadOnlyList<UserNotification> notifications;
                try
                {
                    notifications = await listener.GetNotificationsAsync(NotificationKinds.Toast);
                }
                catch
                {
                    continue;
                }

                var activeIds = new HashSet<uint>();
                UserNotification? latestMatch = null;
                NotificationRule? matchedRule = null;

                foreach (var n in notifications)
                {
                    activeIds.Add(n.Id);
                    bool isNew;
                    lock (_lock)
                    {
                        isNew = _seenNotificationIds.Add(n.Id);
                    }

                    if (!isNew || !_seededInitialIds) continue;

                    string appName = string.Empty;
                    string appId = string.Empty;
                    try
                    {
                        appName = n.AppInfo?.DisplayInfo?.DisplayName ?? string.Empty;
                        appId = n.AppInfo?.AppUserModelId ?? string.Empty;
                    }
                    catch { }

                    foreach (var rule in cfg.Rules)
                    {
                        if (!rule.IsEnabled || string.IsNullOrWhiteSpace(rule.AppKeyword))
                            continue;

                        string kw = rule.AppKeyword.Trim();
                        if ((!string.IsNullOrEmpty(appName) && appName.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                            (!string.IsNullOrEmpty(appId) && appId.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                        {
                            latestMatch = n;
                            matchedRule = rule;
                            break;
                        }
                    }
                }

                lock (_lock)
                {
                    _seenNotificationIds.IntersectWith(activeIds);
                    _seededInitialIds = true;
                }

                if (latestMatch != null && matchedRule != null)
                {
                    var color = RgbColor.FromHexOrDefault(matchedRule.ColorHex, new RgbColor(88, 101, 242));
                    _manager.TriggerNotificationFlash(color, matchedRule.FlashStyle, durationSeconds: 1.5);
                    SetStatus($"Вспышка уведомления: {matchedRule.AppKeyword}");
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private void StopInternal()
    {
        lock (_lock)
        {
            IsActive = false;
            try { _cts?.Cancel(); } catch { }
            try { _cts?.Dispose(); } catch { }
            _cts = null;
        }
    }

    private void SetStatus(string msg)
    {
        StatusMessage = msg;
        StatusChanged?.Invoke(msg);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopInternal();
    }
}
