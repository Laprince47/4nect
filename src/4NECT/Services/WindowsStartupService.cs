using System.Diagnostics;
using Microsoft.Win32;

namespace FourNect.Services;

public sealed record StartupRegistryState(
    bool IsEnabled,
    bool IsMinimized,
    string? RegisteredCommand,
    bool PathMatchesCurrentExe);

/// <summary>
/// Manages per-user Windows autostart via HKCU\Software\Microsoft\Windows\CurrentVersion\Run
/// without requiring administrator privileges.
/// </summary>
public sealed class WindowsStartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "4NECT";
    public const string MinimizedFlag = "--minimized";

    public static string GetCurrentExecutablePath()
    {
        string? path = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(path))
            return path;

        try
        {
            return Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string BuildRunCommand(string exePath, bool minimized)
    {
        string trimmed = exePath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed))
            return string.Empty;
        return minimized ? $"\"{trimmed}\" {MinimizedFlag}" : $"\"{trimmed}\"";
    }

    public static (string ExePath, bool IsMinimized) ParseRunCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return (string.Empty, false);

        string trimmed = command.Trim();
        string exePath;
        string remainder;

        if (trimmed.StartsWith('"'))
        {
            int closing = trimmed.IndexOf('"', 1);
            if (closing > 1)
            {
                exePath = trimmed[1..closing];
                remainder = trimmed[(closing + 1)..];
            }
            else
            {
                exePath = trimmed.Trim('"');
                remainder = string.Empty;
            }
        }
        else
        {
            int space = trimmed.IndexOf(' ');
            if (space > 0)
            {
                exePath = trimmed[..space];
                remainder = trimmed[(space + 1)..];
            }
            else
            {
                exePath = trimmed;
                remainder = string.Empty;
            }
        }

        bool isMinimized = remainder
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(arg => string.Equals(arg, MinimizedFlag, StringComparison.OrdinalIgnoreCase));

        return (exePath, isMinimized);
    }

    public StartupRegistryState GetCurrentState()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (key?.GetValue(ValueName) is string cmd && !string.IsNullOrWhiteSpace(cmd))
            {
                var (exePath, isMinimized) = ParseRunCommand(cmd);
                string currentExe = GetCurrentExecutablePath();
                bool matches = !string.IsNullOrWhiteSpace(currentExe) &&
                               string.Equals(exePath, currentExe, StringComparison.OrdinalIgnoreCase);
                return new StartupRegistryState(true, isMinimized, cmd, matches);
            }
        }
        catch
        {
            // Ignore registry read failure
        }

        return new StartupRegistryState(false, false, null, true);
    }

    public (bool Ok, string Message) Apply(bool enable, bool minimized)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null)
                return (false, "Не удалось открыть ветку автозапуска реестра Windows.");

            if (!enable)
            {
                if (key.GetValue(ValueName) != null)
                    key.DeleteValue(ValueName, throwOnMissingValue: false);
                return (true, "Автозапуск отключён");
            }

            string exePath = GetCurrentExecutablePath();
            if (string.IsNullOrWhiteSpace(exePath))
                return (false, "Не удалось определить путь к 4NECT.exe.");

            string command = BuildRunCommand(exePath, minimized);
            key.SetValue(ValueName, command, RegistryValueKind.String);
            return (true, minimized ? "Включён (свёрнутым в трей)" : "Включён");
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка автозапуска: {ex.Message}");
        }
    }
}
