using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MinimalDock.Services;

public sealed class TaskbarService : IDisposable
{
    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;

    private const int ABM_GETSTATE = 0x00000004;
    private const int ABM_SETSTATE = 0x0000000A;
    private const int ABS_AUTOHIDE = 0x0000001;

    private bool _isHidden;
    private bool _isPeekingTray;
    private int _originalTaskbarState;
    private bool _savedOriginalState;
    private Process? _watchdogProcess;
    private bool _disposed;

    public bool IsTaskbarHidden => _isHidden;
    public bool IsPeekingTray => _isPeekingTray;
    public int OriginalTaskbarState => _originalTaskbarState;

    public void SetTrayPeek(bool show)
    {
        if (!_isHidden)
            return;

        _isPeekingTray = show;
        SetAllTaskbarsVisibility(visible: show);
    }

    public void HideTaskbar(int? persistedOriginalState = null)
    {
        if (!_savedOriginalState)
        {
            // Se a sessão anterior encerrou/reiniciou com a dock ativa, preserva o estado original real salvo em disco
            _originalTaskbarState = persistedOriginalState ?? GetTaskbarState();
            _savedOriginalState = true;
        }

        // Ativa auto-hide na taskbar nativa para o Explorer liberar os 48px de WorkArea sem conflitar com a nossa AppBar
        SetTaskbarState(ABS_AUTOHIDE);

        // Oculta a janela da taskbar para não aparecer ao encostar o mouse na borda inferior
        SetAllTaskbarsVisibility(visible: false);
        _isHidden = true;

        EnsureWatchdogRunning();
    }

    public void EnforceHiddenIfActive()
    {
        if (!_isHidden || _isPeekingTray)
            return;

        // Só chama ShowWindow se o Explorer realmente tiver reexibido alguma barra
        var primary = FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero && IsWindowVisible(primary))
            ShowWindow(primary, SW_HIDE);

        IntPtr secondary = IntPtr.Zero;
        while ((secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
        {
            if (IsWindowVisible(secondary))
                ShowWindow(secondary, SW_HIDE);
        }
    }

    public void RestoreTaskbar()
    {
        if (!_isHidden && !_savedOriginalState)
            return;

        _isHidden = false;
        int stateToRestore = _savedOriginalState ? _originalTaskbarState : 0;
        RestoreAllTaskbars(stateToRestore);
        _savedOriginalState = false;
        StopWatchdog();
    }

    public static void RestoreAllTaskbars(int originalState = 0)
    {
        SetAllTaskbarsVisibility(visible: true);
        SetTaskbarState(originalState);
        // Garante que o Windows 11 mantenha a barra visível após desativar o autohide
        SetAllTaskbarsVisibility(visible: true);
    }

    public static void RunWatchdogLoop(int parentPid, int originalState)
    {
        try
        {
            using var parent = Process.GetProcessById(parentPid);
            parent.WaitForExit();
        }
        catch
        {
            // Parent process already exited
        }
        finally
        {
            RestoreAllTaskbars(originalState);
        }
    }

    private void EnsureWatchdogRunning()
    {
        if (_watchdogProcess is { HasExited: false })
            return;

        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return;

            var currentPid = Environment.ProcessId;
            var dir = System.IO.Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
            var dedicatedWatchdog = System.IO.Path.Combine(dir, "MinimalDock.Watchdog.exe");

            ProcessStartInfo psi;
            if (System.IO.File.Exists(dedicatedWatchdog))
            {
                psi = new ProcessStartInfo
                {
                    FileName = dedicatedWatchdog,
                    Arguments = $"{currentPid} {_originalTaskbarState}",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
            }
            else
            {
                psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--watchdog {currentPid} {_originalTaskbarState}",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
            }

            _watchdogProcess = Process.Start(psi);
        }
        catch
        {
            // Best-effort watchdog
        }
    }

    private void StopWatchdog()
    {
        try
        {
            if (_watchdogProcess is { HasExited: false })
                _watchdogProcess.Kill();
        }
        catch
        {
            // Ignore
        }
        finally
        {
            _watchdogProcess?.Dispose();
            _watchdogProcess = null;
        }
    }

    private static int GetTaskbarState()
    {
        var primary = FindWindow("Shell_TrayWnd", null);
        var abd = new APPBARDATA
        {
            cbSize = Marshal.SizeOf<APPBARDATA>(),
            hWnd = primary
        };
        return (int)SHAppBarMessage(ABM_GETSTATE, ref abd);
    }

    private static void SetTaskbarState(int state)
    {
        var primary = FindWindow("Shell_TrayWnd", null);
        if (primary == IntPtr.Zero)
            return;

        var abd = new APPBARDATA
        {
            cbSize = Marshal.SizeOf<APPBARDATA>(),
            hWnd = primary,
            lParam = new IntPtr(state)
        };
        SHAppBarMessage(ABM_SETSTATE, ref abd);
    }

    private static void SetAllTaskbarsVisibility(bool visible)
    {
        int cmd = visible ? SW_SHOW : SW_HIDE;

        var primary = FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero)
            ShowWindow(primary, cmd);

        IntPtr secondary = IntPtr.Zero;
        while ((secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
        {
            ShowWindow(secondary, cmd);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        RestoreTaskbar();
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

    [DllImport("shell32.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern uint SHAppBarMessage(int dwMessage, ref APPBARDATA pData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);
}
