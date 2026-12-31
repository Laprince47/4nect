using System.Runtime.InteropServices;
using Microsoft.Win32;
using FourNect.Core.Models;
using FourNect.Core.Screen;

namespace FourNect.Services;

public sealed record MonitorOption(
    int Index,
    string DeviceName,
    string DisplayName,
    int Left,
    int Top,
    int Width,
    int Height,
    bool IsPrimary)
{
    public override string ToString() => DisplayName;
}

public sealed class ScreenCaptureService : IDisposable
{
    private const int ThumbWidth = 64;
    private const int ThumbHeight = 36;
    private const int SRCCOPY = 0x00CC0020;
    private const int COLORONCOLOR = 3;
    private const int DESKTOPHORZRES = 118;
    private const int DESKTOPVERTRES = 117;
    private const int MONITORINFOF_PRIMARY = 0x00000001;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    private readonly object _lock = new();
    private readonly object _monitorCacheLock = new();
    private readonly byte[] _bgraBuffer = new byte[ThumbWidth * ThumbHeight * 4];
    private IReadOnlyList<MonitorOption> _cachedMonitors = Array.Empty<MonitorOption>();
    private long _monitorsCacheTickMs = -15_000;
    private long _lastCaptureTickMs;
    private ScreenAnalysisFrame _lastFrame = ScreenAnalysisFrame.Empty;

    private IntPtr _memDc;
    private IntPtr _dibBitmap;
    private IntPtr _oldBitmap;
    private IntPtr _dibBits;
    private bool _disposed;

    public bool IsCapturing { get; private set; }
    public string StatusMessage { get; private set; } = "Захват экрана на паузе";

    public event Action<string>? StatusChanged;

    public ScreenCaptureService()
    {
        EnsureDibAllocated();
        try { SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged; } catch { }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        lock (_monitorCacheLock)
        {
            _monitorsCacheTickMs = -15_000;
        }
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_disposed) return;
            EnsureDibAllocated();
            IsCapturing = true;
        }
        SetStatus("Захват экрана активен");
    }

    public void Stop()
    {
        lock (_lock)
        {
            IsCapturing = false;
        }
        SetStatus("Захват экрана на паузе");
    }

    public IReadOnlyList<MonitorOption> GetMonitors(bool forceRefresh = false)
    {
        long nowTick = Environment.TickCount64;
        lock (_monitorCacheLock)
        {
            if (!forceRefresh && _cachedMonitors.Count > 0 && (nowTick - _monitorsCacheTickMs) < 10_000)
                return _cachedMonitors;
        }

        var list = new List<MonitorOption>();
        try
        {
            EnumDisplayMonitors(
                IntPtr.Zero,
                IntPtr.Zero,
                (IntPtr hMon, IntPtr hdcMon, ref RECT lprcMon, IntPtr dwData) =>
                {
                    var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                    if (GetMonitorInfoW(hMon, ref mi))
                    {
                        bool isPrimary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0;
                        int w = Math.Max(1, mi.rcMonitor.Right - mi.rcMonitor.Left);
                        int h = Math.Max(1, mi.rcMonitor.Bottom - mi.rcMonitor.Top);

                        // Query physical DPI-aware dimensions when possible
                        IntPtr dc = CreateDCW("DISPLAY", mi.szDevice, null, IntPtr.Zero);
                        if (dc != IntPtr.Zero)
                        {
                            try
                            {
                                int physW = GetDeviceCaps(dc, DESKTOPHORZRES);
                                int physH = GetDeviceCaps(dc, DESKTOPVERTRES);
                                if (physW > 0 && physH > 0)
                                {
                                    w = physW;
                                    h = physH;
                                }
                            }
                            finally
                            {
                                DeleteDC(dc);
                            }
                        }

                        int idx = list.Count;
                        string label = isPrimary
                            ? $"Экран {idx + 1} (основной • {w}×{h})"
                            : $"Экран {idx + 1} ({w}×{h})";
                        list.Add(new MonitorOption(idx, mi.szDevice, label, mi.rcMonitor.Left, mi.rcMonitor.Top, w, h, isPrimary));
                    }
                    return true;
                },
                IntPtr.Zero);
        }
        catch { }

        if (list.Count == 0)
        {
            int w = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN));
            int h = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN));
            int x = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int y = GetSystemMetrics(SM_YVIRTUALSCREEN);
            list.Add(new MonitorOption(0, string.Empty, $"Экран 1 (основной • {w}×{h})", x, y, w, h, true));
        }

        lock (_monitorCacheLock)
        {
            _cachedMonitors = list;
            _monitorsCacheTickMs = Environment.TickCount64;
        }
        return list;
    }

    public ScreenAnalysisFrame LastFrame => _lastFrame;

    public ScreenAnalysisFrame CaptureFrame(ScreenSyncSettings settings)
    {
        lock (_lock)
        {
            if (_disposed || !IsCapturing)
                return ScreenAnalysisFrame.Empty;

            // Throttle expensive 2560x1440 GDI StretchBlt to ~35 FPS so the 60 FPS engine loop stays ultra-smooth
            long nowTick = Environment.TickCount64;
            if (_lastFrame.IsActive && (nowTick - _lastCaptureTickMs) < 28)
                return _lastFrame;
            _lastCaptureTickMs = nowTick;

            EnsureDibAllocated();
            if (_memDc == IntPtr.Zero || _dibBits == IntPtr.Zero)
                return _lastFrame;

            var monitors = GetMonitors(forceRefresh: false);
            int monIdx = Math.Clamp(settings.MonitorIndex, 0, monitors.Count - 1);
            var mon = monitors[monIdx];

            bool ok = false;
            if (!string.IsNullOrWhiteSpace(mon.DeviceName))
            {
                IntPtr srcDc = CreateDCW("DISPLAY", mon.DeviceName, null, IntPtr.Zero);
                if (srcDc != IntPtr.Zero)
                {
                    try
                    {
                        int srcW = GetDeviceCaps(srcDc, DESKTOPHORZRES);
                        int srcH = GetDeviceCaps(srcDc, DESKTOPVERTRES);
                        if (srcW <= 0 || srcH <= 0)
                        {
                            srcW = mon.Width;
                            srcH = mon.Height;
                        }
                        ok = StretchBlt(_memDc, 0, 0, ThumbWidth, ThumbHeight, srcDc, 0, 0, srcW, srcH, SRCCOPY);
                    }
                    finally
                    {
                        DeleteDC(srcDc);
                    }
                }
            }

            if (!ok)
            {
                IntPtr screenDc = GetDC(IntPtr.Zero);
                if (screenDc != IntPtr.Zero)
                {
                    try
                    {
                        ok = StretchBlt(
                            _memDc, 0, 0, ThumbWidth, ThumbHeight,
                            screenDc, mon.Left, mon.Top, mon.Width, mon.Height, SRCCOPY);
                    }
                    finally
                    {
                        ReleaseDC(IntPtr.Zero, screenDc);
                    }
                }
            }

            if (!ok)
                return _lastFrame;

            Marshal.Copy(_dibBits, _bgraBuffer, 0, _bgraBuffer.Length);
            var analyzed = ScreenColorAnalyzer.AnalyzeBgraFrame(_bgraBuffer, ThumbWidth, ThumbHeight, settings.SaturationBoost);
            _lastFrame = analyzed;
            return analyzed;
        }
    }

    private void EnsureDibAllocated()
    {
        if (_memDc != IntPtr.Zero && _dibBitmap != IntPtr.Zero && _dibBits != IntPtr.Zero)
            return;

        ReleaseDib();

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return;

        try
        {
            _memDc = CreateCompatibleDC(screenDc);
            if (_memDc == IntPtr.Zero)
                return;

            SetStretchBltMode(_memDc, COLORONCOLOR);

            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = ThumbWidth,
                    biHeight = -ThumbHeight, // top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0 // BI_RGB
                }
            };

            _dibBitmap = CreateDIBSection(_memDc, ref bmi, 0, out _dibBits, IntPtr.Zero, 0);
            if (_dibBitmap == IntPtr.Zero || _dibBits == IntPtr.Zero)
            {
                ReleaseDib();
                return;
            }

            _oldBitmap = SelectObject(_memDc, _dibBitmap);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void ReleaseDib()
    {
        if (_memDc != IntPtr.Zero && _oldBitmap != IntPtr.Zero)
        {
            SelectObject(_memDc, _oldBitmap);
            _oldBitmap = IntPtr.Zero;
        }
        if (_dibBitmap != IntPtr.Zero)
        {
            DeleteObject(_dibBitmap);
            _dibBitmap = IntPtr.Zero;
        }
        if (_memDc != IntPtr.Zero)
        {
            DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }
        _dibBits = IntPtr.Zero;
    }

    private void SetStatus(string message)
    {
        StatusMessage = message;
        StatusChanged?.Invoke(message);
    }

    public void Dispose()
    {
        try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            IsCapturing = false;
            ReleaseDib();
        }
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateDCW(string lpszDriver, string lpszDevice, string? lpszOutput, IntPtr lpInitData);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(
        IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
        IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, int rop);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
}
