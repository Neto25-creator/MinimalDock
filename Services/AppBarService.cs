using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MinimalDock.Services;

public sealed class AppBarService : IDisposable
{
    private const int ABM_NEW = 0x00000000;
    private const int ABM_REMOVE = 0x00000001;
    private const int ABM_QUERYPOS = 0x00000002;
    private const int ABM_SETPOS = 0x00000003;
    private const int ABE_BOTTOM = 3;

    private const int ABN_POSCHANGED = 0x00000001;
    private const int ABN_FULLSCREENAPP = 0x00000002;

    private const uint MONITOR_DEFAULTTOPRIMARY = 0x00000001;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
    private const int QUNS_PRESENTATION_MODE = 4;

    private HwndSource? _helperSource;
    private uint _callbackMessageId;
    private bool _isRegistered;
    private bool _isFullscreenReported;
    private int _reservedPhysicalHeight;
    private bool _isUpdatingPos;
    private bool _disposed;

    public event Action<bool>? FullscreenStateChanged;
    public event Action? PositionChanged;

    public void Register(int reservedPhysicalHeight)
    {
        _reservedPhysicalHeight = Math.Max(24, reservedPhysicalHeight);

        if (_helperSource is null)
        {
            var parameters = new HwndSourceParameters("MinimalDock_AppBarHelper")
            {
                Width = 0,
                Height = 0,
                PositionX = 0,
                PositionY = 0,
                WindowStyle = unchecked((int)0x80000000), // WS_POPUP
                ExtendedWindowStyle = 0x00000080 | 0x08000000 // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
            };

            _helperSource = new HwndSource(parameters);
            _helperSource.AddHook(WndProc);
        }

        if (!_isRegistered)
        {
            _callbackMessageId = RegisterWindowMessage("MinimalDock_AppBarCallback");
            var abd = CreateAppBarData();
            abd.uCallbackMessage = _callbackMessageId;
            SHAppBarMessage(ABM_NEW, ref abd);
            _isRegistered = true;
        }

        UpdateReservedHeight(_reservedPhysicalHeight);
    }

    public void UpdateReservedHeight(int reservedPhysicalHeight)
    {
        _reservedPhysicalHeight = Math.Max(24, reservedPhysicalHeight);
        if (!_isRegistered || _helperSource is null || _isUpdatingPos)
            return;

        _isUpdatingPos = true;
        try
        {
            var monRect = GetPrimaryMonitorRect();
            var abd = CreateAppBarData();
            abd.uEdge = ABE_BOTTOM;
            abd.rc = new RECT
            {
                Left = monRect.Left,
                Right = monRect.Right,
                Bottom = monRect.Bottom,
                Top = monRect.Bottom - _reservedPhysicalHeight
            };

            SHAppBarMessage(ABM_QUERYPOS, ref abd);
            abd.rc.Top = abd.rc.Bottom - _reservedPhysicalHeight;
            SHAppBarMessage(ABM_SETPOS, ref abd);
        }
        finally
        {
            _isUpdatingPos = false;
        }
    }

    public void Unregister()
    {
        if (!_isRegistered || _helperSource is null)
            return;

        var abd = CreateAppBarData();
        SHAppBarMessage(ABM_REMOVE, ref abd);
        _isRegistered = false;
    }

    public bool IsFullscreenActive(IntPtr ownHwnd)
    {
        if (_isFullscreenReported)
            return true;

        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == ownHwnd)
            return false;

        var className = GetWindowClassName(fg);
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return false;

        var primaryMonitor = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
        var fgMonitor = MonitorFromWindow(fg, MONITOR_DEFAULTTOPRIMARY);
        if (fgMonitor != primaryMonitor)
            return false;

        if (TryGetVisibleRect(fg, out var fgRect))
        {
            var monRect = GetPrimaryMonitorRect();
            if (fgRect.Left <= monRect.Left + 2 &&
                fgRect.Top <= monRect.Top + 2 &&
                fgRect.Right >= monRect.Right - 2 &&
                fgRect.Bottom >= monRect.Bottom - 2)
                return true;
        }

        // Fallback para jogos exclusivos DirectX/Vulkan
        if (SHQueryUserNotificationState(out int quns) == 0 &&
            (quns == QUNS_RUNNING_D3D_FULL_SCREEN || quns == QUNS_PRESENTATION_MODE))
            return true;

        return false;
    }

    private static bool TryGetVisibleRect(IntPtr hwnd, out RECT rect)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>()) == 0)
            return true;

        return GetWindowRect(hwnd, out rect);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == _callbackMessageId && _callbackMessageId != 0)
        {
            int notification = wParam.ToInt32();
            if (notification == ABN_FULLSCREENAPP)
            {
                _isFullscreenReported = lParam != IntPtr.Zero;
                FullscreenStateChanged?.Invoke(_isFullscreenReported);
                handled = true;
            }
            else if (notification == ABN_POSCHANGED && !_isUpdatingPos)
            {
                PositionChanged?.Invoke();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    private APPBARDATA CreateAppBarData()
    {
        return new APPBARDATA
        {
            cbSize = Marshal.SizeOf<APPBARDATA>(),
            hWnd = _helperSource?.Handle ?? IntPtr.Zero
        };
    }

    private static RECT GetPrimaryMonitorRect()
    {
        var monitor = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(monitor, ref info))
            return info.rcMonitor;

        return new RECT
        {
            Left = 0,
            Top = 0,
            Right = (int)SystemParameters.PrimaryScreenWidth,
            Bottom = (int)SystemParameters.PrimaryScreenHeight
        };
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var buffer = new char[256];
        int len = GetClassName(hwnd, buffer, buffer.Length);
        return len > 0 ? new string(buffer, 0, len) : string.Empty;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        Unregister();
        if (_helperSource is not null)
        {
            _helperSource.RemoveHook(WndProc);
            _helperSource.Dispose();
            _helperSource = null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("shell32.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern uint SHAppBarMessage(int dwMessage, ref APPBARDATA pData);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, [Out] char[] lpClassName, int nMaxCount);
}
