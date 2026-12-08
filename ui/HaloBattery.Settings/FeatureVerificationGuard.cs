namespace HaloBattery.Settings;

// Explicit isolated-profile verification only. No endpoint exists in ordinary launches.
internal static class FeatureVerificationGuard
{
    internal static bool ProfileEnabled
    {
        get
        {
            var args=Environment.GetCommandLineArgs();
            int at=Array.IndexOf(args,"--profile-dir");
            string? expected=Environment.GetEnvironmentVariable("HALOBATTERY_FEATURE_QA_PROFILE");
            string? output=Environment.GetEnvironmentVariable("HALOBATTERY_SHELL_QA_OUTPUT");
            if(at<0||at+1>=args.Length||string.IsNullOrEmpty(expected)||string.IsNullOrEmpty(output)||
                string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HALOBATTERY_FEATURE_QA_TOKEN")))return false;
            string profile=Path.GetFullPath(args[at+1]);
            return string.Equals(profile,Path.GetFullPath(expected),StringComparison.OrdinalIgnoreCase)&&
                Path.GetFileName(profile).StartsWith("feature-profile-",StringComparison.Ordinal)&&
                profile.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(output))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        }
    }
    internal static void ShowBackground(Microsoft.UI.Xaml.Window window)
    {
        if(!Allowed)throw new InvalidOperationException("Background show requires the explicit verification host.");
        nint hwnd=WinRT.Interop.WindowNative.GetWindowHandle(window);
        var style=GetWindowLongPtr(hwnd,-20).ToInt64();
        _=SetWindowLongPtr(hwnd,-20,(nint)(style|0x08000000L)); // WS_EX_NOACTIVATE, QA only.
        window.AppWindow.Show(false);
        _=SetWindowPos(hwnd,(nint)1,0,0,0,0,0x0013); // HWND_BOTTOM, no activate/move/resize.
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hwnd,int index);
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint hwnd,int index,nint value);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
    internal static bool Allowed=>ProfileEnabled || Environment.GetCommandLineArgs().Contains("--demo-tray") &&
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HALOBATTERY_SHELL_QA_TOKEN"));
}
