using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Win32-only header listener from providers/atk_activity.py and Microsoft's
/// RegisterRawInputDevices/GetRawInputData(RID_HEADER)/GetRawInputDeviceInfoW contracts.
/// Own message-only HWND, native pump and registration. Never activates visible UI.</summary>
public sealed unsafe partial class Win32KeyboardActivityListener : IKeyboardActivityListener
{
    private readonly object lifecycle = new();
    // Raw Input permits only one target per device class in a process. Do not steal
    // another instance's registration. A later shared consumer can inject a shared listener.
    private static Win32KeyboardActivityListener? registrationOwner;
    private readonly ManualResetEventSlim ready = new(false);
    private readonly KeyboardRawInputHeaderReader reader = new(new NativeHeaderApi());
    private Thread? thread;
    private Action<int, string>? observe;
    private CancellationTokenRegistration cancellation;
    private nint window;
    private int stopRequested, running, nativeThread, readyDisposed;
    private long generation;
    private bool disposed;
    public bool IsRunning => Volatile.Read(ref running) != 0;
    public nint WindowHandle => Volatile.Read(ref window);
    public int NativeThreadId => Volatile.Read(ref nativeThread);
    public string? LastError { get; private set; }

    public bool Start(Action<int, string> observe, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observe); cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) return false;
        Thread startingThread;
        long startingGeneration;
        CancellationTokenRegistration retired = default;
        try
        {
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (thread is { IsAlive: true }) return IsRunning;
            if (Interlocked.CompareExchange(ref registrationOwner, this, null) is not null) return false;
            retired = cancellation; cancellation = default;
            this.observe = observe; LastError = null; stopRequested = 0; ready.Reset();
            thread = startingThread = new Thread(Run) { IsBackground = true, Name = "HaloBattery keyboard activity" };
            startingGeneration = ++generation;
            try { thread.Start(); }
            catch { Interlocked.CompareExchange(ref registrationOwner, null, this); thread = null; throw; }
        }
        }
        catch { retired.Dispose(); throw; }
        retired.Dispose(); // A cancelled callback may need lifecycle; never wait under that lock.
        try
        {
            if (!ready.Wait(TimeSpan.FromSeconds(2), cancellationToken)) { CloseGeneration(startingGeneration); return false; }
            cancellationToken.ThrowIfCancellationRequested();
            lock (lifecycle)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (generation != startingGeneration || !ReferenceEquals(thread, startingThread)) return false;
                cancellation = cancellationToken.UnsafeRegister(static state =>
                {
                    var request = (CancellationRequest)state!;
                    lock (request.Owner.lifecycle)
                        if (request.Owner.generation == request.Generation) request.Owner.RequestClose();
                }, new CancellationRequest(this, startingGeneration));
            }
            return IsRunning;
        }
        catch { CloseGeneration(startingGeneration); throw; }
    }
    private sealed record CancellationRequest(Win32KeyboardActivityListener Owner, long Generation);
    private void RequestClose()
    {
        Volatile.Write(ref stopRequested, 1);
        nint hwnd = WindowHandle;
        if (hwnd != 0 && !PostMessage(hwnd, 0x0010, 0, 0))
        {
            LastError = "PostMessage(WM_CLOSE): " + new Win32Exception(Marshal.GetLastPInvokeError()).Message;
            // Wake the owned pump even if a close message could not be queued.
            uint id = (uint)Volatile.Read(ref nativeThread);
            if (id != 0) PostThreadMessage(id, 0x0012, 0, 0);
        }
    }
    public void Close() => CloseGeneration(null);
    private void CloseGeneration(long? expectedGeneration)
    {
        Thread? current;
        lock (lifecycle)
        {
            if (expectedGeneration is long expected && generation != expected) return;
            current = thread; RequestClose();
        }
        // A callback may initiate cancellation. Its owner thread must unwind itself,
        // never join itself or release native callback state while still executing.
        if (current is not null && current != Thread.CurrentThread) current.Join();
        CancellationTokenRegistration retired;
        lock (lifecycle)
        {
            if (!ReferenceEquals(thread, current)) return;
            retired = cancellation; cancellation = default;
            if (thread is null || !thread.IsAlive) { thread = null; observe = null; }
        }
        retired.Dispose(); // Do not deadlock a callback waiting to inspect its generation.
    }
    public void Dispose()
    {
        lock (lifecycle) { if (disposed) return; disposed = true; }
        Close();
        if (thread != Thread.CurrentThread && Interlocked.Exchange(ref readyDisposed, 1) == 0) ready.Dispose();
    }
    private void Run()
    {
        bool registered = false; ushort atom = 0; GCHandle owner = default;
        nint instance = GetModuleHandle(null);
        string className = "HaloBatteryKeyboardActivity_" + Guid.NewGuid().ToString("N");
        Volatile.Write(ref nativeThread, (int)GetCurrentThreadId());
        try
        {
            owner = GCHandle.Alloc(this);
            fixed (char* name = className)
            {
                var wc = new WindowClass { Size = (uint)sizeof(WindowClass), Instance = instance, ClassName = name,
                    Procedure = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&WindowProc };
                atom = RegisterClass(ref wc);
            }
            if (atom == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            window = CreateWindow(0x00000080, className, className, 0, 0, 0, 0, 0, -3, 0, instance, GCHandle.ToIntPtr(owner));
            if (window == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            var registration = new RawInputRegistration { UsagePage = 1, Usage = 6, Flags = 0x100, Target = window };
            if (!RegisterRawInputDevices(&registration, 1, (uint)sizeof(RawInputRegistration))) throw new Win32Exception(Marshal.GetLastPInvokeError());
            registered = true; Volatile.Write(ref running, 1); ready.Set();
            if (Volatile.Read(ref stopRequested) == 0)
            {
                Message message;
                int result;
                while ((result = GetMessage(out message, 0, 0, 0)) > 0)
                {
                    if (Volatile.Read(ref stopRequested) != 0) break;
                    TranslateMessage(ref message); DispatchMessage(ref message);
                }
                if (result < 0) LastError = new Win32Exception(Marshal.GetLastPInvokeError()).Message;
            }
        }
        catch (Exception error) { LastError = error.Message; }
        finally
        {
            Volatile.Write(ref running, 0);
            if (registered)
            {
                var remove = new RawInputRegistration { UsagePage = 1, Usage = 6, Flags = 1, Target = 0 };
                RegisterRawInputDevices(&remove, 1, (uint)sizeof(RawInputRegistration));
            }
            nint hwnd = WindowHandle;
            if (hwnd != 0) { DestroyWindow(hwnd); Volatile.Write(ref window, 0); }
            if (atom != 0) UnregisterClass(className, instance);
            if (owner.IsAllocated) owner.Free();
            Volatile.Write(ref nativeThread, 0);
            Interlocked.CompareExchange(ref registrationOwner, null, this);
            ready.Set();
            if (disposed && Interlocked.Exchange(ref readyDisposed, 1) == 0) ready.Dispose();
        }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProc(nint hwnd, uint message, nuint wp, nint lp)
    {
        Win32KeyboardActivityListener? listener = null;
        try
        {
            if (message == 0x0081) SetWindowLongPtr(hwnd, -21, *(nint*)lp); // CREATESTRUCT.lpCreateParams
            nint value = GetWindowLongPtr(hwnd, -21);
            if (value != 0) listener = GCHandle.FromIntPtr(value).Target as Win32KeyboardActivityListener;
            if (message == 0x00ff && listener is not null && Volatile.Read(ref listener.stopRequested) == 0)
                listener.reader.Dispatch(lp, (kind, path) => listener.observe?.Invoke(kind, path));
            else if (message == 0x0010) { DestroyWindow(hwnd); return 0; }
            else if (message == 0x0002) { PostQuitMessage(0); return 0; }
            else if (message == 0x0082) { SetWindowLongPtr(hwnd, -21, 0); if (listener is not null) Volatile.Write(ref listener.window, 0); }
        }
        catch (Exception error) { if (listener is not null) listener.LastError = error.Message; }
        // WM_INPUT requires DefWindowProc for native foreground-input cleanup.
        return DefWindowProc(hwnd, message, wp, lp);
    }
    private sealed class NativeHeaderApi : IKeyboardRawInputHeaderApi
    {
        public bool ReadHeader(nint input, uint command, out KeyboardRawInputHeader header)
        {
            header = default;
            if (command != KeyboardRawInputHeaderReader.HeaderCommand) return false;
            RawHeader native = default; uint bytes = (uint)sizeof(RawHeader);
            uint result = GetRawInputData(input, command, &native, ref bytes, (uint)sizeof(RawHeader));
            if (result != sizeof(RawHeader)) return false;
            header = new(native.Kind, native.Device); return true;
        }
        public string? DeviceName(nint device, uint command)
        {
            if (command != KeyboardRawInputHeaderReader.DeviceNameCommand) return null;
            uint length = 0;
            if (GetRawInputDeviceInfo(device, command, null, ref length) == uint.MaxValue || length is 0 or > 32768) return null;
            char[] chars = new char[length + 1];
            fixed (char* buffer = chars)
            {
                if (GetRawInputDeviceInfo(device, command, buffer, ref length) == uint.MaxValue) return null;
                return new string(buffer);
            }
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct WindowClass
    { public uint Size, Style; public nint Procedure; public int ClassExtra, WindowExtra; public nint Instance, Icon, Cursor, Brush; public char* MenuName; public char* ClassName; public nint SmallIcon; }
    [StructLayout(LayoutKind.Sequential)] private struct RawInputRegistration { public ushort UsagePage, Usage; public uint Flags; public nint Target; }
    [StructLayout(LayoutKind.Sequential)] private struct RawHeader { public uint Kind, Size; public nint Device; public nuint Parameter; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Hwnd; public uint Id; public nuint WParam; public nint LParam; public uint Time; public int X, Y; public uint Private; }
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandle(string? name);
    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();
    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)] private static partial ushort RegisterClass(ref WindowClass windowClass);
    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)] private static partial nint CreateWindow(uint ex, string cls, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")] private static partial nint DefWindowProc(nint hwnd, uint message, nuint wp, nint lp);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint hwnd, int index);
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW", SetLastError = true)] private static partial int GetMessage(out Message message, nint hwnd, uint min, uint max);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool TranslateMessage(ref Message message);
    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")] private static partial nint DispatchMessage(ref Message message);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessage(nint hwnd, uint message, nuint wp, nint lp);
    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostThreadMessage(uint thread, uint message, nuint wp, nint lp);
    [LibraryImport("user32.dll")] private static partial void PostQuitMessage(int code);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll", EntryPoint = "UnregisterClassW", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnregisterClass(string cls, nint instance);
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool RegisterRawInputDevices(RawInputRegistration* devices, uint count, uint size);
    [LibraryImport("user32.dll", SetLastError = true)] private static partial uint GetRawInputData(nint rawInput, uint command, RawHeader* data, ref uint bytes, uint headerSize);
    [LibraryImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", SetLastError = true)] private static partial uint GetRawInputDeviceInfo(nint device, uint command, char* data, ref uint count);
}
