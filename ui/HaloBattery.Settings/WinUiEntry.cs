using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HaloBattery.Tray.Diagnostics;

namespace HaloBattery.Settings;

public static class WinUiEntry
{
    // Explicit equivalent of the pinned SDK UndockedRegFreeWinRT initializer.
    // Keep out of module initializers and the tray's call graph: same executable,
    // separate process, initialized solely after the --settings branch is chosen.
    [DllImport("Microsoft.WindowsAppRuntime.dll", ExactSpelling = true)]
    private static extern int WindowsAppRuntime_EnsureIsLoaded();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Run(string[] args)
    {
        try
        {
            Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
            Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY_PID", Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            Marshal.ThrowExceptionForHR(WindowsAppRuntime_EnsureIsLoaded());
            return UnifiedProgram.Run(args);
        }
        catch (Exception error)
        {
            TrayTrace.Log("Settings runtime startup failed: " + error);
            Console.Error.WriteLine(error.Message);
            return 2;
        }
    }
}
