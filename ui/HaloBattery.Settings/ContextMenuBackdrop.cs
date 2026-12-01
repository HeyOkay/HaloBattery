using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace HaloBattery.Settings;

// Match halo/flyout.py _Win32.acrylic and _Panel._decorate: the existing menu's
// ACCENT_POLICY(4,2,tint,0), native DWM ROUND contour and default native border.
// XAML draws only the content. No custom material, stroke or geometric clip.
// Transparent WinUI backing follows the documented WinUIEx approach (MIT):
// https://github.com/dotMorten/WinUIEx/blob/main/src/WinUIEx/TransparentTintBackdrop.cs
internal sealed partial class ContextMenuBackdrop : SystemBackdrop
{
    private const nuint HookId = 0x48424454;
    private readonly nint window;
    private readonly SubclassProc callback;
    private Windows.UI.Composition.Compositor? compositor;
    private Windows.UI.Composition.CompositionColorBrush? brush;
    private bool hooked;
    private bool light;
    private bool cloaked;
    internal bool AcrylicEnabled { get; private set; }
    internal uint Tint => light ? 0x99F3F3F3u : 0x99202020u;

    internal ContextMenuBackdrop(nint hwnd, bool lightTheme)
    {
        window = hwnd;
        callback = WindowProc;
        light = lightTheme;
        // Prepare the first composition frame without showing the temporary
        // transparent/unblurred surface while WinUI initializes its target.
        int cloak = 1;
        cloaked = DwmSetWindowAttribute(window, 13, ref cloak, sizeof(int)) >= 0;
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        if (brush is not null) throw new InvalidOperationException("Menu backdrop cannot be shared");
        if (!SetWindowSubclass(window, callback, HookId, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        hooked = true;
        try
        {
            ConfigureTransparency();
            // The Windows compositor uses Windows.System.DispatcherQueue,
            // distinct from WinUI's queue. Integrate it on this existing UI
            // thread; no dedicated dispatcher thread/controller is created.
            // https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.dispatching.dispatcherqueue.ensuresystemdispatcherqueue
            DispatcherQueue.EnsureSystemDispatcherQueue();
            compositor = new Windows.UI.Composition.Compositor();
            brush = compositor.CreateColorBrush(Microsoft.UI.Colors.Transparent);
            target.SystemBackdrop = brush;
            ApplyMaterial();
            var dc = GetDC(window);
            if (dc != 0)
            {
                try { EraseToTransparentBlack(dc); }
                finally { ReleaseDC(window, dc); }
            }
        }
        catch
        {
            target.SystemBackdrop = null;
            brush?.Dispose(); brush = null;
            compositor?.Dispose(); compositor = null;
            Unhook();
            throw;
        }
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        target.SystemBackdrop = null;
        brush?.Dispose(); brush = null;
        compositor?.Dispose(); compositor = null;
        Unhook();
        base.OnTargetDisconnected(target);
    }

    private void ConfigureTransparency()
    {
        // DWM copies this empty/outside-client blur region. It enables the
        // compositor alpha channel without blurring a rectangular client area.
        var region = CreateRectRgn(-2, -2, -1, -1);
        if (region == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var margins = new Margins();
            Marshal.ThrowExceptionForHR(DwmExtendFrameIntoClientArea(window, ref margins));
            var blur = new BlurBehind { Flags = 3, Enable = true, Region = region };
            Marshal.ThrowExceptionForHR(DwmEnableBlurBehindWindow(window, ref blur));
        }
        finally { DeleteObject(region); }
    }

    internal void UpdateTheme(bool lightTheme)
    {
        light = lightTheme;
        if (hooked) ApplyMaterial();
    }

    internal void Reveal()
    {
        if (!cloaked) return;
        int cloak = 0;
        if (DwmSetWindowAttribute(window, 13, ref cloak, sizeof(int)) >= 0) cloaked = false;
    }

    private void ApplyMaterial()
    {
        int nonClient = 2, corners = 2, dark = light ? 0 : 1, defaultBorder = -1;
        DwmSetWindowAttribute(window, 2, ref nonClient, sizeof(int));
        DwmSetWindowAttribute(window, 33, ref corners, sizeof(int));
        DwmSetWindowAttribute(window, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(window, 34, ref defaultBorder, sizeof(int));
        // Apply the accent last: WinUI's initial show/background setup can
        // replace it, so BatteryDayWindow also reapplies after its first show.
        AcrylicEnabled = TryAcrylic(window, Tint);
        if (brush is not null)
            brush.Color = AcrylicEnabled ? Microsoft.UI.Colors.Transparent :
                Windows.UI.Color.FromArgb(255, light ? (byte)243 : (byte)32,
                    light ? (byte)243 : (byte)32, light ? (byte)243 : (byte)32);
    }

    private static bool TryAcrylic(nint hwnd, uint tint)
    {
        var policy = new AccentPolicy { State = 4, Flags = 2, Tint = tint, Animation = 0 };
        var memory = Marshal.AllocHGlobal(Marshal.SizeOf<AccentPolicy>());
        try
        {
            Marshal.StructureToPtr(policy, memory, false);
            var data = new CompositionAttribute { Attribute = 19, Data = memory, Size = (nuint)Marshal.SizeOf<AccentPolicy>() };
            try { return SetWindowCompositionAttribute(hwnd, ref data); }
            catch (EntryPointNotFoundException) { return false; }
            catch (DllNotFoundException) { return false; }
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    private bool EraseToTransparentBlack(nint dc) =>
        dc != 0 && GetClientRect(window, out var rect) && FillRect(dc, ref rect, GetStockObject(4)) != 0;

    private nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == 0x0014 && EraseToTransparentBlack(wParam)) return 1;
        if (message == 0x031E) // WM_DWMCOMPOSITIONCHANGED
        {
            // A native callback must never propagate a managed exception.
            try { ConfigureTransparency(); ApplyMaterial(); }
            catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
        }
        if (message == 0x0082) Unhook(); // WM_NCDESTROY
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void Unhook()
    {
        if (!hooked) return;
        RemoveWindowSubclass(window, callback, HookId);
        hooked = false;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct AccentPolicy { public int State, Flags; public uint Tint; public int Animation; }
    [StructLayout(LayoutKind.Sequential)] private struct CompositionAttribute { public int Attribute; public nint Data; public nuint Size; }
    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct BlurBehind
    {
        public uint Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Enable;
        public nint Region;
        [MarshalAs(UnmanagedType.Bool)] public bool TransitionOnMaximized;
    }
    [DllImport("comctl32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref Margins margins);
    [DllImport("dwmapi.dll")] private static extern int DwmEnableBlurBehindWindow(nint hwnd, ref BlurBehind blur);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowCompositionAttribute(nint hwnd, ref CompositionAttribute data);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")] private static extern nint GetStockObject(int index);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetClientRect(nint hwnd, out NativeRect bounds);
    [DllImport("user32.dll")] private static extern int FillRect(nint dc, ref NativeRect bounds, nint brush);
}
