using System.Runtime.InteropServices;

namespace MinimalDock.Watchdog;

internal static class Program
{
    private const int SW_SHOW = 5;
    private const int ABM_SETSTATE = 0x0000000A;
    private const uint SYNCHRONIZE = 0x00100000;
    private const uint INFINITE = 0xFFFFFFFF;
    private const uint IDLE_PRIORITY_CLASS = 0x00000040;

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length >= 1 && args[0] == "--restore-taskbar")
        {
            int state = args.Length >= 2 && int.TryParse(args[1], out int s) ? s : 0;
            RestoreAllTaskbars(state);
            return;
        }

        if (args.Length < 1 || !int.TryParse(args[0], out int parentPid))
            return;

        int originalState = args.Length >= 2 && int.TryParse(args[1], out int st) ? st : 0;

        // Prioridade Idle e descarte imediato do working set antes de dormir esperando o processo pai
        IntPtr self = GetCurrentProcess();
        SetPriorityClass(self, IDLE_PRIORITY_CLASS);

        IntPtr parentHandle = OpenProcess(SYNCHRONIZE, false, (uint)parentPid);
        if (parentHandle != IntPtr.Zero)
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                SetProcessWorkingSetSize(self, new IntPtr(-1), new IntPtr(-1));
                WaitForSingleObject(parentHandle, INFINITE);
            }
            finally
            {
                CloseHandle(parentHandle);
            }
        }

        RestoreAllTaskbars(originalState);
    }

    private static void RestoreAllTaskbars(int originalState)
    {
        var primary = FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero)
        {
            ShowWindow(primary, SW_SHOW);
            var abd = new APPBARDATA
            {
                cbSize = Marshal.SizeOf<APPBARDATA>(),
                hWnd = primary,
                lParam = new IntPtr(originalState)
            };
            SHAppBarMessage(ABM_SETSTATE, ref abd);
            ShowWindow(primary, SW_SHOW);
        }

        IntPtr secondary = IntPtr.Zero;
        while ((secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
        {
            ShowWindow(secondary, SW_SHOW);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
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

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetPriorityClass(IntPtr hProcess, uint dwPriorityClass);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("shell32.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern uint SHAppBarMessage(int dwMessage, ref APPBARDATA pData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
