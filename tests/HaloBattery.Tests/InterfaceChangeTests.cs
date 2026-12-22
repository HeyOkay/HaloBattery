using System.Text;
using HaloBattery.Tray.Lifecycle;

namespace HaloBattery.Tests;

public sealed class InterfaceChangeTests
{
    private static byte[] Payload(Guid type, string path)
    {
        byte[] link = Encoding.Unicode.GetBytes(path + '\0');
        byte[] data = new byte[24 + link.Length];
        type.TryWriteBytes(data.AsSpan(8, 16));
        link.CopyTo(data, 24);
        return data;
    }

    [Fact]
    public void ReadsUsbArrivalAndHidCollectionRemovalWithinTheCallbackBuffer()
    {
        var usb = Payload(DeviceEvents.Usb, @"\\?\USB#VID_046D&PID_C539#receiver");
        var hid = Payload(DeviceEvents.Hid, @"\\?\hid#vid_046d&pid_c539&mi_02&col01#collection");
        Assert.Equal(new DeviceInterfaceChange(0x046d, 0xc539, true, false), DeviceInterfaceChange.Parse(0, usb));
        Assert.Equal(new DeviceInterfaceChange(0x046d, 0xc539, false, true), DeviceInterfaceChange.Parse(1, hid));
    }

    [Fact]
    public void InvalidOrNonInterfacePayloadCannotIdentifyAPollTarget()
    {
        const string path = @"\\?\USB#VID_046D&PID_C539#receiver";
        byte[] data = Payload(DeviceEvents.Usb, path);
        for (int length = 0; length < data.Length; length++)
            Assert.Null(DeviceInterfaceChange.Parse(0, data.AsSpan(0, length)));
        Assert.Null(DeviceInterfaceChange.Parse(2, data));
        Assert.Null(DeviceInterfaceChange.Parse(0, Payload(DeviceEvents.BthPort, path)));
        data[0] = 1;
        Assert.Null(DeviceInterfaceChange.Parse(0, data));
        foreach (string malformed in new[] { "VID_046D&PID_C5390", "VID_046D&PID_Z539", "VID_046&PID_C539", "other#VID_046D&PID_C539" })
            Assert.Null(DeviceInterfaceChange.Parse(0, Payload(DeviceEvents.Hid, @"\\?\HID#" + malformed + "#instance")));
    }

    private static readonly DeviceInterfaceChange Receiver = new(0x046d, 0xc539, true, true);
    private static readonly DeviceInterfaceChange Controller = new(0x2dc8, 0x310a, false, false);

    [Fact]
    public void DockBatchKeepsEachTargetAndItsLastDirectionAndAbsorbsWindowBroadcasts()
    {
        var clock = new Clock();
        List<LifecycleSignal> signals = [];
        List<IReadOnlyList<DeviceInterfaceChange>> batches = [];
        using var events = new ModernLifecycleEvents(signals.Add, clock);
        events.InterfacesChanged += batches.Add;
        events.DeviceChanged();
        events.InterfaceChanged(Receiver with { Arrived = false });
        events.InterfaceChanged(Controller);
        clock.Advance(200);
        events.InterfaceChanged(Receiver with { IsHid = false });
        events.DeviceChanged();
        clock.Advance(249);
        Assert.Empty(batches);
        clock.Advance(1);
        var batch = Assert.Single(batches);
        Assert.Equal(2, batch.Count);
        Assert.Contains(Receiver, batch);
        Assert.Contains(Controller, batch);
        Assert.Equal(DeviceEvents.Device, events.LastDeviceEventReason);
        events.DeviceChanged();
        clock.Advance(1500);
        Assert.Empty(signals);
        Assert.Single(batches);

        // A later, unaccompanied window broadcast still works without CM.
        events.DeviceChanged();
        clock.Advance(1200);
        Assert.Equal(LifecycleSignal.DevicesChanged, Assert.Single(signals));
    }

    [Fact]
    public void BluetoothOrUnknownInterfaceStillGetsItsScanDuringAKnownBurst()
    {
        var clock = new Clock();
        List<LifecycleSignal> signals = [];
        List<IReadOnlyList<DeviceInterfaceChange>> batches = [];
        using var events = new ModernLifecycleEvents(signals.Add, clock);
        events.InterfacesChanged += batches.Add;
        events.InterfaceChanged(null);
        events.InterfaceChanged(Receiver);
        clock.Advance(250);
        Assert.Equal(Receiver, Assert.Single(Assert.Single(batches)));
        Assert.Empty(signals);
        clock.Advance(950);
        Assert.Equal(LifecycleSignal.DevicesChanged, Assert.Single(signals));
    }

    [Fact]
    public void ResumeSupersedesInterfaceBurstAndDisposalInvalidatesQueuedCallbacks()
    {
        var clock = new Clock();
        List<LifecycleSignal> signals = [];
        List<IReadOnlyList<DeviceInterfaceChange>> batches = [];
        using var events = new ModernLifecycleEvents(signals.Add, clock);
        events.InterfacesChanged += batches.Add;
        events.InterfaceChanged(Controller);
        events.Resumed();
        clock.Advance(400);
        events.InterfaceChanged(Receiver);
        clock.Advance(2999);
        Assert.Empty(signals);
        clock.Advance(1);
        Assert.Equal(LifecycleSignal.DevicesChanged, Assert.Single(signals));
        Assert.Equal(DeviceEvents.Resume, events.LastDeviceEventReason);
        events.InterfaceChanged(Receiver);
        events.Dispose();
        clock.Advance(5000);
        Assert.Empty(batches);
        Assert.Single(signals);
    }

    // Fire even retired timers to simulate callbacks queued before Dispose.
    private sealed class Clock : TimeProvider
    {
        private long now;
        private readonly List<Timer> timers = [];
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => now;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddMilliseconds(now);
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(now + (long)dueTime.TotalMilliseconds, () => callback(state));
            timers.Add(timer);
            return timer;
        }
        public void Advance(long milliseconds)
        {
            now += milliseconds;
            foreach (var timer in timers.Where(timer => timer.Due <= now).ToArray())
            {
                timers.Remove(timer);
                timer.Fire();
            }
        }
        private sealed record Timer(long Due, Action Fire) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => false;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
