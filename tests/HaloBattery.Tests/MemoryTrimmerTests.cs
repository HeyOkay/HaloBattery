using HaloBattery.Core.Memory;
using HaloBattery.Tray.Lifecycle;

namespace HaloBattery.Tests;

public sealed class MemoryTrimmerTests
{
    private sealed class Operations : IMemoryTrimOperations
    {
        public readonly List<string> Calls = [];
        public Action? OnCollect;
        public MemorySample Measure() => new(100, 200);
        public void Collect() { Calls.Add("collect"); OnCollect?.Invoke(); }
        public void WaitForFinalizers() => Calls.Add("finalizers");
        public void EmptyWorkingSet() => Calls.Add("trim");
    }
    private sealed class Clock : TimeProvider
    {
        private readonly List<Timer> timers = [];
        public TimeSpan Now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(Timeout.InfiniteTimeSpan, period);
            var timer = new Timer(this, callback, state, Now + dueTime); timers.Add(timer); return timer;
        }
        public void Advance(TimeSpan amount)
        {
            Now += amount;
            foreach (var timer in timers.ToArray()) if (!timer.Disposed && timer.Due <= Now) timer.Fire();
        }
        public void FireDisposedCallbacks() { foreach (var timer in timers.ToArray()) timer.Fire(); }
        private sealed class Timer(Clock clock, TimerCallback callback, object? state, TimeSpan due) : ITimer
        {
            public TimeSpan Due = due; public bool Disposed;
            public void Fire() => callback(state);
            public bool Change(TimeSpan dueTime, TimeSpan period) { Due = clock.Now + dueTime; return true; }
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
    [Fact]
    public void ColdStartIsOneShotAndHasRequiredCollectionOrder()
    {
        var clock = new Clock(); var operations = new Operations();
        using var trimmer = new MemoryTrimmer(operations, clock);
        int completed = 0; trimmer.Completed += r => { Assert.True(r.Success); completed++; };
        trimmer.ColdStartCompleted(); clock.Advance(TimeSpan.FromSeconds(11)); Assert.Empty(operations.Calls);
        clock.Advance(TimeSpan.FromSeconds(1)); Assert.Equal(new[] { "collect", "finalizers", "collect", "trim" }, operations.Calls);
        trimmer.ColdStartCompleted(); clock.Advance(TimeSpan.FromDays(1)); Assert.Equal(1, completed);
        Assert.False(trimmer.HasPendingTrim);
    }
    [Fact]
    public void OpenCancelsAndLastCloseDebouncesWithNoPeriodicTimer()
    {
        var clock = new Clock(); var operations = new Operations();
        using var trimmer = new MemoryTrimmer(operations, clock);
        trimmer.ColdStartCompleted(); clock.Advance(TimeSpan.FromSeconds(10)); trimmer.SurfaceOpened("settings");
        clock.FireDisposedCallbacks(); Assert.Empty(operations.Calls);
        trimmer.SurfaceOpened("flyout"); trimmer.SurfaceClosed("settings"); Assert.False(trimmer.HasPendingTrim);
        trimmer.SurfaceClosed("flyout"); clock.Advance(TimeSpan.FromSeconds(11));
        trimmer.SurfaceOpened("flyout"); trimmer.SurfaceClosed("flyout");
        clock.Advance(TimeSpan.FromSeconds(1)); Assert.Empty(operations.Calls);
        clock.Advance(TimeSpan.FromSeconds(11)); Assert.Equal(4, operations.Calls.Count);
    }
    [Fact]
    public void DisposalAndLateCallbacksCannotTrim()
    {
        var clock = new Clock(); var operations = new Operations();
        var trimmer = new MemoryTrimmer(operations, clock); trimmer.ColdStartCompleted(); trimmer.Dispose();
        clock.FireDisposedCallbacks(); Assert.Empty(operations.Calls); Assert.False(trimmer.HasPendingTrim);
    }
    [Fact]
    public void StartupWithOpenUiDoesNotArmUntilWindowCloses()
    {
        var clock = new Clock(); var operations = new Operations();
        using var trimmer = new MemoryTrimmer(operations, clock);
        trimmer.SurfaceOpened("settings"); trimmer.ColdStartCompleted(); Assert.False(trimmer.HasPendingTrim);
        trimmer.SurfaceClosed("settings"); Assert.True(trimmer.HasPendingTrim);
        clock.Advance(TimeSpan.FromSeconds(12)); Assert.Equal(4, operations.Calls.Count);
    }
    [Fact]
    public void ReopeningDuringCollectionCancelsNativeTrimWithoutBlockingTheUi()
    {
        var clock = new Clock(); var operations = new Operations();
        using var trimmer = new MemoryTrimmer(operations, clock);
        operations.OnCollect = () => trimmer.SurfaceOpened("settings");
        MemoryTrimResult? result = null; trimmer.Completed += r => result = r;
        trimmer.ColdStartCompleted(); clock.Advance(TimeSpan.FromSeconds(12));
        Assert.Equal(new[] { "collect", "finalizers" }, operations.Calls);
        Assert.False(result!.Success); Assert.False(trimmer.HasPendingTrim);
    }
    [Fact]
    public void DeviceChangesDebounceWithoutStartingNativeWatcherInTests()
    {
        var clock = new Clock(); var changes = new List<LifecycleSignal>();
        using var events = new ModernLifecycleEvents(changes.Add, clock);
        // halo/device_events.py (#569): one refresh 1.2 s after the last device event.
        events.DeviceChanged(); clock.Advance(TimeSpan.FromMilliseconds(300)); events.DeviceChanged();
        clock.Advance(TimeSpan.FromMilliseconds(1199)); Assert.Empty(changes);
        clock.Advance(TimeSpan.FromMilliseconds(1)); Assert.Equal(LifecycleSignal.DevicesChanged, Assert.Single(changes));
        events.DeviceChanged(); events.Dispose(); clock.FireDisposedCallbacks(); Assert.Single(changes);
    }
}
