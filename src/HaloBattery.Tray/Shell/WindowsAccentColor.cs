using System.Runtime.InteropServices;

namespace HaloBattery.Tray.Shell;

/// <summary>
/// The Windows accent colour for "Ring colour: Windows accent colour" (#590). Same source as the
/// native menus' selection colour (HaloBattery.Host NativeSurfaceInterop.SystemAccent): the user's
/// theme-specific accent fill, with the base accent and DWM colorization as fallbacks.
/// The tray reads it only while that choice is selected, and again on each Windows settings broadcast.
/// </summary>
internal static partial class WindowsAccentColor
{
    // Match the active taskbar indicator (WinUI AccentFillColorDefaultBrush).
    // Icon contrast overrides and the app theme do not change the taskbar theme.
    internal static string IndicatorResource(bool lightTaskbar) =>
        lightTaskbar ? "ImmersiveSystemAccentDark1" : "ImmersiveSystemAccentLight2";

    /// <summary>0xRRGGBB, or null when Windows gives no colour.</summary>
    public static uint? Read()
    {
        try
        {
            int type = GetImmersiveColorTypeFromName(IndicatorResource(NativeTrayShell.LightTaskbar()));
            if (type < 0) type = GetImmersiveColorTypeFromName("ImmersiveSystemAccent");
            if (type >= 0)
                return FromAbgr(GetImmersiveColorFromColorSetEx(GetImmersiveUserColorSetPreference(false, false), type, false, 0));
        }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException) { }
        try { return DwmGetColorizationColor(out uint argb, out _) >= 0 ? argb & 0xFFFFFF : null; }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException) { return null; }
    }

    /// <summary>The immersive colour set returns 0xAABBGGRR.</summary>
    internal static uint FromAbgr(uint abgr) => (abgr & 0xFF) << 16 | (abgr & 0xFF00) | (abgr >> 16 & 0xFF);

    // ABI source: Wine dlls/uxtheme/uxtheme.spec ordinals 95/96/98 and Open-Shell 4.4.198
    // MetroColorViewer.cpp lines 348-352, as cited in NativeSurfaceInterop. The name takes
    // WCHAR*, the preference two BOOLs. Ordinals bypass A/W suffix probing, also in NativeAOT.
    [LibraryImport("uxtheme.dll", EntryPoint = "#96", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetImmersiveColorTypeFromName(string name);
    [LibraryImport("uxtheme.dll", EntryPoint = "#95")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetImmersiveColorFromColorSetEx(uint set, int type,
        [MarshalAs(UnmanagedType.Bool)] bool ignoreHighContrast, uint highContrastCache);
    [LibraryImport("uxtheme.dll", EntryPoint = "#98")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetImmersiveUserColorSetPreference([MarshalAs(UnmanagedType.Bool)] bool forceCheck,
        [MarshalAs(UnmanagedType.Bool)] bool skipCheck);
    [LibraryImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DwmGetColorizationColor(out uint color, [MarshalAs(UnmanagedType.Bool)] out bool opaque);
}
