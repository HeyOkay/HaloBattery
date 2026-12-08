using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Dispatching;

namespace HaloBattery.Settings;

/// <summary>One event-scoped lease for the input host of an already observed
/// Windows language picker. No timer, input injection, focus transfer or cache.</summary>
internal sealed partial class ShellInputSwitchRetirement : IDisposable
{
    // A failed native unhook must never leave a collected callback behind.
    // Disable subsequent leases and retain that one inert callback until exit.
    private static WinEventProc? failedUnhookCallback;
    internal static int ActiveHooks { get; private set; }
    private readonly nint picker;
    private readonly uint processId, threadId;
    private readonly DispatcherQueue queue;
    private readonly WinEventProc callback;
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private nint hook;
    private bool disposed;

    private ShellInputSwitchRetirement(nint picker, uint processId, uint threadId, DispatcherQueue queue)
    {
        this.picker = picker; this.processId = processId; this.threadId = threadId; this.queue = queue;
        callback = OnEvent;
    }

    internal Task Completion => completion.Task;

    internal static ShellInputSwitchRetirement? TryCreate(nint observed, DispatcherQueue queue)
    {
        if (!queue.HasThreadAccess) throw new InvalidOperationException("Input picker lease requires the UI thread.");
        if (failedUnhookCallback is not null) return null;
        if (observed == 0 || ClassName(observed) != "Shell_InputSwitchTopLevelWindow") return null;
        uint thread = GetWindowThreadProcessId(observed, out uint pid);
        // Only the real Explorer picker, not an arbitrary foreground window.
        nint taskbar = FindWindowW("Shell_TrayWnd", null);
        if (thread == 0 || taskbar == 0 || GetWindowThreadProcessId(taskbar, out uint shellPid) == 0 || pid != shellPid) return null;
        var lease = new ShellInputSwitchRetirement(observed, pid, thread, queue);
        // Subscribe first, then re-read visibility, so Hide/Destroy cannot be lost.
        lease.hook = SetWinEventHook(0x8001, 0x8018, 0, lease.callback, pid, thread, 0);
        if (lease.hook == 0)
        {
            UiEventLog.Write("Day input picker hook failed; continuing normal retirement: " + Marshal.GetLastWin32Error());
            return null;
        }
        ActiveHooks++;
        UiEventLog.Write($"Day input picker retirement lease hwnd=0x{observed:x}");
        lease.CheckClosed();
        return lease;
    }

    private void OnEvent(nint eventHook, uint eventId, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (disposed || eventHook != hook || window != picker || objectId != 0 || childId != 0 ||
            eventId is not (0x8001 or 0x8003 or 0x8017)) return;
        // OUTOFCONTEXT is delivered by the installing UI thread. Always leave
        // the WinEvent callback before closing WinUI/its external backdrop.
        queue.TryEnqueue(CheckClosed);
    }

    private void CheckClosed()
    {
        if (disposed) return;
        uint thread = GetWindowThreadProcessId(picker, out uint pid);
        bool sameWindow = thread == threadId && pid == processId && ClassName(picker) == "Shell_InputSwitchTopLevelWindow";
        bool visible = sameWindow && IsWindowVisible(picker) &&
            (DwmGetWindowAttribute(picker, 14, out int cloaked, sizeof(int)) < 0 || cloaked == 0);
        if (!visible) Dispose();
    }

    public void Dispose()
    {
        if (!queue.HasThreadAccess)
        {
            if (!queue.TryEnqueue(Dispose)) UiEventLog.Write("Day input picker release dispatcher stopped.");
            return;
        }
        if (disposed) return;
        disposed = true;
        if (hook != 0)
        {
            if (!UnhookWinEvent(hook))
            {
                failedUnhookCallback = callback;
                UiEventLog.Write("Day input picker unhook failed; callback retained and new leases disabled: " + Marshal.GetLastWin32Error());
            }
            else ActiveHooks--;
            hook = 0;
        }
        UiEventLog.Write($"Day input picker retirement released hwnd=0x{picker:x}");
        completion.TrySetResult();
        GC.KeepAlive(callback);
    }

    private static string ClassName(nint window)
    { var name = new StringBuilder(128); GetClassNameW(window, name, name.Capacity); return name.ToString(); }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void WinEventProc(nint hook, uint ev, nint window, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string name, string? title);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
