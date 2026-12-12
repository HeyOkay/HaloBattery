using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace HaloBattery.Tray.Shell;

/// <summary>Thin hidden top-level Shell owner for callbacks, TaskbarCreated and DPI changes.</summary>
internal sealed unsafe class TrayWindow : IDisposable
{
    public const uint CallbackMessage = 0x8001;
    private readonly WNDPROC windowProc;
    private readonly string className = "HaloBattery.Tray." + Guid.NewGuid().ToString("N");
    private readonly HINSTANCE instance;
    private ushort atom;
    private bool disposed;
    public HWND Handle { get; private set; }
    public uint TaskbarCreated { get; }
    public event Action<uint, nuint, nint>? Message;
    public event Action<Exception>? Error;
    public TrayWindow(bool compactOwner = false)
    {
        windowProc = WndProc;
        instance = new(PInvoke.GetModuleHandle(default(PCWSTR)).Value);
        fixed (char* name = className)
        {
            var wc = new WNDCLASSEXW { cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = windowProc, hInstance = instance, lpszClassName = new(name) };
            atom = PInvoke.RegisterClassEx(in wc);
            if (atom == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            // Per-icon callback owners need no overlapped-window frame or its
            // minimum dimensions. The central lifecycle window keeps its contract.
            var extendedStyle = (WINDOW_EX_STYLE)(compactOwner ? 0x08000080u : 0x80u); // NOACTIVATE | TOOLWINDOW
            var style = compactOwner ? WINDOW_STYLE.WS_POPUP : (WINDOW_STYLE)0;
            int size = compactOwner ? 1 : 0;
            fixed (char* title = "HaloBattery.Tray")
                Handle = PInvoke.CreateWindowEx(extendedStyle, new PCWSTR(name), new PCWSTR(title), style, 0, 0, size, size, default, default, instance, null);
        }
        if (Handle.IsNull) { Dispose(); throw new Win32Exception(Marshal.GetLastWin32Error()); }
        TaskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
        if (TaskbarCreated == 0) { Dispose(); throw new Win32Exception(Marshal.GetLastWin32Error()); }
    }
    private LRESULT WndProc(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        // No managed exception may unwind through the native callback.
        try
        {
            Message?.Invoke(message, wParam.Value, lParam.Value);
        }
        catch (Exception error)
        {
            try { Error?.Invoke(error); }
            catch (Exception) { /* An error observer must not unwind through WNDPROC either. */ }
        }
        return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (!Handle.IsNull) { PInvoke.DestroyWindow(Handle); Handle = default; }
        if (atom != 0) { fixed (char* name = className) PInvoke.UnregisterClass(new PCWSTR(name), instance); atom = 0; }
        GC.KeepAlive(windowProc);
    }
}
