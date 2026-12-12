using HaloBattery.Tray.Lifecycle;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

/// <summary>
/// Port of tests/test_device_events.py (#569): device and power broadcasts without a window,
/// the mapping and the coalescing. The C# watcher uses cfgmgr32 registrations (AGENTS.md:
/// native ABI for lifecycle) instead of Python's private window class, so the Python
/// window-thread and private-prototype cases map to the registration list below.
/// </summary>
public sealed class DeviceEventsTests
{
    // ---- ClassifyTests
    [Fact]
    public void DeviceArrivalOrRemovalAsksForAPoll()
    {
        foreach (uint reason in new[] { DeviceEvents.DBT_DEVICEARRIVAL, DeviceEvents.DBT_DEVICEREMOVECOMPLETE, DeviceEvents.DBT_DEVNODES_CHANGED })
            Assert.Equal("device", DeviceEvents.Classify(DeviceEvents.WM_DEVICECHANGE, reason));
    }

    [Fact]
    public void ResumeAsksForAPoll()
    {
        foreach (uint reason in new[] { DeviceEvents.PBT_APMRESUMESUSPEND, DeviceEvents.PBT_APMRESUMEAUTOMATIC })
            Assert.Equal("resume", DeviceEvents.Classify(DeviceEvents.WM_POWERBROADCAST, reason));
    }

    [Fact]
    public void SuspendAndUnrelatedMessagesAreIgnored()
    {
        Assert.Null(DeviceEvents.Classify(DeviceEvents.WM_POWERBROADCAST, DeviceEvents.PBT_APMSUSPEND));
        Assert.Null(DeviceEvents.Classify(DeviceEvents.WM_DEVICECHANGE, 0x0001)); // DBT_CONFIGCHANGED
        Assert.Null(DeviceEvents.Classify(0x0400, DeviceEvents.DBT_DEVICEARRIVAL)); // a private message
    }

    // ---- DebounceTests
    [Fact]
    public void StormOfDeviceMessagesPollsOnce()
    {
        var clock = new ManualClock(); var seen = new List<LifecycleSignal>();
        using var events = new ModernLifecycleEvents(seen.Add, clock);
        for (int i = 0; i < 6; i++) events.DeviceChanged();
        clock.Advance(TimeSpan.FromSeconds(1.19)); Assert.Empty(seen);
        clock.Advance(TimeSpan.FromSeconds(0.01));
        Assert.Equal(LifecycleSignal.DevicesChanged, Assert.Single(seen));
        clock.Advance(TimeSpan.FromSeconds(10)); // a second callback would land here
        Assert.Single(seen);
        Assert.Equal("device", events.LastDeviceEventReason);
    }

    [Fact]
    public void ResumeTakesOverAPendingDeviceMessage()
    {
        var clock = new ManualClock(); var seen = new List<LifecycleSignal>();
        using var events = new ModernLifecycleEvents(seen.Add, clock);
        events.DeviceChanged(); events.Resumed();
        clock.Advance(TimeSpan.FromSeconds(2.9)); Assert.Empty(seen); // 3 s after a resume, not 1.2 s
        events.DeviceChanged(); // the device messages a resume produces keep the resume reason
        clock.Advance(TimeSpan.FromSeconds(2.9)); Assert.Empty(seen);
        clock.Advance(TimeSpan.FromSeconds(0.1));
        Assert.Equal(LifecycleSignal.DevicesChanged, Assert.Single(seen));
        Assert.Equal("resume", events.LastDeviceEventReason);
        clock.Advance(TimeSpan.FromSeconds(10)); Assert.Single(seen);
    }

    [Fact]
    public void StopDropsThePendingCallback()
    {
        var clock = new ManualClock(); var seen = new List<LifecycleSignal>();
        var events = new ModernLifecycleEvents(seen.Add, clock);
        events.DeviceChanged(); events.Dispose();
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Empty(seen);
        Assert.Equal("", events.LastDeviceEventReason);
    }

    [Fact]
    public void PlatformResumeIsPublishedAtOnceAndPollsAgainWhenDevicesAnswer()
    {
        var clock = new ManualClock(); var seen = new List<LifecycleSignal>();
        Action<LifecycleSignal>? platform = null;
        using var events = new ModernLifecycleEvents(seen.Add, clock, sink => { platform = sink; return new Nothing(); });
        events.Start();
        platform!(LifecycleSignal.Resume);
        Assert.Equal(new[] { LifecycleSignal.Resume }, seen);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(new[] { LifecycleSignal.Resume, LifecycleSignal.DevicesChanged }, seen);
    }

    [Fact]
    public void DeviceEventWakesThePollLoop()
    {
        // halo_battery.pyw _on_device_change: the coalesced event is a refresh request.
        Assert.Equal(TrayLifecycleAction.DevicesChanged, new TrayLifecycle(0).Signal(LifecycleSignal.DevicesChanged));
    }

    // ---- InterfaceTests
    [Fact]
    public void TheBluetoothRadioGuidIsTheOneWindowsUses()
    {
        // GUID_BTHPORT_DEVICE_INTERFACE in bthdef.h, the class Windows registers under the
        // DeviceClasses key for every Bluetooth radio
        Assert.Contains(new Guid("{0850302A-B344-4FDA-9BE9-90576B8D46F0}"), DeviceEvents.Interfaces);
        Assert.Equal(new[] { new Guid("{4D1E55B2-F16F-11CF-88CB-001111000030}"), new Guid("{A5DCBF10-6530-11D2-901F-00C04FB951ED}"),
            new Guid("{0850302A-B344-4FDA-9BE9-90576B8D46F0}") }, DeviceEvents.Interfaces);
    }

    [Fact]
    public void EveryInterfaceClassRegistersAndIsReleased()
    {
        // The registrations replace Python's window class: they must be accepted and released.
        int changes = 0;
        var notifications = new CfgMgrDeviceNotifications(DeviceEvents.Interfaces, () => Interlocked.Increment(ref changes));
        notifications.Dispose(); notifications.Dispose();
    }

    private sealed class Nothing : IDisposable { public void Dispose() { } }

    private sealed class ManualClock : TimeProvider
    {
        private readonly List<ManualTimer> timers = [];
        private TimeSpan now;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state, now + dueTime); timers.Add(timer); return timer;
        }
        public void Advance(TimeSpan amount)
        {
            now += amount;
            foreach (var timer in timers.ToArray()) if (!timer.Disposed && timer.Due <= now) timer.Fire();
        }
        private sealed class ManualTimer(TimerCallback callback, object? state, TimeSpan due) : ITimer
        {
            public TimeSpan Due { get; private set; } = due;
            public bool Disposed { get; private set; }
            public void Fire() { Disposed = true; callback(state); }
            public bool Change(TimeSpan dueTime, TimeSpan period) => false;
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
