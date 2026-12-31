using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace FourNect.Services;

public sealed record AudioSourceItem(
    bool IsAllSystem,
    int ProcessId,
    string ProcessName,
    string FriendlyName,
    bool IsCurrentlyPlayingSound,
    string Subtitle)
{
    public override string ToString() => IsAllSystem
        ? FriendlyName
        : (IsCurrentlyPlayingSound ? $"{FriendlyName}  —  🔊 играет звук" : FriendlyName);
}

public static class AudioAppDiscovery
{
    private const uint Th32CsSnapProcess = 0x00000002;
    private const long SourcesCacheTtlMs = 2500;
    private static readonly IntPtr InvalidHandleValue = new(-1);
    private static readonly object SourcesCacheLock = new();
    private static IReadOnlyList<AudioSourceItem> _cachedAudioSources = Array.Empty<AudioSourceItem>();
    private static long _cachedAudioSourcesTickMs = -SourcesCacheTtlMs;

    private static readonly Dictionary<string, string> KnownAppNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Spotify"] = "🎵 Spotify",
        ["chrome"] = "🌐 Google Chrome",
        ["browser"] = "🌐 Яндекс Браузер",
        ["msedge"] = "🌐 Microsoft Edge",
        ["firefox"] = "🌐 Firefox",
        ["opera"] = "🌐 Opera",
        ["operagx"] = "🌐 Opera GX",
        ["brave"] = "🌐 Brave",
        ["vivaldi"] = "🌐 Vivaldi",
        ["vlc"] = "🎬 VLC Media Player",
        ["aimp"] = "🎵 AIMP",
        ["foobar2000"] = "🎵 foobar2000",
        ["winamp"] = "🎵 Winamp",
        ["Telegram"] = "💬 Telegram",
        ["Discord"] = "🎧 Discord",
        ["YandexMusic"] = "🎵 Яндекс Музыка",
        ["AppleMusic"] = "🎵 Apple Music",
        ["iTunes"] = "🎵 iTunes",
        ["wmplayer"] = "🎬 Windows Media Player",
        ["Music.UI"] = "🎵 Медиаплеер Windows",
        ["Microsoft.Media.Player"] = "🎬 Медиаплеер Windows",
        ["FL64"] = "🎹 FL Studio",
        ["Ableton Live 12 Suite"] = "🎹 Ableton Live",
        ["Ableton Live 11 Suite"] = "🎹 Ableton Live",
        ["mpv"] = "🎬 MPV Player",
        ["potplayermini64"] = "🎬 PotPlayer",
        ["mpc-hc64"] = "🎬 MPC-HC",
        ["SoundCloud"] = "🎵 SoundCloud",
        ["Deezer"] = "🎵 Deezer",
        ["TIDAL"] = "🎵 TIDAL",
        ["vk_music"] = "🎵 VK Музыка",
        ["VK Music"] = "🎵 VK Музыка",
        ["obs64"] = "🎥 OBS Studio"
    };

    private static readonly HashSet<string> IgnoredProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "4NECT",
        "FourNect",
        "Idle",
        "System",
        "smss",
        "csrss",
        "wininit",
        "services",
        "lsass",
        "svchost",
        "dwm",
        "audiodg",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "SearchHost",
        "TextInputHost",
        "RuntimeBroker",
        "ApplicationFrameHost",
        "explorer",
        "ctfmon",
        "fontdrvhost"
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static AudioSourceItem AllSystemItem { get; } = new(
        IsAllSystem: true,
        ProcessId: 0,
        ProcessName: string.Empty,
        FriendlyName: "🔊 Весь звук компьютера (все программы)",
        IsCurrentlyPlayingSound: false,
        Subtitle: "Ловит музыку из любой открытой программы");

    public static IReadOnlyList<AudioSourceItem> GetAvailableAudioSources(bool forceRefresh = false)
    {
        long nowTick = Environment.TickCount64;
        lock (SourcesCacheLock)
        {
            if (!forceRefresh &&
                _cachedAudioSources.Count > 0 &&
                (nowTick - _cachedAudioSourcesTickMs) < SourcesCacheTtlMs)
            {
                return _cachedAudioSources;
            }
        }

        var results = new List<AudioSourceItem> { AllSystemItem };
        var procMap = BuildProcessTreeMap();
        var discoveredByName = new Dictionary<string, AudioSourceItem>(StringComparer.OrdinalIgnoreCase);

        int currentPid = Environment.ProcessId;

        // 1. Inspect active Windows audio render sessions and explicitly dispose every COM wrapper
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            foreach (var device in devices)
            {
                try
                {
                    var sessions = device.AudioSessionManager?.Sessions;
                    if (sessions == null) continue;

                    for (int i = 0; i < sessions.Count; i++)
                    {
                        using var session = sessions[i];
                        try
                        {
                            if (session.IsSystemSoundsSession) continue;

                            int sessionPid = (int)session.GetProcessID;
                            if (sessionPid <= 0 || sessionPid == currentPid) continue;

                            int rootPid = ResolveRootProcessId(sessionPid, procMap);
                            string procName = procMap.TryGetValue(rootPid, out var info)
                                ? StripExeExtension(info.ExeName)
                                : TryGetProcessNameSafe(rootPid);

                            if (string.IsNullOrWhiteSpace(procName) || IgnoredProcessNames.Contains(procName))
                                continue;

                            bool isActive = session.State == AudioSessionState.AudioSessionStateActive;
                            string friendly = GetFriendlyName(procName, rootPid, session.DisplayName);

                            if (discoveredByName.TryGetValue(procName, out var existing))
                            {
                                if (isActive && !existing.IsCurrentlyPlayingSound)
                                {
                                    discoveredByName[procName] = existing with
                                    {
                                        ProcessId = rootPid,
                                        IsCurrentlyPlayingSound = true,
                                        Subtitle = "🔊 Сейчас играет звук"
                                    };
                                }
                            }
                            else
                            {
                                discoveredByName[procName] = new AudioSourceItem(
                                    IsAllSystem: false,
                                    ProcessId: rootPid,
                                    ProcessName: procName,
                                    FriendlyName: friendly,
                                    IsCurrentlyPlayingSound: isActive,
                                    Subtitle: isActive ? "🔊 Сейчас играет звук" : "Запущено • готово к захвату");
                            }
                        }
                        catch
                        {
                            // Ignore transient/exited session errors
                        }
                    }
                }
                finally
                {
                    device.Dispose();
                }
            }
        }
        catch
        {
            // Ignore audio enumeration failures gracefully
        }

        // 2. Also include well-known media players / browsers that are open even if currently paused
        foreach (var kv in procMap)
        {
            int pid = kv.Key;
            if (pid == currentPid) continue;

            string procName = StripExeExtension(kv.Value.ExeName);
            if (string.IsNullOrWhiteSpace(procName) || IgnoredProcessNames.Contains(procName))
                continue;

            if (!KnownAppNames.ContainsKey(procName))
                continue;

            if (discoveredByName.ContainsKey(procName))
                continue;

            int rootPid = ResolveRootProcessId(pid, procMap);
            string friendly = GetFriendlyName(procName, rootPid, null);

            discoveredByName[procName] = new AudioSourceItem(
                IsAllSystem: false,
                ProcessId: rootPid,
                ProcessName: procName,
                FriendlyName: friendly,
                IsCurrentlyPlayingSound: false,
                Subtitle: "Запущено • готово к захвату");
        }

        var ordered = discoveredByName.Values
            .OrderByDescending(a => a.IsCurrentlyPlayingSound)
            .ThenBy(a => a.FriendlyName, StringComparer.CurrentCultureIgnoreCase);

        results.AddRange(ordered);

        lock (SourcesCacheLock)
        {
            _cachedAudioSources = results;
            _cachedAudioSourcesTickMs = Environment.TickCount64;
        }

        return results;
    }

    public static void InvalidateCache()
    {
        lock (SourcesCacheLock)
        {
            _cachedAudioSourcesTickMs = -SourcesCacheTtlMs;
        }
    }

    public static HashSet<string> GetRunningProcessNamesSnapshot()
    {
        var map = BuildProcessTreeMap();
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in map)
        {
            string clean = StripExeExtension(kv.Value.ExeName);
            if (!string.IsNullOrWhiteSpace(clean))
                set.Add(clean);
        }
        return set;
    }

    private static readonly string[] BrowserProcessNames =
    {
        "chrome", "browser", "msedge", "opera", "operagx", "firefox", "brave", "vivaldi"
    };

    public static AudioSourceItem? FindBestBrowserSource()
    {
        var all = GetAvailableAudioSources();
        var browsers = all
            .Where(s => !s.IsAllSystem && BrowserProcessNames.Contains(s.ProcessName, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(s => s.IsCurrentlyPlayingSound)
            .FirstOrDefault();
        return browsers;
    }

    public static int FindRootPidByProcessName(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return 0;

        string target = StripExeExtension(processName.Trim());
        var procMap = BuildProcessTreeMap();

        // Prefer a PID that currently has an active audio session
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessions = def.AudioSessionManager?.Sessions;
            if (sessions != null)
            {
                int fallbackPid = 0;
                for (int i = 0; i < sessions.Count; i++)
                {
                    using var s = sessions[i];
                    if (s.IsSystemSoundsSession) continue;
                    int pid = (int)s.GetProcessID;
                    if (pid <= 0) continue;

                    int root = ResolveRootProcessId(pid, procMap);
                    string name = procMap.TryGetValue(root, out var info)
                        ? StripExeExtension(info.ExeName)
                        : TryGetProcessNameSafe(root);

                    if (string.Equals(name, target, StringComparison.OrdinalIgnoreCase))
                    {
                        if (s.State == AudioSessionState.AudioSessionStateActive)
                            return root;
                        if (fallbackPid == 0)
                            fallbackPid = root;
                    }
                }
                if (fallbackPid > 0) return fallbackPid;
            }
        }
        catch
        {
            // Fall through to process tree scan
        }

        foreach (var kv in procMap)
        {
            string name = StripExeExtension(kv.Value.ExeName);
            if (string.Equals(name, target, StringComparison.OrdinalIgnoreCase))
                return ResolveRootProcessId(kv.Key, procMap);
        }

        return 0;
    }

    public static string GetFriendlyNameForProcess(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return "Весь звук ПК";
        string clean = StripExeExtension(processName.Trim());
        if (KnownAppNames.TryGetValue(clean, out var known))
            return known;
        return $"🎧 {clean}";
    }

    private static Dictionary<int, (int ParentPid, string ExeName)> BuildProcessTreeMap()
    {
        var map = new Dictionary<int, (int ParentPid, string ExeName)>();
        IntPtr snap = CreateToolhelp32Snapshot(Th32CsSnapProcess, 0);
        if (snap == InvalidHandleValue || snap == IntPtr.Zero)
            return map;

        try
        {
            var entry = new ProcessEntry32W
            {
                dwSize = (uint)Marshal.SizeOf<ProcessEntry32W>()
            };

            if (Process32FirstW(snap, ref entry))
            {
                do
                {
                    int pid = (int)entry.th32ProcessID;
                    int ppid = (int)entry.th32ParentProcessID;
                    map[pid] = (ppid, entry.szExeFile ?? string.Empty);
                }
                while (Process32NextW(snap, ref entry));
            }
        }
        finally
        {
            CloseHandle(snap);
        }

        return map;
    }

    private static int ResolveRootProcessId(int pid, Dictionary<int, (int ParentPid, string ExeName)> procMap)
    {
        if (!procMap.TryGetValue(pid, out var current))
            return pid;

        string targetExe = StripExeExtension(current.ExeName);
        int rootPid = pid;
        int guard = 0;

        while (guard++ < 16)
        {
            int ppid = current.ParentPid;
            if (ppid <= 0 || ppid == rootPid) break;
            if (!procMap.TryGetValue(ppid, out var parent)) break;
            if (!string.Equals(StripExeExtension(parent.ExeName), targetExe, StringComparison.OrdinalIgnoreCase))
                break;

            rootPid = ppid;
            current = parent;
        }

        return rootPid;
    }

    private static string GetFriendlyName(string procName, int rootPid, string? sessionDisplayName)
    {
        if (KnownAppNames.TryGetValue(procName, out var known))
            return known;

        if (!string.IsNullOrWhiteSpace(sessionDisplayName) &&
            !sessionDisplayName.StartsWith('@') &&
            sessionDisplayName.Length <= 40)
        {
            return $"🎧 {sessionDisplayName.Trim()}";
        }

        try
        {
            using var proc = Process.GetProcessById(rootPid);
            string? title = proc.MainWindowTitle;
            if (!string.IsNullOrWhiteSpace(title) && title.Length <= 38)
                return $"🎧 {title.Trim()} ({procName})";
        }
        catch
        {
            // Ignore access denied / exited process
        }

        return $"🎧 {procName}";
    }

    private static string TryGetProcessNameSafe(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string StripExeExtension(string name)
        => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(name)
            : name;
}
