using System.Runtime.InteropServices;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>Whether Windows' battery saver is on (false on other systems, and when Windows cannot say).</summary>
public static partial class PowerStatus
{
    /// <summary>
    /// <c>GetSystemPowerStatus</c>'s <c>SystemStatusFlag</c>: 1 while battery saver is on (Windows 10 and later). One
    /// kernel32 call, made at most once per hidden refresh.
    /// </summary>
    public static bool IsBatterySaverOn()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return GetSystemPowerStatus(out var status) && status.SystemStatusFlag == 1;
    }

    // SYSTEM_POWER_STATUS: four bytes and two DWORDs.
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out SystemPowerStatus status);
}
