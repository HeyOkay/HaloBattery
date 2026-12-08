using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace HaloBattery.Settings;

internal sealed record ShellDismissHookDiagnostics(int Subscribers, bool ForegroundHookActive,
    bool MouseHookActive, uint OwnerThreadId, long Generation);

/// <summary>Event-driven, read-only observation shared by transient surfaces on
/// the existing UI thread. No timer, input capture, injection or suppression.</summary>
internal static partial class ShellDismissMonitor
{
    [ThreadStatic] private static Observer? observer;

    internal static IDisposable Subscribe(Action<nint> foreground, Action<int, int, uint> mouseDown)
    {
        ArgumentNullException.ThrowIfNull(foreground);
        ArgumentNullException.ThrowIfNull(mouseDown);
        var queue = DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException("Shell dismiss observation requires the existing UI dispatcher.");
        return (observer ??= new Observer(queue)).Subscribe(foreground, mouseDown);
    }

    internal static ShellDismissHookDiagnostics Diagnostics => observer?.Diagnostics ?? new(0, false, false, 0, 0);

    private sealed partial class Subscription(Observer owner, long id, Action<nint> foreground,
        Action<int, int, uint> mouseDown) : IDisposable
    {
        private int disposed;
        internal bool IsDisposed => Volatile.Read(ref disposed) != 0;
        internal Action<nint> Foreground { get; } = foreground;
        internal Action<int, int, uint> MouseDown { get; } = mouseDown;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0) owner.Remove(id);
        }
    }

    private sealed partial class Observer
    {
        private const int MaxSubscriptions = 64;
        private readonly DispatcherQueue queue;
        private readonly uint threadId = GetCurrentThreadId();
        private readonly Dictionary<long, Subscription> subscriptions = [];
        // Strong roots remain valid even if an unhooked callback is in flight.
        private readonly WinEventCallback foregroundCallback;
        private readonly MouseCallback mouseCallback;
        private nint foregroundHook, mouseHook;
        private long nextId, generation;

        internal Observer(DispatcherQueue queue)
        {
            this.queue = queue;
            foregroundCallback = OnForeground;
            mouseCallback = OnMouse;
        }

        internal ShellDismissHookDiagnostics Diagnostics => new(subscriptions.Values.Count(s => !s.IsDisposed),
            foregroundHook != 0, mouseHook != 0, threadId, generation);

        internal IDisposable Subscribe(Action<nint> foreground, Action<int, int, uint> mouseDown)
        {
            CheckThread();
            if (subscriptions.Count >= MaxSubscriptions)
                throw new InvalidOperationException("Too many concurrent shell dismiss subscribers.");
            if (subscriptions.Count == 0) Attach();
            long id = ++nextId;
            var subscription = new Subscription(this, id, foreground, mouseDown);
            subscriptions.Add(id, subscription);
            return subscription;
        }

        private void CheckThread()
        {
            if (GetCurrentThreadId() != threadId)
                throw new InvalidOperationException("Shell dismiss hooks belong to their existing UI thread.");
        }

        internal void Remove(long id)
        {
            if (GetCurrentThreadId() != threadId)
            {
                // The subscription is already atomically disabled, so pending
                // callbacks cannot invoke it while UI-thread removal is queued.
                if (!queue.TryEnqueue(() => Remove(id))) Log("Shell dismiss unsubscribe dispatcher stopped.");
                return;
            }
            subscriptions.Remove(id);
            if (subscriptions.Count == 0) Detach();
        }

        private void Attach()
        {
            CheckThread();
            ++generation;
            try
            {
                // OUTOFCONTEXT delivers on this installing thread's message loop.
                // https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setwineventhook
                if (foregroundHook == 0)
                {
                    foregroundHook = SetWinEventHook(3, 3, 0, foregroundCallback, 0, 0, 0);
                    if (foregroundHook == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                // WH_MOUSE_LL is observed in the installing process; callbacks
                // always continue the hook chain and inspect button-down only.
                // https://learn.microsoft.com/windows/win32/winmsg/lowlevelmouseproc
                if (mouseHook == 0)
                {
                    mouseHook = SetWindowsHookExW(14, mouseCallback, GetModuleHandleW(null), 0);
                    if (mouseHook == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
            catch { Detach(); throw; }
        }

        private void Detach()
        {
            CheckThread();
            ++generation; // Invalidates all already-posted immutable events.
            if (mouseHook != 0)
            {
                if (UnhookWindowsHookEx(mouseHook)) mouseHook = 0;
                else Log("Shell dismiss mouse unhook failed: " + Marshal.GetLastWin32Error());
            }
            if (foregroundHook != 0)
            {
                if (UnhookWinEvent(foregroundHook)) foregroundHook = 0;
                else Log("Shell dismiss foreground unhook failed: " + Marshal.GetLastWin32Error());
            }
        }

        private void OnForeground(nint hook, uint eventId, nint hwnd, int objectId,
            int childId, uint eventThread, uint eventTime)
        {
            try
            {
                CheckThread();
                if (eventId != 3 || foregroundHook == 0 || hook != foregroundHook) return;
                // hwnd is this event's immutable value, never a later foreground query.
                Post(subscription => subscription.Foreground(hwnd));
            }
            catch (Exception error) { Log("Shell dismiss foreground callback failed.", error); }
        }

        private nint OnMouse(int code, nint message, nint data)
        {
            try
            {
                uint kind = unchecked((uint)message.ToInt64());
                if (code >= 0 && mouseHook != 0 && kind is 0x0201 or 0x0204 or 0x0207 or 0x020B)
                {
                    CheckThread();
                    var sample = Marshal.PtrToStructure<MouseSample>(data);
                    int x = sample.Point.X, y = sample.Point.Y;
                    Post(subscription => subscription.MouseDown(x, y, kind));
                }
            }
            catch (Exception error) { Log("Shell dismiss mouse callback failed.", error); }
            // Never consume input, including negative hook codes and unobserved events.
            try { return CallNextHookEx(0, code, message, data); }
            catch (Exception error) { Log("Shell dismiss hook chain failed.", error); return 0; }
        }

        private void Post(Action<Subscription> notify)
        {
            if (subscriptions.Count == 0) return;
            long capturedGeneration = generation;
            var captured = subscriptions.Values.ToArray();
            if (!queue.TryEnqueue(() =>
            {
                if (capturedGeneration != generation) return;
                foreach (var subscription in captured)
                {
                    if (subscription.IsDisposed) continue;
                    try { notify(subscription); }
                    catch (Exception error) { Log("Shell dismiss subscriber failed.", error); }
                }
            })) Log("Shell dismiss event dispatcher stopped.");
        }
    }

    private static void Log(string message, Exception? error = null)
    {
        try { UiEventLog.Write(message, error); }
        catch (Exception) { /* Diagnostics must never unwind through a native ABI. */ }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseSample
    {
        public NativePoint Point;
        public uint MouseData, Flags, Time;
        public nuint ExtraInfo;
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void WinEventCallback(nint hook, uint eventId, nint hwnd, int objectId, int childId, uint threadId, uint time);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint MouseCallback(int code, nint message, nint data);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint module, WinEventCallback callback, uint processId, uint threadId, uint flags);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern nint SetWindowsHookExW(int id, MouseCallback callback, nint module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint GetModuleHandleW(string? moduleName);
}