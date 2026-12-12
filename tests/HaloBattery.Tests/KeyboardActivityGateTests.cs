using HaloBattery.Core.Providers.Vendors;
using System.Runtime.InteropServices;

namespace HaloBattery.Tests;

public sealed class KeyboardActivityGateTests
{
    [Fact]
    public void PathNormalizationMatchesInstanceNotInterfaceGuidOrCase()
    {
        double now = 100; using var gate = new KeyboardActivityGate(() => now, new Listener());
        gate.Configure(new[] { @"\\?\hid#vid_3837&pid_3033#instance-a#{hid-guid}\kbd" });
        gate.Observe(1, @"\\?\HID#VID_3837&PID_3033#instance-b#{keyboard-guid}"); Assert.False(gate.Active());
        gate.Observe(0, @"\\?\hid#vid_3837&pid_3033#instance-a#{keyboard-guid}"); Assert.False(gate.Active());
        gate.Observe(2, @"\\?\hid#vid_3837&pid_3033#instance-a#{keyboard-guid}"); Assert.False(gate.Active());
        gate.Observe(1, @"\\?\HID#VID_3837&PID_3033#instance-a#{keyboard-guid}"); Assert.True(gate.Active());
        Assert.Equal(100, gate.LastActivity); Assert.Equal(130, gate.NextWake);
    }
    [Fact]
    public void ActiveWindowClockReversalWakeFloorAndFreshHoldMatchSource()
    {
        double now = 0; using var gate = new KeyboardActivityGate(() => now, new Listener()); gate.Configure(new[] { "keys" }); int wakes = 0; gate.Wake += () => wakes++;
        gate.Observe(1, "keys"); Assert.Equal(1, wakes); now = 9.999; Assert.True(gate.Active()); now = 10; Assert.False(gate.Active());
        now = -1; Assert.False(gate.Active()); now = 29.999; gate.Observe(1, "keys"); Assert.Equal(1, wakes);
        now = 30; gate.Observe(1, "keys"); Assert.Equal(2, wakes); now = 100; gate.Hold(300);
        now = 399.999; gate.Observe(1, "keys"); Assert.True(gate.Active()); Assert.Equal(2, wakes);
        now = 400; gate.Observe(1, "keys"); Assert.Equal(3, wakes);
        gate.Configure(new[] { "KEYS" }); Assert.Equal(400, gate.LastActivity);
        gate.Configure(new[] { "other" }); Assert.Null(gate.LastActivity); Assert.Null(gate.NextWake);
    }
    [Fact]
    public void ConstructionIsLazyAndCloseIsRestartableWithoutResettingActivity()
    {
        var listener = new Listener(); var gate = new KeyboardActivityGate(() => 10, listener);
        Assert.Equal(0, listener.Starts); gate.Configure(new[] { "keys" }); Assert.True(gate.Start());
        listener.Callback!(1, "keys"); Assert.True(gate.Active()); gate.Close(); Assert.Equal(1, listener.Closes);
        Assert.True(gate.Active()); Assert.True(gate.Start()); Assert.Equal(2, listener.Starts);
        gate.Dispose(); Assert.Equal(1, listener.Disposals); gate.Dispose(); Assert.Equal(1, listener.Disposals);
        Assert.Throws<ObjectDisposedException>(() => gate.Start()); Assert.False(gate.Active());
        gate.Observe(1, "keys"); Assert.Equal(10, gate.LastActivity);
    }
    [Fact]
    public void CancelledStartNeverCreatesListener()
    {
        var listener = new Listener(); using var gate = new KeyboardActivityGate(listener: listener);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => gate.Start(cancel.Token)); Assert.Equal(0, listener.Starts);
    }
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 2)]
    public void NonKeyboardOrInvalidHeaderNeverLooksUpADeviceOrEmitsActivity(bool valid, int kind)
    {
        var api = new Headers { Valid = valid, Kind = (uint)kind }; var reader = new KeyboardRawInputHeaderReader(api); int events = 0;
        Assert.False(reader.Dispatch(7, (_, _) => events++)); Assert.Equal(0x10000005u, api.ReadCommand);
        Assert.Equal(0, api.DeviceReads); Assert.Equal(0, events);
    }
    [Fact]
    public void HeaderOnlyReaderRequestsOnlyHeaderThenNameWithoutAnyPayloadApi()
    {
        var api = new Headers { Valid = true, Kind = 1 }; var reader = new KeyboardRawInputHeaderReader(api); var observed = new List<(int, string)>();
        Assert.True(reader.Dispatch(7, (kind, path) => observed.Add((kind, path))));
        Assert.Equal(0x10000005u, api.ReadCommand); Assert.Equal(0x20000007u, api.NameCommand); Assert.Equal(99, api.NameDevice);
        Assert.Equal((1, "keys"), Assert.Single(observed));
    }
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void UnavailableDeviceNameDoesNotEnableAnyKeyboard(string? name)
    {
        var api = new Headers { Valid = true, Kind = 1, Name = name }; int events = 0;
        Assert.False(new KeyboardRawInputHeaderReader(api).Dispatch(7, (_, _) => events++)); Assert.Equal(0, events);
    }
    private sealed class Listener : IKeyboardActivityListener
    {
        public int Starts, Closes, Disposals; public Action<int, string>? Callback;
        public bool Start(Action<int, string> observe, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Starts++; Callback = observe; return true; }
        public void Close() => Closes++;
        public void Dispose() => Disposals++;
    }
    private sealed class Headers : IKeyboardRawInputHeaderApi
    {
        public bool Valid; public uint Kind, ReadCommand, NameCommand; public nint NameDevice; public int DeviceReads; public string? Name = "keys";
        public bool ReadHeader(nint input, uint command, out KeyboardRawInputHeader header) { Assert.Equal(7, input); ReadCommand = command; header = new(Kind, 99); return Valid; }
        public string? DeviceName(nint device, uint command) { DeviceReads++; NameDevice = device; NameCommand = command; return Name; }
    }
}

/// <summary>Actual OS registration/window cleanup, with no keyboard simulation, HID
/// enumeration, device report or dependency on attached hardware.</summary>
public sealed class KeyboardActivityNativeLifecycleTests
{
    [Fact]
    public void MessageOnlyWindowAndNativeThreadAreRetiredOnCloseAndCancellation()
    {
        using var listener = new Win32KeyboardActivityListener();
        using var cancel = new CancellationTokenSource();
        Assert.True(listener.Start((_, _) => { }, cancel.Token), listener.LastError);
        Assert.True(listener.IsRunning); Assert.NotEqual(0, listener.WindowHandle); Assert.NotEqual(0, listener.NativeThreadId);
        Assert.False(IsWindowVisible(listener.WindowHandle)); Assert.True(IsMessageOnly(listener.WindowHandle));
        using (var competing = new Win32KeyboardActivityListener())
        {
            Assert.False(competing.Start((_, _) => { })); Assert.True(listener.IsRunning);
            Assert.Equal(0, competing.WindowHandle); Assert.Equal(0, competing.NativeThreadId);
        }
        listener.Close(); Assert.False(listener.IsRunning); Assert.Equal(0, listener.WindowHandle); Assert.Equal(0, listener.NativeThreadId);
        Assert.True(listener.Start((_, _) => { }, cancel.Token), listener.LastError);
        cancel.Cancel(); listener.Close();
        Assert.False(listener.IsRunning); Assert.Equal(0, listener.WindowHandle); Assert.Equal(0, listener.NativeThreadId);
        using var successor = new Win32KeyboardActivityListener();
        Assert.True(successor.Start((_, _) => { }), successor.LastError);
        successor.Close(); Assert.Equal(0, successor.WindowHandle); Assert.Equal(0, successor.NativeThreadId);
    }
    [Fact]
    public async Task ConcurrentCancellationAndDisposalCannotLeaveAListenerOrCallbackLease()
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            using var cancel = new CancellationTokenSource(); var listener = new Win32KeyboardActivityListener();
            Assert.True(listener.Start((_, _) => { }, cancel.Token), listener.LastError);
            await Task.WhenAll(Task.Run(() => cancel.Cancel()), Task.Run(() => listener.Dispose())).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(listener.IsRunning); Assert.Equal(0, listener.WindowHandle); Assert.Equal(0, listener.NativeThreadId);
            listener.Dispose();
        }
    }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    private static bool IsMessageOnly(nint window)
    {
        // Documented message-only enumeration, not an assumption about the
        // numeric HWND that GetParent returns for the system message root.
        nint previous = 0;
        for (int count = 0; count < 4096; count++)
        {
            previous = FindWindowEx(-3, previous, 0, 0);
            if (previous == window) return true;
            if (previous == 0) return false;
        }
        return false;
    }
    [DllImport("user32.dll", EntryPoint = "FindWindowExW")] private static extern nint FindWindowEx(nint parent, nint after, nint cls, nint name);
}
