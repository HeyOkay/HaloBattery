using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

/// <summary>Stands in for Windows' passive advertisement watcher: no radio, adverts are fed by the test.</summary>
internal sealed class FakeBleWatcherApi : IBleAdvertisementWatcherApi
{
    private readonly object gate = new();
    private readonly ManualResetEventSlim abort = new(false);
    private Action<BleAdvertisement>? received;
    public int Runs, Running, MaxRunning;
    public Exception? FailStart;
    /// <summary>Holds a stopped watcher's end, as a slow Stop would.</summary>
    public readonly ManualResetEventSlim LetStop = new(true);
    public readonly SemaphoreSlim Started = new(0);
    public readonly SemaphoreSlim Ended = new(0);

    public void Run(Action started, Action<BleAdvertisement> received, CancellationToken stop)
    {
        lock (gate) { Runs++; Running++; MaxRunning = Math.Max(MaxRunning, Running); }
        try
        {
            if (FailStart is { } error) throw error;
            Volatile.Write(ref this.received, received);
            started();
            Started.Release();
            WaitHandle.WaitAny([stop.WaitHandle, abort.WaitHandle]);
            if (!stop.IsCancellationRequested) { abort.Reset(); throw new IOException("The Bluetooth LE advertisement watcher is aborted (Bluetooth off?)."); }
            LetStop.Wait();
        }
        finally
        {
            Interlocked.CompareExchange(ref this.received, null, received);
            lock (gate) Running--;
            Ended.Release();
        }
    }

    /// <summary>The running watcher's callback, kept by a test to play a late event.</summary>
    public Action<BleAdvertisement>? Callback => Volatile.Read(ref received);
    public void Abort() => abort.Set();

    public void Hear(BleAdvertisement advertisement) => Callback?.Invoke(advertisement);
    public static BleAdvertisement Apple(byte[] data, short rssi = -50, ulong address = 0xAABBCCDDEEFF) =>
        new(address, rssi, [new(0x004C, data)], []);
    public static BleAdvertisement FastPair(byte[] data, short rssi = -50, ulong address = 0x112233445566) =>
        new(address, rssi, [], [new(0xFE2C, data)]);

    public static async Task Until(Func<bool> condition, string what)
    {
        for (int i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition(), what);
    }
}

public sealed class BleAdvertisementHubTests
{
    [Fact]
    public void ConstructionStartsNothing()
    {
        var api = new FakeBleWatcherApi();
        var hub = new BleAdvertisementHub(api);
        Assert.False(hub.Listening);
        Assert.Equal(0, hub.SessionsStarted);
        Assert.Equal(0, api.Runs);
    }

    [Fact]
    public async Task OneWatcherRunsWhileAnyReaderListensAndStopsWithTheLast()
    {
        var api = new FakeBleWatcherApi();
        var hub = new BleAdvertisementHub(api);
        var a = new List<BleAdvertisement>(); var b = new List<BleAdvertisement>();
        var first = hub.Subscribe(a.Add);
        await first.Started.WaitAsync(TimeSpan.FromSeconds(5));
        var second = hub.Subscribe(b.Add);
        await second.Started.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, api.Runs);                                     // shared, not one per reader
        var heard = FakeBleWatcherApi.Apple([1, 2, 3]);
        api.Hear(heard);
        Assert.Equal(new[] { heard }, a); Assert.Equal(new[] { heard }, b);
        first.Dispose();
        Assert.True(hub.Listening);
        Assert.Equal(1, api.Running);                                  // the other reader still listens
        api.Hear(heard);
        Assert.Single(a); Assert.Equal(2, b.Count);
        second.Dispose();
        Assert.False(hub.Listening);
        await hub.Idle.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, api.Running);
        second.Dispose();                                              // again: harmless
        Assert.Equal(1, api.Runs);
    }

    [Fact]
    public async Task NothingIsDeliveredAfterDisposeEvenALateEvent()
    {
        var api = new FakeBleWatcherApi();
        var hub = new BleAdvertisementHub(api);
        var got = new List<BleAdvertisement>();
        api.LetStop.Reset();                                           // the watcher is slow to stop
        var subscription = hub.Subscribe(got.Add);
        await subscription.Started.WaitAsync(TimeSpan.FromSeconds(5));
        var late = api.Callback!;
        subscription.Dispose();
        late(FakeBleWatcherApi.Apple([1]));                            // already on its way
        Assert.Empty(got);
        api.LetStop.Set();
        await hub.Idle.WaitAsync(TimeSpan.FromSeconds(5));
        late(FakeBleWatcherApi.Apple([2]));
        Assert.Empty(got);
    }

    [Fact]
    public async Task ANewWatcherStartsOnlyAfterTheStoppedOneHasEnded()
    {
        var api = new FakeBleWatcherApi();
        var hub = new BleAdvertisementHub(api);
        api.LetStop.Reset();
        var old = hub.Subscribe(_ => { });
        await old.Started.WaitAsync(TimeSpan.FromSeconds(5));
        old.Dispose();                                                 // still stopping
        var got = new List<BleAdvertisement>();
        var next = hub.Subscribe(got.Add);
        await Task.Delay(100);
        Assert.Equal(1, api.Runs);
        Assert.False(next.Started.IsCompleted);
        api.LetStop.Set();
        await next.Started.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, api.Runs);
        Assert.Equal(1, api.MaxRunning);                               // never two at once
        api.Hear(FakeBleWatcherApi.Apple([7]));
        Assert.Single(got);
        next.Dispose();
    }

    [Fact]
    public async Task AWatcherThatCannotStartFailsItsReadersAndTheNextReaderStartsAFreshOne()
    {
        var api = new FakeBleWatcherApi { FailStart = new IOException("The Bluetooth LE advertisement watcher is aborted (Bluetooth off?).") };
        var hub = new BleAdvertisementHub(api);
        var subscription = hub.Subscribe(_ => { });
        await Assert.ThrowsAsync<IOException>(() => subscription.Started.WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAsync<IOException>(() => subscription.Ended.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(hub.Listening);
        subscription.Dispose();
        api.FailStart = null;
        using var retry = hub.Subscribe(_ => { });
        await retry.Started.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, api.Runs);
    }

    [Fact]
    public async Task AWatcherAbortedWhileListeningEndsItsReaders()
    {
        var api = new FakeBleWatcherApi();
        var hub = new BleAdvertisementHub(api);
        using var subscription = hub.Subscribe(_ => { });
        await subscription.Started.WaitAsync(TimeSpan.FromSeconds(5));
        api.Abort();                                                   // Bluetooth turned off
        var error = await Assert.ThrowsAsync<IOException>(() => subscription.Ended.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains("aborted", error.Message);
        Assert.False(hub.Listening);
    }

    [Fact]
    public async Task AReaderThatThrowsHarmsNeitherTheWatcherNorAnotherReader()
    {
        var api = new FakeBleWatcherApi();
        var hub = new BleAdvertisementHub(api);
        var got = new List<BleAdvertisement>();
        using var bad = hub.Subscribe(_ => throw new InvalidOperationException("reader bug"));
        using var good = hub.Subscribe(got.Add);
        await good.Started.WaitAsync(TimeSpan.FromSeconds(5));
        api.Hear(FakeBleWatcherApi.Apple([1]));
        Assert.Single(got);
    }

    // ---- the native Received delegate, exercised through its own vtable without a radio

    [Fact]
    public void TheDelegateIidFollowsTheWinRtParameterisedTypeRule()
    {
        // SHA-1 over the WinRT namespace id and the UTF-8 type signature, first 16 bytes,
        // stamped as a version-5 UUID (big-endian byte order).
        byte[] namespaceId = Convert.FromHexString("11f47ad57b7342c0abae878b1e16adee");
        byte[] hash = SHA1.HashData([.. namespaceId, .. Encoding.UTF8.GetBytes(BleAdvertisementWatcherAbi.ReceivedHandlerSignature)]);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        Assert.Equal(BleAdvertisementWatcherAbi.IidReceivedHandler, new Guid(hash.AsSpan(0, 16), bigEndian: true));
    }

    [Fact]
    public void QueryInterfaceAnswersIUnknownAgileAndTheDelegateOnly()
    {
        var sink = new BleAdvertisementWatcherAbi.ReceivedSink(_ => { });
        nint handler = BleAdvertisementWatcherAbi.ReceivedHandler.Create(sink);
        try
        {
            foreach (var (iid, ok) in new[] { (BleAdvertisementWatcherAbi.IidUnknown, true), (BleAdvertisementWatcherAbi.IidAgileObject, true),
                (BleAdvertisementWatcherAbi.IidReceivedHandler, true), (new Guid("905a0fe0-bc53-11df-8c49-001e4fc686da"), false) })
            {
                int hr = BleAdvertisementWatcherAbi.ReceivedHandler.CallQueryInterface(handler, iid, out nint result);
                Assert.Equal(ok ? 0 : unchecked((int)0x80004002), hr);
                Assert.Equal(ok ? handler : 0, result);
                if (ok)
                {
                    Assert.Equal(2, BleAdvertisementWatcherAbi.ReceivedHandler.References(handler));
                    Assert.Equal(1u, BleAdvertisementWatcherAbi.ReceivedHandler.CallRelease(handler));
                }
            }
            Assert.Equal(2u, BleAdvertisementWatcherAbi.ReceivedHandler.CallAddRef(handler));
            Assert.Equal(1u, BleAdvertisementWatcherAbi.ReceivedHandler.CallRelease(handler));
        }
        finally { BleAdvertisementWatcherAbi.ReceivedHandler.Release(handler); }    // the last reference frees it
    }

    [Fact]
    public void InvokeWithoutArgumentsOrAfterDetachDeliversNothingAndReturnsSOk()
    {
        int delivered = 0;
        var sink = new BleAdvertisementWatcherAbi.ReceivedSink(_ => delivered++);
        nint handler = BleAdvertisementWatcherAbi.ReceivedHandler.Create(sink);
        try
        {
            Assert.Equal(0, BleAdvertisementWatcherAbi.ReceivedHandler.CallInvoke(handler, 0, 0));
            sink.Detach();
            Assert.False(sink.Attached);
            sink.Deliver(new(1, -50, [], []));
            Assert.Equal(0, delivered);
        }
        finally { BleAdvertisementWatcherAbi.ReceivedHandler.Release(handler); }
    }
}
