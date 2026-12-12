using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HaloBattery.Host;

/// <summary>One ordinary Win32 state owner; contains no Windows SDK projection or UI framework.</summary>
internal sealed partial class NativeDispatcher : SynchronizationContext, IDisposable
{
    private readonly ConcurrentQueue<Action> pending = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly object gate = new();
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly CancellationTokenSource lifetime = new();
    private volatile bool stopped;
    internal CancellationToken Stopping => lifetime.Token;
    internal bool IsOwner => Environment.CurrentManagedThreadId == owner;
    internal bool TryPost(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (gate)
        {
            if (stopped) return false;
            pending.Enqueue(action); wake.Set(); return true;
        }
    }
    public override void Post(SendOrPostCallback d, object? state) => TryPost(() => d(state));
    public override void Send(SendOrPostCallback d, object? state)
    {
        if (IsOwner) { d(state); return; }
        InvokeAsync(() => { d(state); return Task.FromResult(true); }).GetAwaiter().GetResult();
    }
    internal Task<T> InvokeAsync<T>(Func<Task<T>> action, CancellationToken cancel = default)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancel, Stopping);
        var token = cancellation.Token;
        var registration = token.Register(() => completion.TrySetCanceled(token));
        if (!TryPost(async () =>
        {
            if (completion.Task.IsCompleted) return;
            try { completion.TrySetResult(await action()); }
            catch (OperationCanceledException) { completion.TrySetCanceled(token); }
            catch (Exception error) { completion.TrySetException(error); }
        })) completion.TrySetException(new ObjectDisposedException(nameof(NativeDispatcher)));
        return CompleteAsync();
        async Task<T> CompleteAsync()
        {
            try { return await completion.Task.ConfigureAwait(false); }
            finally { registration.Dispose(); cancellation.Dispose(); }
        }
    }
    internal unsafe void Run()
    {
        if (!IsOwner) throw new InvalidOperationException("The native pump must run on its creator.");
        var previous = Current; SetSynchronizationContext(this);
        bool held = false;
        var handle = wake.SafeWaitHandle;
        try
        {
            handle.DangerousAddRef(ref held); nint wait = handle.DangerousGetHandle();
            while (!stopped)
            {
                for (int count = 0; count < 64 && pending.TryDequeue(out var command); count++) command();
                for (int count = 0; count < 64 && PeekMessageW(out var message, 0, 0, 0, 1); count++)
                {
                    if (message.Id == 0x12) { Stop(); break; }
                    TranslateMessage(in message); DispatchMessageW(in message);
                }
                if (stopped) break;
                if (!pending.IsEmpty) continue;
                if (MsgWaitForMultipleObjectsEx(1, &wait, uint.MaxValue, 0x1CFF, 4) == uint.MaxValue)
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }
        finally { if (held) handle.DangerousRelease(); SetSynchronizationContext(previous); }
    }
    internal void Stop()
    {
        lock (gate) { if (stopped) return; stopped = true; wake.Set(); }
        lifetime.Cancel();
    }
    public void Dispose() { Stop(); wake.Dispose(); lifetime.Dispose(); }
    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public nint Window; public uint Id; public nuint WParam; public nint LParam; public uint Time; public int X, Y; public uint Private; }
    [LibraryImport("user32.dll", SetLastError = true)] private static unsafe partial uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint timeout, uint wakeMask, uint flags);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool PeekMessageW(out Message message, nint window, uint minimum, uint maximum, uint remove);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool TranslateMessage(in Message message);
    [LibraryImport("user32.dll")] private static partial nint DispatchMessageW(in Message message);
}
