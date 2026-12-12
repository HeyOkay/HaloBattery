using HaloBattery.Tray.Lifecycle;

namespace HaloBattery.Tests;

public sealed class NativeLifecycleBoundaryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProductionAssembliesDoNotReferenceManagedWinRtOrWinUi(bool tray)
    {
        var assembly = tray ? typeof(ModernLifecycleEvents).Assembly : typeof(HaloBattery.Core.Transport.WindowsGamingInputBattery).Assembly;
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(), reference =>
            reference.Name == "WinRT.Runtime" || reference.Name == "Microsoft.Windows.SDK.NET"
            || reference.Name!.StartsWith("Microsoft.UI.", StringComparison.Ordinal)
            || reference.Name.StartsWith("Microsoft.WindowsAppSDK", StringComparison.Ordinal));
    }

    private sealed class Subscription(Action? disposing = null) : IDisposable
    {
        public int Disposals;
        public void Dispose() { Disposals++; disposing?.Invoke(); }
    }

    [Fact]
    public void StartOwnsExactlyOneSubscriptionAndIgnoresLateCallbacks()
    {
        Action<LifecycleSignal>? callback = null;
        var subscription = new Subscription(); int starts = 0;
        var signals = new List<LifecycleSignal>();
        var lifecycle = new ModernLifecycleEvents(signals.Add, null, sink =>
        { callback = sink; starts++; return subscription; });
        lifecycle.Start(); lifecycle.Start();
        callback!(LifecycleSignal.ThemeChanged); callback(LifecycleSignal.Suspend); callback(LifecycleSignal.Resume);
        Assert.Equal(new[] { LifecycleSignal.ThemeChanged, LifecycleSignal.Suspend, LifecycleSignal.Resume }, signals);
        lifecycle.Dispose(); lifecycle.Dispose();
        callback(LifecycleSignal.ThemeChanged); callback(LifecycleSignal.DevicesChanged);
        Assert.Equal(3, signals.Count); Assert.Equal(1, starts); Assert.Equal(1, subscription.Disposals);
        Assert.Throws<ObjectDisposedException>(lifecycle.Start);
    }

    [Fact]
    public void FailedStartCanRetryWithoutLeakingTheAcceptedSubscription()
    {
        int attempts = 0; var subscription = new Subscription();
        using var lifecycle = new ModernLifecycleEvents(_ => { }, null, _ =>
        { if (++attempts == 1) throw new IOException(); return subscription; });
        Assert.Throws<IOException>(lifecycle.Start); lifecycle.Start(); lifecycle.Start();
        Assert.Equal(2, attempts);
        lifecycle.Dispose(); Assert.Equal(1, subscription.Disposals);
    }

    [Fact]
    public async Task DisposalRacingRegistrationRetiresTheLateSubscription()
    {
        using var entered = new ManualResetEventSlim(); using var resume = new ManualResetEventSlim();
        var subscription = new Subscription();
        var lifecycle = new ModernLifecycleEvents(_ => { }, null, _ =>
        { entered.Set(); Assert.True(resume.Wait(TimeSpan.FromSeconds(5))); return subscription; });
        Task starting = Task.Run(lifecycle.Start);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        lifecycle.Dispose(); resume.Set(); await starting;
        Assert.Equal(1, subscription.Disposals);
    }

    [Fact]
    public async Task UnsubscribeCanDrainAConcurrentCallbackWithoutHoldingTheLifecycleGate()
    {
        Action<LifecycleSignal>? callback = null;
        var subscription = new Subscription(() =>
        {
            // Models CM_Unregister_Notification waiting for an in-flight callback.
            Assert.True(Task.Run(() => callback!(LifecycleSignal.DevicesChanged)).Wait(TimeSpan.FromSeconds(5)));
        });
        var lifecycle = new ModernLifecycleEvents(_ => { }, null, sink => { callback = sink; return subscription; });
        lifecycle.Start(); await Task.Run(lifecycle.Dispose);
        Assert.Equal(1, subscription.Disposals);
    }

    [Fact]
    public void ObserverFailureCannotEscapeTheSystemSubscriptionCallback()
    {
        Action<LifecycleSignal>? callback = null;
        using var lifecycle = new ModernLifecycleEvents(_ => throw new IOException(), null,
            sink => { callback = sink; return new Subscription(); });
        var errors = new List<Exception>(); lifecycle.Error += errors.Add;
        lifecycle.Start(); callback!(LifecycleSignal.ThemeChanged);
        Assert.IsType<IOException>(Assert.Single(errors));
    }
}
