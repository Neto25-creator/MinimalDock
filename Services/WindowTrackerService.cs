using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MinimalDock.Services;

public sealed record TrackedWindowInfo(
    IntPtr Hwnd,
    uint ProcessId,
    string ExecutablePath,
    string AppName,
    string Title,
    bool IsMinimized,
    bool IsFocused,
    ImageSource? Icon);

public sealed class WindowTrackerService : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    private const int HSHELL_WINDOWCREATED = 1;
    private const int HSHELL_WINDOWDESTROYED = 2;
    private const int HSHELL_WINDOWACTIVATED = 4;
    private const int HSHELL_WINDOWREPLACED = 13;
    private const int HSHELL_RUDEAPPACTIVATED = 0x8004;

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private const uint GW_OWNER = 4;
    private const int DWMWA_CLOAKED = 14;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private const uint WM_GETICON = 0x007F;
    private const uint WM_CLOSE = 0x0010;
    private const int ICON_BIG = 1;
    private const int ICON_SMALL2 = 2;
    private const int GCL_HICON = -14;
    private const uint SMTO_ABORTIFHUNG = 0x0002;

    private const int SW_RESTORE = 9;
    private const int SW_MINIMIZE = 6;
    private const int SW_SHOW = 5;

    private readonly List<IntPtr> _hooks = new();
    private readonly WinEventDelegate _winEventDelegate;
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    private HwndSource? _shellHookWindow;
    private uint _shellHookMsgId;
    private bool _shellHookRegistered;
    private bool _isPaused;
    private bool _disposed;

    public event Action? WindowsChanged;

    public WindowTrackerService()
    {
        _winEventDelegate = OnWinEvent;
    }

    public void Start()
    {
        if (!_shellHookRegistered)
        {
            var parameters = new HwndSourceParameters("MinimalDock_ShellHook")
            {
                Width = 0,
                Height = 0,
                WindowStyle = unchecked((int)0x80000000),
                ExtendedWindowStyle = 0x00000080 | 0x08000000
            };

            _shellHookWindow = new HwndSource(parameters);
            _shellHookWindow.AddHook(ShellWndProc);
            _shellHookMsgId = RegisterWindowMessage("SHELLHOOK");
            _shellHookRegistered = RegisterShellHookWindow(_shellHookWindow.Handle);
        }

        if (_hooks.Count == 0)
        {
            AddHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
            AddHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        }
    }

    public void Pause()
    {
        if (_isPaused)
            return;
        _isPaused = true;

        foreach (var hook in _hooks)
            UnhookWinEvent(hook);
        _hooks.Clear();
    }

    public void Resume()
    {
        if (!_isPaused || _disposed)
            return;
        _isPaused = false;

        if (_hooks.Count == 0)
        {
            AddHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
            AddHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        }
    }

    private IntPtr ShellWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!_isPaused && msg == _shellHookMsgId && _shellHookMsgId != 0)
        {
            int code = wParam.ToInt32();
            if (code is HSHELL_WINDOWCREATED or HSHELL_WINDOWDESTROYED or HSHELL_WINDOWACTIVATED
                or HSHELL_WINDOWREPLACED or HSHELL_RUDEAPPACTIVATED)
            {
                WindowsChanged?.Invoke();
            }
        }
        return IntPtr.Zero;
    }

    private void AddHook(uint eventMin, uint eventMax)
    {
        var hook = SetWinEventHook(
            eventMin,
            eventMax,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);

        if (hook != IntPtr.Zero)
            _hooks.Add(hook);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero)
            return;

        WindowsChanged?.Invoke();
    }

    public List<TrackedWindowInfo> GetOpenWindows()
    {
        var result = new List<TrackedWindowInfo>();
        var foregroundHwnd = GetForegroundWindow();

        EnumWindows((hwnd, _) =>
        {
            if (!IsTaskbarWindow(hwnd))
                return true;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == _ownProcessId)
                return true;

            var exePath = TryGetProcessPath(pid);
            if (string.IsNullOrWhiteSpace(exePath))
                return true;

            var title = GetWindowTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title))
                return true;

            var appName = Path.GetFileNameWithoutExtension(exePath);
            var icon = GetOrCacheIcon(hwnd, exePath);
            bool isMinimized = IsIconic(hwnd);
            bool isFocused = hwnd == foregroundHwnd;

            result.Add(new TrackedWindowInfo(
                hwnd,
                pid,
                exePath,
                appName,
                title,
                isMinimized,
                isFocused,
                icon));

            return true;
        }, IntPtr.Zero);

        return result;
    }

    public static void ActivateOrToggle(IReadOnlyList<IntPtr> hwnds)
    {
        if (hwnds.Count == 0)
            return;

        var foreground = GetForegroundWindow();

        if (hwnds.Count > 1)
        {
            int idx = -1;
            for (int i = 0; i < hwnds.Count; i++)
            {
                if (hwnds[i] == foreground)
                {
                    idx = i;
                    break;
                }
            }

            var target = idx >= 0 ? hwnds[(idx + 1) % hwnds.Count] : hwnds[0];
            BringToFront(target);
            return;
        }

        var single = hwnds[0];
        if (IsIconic(single))
        {
            BringToFront(single);
        }
        else if (single == foreground)
        {
            ShowWindow(single, SW_MINIMIZE);
        }
        else
        {
            BringToFront(single);
        }
    }

    public static void CloseWindows(IEnumerable<IntPtr> hwnds)
    {
        foreach (var hwnd in hwnds)
            PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    private static void BringToFront(IntPtr hwnd)
    {
        var fg = GetForegroundWindow();
        uint currentThread = GetCurrentThreadId();
        uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
        uint targetThread = GetWindowThreadProcessId(hwnd, out _);

        bool attachedFg = false;
        bool attachedTarget = false;

        try
        {
            if (fgThread != 0 && fgThread != currentThread)
                attachedFg = AttachThreadInput(currentThread, fgThread, true);
            if (targetThread != 0 && targetThread != currentThread && targetThread != fgThread)
                attachedTarget = AttachThreadInput(currentThread, targetThread, true);

            if (IsIconic(hwnd))
                ShowWindow(hwnd, SW_RESTORE);
            else
                ShowWindow(hwnd, SW_SHOW);

            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attachedTarget)
                AttachThreadInput(currentThread, targetThread, false);
            if (attachedFg)
                AttachThreadInput(currentThread, fgThread, false);
        }
    }

    private bool IsTaskbarWindow(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd))
            return false;

        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return false;

        long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        if ((exStyle & WS_EX_TOOLWINDOW) != 0 || (exStyle & WS_EX_NOACTIVATE) != 0)
            return false;

        var owner = GetWindow(hwnd, GW_OWNER);
        if (owner != IntPtr.Zero && (exStyle & WS_EX_APPWINDOW) == 0)
            return false;

        var className = GetWindowClassName(hwnd);
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "Xaml_WindowedPopupClass")
            return false;

        return true;
    }

    private ImageSource? GetOrCacheIcon(IntPtr hwnd, string exePath)
    {
        if (_iconCache.TryGetValue(exePath, out var cached) && cached is not null)
            return cached;

        var icon = IconExtractor.GetIcon(exePath) ?? TryGetWindowIcon(hwnd);
        if (icon is not null)
            _iconCache[exePath] = icon;

        return icon;
    }

    private static ImageSource? TryGetWindowIcon(IntPtr hwnd)
    {
        IntPtr hIcon = IntPtr.Zero;
        if (SendMessageTimeout(hwnd, WM_GETICON, new IntPtr(ICON_BIG), IntPtr.Zero, SMTO_ABORTIFHUNG, 100, out var res) != IntPtr.Zero)
            hIcon = res;

        if (hIcon == IntPtr.Zero &&
            SendMessageTimeout(hwnd, WM_GETICON, new IntPtr(ICON_SMALL2), IntPtr.Zero, SMTO_ABORTIFHUNG, 100, out res) != IntPtr.Zero)
            hIcon = res;

        if (hIcon == IntPtr.Zero)
            hIcon = GetClassLongPtr(hwnd, GCL_HICON);

        if (hIcon == IntPtr.Zero)
            return null;

        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
    }

    private static string TryGetProcessPath(uint pid)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
            return string.Empty;

        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            if (QueryFullProcessImageName(handle, 0, sb, ref size))
                return sb.ToString();
            return string.Empty;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        int len = GetWindowTextLength(hwnd);
        if (len <= 0)
            return string.Empty;

        var sb = new StringBuilder(len + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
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

        foreach (var hook in _hooks)
            UnhookWinEvent(hook);
        _hooks.Clear();

        if (_shellHookWindow is not null)
        {
            if (_shellHookRegistered)
                DeregisterShellHookWindow(_shellHookWindow.Handle);
            _shellHookWindow.RemoveHook(ShellWndProc);
            _shellHookWindow.Dispose();
            _shellHookWindow = null;
            _shellHookRegistered = false;
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterShellHookWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeregisterShellHookWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetClassLongPtr")]
    private static extern IntPtr GetClassLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, [Out] char[] lpClassName, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint Msg,
        IntPtr wParam,
        IntPtr lParam,
        uint fuFlags,
        uint uTimeout,
        out IntPtr lpdwResult);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
