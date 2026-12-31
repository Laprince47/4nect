using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using FourNect.Core.Localization;

namespace FourNect.Services;

public sealed class SystemTrayService : IDisposable
{
    private const int WmTrayIcon = 0x8001;
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;
    private const int NinBalloonUserClick = 0x0405;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;
    private const uint NiifInfo = 0x00000001;
    private const uint NiifNoSound = 0x00000010;

    private const int SmCxSmIcon = 49;
    private const uint TrayIconId = 1001;

    private static readonly Uri DarkIconUri = new("pack://application:,,,/Assets/app_dark.ico", UriKind.Absolute);
    private static readonly Uri LightIconUri = new("pack://application:,,,/Assets/app_light.ico", UriKind.Absolute);

    private HwndSource? _hwndSource;
    private IntPtr _currentIconHandle = IntPtr.Zero;
    private bool _ownsIconHandle;
    private uint _taskbarCreatedMessage;
    private bool _isAdded;
    private bool _isLightTheme;
    private bool _powerOn = true;
    private bool _hintShown;
    private bool _disposed;
    private ContextMenu? _contextMenu;
    private MenuItem? _openMenuItem;
    private MenuItem? _powerMenuItem;
    private MenuItem? _exitMenuItem;

    public event Action? OpenRequested;
    public event Action? TogglePowerRequested;
    public event Action? ExitRequested;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconFromResourceEx(
        byte[] presbits,
        uint dwResSize,
        bool fIcon,
        uint dwVer,
        int cxDesired,
        int cyDesired,
        uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void Initialize(bool isLightTheme, bool powerOn)
    {
        if (_hwndSource != null || _disposed) return;

        _isLightTheme = isLightTheme;
        _powerOn = powerOn;
        _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");

        var parameters = new HwndSourceParameters("4NECTTraySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        BuildContextMenu();
        LoadThemeIcon(_isLightTheme);
        AddOrModifyIcon(NimAdd);
    }

    public void UpdateTheme(bool isLightTheme)
    {
        if (_disposed) return;
        _isLightTheme = isLightTheme;
        if (_hwndSource == null) return;

        LoadThemeIcon(isLightTheme);
        AddOrModifyIcon(_isAdded ? NimModify : NimAdd);
    }

    public void UpdatePowerState(bool isOn)
    {
        if (_disposed) return;
        _powerOn = isOn;
        if (_powerMenuItem != null)
            _powerMenuItem.Header = isOn
                ? AppLocalizer.Pick("Питание лент: Вкл", "Strip power: On")
                : AppLocalizer.Pick("Питание лент: Выкл", "Strip power: Off");
        if (_hwndSource != null && _isAdded)
            AddOrModifyIcon(NimModify);
    }

    public void RefreshLocalization()
    {
        if (_disposed) return;
        if (_openMenuItem != null)
            _openMenuItem.Header = AppLocalizer.Pick("Открыть 4NECT", "Open 4NECT");
        if (_powerMenuItem != null)
            _powerMenuItem.Header = _powerOn
                ? AppLocalizer.Pick("Питание лент: Вкл", "Strip power: On")
                : AppLocalizer.Pick("Питание лент: Выкл", "Strip power: Off");
        if (_exitMenuItem != null)
            _exitMenuItem.Header = AppLocalizer.Pick("Выход", "Exit");
        if (_hwndSource != null && _isAdded)
            AddOrModifyIcon(NimModify);
    }

    public void ShowMinimizedHintOnce()
    {
        if (_disposed || _hintShown || _hwndSource == null || !_isAdded) return;
        _hintShown = true;

        var data = CreateBaseData();
        data.uFlags = NifInfo;
        data.szInfoTitle = AppLocalizer.Pick("4NECT работает в фоне", "4NECT is running in the background");
        data.szInfo = AppLocalizer.Pick(
            "Приложение свёрнуто в трей. Нажмите на иконку, чтобы открыть окно, или «Выход» для закрытия.",
            "Minimized to system tray. Click the icon to reopen, or choose Exit to quit.");
        data.dwInfoFlags = NiifInfo | NiifNoSound;
        data.uTimeoutOrVersion = 4000;
        Shell_NotifyIconW(NimModify, ref data);
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();
        menu.SetResourceReference(FrameworkElement.StyleProperty, "M3ContextMenu");

        var openItem = new MenuItem
        {
            Header = AppLocalizer.Pick("Открыть 4NECT", "Open 4NECT"),
            FontWeight = FontWeights.SemiBold
        };
        openItem.SetResourceReference(FrameworkElement.StyleProperty, "M3MenuItem");
        openItem.Click += (_, _) => OpenRequested?.Invoke();
        _openMenuItem = openItem;

        var powerItem = new MenuItem
        {
            Header = _powerOn
                ? AppLocalizer.Pick("Питание лент: Вкл", "Strip power: On")
                : AppLocalizer.Pick("Питание лент: Выкл", "Strip power: Off")
        };
        powerItem.SetResourceReference(FrameworkElement.StyleProperty, "M3MenuItem");
        powerItem.Click += (_, _) => TogglePowerRequested?.Invoke();
        _powerMenuItem = powerItem;

        var sep = new Separator();
        sep.SetResourceReference(FrameworkElement.StyleProperty, "M3MenuSeparator");

        var exitItem = new MenuItem
        {
            Header = AppLocalizer.Pick("Выход", "Exit")
        };
        exitItem.SetResourceReference(FrameworkElement.StyleProperty, "M3MenuItem");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();
        _exitMenuItem = exitItem;

        menu.Items.Add(openItem);
        menu.Items.Add(powerItem);
        menu.Items.Add(sep);
        menu.Items.Add(exitItem);
        _contextMenu = menu;
    }

    private NotifyIconData CreateBaseData()
    {
        string tip = _powerOn
            ? AppLocalizer.Pick("4NECT — Ленты включены", "4NECT — Strips On")
            : AppLocalizer.Pick("4NECT — Ленты выключены", "4NECT — Strips Off");
        return new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = _hwndSource?.Handle ?? IntPtr.Zero,
            uID = TrayIconId,
            uCallbackMessage = WmTrayIcon,
            hIcon = _currentIconHandle,
            szTip = tip,
            szInfo = string.Empty,
            szInfoTitle = string.Empty
        };
    }

    private void AddOrModifyIcon(uint message)
    {
        if (_hwndSource == null) return;
        var data = CreateBaseData();
        data.uFlags = NifMessage | NifIcon | NifTip;
        if (Shell_NotifyIconW(message, ref data))
            _isAdded = true;
    }

    private void LoadThemeIcon(bool isLight)
    {
        IntPtr newHandle = LoadIconFromResourceUri(isLight ? LightIconUri : DarkIconUri);
        bool ownsNew = true;
        if (newHandle == IntPtr.Zero)
        {
            // Fallback to default Windows application icon (IDI_APPLICATION = 32512)
            newHandle = LoadIconW(IntPtr.Zero, new IntPtr(32512));
            ownsNew = false;
        }

        IntPtr oldHandle = _currentIconHandle;
        bool ownedOld = _ownsIconHandle;
        _currentIconHandle = newHandle;
        _ownsIconHandle = ownsNew;

        if (ownedOld && oldHandle != IntPtr.Zero)
            DestroyIcon(oldHandle);
    }

    private static IntPtr LoadIconFromResourceUri(Uri uri)
    {
        try
        {
            var streamInfo = Application.GetResourceStream(uri);
            if (streamInfo?.Stream == null) return IntPtr.Zero;

            using var ms = new MemoryStream();
            streamInfo.Stream.CopyTo(ms);
            byte[] icoBytes = ms.ToArray();
            if (icoBytes.Length < 22) return IntPtr.Zero;

            // Validate ICONDIR header: reserved=0, type=1 (icon), count>=1
            ushort reserved = BitConverter.ToUInt16(icoBytes, 0);
            ushort type = BitConverter.ToUInt16(icoBytes, 2);
            ushort count = BitConverter.ToUInt16(icoBytes, 4);
            if (reserved != 0 || type != 1 || count == 0) return IntPtr.Zero;

            int desiredSize = Math.Clamp(GetSystemMetrics(SmCxSmIcon), 16, 64);
            int bestIndex = -1;
            int bestScore = int.MaxValue;

            for (int i = 0; i < count; i++)
            {
                int entryOffset = 6 + i * 16;
                if (entryOffset + 16 > icoBytes.Length) break;

                int width = icoBytes[entryOffset] == 0 ? 256 : icoBytes[entryOffset];
                int height = icoBytes[entryOffset + 1] == 0 ? 256 : icoBytes[entryOffset + 1];
                int sizeDiff = Math.Abs(Math.Max(width, height) - desiredSize);
                // Prefer exact/larger sizes slightly over smaller ones
                int score = width >= desiredSize ? sizeDiff : sizeDiff + 100;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestIndex = i;
                }
            }

            if (bestIndex < 0) return IntPtr.Zero;

            int off = 6 + bestIndex * 16;
            uint bytesInRes = BitConverter.ToUInt32(icoBytes, off + 8);
            uint imageOffset = BitConverter.ToUInt32(icoBytes, off + 12);
            if (bytesInRes == 0 || imageOffset + bytesInRes > icoBytes.Length) return IntPtr.Zero;

            byte[] frame = new byte[bytesInRes];
            Array.Copy(icoBytes, imageOffset, frame, 0, bytesInRes);

            return CreateIconFromResourceEx(frame, bytesInRes, true, 0x00030000, desiredSize, desiredSize, 0);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmTrayIcon)
        {
            int mouseMsg = lParam.ToInt32() & 0xFFFF;
            switch (mouseMsg)
            {
                case WmLButtonUp:
                case WmLButtonDblClk:
                case NinBalloonUserClick:
                    OpenRequested?.Invoke();
                    handled = true;
                    break;
                case WmRButtonUp:
                case WmContextMenu:
                    ShowContextMenu();
                    handled = true;
                    break;
            }
        }
        else if (_taskbarCreatedMessage != 0 && (uint)msg == _taskbarCreatedMessage && _isAdded)
        {
            AddOrModifyIcon(NimAdd);
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        if (_contextMenu == null || _hwndSource == null) return;
        SetForegroundWindow(_hwndSource.Handle);
        _contextMenu.Placement = PlacementMode.MousePoint;
        _contextMenu.IsOpen = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_isAdded && _hwndSource != null)
        {
            var data = CreateBaseData();
            Shell_NotifyIconW(NimDelete, ref data);
            _isAdded = false;
        }

        if (_ownsIconHandle && _currentIconHandle != IntPtr.Zero)
        {
            DestroyIcon(_currentIconHandle);
            _currentIconHandle = IntPtr.Zero;
            _ownsIconHandle = false;
        }

        if (_hwndSource != null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}
