using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media.Animation;
using MinimalDock.Services;

namespace MinimalDock;

public partial class App : Application
{
    private const int ENUM_CURRENT_SETTINGS = -1;

    private Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Modo Watchdog: não abre UI, apenas aguarda o processo principal encerrar e restaura a taskbar + estado original
        if (e.Args.Length >= 2 && e.Args[0] == "--watchdog" && int.TryParse(e.Args[1], out int parentPid))
        {
            int originalState = e.Args.Length >= 3 && int.TryParse(e.Args[2], out int s) ? s : 0;
            TaskbarService.RunWatchdogLoop(parentPid, originalState);
            Environment.Exit(0);
            return;
        }

        // Modo de emergência manual
        if (e.Args.Length >= 1 && e.Args[0] == "--restore-taskbar")
        {
            TaskbarService.RestoreAllTaskbars(0);
            Environment.Exit(0);
            return;
        }

        _singleInstanceMutex = new Mutex(true, "MinimalDock_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        // Desbloqueia a taxa de quadros das animações WPF para acompanhar a taxa real do monitor (ex.: 144Hz, 240Hz, 300Hz)
        int refreshRate = GetPrimaryMonitorRefreshRate();
        Timeline.DesiredFrameRateProperty.OverrideMetadata(
            typeof(Timeline),
            new FrameworkPropertyMetadata { DefaultValue = refreshRate });

        AppDomain.CurrentDomain.UnhandledException += (_, _) => TaskbarService.RestoreAllTaskbars(0);
        DispatcherUnhandledException += (_, _) => TaskbarService.RestoreAllTaskbars(0);
        SessionEnding += (_, _) => TaskbarService.RestoreAllTaskbars(0);

        base.OnStartup(e);

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static int GetPrimaryMonitorRefreshRate()
    {
        try
        {
            var devMode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref devMode) && devMode.dmDisplayFrequency >= 60)
                return Math.Clamp(devMode.dmDisplayFrequency, 60, 360);
        }
        catch
        {
            // Fallback para 60Hz
        }
        return 60;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string? lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);
}
