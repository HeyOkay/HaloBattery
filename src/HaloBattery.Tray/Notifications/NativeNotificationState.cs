using System.Runtime.InteropServices;
using Windows.Win32;

namespace HaloBattery.Tray.Notifications;

public sealed partial class NativeNotificationState : IUserNotificationState
{
    // Same 2/3/4 policy as Python; quiet-time ballons also use NIIF_RESPECT_QUIET_TIME.
    // https://learn.microsoft.com/windows/win32/api/shellapi/ne-shellapi-query_user_notification_state
    public bool FullscreenAppRunning() => IsFullscreenState(CurrentState()) || CoversMonitor();

    // Called on the selected owner. Native policy and error behavior are unchanged.
    internal static bool QueryCurrentThread() => IsFullscreenState(CurrentState());

    private static int CurrentState()
    {
        try
        {
            return PInvoke.SHQueryUserNotificationState(out var state).Value == 0 ? (int)state : 0;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            return 0;
        }
    }
    public static bool IsFullscreenState(int state) => state is 2 or 3 or 4;

    public static bool DoNotDisturb(bool overlay)
    {
        int state = CurrentState();
        return ShouldSuppress(state, overlay && CoversMonitor(), ToastMode(), overlay);
    }

    // NotificationMode reports the restriction, not whether a game rule enabled it.
    // The explicit overlay preference wins only in a fullscreen context. Unavailable
    // desktops, presentations and quiet time always take priority over geometry.
    internal static bool ShouldSuppress(int state, bool coversMonitor, int? mode, bool overlay) =>
        state is 1 or 4 or 6 || (mode is 1 or 2 && !(overlay && (state is 2 or 3 || coversMonitor)));

    // Unpackaged desktop notifications use the explicit identity set by the UI.
    public const string AppUserModelId = "HaloBattery";
    private const string ManagerClass = "Windows.UI.Notifications.ToastNotificationManager";

    private static unsafe nint Slot(nint p, int slot) => (*(nint**)p)[slot];
    private static unsafe void Release(nint p)
    {
        if (p != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(p, 2))(p);
    }

    // windows.ui.notifications.h (SDK 26100). IToastNotificationManagerStatics2
    // get_History is slot 6. IToastNotificationHistory.RemoveGroupedTagWithId
    // follows the two RemoveGroup overloads at slot 8. Never clear a whole group.
    public static unsafe void RemoveWarning(BatteryWarningId id)
    {
        static void Check(int hr)
        {
            if (hr < 0) throw new COMException("Toast history removal failed.", hr);
        }

        Guid statics2 = new("7ab93c52-0e48-4750-ba9d-1a4113981847");
        nint name = 0, factory = 0, history = 0, tag = 0, group = 0, app = 0;
        Check(RoInitialize(1)); // MTA pool worker
        try
        {
            Check(WindowsCreateString(ManagerClass, (uint)ManagerClass.Length, out name));
            Check(RoGetActivationFactory(name, statics2, out factory));
            if (factory == 0) throw new InvalidOperationException("Toast manager unavailable.");
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(factory, 6))(factory, &history));
            if (history == 0) throw new InvalidOperationException("Toast history unavailable.");
            Check(WindowsCreateString(id.Tag, (uint)id.Tag.Length, out tag));
            Check(WindowsCreateString(id.Group, (uint)id.Group.Length, out group));
            Check(WindowsCreateString(AppUserModelId, (uint)AppUserModelId.Length, out app));
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, int>)Slot(history, 8))(history, tag, group, app));
        }
        finally
        {
            if (app != 0) WindowsDeleteString(app);
            if (group != 0) WindowsDeleteString(group);
            if (tag != 0) WindowsDeleteString(tag);
            Release(history);
            Release(factory);
            if (name != 0) WindowsDeleteString(name);
            RoUninitialize();
        }
    }

    // Windows.UI.Notifications.ToastNotificationManager.GetDefault().NotificationMode.
    // Native ABI from windows.ui.notifications.h (SDK 26100). QueryInterface
    // fails on older releases; the caller retains SHQueryUserNotificationState.
    // https://learn.microsoft.com/uwp/api/windows.ui.notifications.toastnotificationmode
    internal static unsafe int? ToastMode()
    {
        const string name = ManagerClass;
        Guid statics5 = new("d6f5f569-d40d-407c-8989-88cab42cfd14");
        Guid forUser3 = new("3efcb176-6cc1-56dc-973b-251f7aacb1c5");
        nint text = 0, factory = 0, user = 0, manager = 0;
        int hr = RoInitialize(0);
        if (hr == unchecked((int)0x80010106)) hr = RoInitialize(1); // already MTA
        if (hr < 0) return null;
        try
        {
            if (WindowsCreateString(name, (uint)name.Length, out text) < 0 ||
                RoGetActivationFactory(text, statics5, out factory) < 0 || factory == 0) return null;
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(factory, 6))(factory, &user) < 0 || user == 0)
                return null;
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(user, 0))(user, &forUser3, &manager) < 0 ||
                manager == 0) return null;
            int mode = 0;
            return ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(manager, 6))(manager, &mode) >= 0 ? mode : null;
        }
        finally
        {
            Release(manager);
            Release(user);
            Release(factory);
            if (text != 0) WindowsDeleteString(text);
            RoUninitialize();
        }
    }

    [LibraryImport("combase.dll")] private static partial int RoInitialize(uint type);
    [LibraryImport("combase.dll")] private static partial void RoUninitialize();
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(nint name, in Guid iid, out nint factory);
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string source, uint length, out nint value);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint text);

    // Only the foreground HWND and the containing monitor are inspected.
    public static bool QueryGame() => CurrentState() is 2 or 3 || CoversMonitor();

    private static bool CoversMonitor()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0 || hwnd == GetShellWindow() || hwnd == GetDesktopWindow() ||
            GetWindowRect(hwnd, out var window) == 0) return false;
        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        return monitor != 0 && GetMonitorInfoW(monitor, ref info) != 0 &&
            Covers(window, info.Screen);
    }

    internal static bool Covers(Rect window, Rect screen) =>
        window.Left <= screen.Left && window.Top <= screen.Top &&
        window.Right >= screen.Right && window.Bottom >= screen.Bottom;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public uint Size; public Rect Screen, Work; public uint Flags; }
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial nint GetShellWindow();
    [LibraryImport("user32.dll")] private static partial nint GetDesktopWindow();
    [LibraryImport("user32.dll")] private static partial int GetWindowRect(nint hwnd, out Rect rect);
    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint hwnd, uint flags);
    [LibraryImport("user32.dll")] private static partial int GetMonitorInfoW(nint monitor, ref MonitorInfo info);
}
