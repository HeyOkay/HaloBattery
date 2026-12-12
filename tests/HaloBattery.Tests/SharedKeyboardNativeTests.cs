using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.KeyboardReceiversTestWire;

namespace HaloBattery.Tests;

[CollectionDefinition("SharedKeyboardNative", DisableParallelization = true)]
public sealed class SharedKeyboardNativeCollection;

// Actual message-only OS lifecycle. No physical input, key simulation, HID data handles or network.
[Collection("SharedKeyboardNative")]
public sealed class SharedKeyboardNativeTests
{
    [Fact]
    public void DefaultGatesShareOneProcessRegistrationAndCancellationOfOneKeepsTheOtherRunning()
    {
        using var a = new KeyboardActivityGate(); using var b = new KeyboardActivityGate(); using var cancel = new CancellationTokenSource(); a.Configure(new[] { "fixture-mchose" }); b.Configure(new[] { "fixture-atk" });
        Assert.Equal(0, SharedKeyboardActivityHub.Default.ActiveLeaseCount); Assert.True(a.Start(cancel.Token)); Assert.True(b.Start()); Assert.Equal(2, SharedKeyboardActivityHub.Default.ActiveLeaseCount); Assert.True(SharedKeyboardActivityHub.Default.IsRunning);
        cancel.Cancel(); a.Close(); Assert.Equal(1, SharedKeyboardActivityHub.Default.ActiveLeaseCount); Assert.True(SharedKeyboardActivityHub.Default.IsRunning); b.Close(); Assert.Equal(0, SharedKeyboardActivityHub.Default.ActiveLeaseCount); Assert.False(SharedKeyboardActivityHub.Default.IsRunning);
    }
    [Fact]
    public async Task MchoseAndAtkWatchLeasesCoexistOnOneActualNativeWindowAndReleaseIndependently()
    {
        var native = new Win32KeyboardActivityListener(); using var hub = new SharedKeyboardActivityHub(() => native); using var mchoseGate = new KeyboardActivityGate(listener: hub.CreateListener()); using var atkGate = new KeyboardActivityGate(listener: hub.CreateListener());
        var m = Info(0x3837, 0x3033, "m", 1, 0); var a = Atk(); var keys = a with { Path = "atk-keys"u8.ToArray(), UsagePage = 1, Usage = 6 }; var mt = new KeyboardTransactionsTransport([Enum(0x3837, m)]); var at = new KeyboardTransactionsTransport([Enum(0x320f, a, keys)]);
        using var mchose = new MchoseK99Provider(mt, mt.Clock, mchoseGate); using var atk = new AtkKeyboardProvider(at, at.Clock, atkGate); using var mc = new CancellationTokenSource(); using var ac = new CancellationTokenSource();
        var mReady = new TaskCompletionSource<BackgroundDeviceUpdate>(TaskCreationOptions.RunContinuationsAsynchronously); var aReady = new TaskCompletionSource<BackgroundDeviceUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mw = mchose.WatchAsync(update => mReady.TrySetResult(update), mc.Token); var aw = atk.WatchAsync(update => aReady.TrySetResult(update), ac.Token);
        try
        {
            var mu = await mReady.Task.WaitAsync(TimeSpan.FromSeconds(4)); var au = await aReady.Task.WaitAsync(TimeSpan.FromSeconds(4)); Assert.True(Assert.Single(mu.Statuses).PollingPaused); Assert.True(Assert.Single(au.Statuses).PollingPaused); Assert.Empty(mu.FreshKeys); Assert.Empty(au.FreshKeys);
            Assert.Equal(2, hub.ActiveLeaseCount); Assert.True(native.IsRunning, native.LastError); Assert.NotEqual(0, native.WindowHandle); Assert.NotEqual(0, native.NativeThreadId); var window = native.WindowHandle;
            mc.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mw); Assert.Equal(1, hub.ActiveLeaseCount); Assert.True(native.IsRunning); Assert.Equal(window, native.WindowHandle); Assert.True(Assert.Single(await atk.PollAsync()).PollingPaused);
            ac.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => aw); Assert.False(native.IsRunning); Assert.Equal(0, native.WindowHandle); Assert.Equal(0, native.NativeThreadId); Assert.Equal(0, hub.ActiveLeaseCount); mt.Complete(); at.Complete();
        }
        finally { mc.Cancel(); ac.Cancel(); try { await mw; } catch (OperationCanceledException) { } try { await aw; } catch (OperationCanceledException) { } }
    }
}
