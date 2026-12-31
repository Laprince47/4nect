using System.Runtime.InteropServices;
using System.Windows.Interop;
using FourNect.Core.Models;

namespace FourNect.Automation;

/// <summary>
/// Registers system-wide Win32 hotkeys via a dedicated hidden message window so hotkeys work
/// reliably over fullscreen games and while 4NECT is minimized to the system tray.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    private const int IdTogglePower = 9001;
    private const int IdCycleMode = 9002;
    private const int IdBrightnessUp = 9003;
    private const int IdBrightnessDown = 9004;

    private HwndSource? _hwndSource;
    private readonly List<int> _registeredIds = new();
    private bool _disposed;

    public string StatusSummary { get; private set; } = "Горячие клавиши не инициализированы";

    public event Action? TogglePowerRequested;
    public event Action? CycleModeRequested;
    public event Action? BrightnessUpRequested;
    public event Action? BrightnessDownRequested;

    public void Initialize(HotkeySettings settings)
    {
        EnsureMessageWindow();
        ApplySettings(settings);
    }

    public string ApplySettings(HotkeySettings settings)
    {
        if (_disposed) return StatusSummary;
        EnsureMessageWindow();
        UnregisterAll();

        if (!settings.Enabled || _hwndSource == null)
        {
            StatusSummary = "Глобальные горячие клавиши выключены";
            return StatusSummary;
        }

        IntPtr hwnd = _hwndSource.Handle;
        int okCount = 0;
        var failed = new List<string>();

        void TryBind(int id, string shortcut, string label)
        {
            if (TryParseShortcut(shortcut, out uint mods, out uint vk))
            {
                if (RegisterHotKey(hwnd, id, mods | MOD_NOREPEAT, vk))
                {
                    _registeredIds.Add(id);
                    okCount++;
                }
                else
                {
                    failed.Add($"{label} ({shortcut} занята)");
                }
            }
            else if (!string.IsNullOrWhiteSpace(shortcut))
            {
                failed.Add($"{label} (неверный формат: {shortcut})");
            }
        }

        TryBind(IdTogglePower, settings.TogglePowerHotkey, "Питание");
        TryBind(IdCycleMode, settings.CycleModeHotkey, "Режим");
        TryBind(IdBrightnessUp, settings.BrightnessUpHotkey, "Яркость +");
        TryBind(IdBrightnessDown, settings.BrightnessDownHotkey, "Яркость -");

        StatusSummary = failed.Count == 0
            ? $"Активны ({okCount}/4) — работают в трее и поверх игр"
            : $"Активны ({okCount}/4). Не удалось: {string.Join(", ", failed)}";
        return StatusSummary;
    }

    private void EnsureMessageWindow()
    {
        if (_hwndSource != null) return;

        var parameters = new HwndSourceParameters("FourNectGlobalHotkeyWindow")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            switch (id)
            {
                case IdTogglePower:
                    TogglePowerRequested?.Invoke();
                    handled = true;
                    break;
                case IdCycleMode:
                    CycleModeRequested?.Invoke();
                    handled = true;
                    break;
                case IdBrightnessUp:
                    BrightnessUpRequested?.Invoke();
                    handled = true;
                    break;
                case IdBrightnessDown:
                    BrightnessDownRequested?.Invoke();
                    handled = true;
                    break;
            }
        }
        return IntPtr.Zero;
    }

    private void UnregisterAll()
    {
        if (_hwndSource != null && _hwndSource.Handle != IntPtr.Zero)
        {
            foreach (int id in _registeredIds)
            {
                try { UnregisterHotKey(_hwndSource.Handle, id); } catch { }
            }
        }
        _registeredIds.Clear();
    }

    public static bool TryParseShortcut(string? shortcut, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(shortcut))
            return false;

        string[] parts = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
            return false;

        string keyPart = parts[^1].ToUpperInvariant();
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= MOD_CONTROL;
                    break;
                case "ALT":
                    modifiers |= MOD_ALT;
                    break;
                case "SHIFT":
                    modifiers |= MOD_SHIFT;
                    break;
                case "WIN":
                case "WINDOWS":
                    modifiers |= MOD_WIN;
                    break;
                default:
                    return false;
            }
        }

        if (modifiers == 0)
            return false; // Require at least one modifier so we never hijack normal typing keys

        virtualKey = ParseVirtualKey(keyPart);
        return virtualKey != 0;
    }

    private static uint ParseVirtualKey(string key)
    {
        if (key.Length == 1)
        {
            char c = key[0];
            if (c is >= 'A' and <= 'Z') return c;
            if (c is >= '0' and <= '9') return c;
        }

        if (key.StartsWith('F') && int.TryParse(key[1..], out int fNum) && fNum is >= 1 and <= 24)
            return (uint)(0x70 + (fNum - 1));

        return key switch
        {
            "UP" => 0x26,
            "DOWN" => 0x28,
            "LEFT" => 0x25,
            "RIGHT" => 0x27,
            "SPACE" => 0x20,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" or "PGUP" => 0x21,
            "PAGEDOWN" or "PGDN" => 0x22,
            "INSERT" or "INS" => 0x2D,
            "DELETE" or "DEL" => 0x2E,
            "PLUS" or "ADD" => 0xBB,
            "MINUS" or "SUBTRACT" => 0xBD,
            "NUMPAD+" => 0x6B,
            "NUMPAD-" => 0x6D,
            _ => 0
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        if (_hwndSource != null)
        {
            try { _hwndSource.RemoveHook(WndProc); } catch { }
            try { _hwndSource.Dispose(); } catch { }
            _hwndSource = null;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
