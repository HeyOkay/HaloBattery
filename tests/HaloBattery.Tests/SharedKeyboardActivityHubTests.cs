using System.Collections.Concurrent;
using HaloBattery.Core.Providers.Vendors;
using Xunit;

namespace HaloBattery.Tests;

public sealed class SharedKeyboardActivityHubTests
{
    [Fact]
    public void HubConstructionAndInactiveClientsAreLazyAndTwoGatesKeepIndependentPaths()
    {
        var native = new HeaderListener(); int factories = 0; using var hub = new SharedKeyboardActivityHub(() => { factories++; return native; }); using var a = new KeyboardActivityGate(() => 1, hub.CreateListener()); using var b = new KeyboardActivityGate(() => 1, hub.CreateListener());
        Assert.Equal(0, factories); a.Configure(new[] { "mchose" }); b.Configure(new[] { "atk" }); Assert.True(a.Start()); Assert.True(b.Start()); Assert.Equal(1, factories); Assert.Equal(1, native.Starts); Assert.Equal(2, hub.ActiveLeaseCount);
        native.Emit(1, "atk"); Assert.False(a.Active()); Assert.True(b.Active()); native.Emit(1, "mchose"); Assert.True(a.Active()); a.Close(); Assert.Equal(0, native.Closes); Assert.True(hub.IsRunning); b.Close(); Assert.Equal(1, native.Closes); Assert.Equal(1, native.Disposals); Assert.False(hub.IsRunning);
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public void CancellingClosingOrDisposingOneLeaseDoesNotStopTheOther(int release)
    {
        var native = new HeaderListener(); using var hub = new SharedKeyboardActivityHub(() => native); using var a = hub.CreateListener(); using var b = hub.CreateListener(); using var cancel = new CancellationTokenSource(); int seen = 0;
        Assert.True(a.Start((_, _) => { }, cancel.Token)); Assert.True(b.Start((_, _) => seen++)); if (release == 0) cancel.Cancel(); else if (release == 1) a.Close(); else a.Dispose();
        Assert.Equal(1, hub.ActiveLeaseCount); Assert.Equal(0, native.Closes); native.Emit(1, "path"); Assert.Equal(1, seen); b.Close(); Assert.Equal(1, native.Closes); Assert.Equal(1, native.Disposals); Assert.Equal(0, hub.ActiveLeaseCount);
    }
    [Fact]
    public void OldCancellationCannotRetireReopenedGenerationAndOldEpochCannotDeliverNewCallbacks()
    {
        var natives = new List<HeaderListener>(); using var hub = new SharedKeyboardActivityHub(() => { var n = new HeaderListener(); natives.Add(n); return n; }); using var c = hub.CreateListener(); using var old = new CancellationTokenSource(); using var current = new CancellationTokenSource(); int seen = 0;
        Assert.True(c.Start((_, _) => seen += 1, old.Token)); c.Close(); Assert.True(c.Start((_, _) => seen += 10, current.Token)); old.Cancel(); Assert.True(hub.IsRunning); natives[0].Emit(1, "old"); Assert.Equal(0, seen); natives[1].Emit(1, "new"); Assert.Equal(10, seen); current.Cancel(); Assert.False(hub.IsRunning); Assert.Equal(2, natives.Count);
    }
    [Fact]
    public async Task ConcurrentDistinctStartsShareExactlyOneNativeOwnerAndLastConcurrentCloseRetiresIt()
    {
        var native = new HeaderListener(); using var hub = new SharedKeyboardActivityHub(() => native); var clients = Enumerable.Range(0, 12).Select(_ => hub.CreateListener()).ToArray();
        try { var starts = await Task.WhenAll(clients.Select(c => Task.Run(() => c.Start((_, _) => { })))).WaitAsync(TimeSpan.FromSeconds(4)); Assert.All(starts, value => Assert.True(value)); Assert.Equal(1, native.Starts); Assert.Equal(12, hub.ActiveLeaseCount); await Task.WhenAll(clients.Select(c => Task.Run(c.Close))).WaitAsync(TimeSpan.FromSeconds(4)); Assert.Equal(1, native.Closes); Assert.Equal(1, native.Disposals); }
        finally { foreach (var client in clients) client.Dispose(); }
    }
    [Fact]
    public async Task ConcurrentStartsOnOneClientCannotLeaveAnUnownedExtraLease()
    {
        var epochs = new ConcurrentBag<HeaderListener>(); using var hub = new SharedKeyboardActivityHub(() => { var n = new HeaderListener(); epochs.Add(n); return n; }); using var c = hub.CreateListener(); await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => c.Start((_, _) => { })))).WaitAsync(TimeSpan.FromSeconds(4)); Assert.Equal(1, hub.ActiveLeaseCount); Assert.Equal(epochs.Count - 1, epochs.Sum(n => n.Closes)); c.Close(); Assert.Equal(epochs.Count, epochs.Sum(n => n.Closes)); Assert.Equal(epochs.Count, epochs.Sum(n => n.Disposals)); Assert.False(hub.IsRunning);
    }
    [Fact]
    public async Task ReentrantCloseInsideHeaderCallbackNeverJoinsItsOwnNativePump()
    {
        var native = new HeaderListener(); using var hub = new SharedKeyboardActivityHub(() => native); using var c = hub.CreateListener(); Assert.True(c.Start((_, _) => c.Close()));
        await Task.Run(() => native.Emit(1, "keys")).WaitAsync(TimeSpan.FromSeconds(3)); hub.Dispose(); c.Close(); Assert.Equal(0, hub.ActiveLeaseCount); Assert.Equal(1, native.Closes); Assert.Equal(1, native.Disposals);
    }
    [Fact]
    public async Task LiveCallbackCanOpenAnotherLeaseAndOneThrowingSubscriberCannotSuppressOthers()
    {
        var native = new HeaderListener(); using var hub = new SharedKeyboardActivityHub(() => native); using var first = hub.CreateListener(); using var next = hub.CreateListener(); int calls = 0;
        Assert.True(first.Start((_, _) => { Assert.True(next.Start((_, _) => calls++)); throw new IOException("subscriber failed"); })); await Task.Run(() => native.Emit(1, "a")).WaitAsync(TimeSpan.FromSeconds(3)); Assert.Equal(2, hub.ActiveLeaseCount); native.Emit(1, "b"); Assert.Equal(1, calls); Assert.Equal(1, native.Starts);
    }
    [Fact]
    public async Task CallbackDuringUnderlyingStartupCannotWaitForItsOwnEpochReadySignal()
    {
        var native = new HeaderListener { EmitDuringStart = true }; using var hub = new SharedKeyboardActivityHub(() => native); using var first = hub.CreateListener(); using var second = hub.CreateListener(); bool? nested = null;
        Assert.True(await Task.Run(() => first.Start((_, _) => nested = second.Start((_, _) => { }))).WaitAsync(TimeSpan.FromSeconds(3))); Assert.False(nested); Assert.Equal(1, hub.ActiveLeaseCount); Assert.True(second.Start((_, _) => { })); Assert.Equal(2, hub.ActiveLeaseCount);
    }
    [Fact]
    public void FailedEpochIsRetiredAndLaterStartUsesNewNativeGeneration()
    {
        int generations = 0; var natives = new List<HeaderListener>(); using var hub = new SharedKeyboardActivityHub(() => { var n = new HeaderListener { StartResult = ++generations > 1 }; natives.Add(n); return n; }); using var c = hub.CreateListener();
        Assert.False(c.Start((_, _) => { })); Assert.Equal(1, natives[0].Closes); Assert.Equal(1, natives[0].Disposals); Assert.True(c.Start((_, _) => { })); Assert.Equal(2, generations); Assert.True(hub.IsRunning);
    }
    [Fact]
    public void PreCancelledAndDisposedClientsNeverAcquireNativeRegistration()
    {
        int factories = 0; using var hub = new SharedKeyboardActivityHub(() => { factories++; return new HeaderListener(); }); using var c = hub.CreateListener(); using var token = new CancellationTokenSource(); token.Cancel(); Assert.ThrowsAny<OperationCanceledException>(() => c.Start((_, _) => { }, token.Token)); c.Dispose(); Assert.Throws<ObjectDisposedException>(() => c.Start((_, _) => { })); Assert.Equal(0, factories);
    }
    [Fact]
    public void HeaderOnlyReaderCanFanOutWithoutReadingAnyKeyPayload()
    {
        var native = new HeaderListener(); using var hub = new SharedKeyboardActivityHub(() => native); using var a = new KeyboardActivityGate(() => 0, hub.CreateListener()); using var b = new KeyboardActivityGate(() => 0, hub.CreateListener()); a.Configure(new[] { "a" }); b.Configure(new[] { "b" }); a.Start(); b.Start(); var api = new Headers(); var reader = new KeyboardRawInputHeaderReader(api);
        Assert.True(reader.Dispatch(7, native.Emit)); Assert.True(a.Active()); Assert.False(b.Active()); Assert.Equal(new uint[] { 0x10000005, 0x20000007 }, api.Commands); Assert.Equal(2, api.Commands.Count);
    }
    [Fact]
    public async Task CancellationWhileNativeEpochIsStartingRetiresItBeforeReopen()
    {
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim(); var firstNative = new HeaderListener { DuringStart = () => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(3))); } }; var nextNative = new HeaderListener(); int factories = 0;
        using var hub = new SharedKeyboardActivityHub(() => Interlocked.Increment(ref factories) == 1 ? firstNative : nextNative); using var client = hub.CreateListener(); using var c = new CancellationTokenSource(); var starting = Task.Run(() => client.Start((_, _) => { }, c.Token));
        try { Assert.True(await Task.Run(() => entered.Wait(TimeSpan.FromSeconds(2)))); var cancelling = Task.Run(c.Cancel); Assert.True(SpinWait.SpinUntil(() => c.IsCancellationRequested, TimeSpan.FromSeconds(2))); release.Set(); await cancelling.WaitAsync(TimeSpan.FromSeconds(3)); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting); Assert.Equal(0, hub.ActiveLeaseCount); Assert.Equal(1, firstNative.Closes); Assert.Equal(1, firstNative.Disposals); Assert.True(client.Start((_, _) => { })); Assert.Equal(1, hub.ActiveLeaseCount); Assert.Equal(1, nextNative.Starts); }
        finally { release.Set(); }
    }
    private sealed class HeaderListener : IKeyboardActivityListener
    {
        public int Starts, Closes, Disposals; public bool StartResult = true, EmitDuringStart; private Action<int, string>? callback;
        public Action? DuringStart;
        public bool Start(Action<int, string> observe, CancellationToken token = default) { token.ThrowIfCancellationRequested(); Interlocked.Increment(ref Starts); callback = observe; DuringStart?.Invoke(); if (EmitDuringStart) observe(1, "startup"); return StartResult; }
        public void Emit(int kind, string path) => callback?.Invoke(kind, path);
        public void Close() => Interlocked.Increment(ref Closes);
        public void Dispose() => Interlocked.Increment(ref Disposals);
    }
    private sealed class Headers : IKeyboardRawInputHeaderApi
    {
        public List<uint> Commands = [];
        public bool ReadHeader(nint input, uint command, out KeyboardRawInputHeader header) { Assert.Equal(7, input); Commands.Add(command); header = new(1, 11); return true; }
        public string DeviceName(nint device, uint command) { Assert.Equal(11, device); Commands.Add(command); return "a"; }
    }
}
