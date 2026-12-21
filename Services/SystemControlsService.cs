using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MinimalDock.Services;

public sealed record BatterySnapshot(bool HasBattery, int Percent, bool IsCharging);

public static class SystemControlsService
{
    private const string StartupRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValueName = "MinimalDock";

    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_A = 0x41;
    private const ushort VK_N = 0x4E;
    private const ushort VK_S = 0x53;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    public static void OpenStartMenu()
    {
        var inputs = new INPUT[]
        {
            CreateKeyInput(VK_LWIN, keyUp: false),
            CreateKeyInput(VK_LWIN, keyUp: true)
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void OpenSearch() => SendWinCombo(VK_S);

    public static void OpenQuickSettings() => SendWinCombo(VK_A);

    public static void OpenNotificationCenter() => SendWinCombo(VK_N);

    public static void OpenWindowsSettings(string pageUri = "ms-settings:")
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = pageUri,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch errors
        }
    }

    public static BatterySnapshot GetBatteryInfo()
    {
        if (!GetSystemPowerStatus(out var power))
            return new BatterySnapshot(false, 0, false);

        // 128 = No system battery, 255 = Unknown
        bool hasBattery = (power.BatteryFlag & 128) == 0 && power.BatteryLifePercent <= 100;
        bool isCharging = power.ACLineStatus == 1;
        return new BatterySnapshot(hasBattery, hasBattery ? power.BatteryLifePercent : 0, isCharging);
    }

    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegistryPath, writable: false);
            var val = key?.GetValue(StartupValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetStartupEnabled(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegistryPath, writable: true);
            if (key is null)
                return;

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                    key.SetValue(StartupValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(StartupValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Best-effort registry update
        }
    }

    private static void SendWinCombo(ushort keyCode)
    {
        var inputs = new INPUT[]
        {
            CreateKeyInput(VK_LWIN, keyUp: false),
            CreateKeyInput(keyCode, keyUp: false),
            CreateKeyInput(keyCode, keyUp: true),
            CreateKeyInput(VK_LWIN, keyUp: true)
        };

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT CreateKeyInput(ushort vk, bool keyUp) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                dwFlags = keyUp ? KEYEVENTF_KEYUP : 0
            }
        }
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
}
