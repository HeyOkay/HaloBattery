using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace HaloBattery.Settings;

// Transparent HWND backing only. The animated ShellAnimatedSurface owns the
// acrylic, outline and GPU DropShadow; no native shadow or hard rounded mask.
// https://github.com/dotMorten/WinUIEx/blob/main/src/WinUIEx/TransparentTintBackdrop.cs
[WinRT.GeneratedWinRTExposedType]
internal sealed partial class QuickSettingsBackdrop : SystemBackdrop
{
    internal event Action<bool>? NativeActivationChanged;
    private bool nativeActive;
    internal bool IsNativeActive => nativeActive;
    internal bool IsRevealed => !cloaked;
    internal Func<Windows.Graphics.RectInt32>? VisibleBoundsForInput { get; set; }
    private const nuint HookId = 0x48425153;
    private readonly nint window;
    private readonly SubclassProc callback;
    private bool light, hooked, cloaked;
    private ICompositionSupportsSystemBackdrop? connectedTarget;
    private Windows.UI.Composition.Compositor? compositor;
    private Windows.UI.Composition.CompositionColorBrush? brush;

    // Material belongs to the animated SystemBackdropElement, not this HWND.
    internal bool NativeFrameDisabled => DwmGetWindowAttribute(window, 1, out int enabled, sizeof(int)) >= 0 && enabled == 0;
    internal bool AcrylicEnabled => false;
    internal string MaterialState => "TransparentWindowBacking";

    internal QuickSettingsBackdrop(nint hwnd, bool lightTheme)
    {
        window = hwnd;
        light = lightTheme;
        callback = WindowProc;
        int cloak = 1;
        cloaked = DwmSetWindowAttribute(window, 13, ref cloak, sizeof(int)) >= 0;
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        if (connectedTarget is not null) throw new InvalidOperationException("Quick Settings backdrop cannot be shared");
        connectedTarget = target;
        if (!SetWindowSubclass(window, callback, HookId, 0))
        {
            connectedTarget = null;
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        hooked = true;
        try
        {
            ConfigureTransparency();
            ApplyNativeChrome();
            DispatcherQueue.EnsureSystemDispatcherQueue();
            compositor = new Windows.UI.Composition.Compositor();
            brush = compositor.CreateColorBrush(Microsoft.UI.Colors.Transparent);
            target.SystemBackdrop = brush;
            var dc = GetDC(window);
            if (dc != 0)
            {
                try { EraseToTransparentBlack(dc); }
                finally { ReleaseDC(window, dc); }
            }
        }
        catch
        {
            ReleaseMaterial(target);
            Unhook();
            connectedTarget = null;
            throw;
        }
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        ReleaseMaterial(target);
        Unhook();
        connectedTarget = null;
        base.OnTargetDisconnected(target);
    }

    internal void UpdateTheme(bool lightTheme)
    {
        light = lightTheme;
        if (hooked) ApplyNativeChrome();
    }

    internal bool Reveal()
    {
        ApplyNativeChrome();
        if (!cloaked) return false;
        int cloak = 0;
        if (DwmSetWindowAttribute(window, 13, ref cloak, sizeof(int)) < 0) return false;
        cloaked = false;
        DwmFlush(); // One presentation barrier before activation, never a per-frame animation loop.
        UiEventLog.Write($"Shell reveal hwnd=0x{window:x} cloak={GetNativeCloak()}");
        return true;
    }

    private int GetNativeCloak()=>DwmGetWindowAttribute(window,14,out int flags,sizeof(int))>=0?flags:-1;
    [DllImport("dwmapi.dll")]private static extern int DwmFlush();
    private void ApplyNativeChrome()
    {
        // A padded transparent HWND hosts the animated surface. Its own native
        // frame/shadow must not duplicate the surface's Composition.DropShadow or outline.
        int nonClient = 1, corners = 1, dark = light ? 0 : 1, noBorder = -2;
        DwmSetWindowAttribute(window, 2, ref nonClient, sizeof(int));
        DwmSetWindowAttribute(window, 33, ref corners, sizeof(int));
        DwmSetWindowAttribute(window, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(window, 34, ref noBorder, sizeof(int));
    }

    private void ConfigureTransparency()
    {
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

    private void ReleaseMaterial(ICompositionSupportsSystemBackdrop target)
    {
        target.SystemBackdrop = null;
        brush?.Dispose(); brush = null;
        compositor?.Dispose(); compositor = null;
    }

    private bool EraseToTransparentBlack(nint dc) =>
        dc != 0 && GetClientRect(window, out var rect) && FillRect(dc, ref rect, GetStockObject(4)) != 0;

    private nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == 0x0084 && VisibleBoundsForInput is {} getVisible)
        {
            try
            {
                var visible = getVisible();
                int x = (short)(lParam.ToInt64() & 0xFFFF), y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                if (x < visible.X || y < visible.Y || x >= (long)visible.X + visible.Width || y >= (long)visible.Y + visible.Height) return -1;
            }
            catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); return -1; }
        }
        if (message == 0x0006)
        {
            bool observedActive = (wParam.ToInt64() & 0xFFFF) != 0;
            nativeActive = observedActive;
            DispatcherQueue.TryEnqueue(() => { if (hooked) NativeActivationChanged?.Invoke(observedActive); });
        }
        if (message == 0x0006 && (wParam.ToInt64() & 0xFFFF) != 0) OnFixtureActivated();
        if (message == 0x0014 && EraseToTransparentBlack(wParam)) return 1;
        if (message == 0x031E)
        {
            try { ConfigureTransparency(); ApplyNativeChrome(); }
            catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
        }
        if (message == 0x0082) Unhook();
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    partial void OnFixtureActivated();
    private void Unhook()
    {
        if (!hooked) return;
        RemoveWindowSubclass(window, callback, HookId); hooked = false;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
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
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")] private static extern nint GetStockObject(int index);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetClientRect(nint hwnd, out NativeRect bounds);
    [DllImport("user32.dll")] private static extern int FillRect(nint dc, ref NativeRect bounds, nint brush);
}
