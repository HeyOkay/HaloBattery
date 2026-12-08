using System.ComponentModel;
using System.Runtime.InteropServices;
using HaloBattery.Core.Presentation;
using HaloBattery.Tray.Diagnostics;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Host;

/// <summary>Emergency native menu. It never loads the optional WinUI companion.</summary>
internal sealed partial class NativePreferencesMenu : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint WindowProcedure(nint window, uint message, nuint wParam, nint lParam);
    private readonly WindowProcedure procedure;
    private readonly string className = "HaloBattery.Preferences." + Guid.NewGuid().ToString("N");
    private readonly nint instance;
    private readonly Action shutdown;
    private nint window;
    private bool open;
    internal NativePreferencesMenu(Action shutdown)
    {
        this.shutdown = shutdown;
        procedure = WndProc; instance = GetModuleHandleW(null);
        var type = new WindowClass { Size = (uint)Marshal.SizeOf<WindowClass>(), Procedure = Marshal.GetFunctionPointerForDelegate(procedure), Instance = instance, ClassName = className };
        if (RegisterClassExW(in type) == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
        window = CreateWindowExW(0x80, className, "HaloBattery", 0, 0, 0, 0, 0, 0, 0, instance, 0);
        if (window == 0) { UnregisterClassW(className, instance); throw new Win32Exception(Marshal.GetLastPInvokeError()); }
    }
    private nint WndProc(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (message == 0x11) return 1; // Allow Windows session shutdown.
        if (message == 0x16 && wParam != 0) shutdown();
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }
    internal void Show(IReadOnlyList<TrayMenuEntry> entries, TrayAnchor anchor)
    {
        if (window == 0 || open) return;
        var actions = new Dictionary<uint, Action>(); uint next = 1;
        nint menu = Build(entries);
        open = true;
        try
        {
            // Only reached from an actual tray click. Native popup dismissal needs
            // a foreground owner; the isolated QA proxy never calls this method.
            _ = SetForegroundWindow(window);
            uint selected = TrackPopupMenuEx(menu, 0x100 | 0x2 | 0x20, anchor.Left, anchor.Top, window, 0);
            _ = PostMessageW(window, 0, 0, 0);
            if (actions.TryGetValue(selected, out var action)) action();
        }
        finally { open = false; DestroyMenu(menu); }
        nint Build(IReadOnlyList<TrayMenuEntry> items)
        {
            nint owner = CreatePopupMenu();
            if (owner == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            try
            {
                foreach (var item in items)
                {
                    uint flags = item.IsChecked ? 8u : 0u;
                    if (item.IsHeader) flags |= 2;
                    if (item.Children.Count > 0)
                    {
                        nint submenu = Build(item.Children);
                        if (!AppendMenuW(owner, flags | 0x10, (nuint)submenu, item.Label))
                        { DestroyMenu(submenu); throw new Win32Exception(Marshal.GetLastPInvokeError()); }
                    }
                    else
                    {
                        uint id = next++;
                        if (item.Invoke is { } invoke) actions.Add(id, invoke); else flags |= 2;
                        if (!AppendMenuW(owner, flags, id, item.Label)) throw new Win32Exception(Marshal.GetLastPInvokeError());
                    }
                    if (item.DividerAfter && !AppendMenuW(owner, 0x800, 0, null)) throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
                return owner;
            }
            catch { DestroyMenu(owner); throw; }
        }
    }
    public void Dispose()
    {
        if (window == 0) return;
        DestroyWindow(window); window = 0; UnregisterClassW(className, instance); GC.KeepAlive(procedure);
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size, Style; public nint Procedure; public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background; public string? MenuName; public string ClassName; public nint SmallIcon;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassExW(in WindowClass type);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandleW(string? name);
    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateWindowExW(uint extended, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnregisterClassW(string name, nint instance);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint window);
    [LibraryImport("user32.dll")] private static partial nint DefWindowProcW(nint window, uint message, nuint wParam, nint lParam);
    [LibraryImport("user32.dll", SetLastError = true)] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [LibraryImport("user32.dll")] private static partial uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint parameters);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessageW(nint window, uint message, nuint wParam, nint lParam);
}
