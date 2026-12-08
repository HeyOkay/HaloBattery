using System.Collections.Concurrent;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class BluetoothMtaWorkerTests
{
    private const string Address = "AABBCCDDEEFF";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);
    private static readonly (string Address, bool LowEnergy)[] Roots = [(Address, false), ("112233445566", true)];

    private sealed class Api : IBluetoothWinRtApi, IDisposable
    {
        private readonly object gate = new();
        private readonly HashSet<nint> owned = [];
        private int owner;
        private bool terminal;
        public readonly ConcurrentQueue<(string Name, int Thread)> Events = new();
        public readonly ConcurrentQueue<Thread> Threads = new();
        public readonly ConcurrentQueue<ApartmentState> Apartments = new();
        public readonly ConcurrentQueue<ulong> Addresses = new();
        public readonly ManualResetEventSlim InitializeEntered = new();
        public readonly ManualResetEventSlim InitializeProceed = new(true);
        public readonly ManualResetEventSlim Waiting = new();
        public readonly ManualResetEventSlim Progress = new(true);
        public readonly ManualResetEventSlim Cancelled = new();
        public int Status = 1, FailInitialize, FailFactory, FailUninitialize;
        public int Initializations, Uninitializations, Factories, Starts, Cancels, Results, Reads, DeviceCloses, OperationCloses;
        public bool WrongThread, EarlyClose;
        public int OwnedCount { get { lock (gate) return owned.Count; } }

        private void Step(string name)
        {
            int thread = Environment.CurrentManagedThreadId;
            int expected = Volatile.Read(ref owner);
            if (expected != 0 && expected != thread) WrongThread = true;
            Events.Enqueue((name, thread));
        }
        private nint Acquire(string name, nint pointer)
        {
            Step(name);
            lock (gate) Assert.True(owned.Add(pointer));
            return pointer;
        }
        private void Require(nint pointer) { lock (gate) Assert.Contains(pointer, owned); }
        public void Initialize()
        {
            Step("initialize");
            Volatile.Write(ref owner, Environment.CurrentManagedThreadId);
            Interlocked.Increment(ref Initializations);
            Threads.Enqueue(Thread.CurrentThread);
            Apartments.Enqueue(Thread.CurrentThread.GetApartmentState());
            InitializeEntered.Set();
            if (!InitializeProceed.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test initialization gate.");
            if (Interlocked.Exchange(ref FailInitialize, 0) != 0)
            {
                Volatile.Write(ref owner, 0);
                throw new IOException("initialize");
            }
        }
        public void Uninitialize()
        {
            Step("uninitialize");
            Assert.Equal(0, OwnedCount);
            Interlocked.Increment(ref Uninitializations);
            Volatile.Write(ref owner, 0);
            if (Interlocked.Exchange(ref FailUninitialize, 0) != 0) throw new IOException("uninitialize");
        }
        public nint GetFactory(bool lowEnergy)
        {
            Step("factory-attempt");
            Interlocked.Increment(ref Factories);
            Assert.Equal(0, OwnedCount);
            if (Interlocked.Exchange(ref FailFactory, 0) != 0) throw new IOException("factory");
            return Acquire("factory", 1);
        }
        public nint Start(nint factory, ulong address, bool lowEnergy)
        {
            Require(factory);
            terminal = false;
            Interlocked.Increment(ref Starts);
            Addresses.Enqueue(address);
            return Acquire("start", 2);
        }
        public nint GetAsyncInfo(nint operation) { Require(operation); return Acquire("info", 3); }
        public int GetStatus(nint asyncInfo)
        {
            Require(asyncInfo);
            Step("status");
            int result = Volatile.Read(ref Status);
            terminal = result is >= 1 and <= 3;
            return result;
        }
        public int GetError(nint asyncInfo) { Require(asyncInfo); Step("error"); return unchecked((int)0x80004005); }
        public void Cancel(nint asyncInfo)
        {
            Require(asyncInfo);
            Step("cancel");
            Interlocked.Increment(ref Cancels);
            Cancelled.Set();
        }
        public void WaitPending()
        {
            Step("wait");
            Waiting.Set();
            if (!Progress.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test native gate.");
            if (Volatile.Read(ref Status) == 0) Thread.Sleep(1);
        }
        public nint GetResults(nint operation)
        {
            Require(operation);
            Interlocked.Increment(ref Results);
            return Acquire("result", 4);
        }
        public BluetoothConnection ReadDevice(nint device, string address, bool lowEnergy)
        {
            Require(device);
            Step("read");
            Interlocked.Increment(ref Reads);
            return new(address, true, "fixture", lowEnergy ? 961u : 0x580u, lowEnergy);
        }
        public void CloseDevice(nint device) { Require(device); Step("close-device"); Interlocked.Increment(ref DeviceCloses); }
        public void CloseOperation(nint asyncInfo)
        {
            Require(asyncInfo);
            if (!terminal) EarlyClose = true;
            Step("close-operation");
            Interlocked.Increment(ref OperationCloses);
        }
        public void Release(nint pointer) { Step("release:" + pointer); lock (gate) Assert.True(owned.Remove(pointer)); }
        public void HoldNative() { Status = 0; Progress.Reset(); }
        public void ReleaseNative() { Volatile.Write(ref Status, 1); Progress.Set(); InitializeProceed.Set(); }
        public void Dispose()
        {
            InitializeEntered.Dispose(); InitializeProceed.Dispose(); Waiting.Dispose(); Progress.Dispose(); Cancelled.Dispose();
        }
    }

    private static BluetoothWinRtSource Source(Api api) => new(api, 1, TimeSpan.FromMilliseconds(50));

    private static async Task<BluetoothConnection> RestartAsync(BluetoothWinRtSource source)
    {
        using var limit = new CancellationTokenSource(Limit);
        while (true)
        {
            try { return await source.ReadAsync(Address, false, limit.Token); }
            catch (IOException) { await Task.Delay(1, limit.Token); }
        }
    }

    private static async Task WaitForNativeAdmissionAsync(BluetoothNativeSource source)
    {
        using var limit = new CancellationTokenSource(Limit);
        while (true)
        {
            try { await source.ReadConnectionsAsync([], limit.Token); return; }
            catch (IOException) { await Task.Delay(1, limit.Token); }
        }
    }

    private static async Task WaitForThreadExitAsync(Api api)
    {
        using var limit = new CancellationTokenSource(Limit);
        while (api.Threads.Any(thread => thread.IsAlive)) await Task.Delay(1, limit.Token);
    }

    private static async Task DrainAsync(Api api, Task read)
    {
        api.ReleaseNative();
        try { await read.WaitAsync(Limit); } catch (Exception) { }
    }

    [Fact]
    public async Task UnusedSourceAndRepeatedDisposalDoNotInitializeNativeCode()
    {
        using var api = new Api();
        await using var source = Source(api);
        await source.DisposeAsync();
        await source.DisposeAsync();
        Assert.Empty(api.Events);
        Assert.True((await source.ReadAsync(Address, false, default)).Connected);
        await source.DisposeAsync();
        Assert.Equal(1, api.Initializations);
        Assert.Equal(1, api.Uninitializations);
    }

    [Fact]
    public async Task AlreadyCancelledRequestDoesNotCreateAnApartment()
    {
        using var api = new Api();
        await using var source = Source(api);
        var token = new CancellationToken(true);
        Assert.ThrowsAny<OperationCanceledException>(() => { _ = source.ReadAsync(Address, false, token); });
        await source.DisposeAsync();
        Assert.Empty(api.Events);
    }

    [Fact]
    public async Task RepeatedRetirementAndAdmissionFailuresCannotMultiplyAnUnfinishedNativeWorker()
    {
        using var api = new Api();
        await using var source = Source(api);
        api.HoldNative();
        var first = source.ReadAsync(Address, false, default);
        try
        {
            Assert.True(api.Waiting.Wait(Limit));
            await source.DisposeAsync();
            for (int attempt = 0; attempt < 30; attempt++)
            {
                await source.DisposeAsync();
                Assert.Throws<IOException>(() => { _ = source.ReadAsync(Address, true, default); });
            }
            Assert.Single(api.Threads);
            Assert.Equal(1, api.Initializations);
            Assert.Equal(1, api.Starts);
            Assert.Equal(3, api.OwnedCount);
            Assert.Equal(0, api.DeviceCloses);
            Assert.Equal(0, api.OperationCloses);

            api.ReleaseNative();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Limit));
            await WaitForThreadExitAsync(api);
            Assert.Equal(0, api.OwnedCount);
            Assert.Equal(1, api.DeviceCloses);
            Assert.Equal(1, api.OperationCloses);
            Assert.Equal(1, api.Uninitializations);

            Assert.True((await RestartAsync(source)).Connected);
            await source.DisposeAsync();
            await source.DisposeAsync();
            Assert.Equal(2, api.Initializations);
            Assert.Equal(2, api.Uninitializations);
            Assert.Equal(0, api.OwnedCount);
            Assert.False(api.EarlyClose);
            Assert.False(api.WrongThread);
        }
        finally { await DrainAsync(api, first); }
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("FFFFFFFFFFFFFFFFF")]
    public async Task InvalidAddressDoesNotCreateAnApartment(string address)
    {
        using var api = new Api();
        await using var source = Source(api);
        var error = await Record.ExceptionAsync(() => source.ReadAsync(address, false, default));
        Assert.True(error is FormatException or OverflowException);
        await source.DisposeAsync();
        Assert.Empty(api.Events);
    }

    [Fact]
    public async Task SeveralReadsShareOneMtaThreadAndApartmentButReleaseEveryFactory()
    {
        using var api = new Api();
        await using var source = Source(api);
        for (int i = 0; i < 4; i++)
        {
            bool lowEnergy = (i & 1) != 0;
            Assert.Equal(new BluetoothConnection(Address, true, "fixture", lowEnergy ? 961u : 0x580u, lowEnergy),
                await source.ReadAsync(Address, lowEnergy, default));
            Assert.Equal(0, api.OwnedCount);
        }
        Assert.Equal(1, api.Initializations);
        Assert.Equal(0, api.Uninitializations);
        Assert.Equal(4, api.Factories);
        Assert.Equal(4, api.OperationCloses);
        Assert.Equal(4, api.DeviceCloses);
        Assert.Single(api.Events.Select(step => step.Thread).Distinct());
        Assert.Equal(ApartmentState.MTA, Assert.Single(api.Apartments));
        await source.DisposeAsync();
        Assert.Equal(1, api.Uninitializations);
        Assert.False(api.WrongThread);
        Assert.False(api.EarlyClose);
        Assert.Equal("uninitialize", api.Events.Last().Name);
    }

    [Fact]
    public async Task QueueIsBoundedAndCancelledPendingRequestFreesCapacityWithoutNativeWork()
    {
        using var api = new Api();
        await using var source = Source(api);
        using var queuedCancellation = new CancellationTokenSource();
        api.HoldNative();
        var first = source.ReadAsync("000000000001", false, default);
        Task<BluetoothConnection>? queued = null, last = null;
        try
        {
            Assert.True(api.Waiting.Wait(Limit));
            queued = source.ReadAsync("000000000002", false, queuedCancellation.Token);
            Assert.Throws<IOException>(() => { _ = source.ReadAsync("000000000003", false, default); });
            queuedCancellation.Cancel();
            var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(Limit));
            Assert.Equal(queuedCancellation.Token, cancelled.CancellationToken);
            Assert.False(first.IsCompleted);
            Assert.Equal(1, api.Starts);
            last = source.ReadAsync("000000000004", true, default);
            Assert.False(last.IsCompleted);
            api.ReleaseNative();
            Assert.True((await first.WaitAsync(Limit)).Connected);
            Assert.True((await last.WaitAsync(Limit)).Connected);
            Assert.Equal(new ulong[] { 1, 4 }, api.Addresses.ToArray());
            Assert.Equal(1, api.Initializations);
            Assert.Equal(2, api.Factories);
        }
        finally
        {
            await DrainAsync(api, first);
            if (queued is not null) await DrainAsync(api, queued);
            if (last is not null) await DrainAsync(api, last);
        }
        Assert.Equal(0, api.OwnedCount);
        Assert.False(api.WrongThread);
    }

    [Fact]
    public async Task ActiveCancellationRequestsOnceAndDrainsLateSuccessBeforeCompletingAsynchronously()
    {
        using var api = new Api();
        await using var source = Source(api);
        using var cancellation = new CancellationTokenSource();
        api.HoldNative();
        var read = source.ReadAsync(Address, false, cancellation.Token);
        try
        {
            Assert.True(api.Waiting.Wait(Limit));
            var continuation = read.ContinueWith(_ => Environment.CurrentManagedThreadId, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            cancellation.Cancel();
            Assert.False(read.IsCompleted);
            Assert.Equal(3, api.OwnedCount);
            Assert.Equal(0, api.OperationCloses);
            api.Progress.Set();
            Assert.True(api.Cancelled.Wait(Limit));
            Assert.False(read.IsCompleted);
            api.ReleaseNative();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Limit));
            Assert.Equal(cancellation.Token, error.CancellationToken);
            Assert.NotEqual(Assert.Single(api.Threads).ManagedThreadId, await continuation.WaitAsync(Limit));
            Assert.Equal(1, api.Cancels);
            Assert.Equal(1, api.Results);
            Assert.Equal(0, api.Reads);
            Assert.Equal(1, api.DeviceCloses);
            Assert.Equal(1, api.OperationCloses);
            Assert.Equal(0, api.OwnedCount);
            Assert.Equal(0, api.Uninitializations);
            Assert.False(api.EarlyClose);
        }
        finally { await DrainAsync(api, read); }
    }

    [Fact]
    public async Task BoundedDisposalCancelsQueuedWorkButNeverReplacesOrClosesHungNativeWorker()
    {
        using var api = new Api();
        await using var source = Source(api);
        api.HoldNative();
        var read = source.ReadAsync(Address, false, default);
        Task<BluetoothConnection>? queued = null;
        try
        {
            Assert.True(api.Waiting.Wait(Limit));
            queued = source.ReadAsync("112233445566", true, default);
            Task disposal = source.DisposeAsync().AsTask();
            await disposal.WaitAsync(Limit);
            Assert.Same(disposal, source.DisposeAsync().AsTask());
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(Limit));
            Assert.False(read.IsCompleted);
            Assert.Equal(3, api.OwnedCount);
            Assert.Equal(0, api.Uninitializations);
            Assert.Equal(0, api.OperationCloses);
            for (int i = 0; i < 3; i++)
                Assert.Throws<IOException>(() => { _ = source.ReadAsync(Address, false, default); });
            Assert.Equal(1, api.Initializations);
            api.ReleaseNative();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Limit));
            Assert.True((await RestartAsync(source)).Connected);
            Assert.Equal(2, api.Initializations);
            Assert.NotSame(api.Threads.First(), api.Threads.Last());
            await source.DisposeAsync();
            Assert.Equal(2, api.Uninitializations);
            Assert.Equal(0, api.OwnedCount);
            Assert.False(api.EarlyClose);
            Assert.False(api.WrongThread);
        }
        finally
        {
            await DrainAsync(api, read);
            if (queued is not null) await DrainAsync(api, queued);
        }
    }

    [Fact]
    public async Task DisposalDuringInitializationDrainsBeforeAnyFactoryAndAllowsLaterEpoch()
    {
        using var api = new Api();
        await using var source = Source(api);
        api.InitializeProceed.Reset();
        var read = source.ReadAsync(Address, false, default);
        try
        {
            Assert.True(api.InitializeEntered.Wait(Limit));
            await source.DisposeAsync().AsTask().WaitAsync(Limit);
            Assert.False(read.IsCompleted);
            Assert.Equal(0, api.Factories);
            Assert.Equal(0, api.Uninitializations);
            Assert.Throws<IOException>(() => { _ = source.ReadAsync(Address, false, default); });
            api.InitializeProceed.Set();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Limit));
            Assert.Equal(0, api.Factories);
            Assert.True((await RestartAsync(source)).Connected);
            Assert.Equal(2, api.Initializations);
            Assert.Equal(1, api.Factories);
        }
        finally { await DrainAsync(api, read); }
    }

    [Fact]
    public async Task CancellationWhileInitializationIsStartingDoesNotOpenAnyOperation()
    {
        using var api = new Api();
        await using var source = Source(api);
        using var cancellation = new CancellationTokenSource();
        api.InitializeProceed.Reset();
        var read = source.ReadAsync(Address, false, cancellation.Token);
        try
        {
            Assert.True(api.InitializeEntered.Wait(Limit));
            cancellation.Cancel();
            Assert.False(read.IsCompleted);
            api.InitializeProceed.Set();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Limit));
            Assert.Equal(cancellation.Token, error.CancellationToken);
            Assert.Equal(0, api.Factories);
            Assert.Equal(0, api.Starts);
            Assert.True((await source.ReadAsync(Address, true, default)).Connected);
            Assert.Equal(1, api.Initializations);
        }
        finally { await DrainAsync(api, read); }
    }

    [Fact]
    public async Task FailedInitializationFailsBoundedQueueWithoutUninitializingAndCanRecover()
    {
        using var api = new Api { FailInitialize = 1 };
        await using var source = Source(api);
        api.InitializeProceed.Reset();
        var first = source.ReadAsync(Address, false, default);
        Task<BluetoothConnection>? queued = null;
        try
        {
            Assert.True(api.InitializeEntered.Wait(Limit));
            queued = source.ReadAsync("112233445566", true, default);
            api.InitializeProceed.Set();
            await Assert.ThrowsAsync<IOException>(() => first.WaitAsync(Limit));
            await Assert.ThrowsAsync<IOException>(() => queued.WaitAsync(Limit));
            await source.DisposeAsync();
            Assert.Equal(1, api.Initializations);
            Assert.Equal(0, api.Uninitializations);
            Assert.Equal(0, api.Factories);
            Assert.True((await RestartAsync(source)).Connected);
            await source.DisposeAsync();
            Assert.Equal(2, api.Initializations);
            Assert.Equal(1, api.Uninitializations);
            Assert.Equal(0, api.OwnedCount);
        }
        finally
        {
            await DrainAsync(api, first);
            if (queued is not null) await DrainAsync(api, queued);
        }
    }

    [Fact]
    public async Task FailedFactoryDoesNotPoisonTheInitializedWorker()
    {
        using var api = new Api { FailFactory = 1 };
        await using var source = Source(api);
        await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(Address, false, default));
        Assert.Equal(0, api.OwnedCount);
        Assert.True((await source.ReadAsync(Address, true, default)).Connected);
        Assert.Equal(1, api.Initializations);
        Assert.Equal(2, api.Factories);
        await source.DisposeAsync();
        Assert.Equal(1, api.Uninitializations);
        Assert.False(api.WrongThread);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public async Task UnprovenTerminalStatusNeverClosesOperationAndDoesNotPoisonNextRead(int status)
    {
        using var api = new Api { Status = status };
        await using var source = Source(api);
        await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(Address, false, default));
        Assert.Equal(0, api.OperationCloses);
        Assert.Equal(0, api.Results);
        Assert.Equal(0, api.OwnedCount);
        api.Status = 1;
        Assert.True((await source.ReadAsync(Address, true, default)).Connected);
        Assert.Equal(1, api.OperationCloses);
        Assert.Equal(1, api.Initializations);
        Assert.False(api.EarlyClose);
    }

    [Fact]
    public async Task FailedUninitializationIsReportedWithoutEscapingBackgroundThreadAndCanRestart()
    {
        using var api = new Api { FailUninitialize = 1 };
        await using var source = Source(api);
        await source.ReadAsync(Address, false, default);
        await Assert.ThrowsAsync<IOException>(() => source.DisposeAsync().AsTask());
        Assert.True((await RestartAsync(source)).Connected);
        await source.DisposeAsync();
        Assert.Equal(2, api.Initializations);
        Assert.Equal(2, api.Uninitializations);
        Assert.Equal(0, api.OwnedCount);
    }

    [Fact]
    public async Task OwnedNativeDisposalCancelsWholeRoundWithoutCallerCancellationOrStartingNextRoot()
    {
        using var api = new Api();
        await using var connection = Source(api);
        await using var native = new BluetoothNativeSource(_ => [], connection, null, ownsConnections: true);
        api.HoldNative();
        var round = native.ReadConnectionsAsync(Roots, default);
        try
        {
            Assert.True(api.Waiting.Wait(Limit));
            await native.DisposeAsync().AsTask().WaitAsync(Limit);
            await native.DisposeAsync();
            Assert.False(round.IsCompleted);
            await Assert.ThrowsAsync<IOException>(() => native.ReadConnectionsAsync([], default));
            await Assert.ThrowsAsync<IOException>(() => native.ReadAsync(default));
            Assert.Equal(1, api.Starts);
            Assert.Equal(3, api.OwnedCount);
            api.ReleaseNative();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => round.WaitAsync(Limit));
            await WaitForNativeAdmissionAsync(native);
            Assert.Equal(1, api.Starts);
            Assert.Equal(1, api.Initializations);
            Assert.Equal(1, api.DeviceCloses);
            await WaitForThreadExitAsync(api);
            var result = await native.ReadConnectionsAsync(Roots, default);
            Assert.Equal(2, result.Count);
            Assert.All(result, item => Assert.True(item.Connected));
            Assert.Equal(2, api.Initializations);
            Assert.Equal(3, api.Starts);
            Assert.False(api.WrongThread);
            Assert.False(api.EarlyClose);
        }
        finally { await DrainAsync(api, round); }
    }

    [Fact]
    public async Task CancelledNativeCallerCannotReleaseGlobalGuardBeforeMtaCleanup()
    {
        using var api = new Api();
        await using var connection = Source(api);
        await using var native = new BluetoothNativeSource(_ => [], connection, null, ownsConnections: true);
        using var cancellation = new CancellationTokenSource();
        api.HoldNative();
        var caller = native.ReadConnectionsAsync(Roots, cancellation.Token);
        try
        {
            Assert.True(api.Waiting.Wait(Limit));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => caller.WaitAsync(Limit));
            await Assert.ThrowsAsync<IOException>(() => native.ReadConnectionsAsync([], default));
            await Assert.ThrowsAsync<IOException>(() => native.ReadAsync(default));
            Assert.Equal(3, api.OwnedCount);
            Assert.Equal(0, api.OperationCloses);
            api.ReleaseNative();
            await WaitForNativeAdmissionAsync(native);
            Assert.Equal(1, api.Starts);
            Assert.Equal(0, api.OwnedCount);
            Assert.Equal(1, api.DeviceCloses);
        }
        finally
        {
            api.ReleaseNative();
            await native.DisposeAsync();
            await WaitForNativeAdmissionAsync(native);
        }
    }

    [Fact]
    public async Task NativeTimeoutKeepsGlobalGuardUntilActualMtaCompletion()
    {
        using var api = new Api();
        await using var connection = Source(api);
        await using var native = new BluetoothNativeSource(_ => [], connection, TimeSpan.FromMilliseconds(100), ownsConnections: true);
        api.HoldNative();
        var caller = native.ReadConnectionsAsync([(Address, false)], default);
        try
        {
            Assert.True(api.Waiting.Wait(Limit));
            await Assert.ThrowsAsync<TimeoutException>(() => caller.WaitAsync(Limit));
            await Assert.ThrowsAsync<IOException>(() => native.ReadConnectionsAsync([], default));
            await Assert.ThrowsAsync<IOException>(() => native.ReadAsync(default));
            Assert.Equal(3, api.OwnedCount);
            Assert.Equal(0, api.OperationCloses);
            api.ReleaseNative();
            await WaitForNativeAdmissionAsync(native);
            Assert.Equal(1, api.Starts);
            // The snapshot deadline now requests cancellation immediately. The late
            // successful native result is still closed, but never read as fresh data.
            Assert.Equal(0, api.Reads);
            Assert.Equal(0, api.OwnedCount);
        }
        finally
        {
            api.ReleaseNative();
            await native.DisposeAsync();
            await WaitForNativeAdmissionAsync(native);
        }
    }

    [Fact]
    public async Task DisposalWhilePnpReadIsBlockedDoesNotInitializeBluetoothOrPermitSuccessors()
    {
        using var api = new Api();
        await using var connection = Source(api);
        using var entered = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        await using var native = new BluetoothNativeSource(_ =>
        {
            entered.Set();
            if (!proceed.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test PnP gate.");
            return [new(@"BTHENUM\DEV_AABBCCDDEEFF\1", "fixture", "OK", 75, true)];
        }, connection, null, ownsConnections: true);
        var read = native.ReadAsync(default);
        try
        {
            Assert.True(entered.Wait(Limit));
            await native.DisposeAsync().AsTask().WaitAsync(Limit);
            Assert.False(read.IsCompleted);
            await Assert.ThrowsAsync<IOException>(() => native.ReadConnectionsAsync([], default));
            Assert.Empty(api.Events);
            proceed.Set();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Limit));
            Assert.Empty(api.Events);
            await WaitForNativeAdmissionAsync(native);
        }
        finally
        {
            proceed.Set();
            try { await read.WaitAsync(Limit); } catch (Exception) { }
        }
    }

    [Fact]
    public async Task NativeDisposalDoesNotRetireCallerOwnedConnectionSource()
    {
        using var api = new Api();
        await using var connection = Source(api);
        await using var native = new BluetoothNativeSource(_ => [], connection);
        Assert.True(Assert.Single(await native.ReadConnectionsAsync([(Address, false)], default)).Connected);
        await native.DisposeAsync();
        Assert.Equal(0, api.Uninitializations);
        Assert.True(Assert.Single(await native.ReadConnectionsAsync([(Address, false)], default)).Connected);
        Assert.Equal(1, api.Initializations);
        await connection.DisposeAsync();
        Assert.Equal(1, api.Uninitializations);
    }

    [Fact]
    public async Task DisposalBeforeOwnedAdmissionCannotCreateWorkerWhileLinkedDeadlineCancellationIsDelayed()
    {
        using var api = new Api();
        await using var connection = Source(api);
        using var admissionEntered = new ManualResetEventSlim();
        using var admissionProceed = new ManualResetEventSlim();
        using var callbackEntered = new ManualResetEventSlim();
        using var callbackProceed = new ManualResetEventSlim();
        CancellationToken roundToken = default, deadlineToken = default;
        CancellationTokenRegistration registration = default;
        await using var native = new BluetoothNativeSource(_ => [], connection, null, ownsConnections: true,
            beforeOwnedConnectionAdmission: (round, deadline) =>
            {
                roundToken = round;
                deadlineToken = deadline;
                // Registered after the deadline link: LIFO cancellation pauses before
                // propagation to the deadline while the direct round is already cancelled.
                registration = round.Register(() =>
                {
                    callbackEntered.Set();
                    if (!callbackProceed.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test linked cancellation gate.");
                });
                admissionEntered.Set();
                if (!admissionProceed.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test admission gate.");
            });
        var read = native.ReadConnectionsAsync([(Address, false)], default);
        try
        {
            Assert.True(admissionEntered.Wait(Limit));
            await native.DisposeAsync().AsTask().WaitAsync(Limit);
            Assert.True(callbackEntered.Wait(Limit));
            Assert.True(roundToken.IsCancellationRequested);
            Assert.False(deadlineToken.IsCancellationRequested);
            Assert.False(read.IsCompleted);
            Assert.Empty(api.Events);
            admissionProceed.Set();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Limit));
            Assert.Empty(api.Events);
            await WaitForNativeAdmissionAsync(native);
            Assert.Empty(api.Events);
        }
        finally
        {
            admissionProceed.Set();
            callbackProceed.Set();
            try { await read.WaitAsync(Limit); } catch (Exception) { }
            registration.Dispose();
        }
    }

    [Fact]
    public async Task BlockingCancellationCallbackCannotBlockOwnedNativeDisposal()
    {
        using var api = new Api();
        await using var connection = Source(api);
        using var entered = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        using var callbackEntered = new ManualResetEventSlim();
        using var callbackProceed = new ManualResetEventSlim();
        CancellationTokenRegistration registration = default;
        await using var native = new BluetoothNativeSource(token =>
        {
            registration = token.Register(() =>
            {
                callbackEntered.Set();
                if (!callbackProceed.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test cancellation callback gate.");
            });
            entered.Set();
            if (!proceed.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test PnP gate.");
            return [];
        }, connection, null, ownsConnections: true);
        var read = native.ReadAsync(default);
        try
        {
            Assert.True(entered.Wait(Limit));
            await native.DisposeAsync().AsTask().WaitAsync(Limit);
            Assert.True(callbackEntered.Wait(Limit));
            Assert.False(read.IsCompleted);
            await Assert.ThrowsAsync<IOException>(() => native.ReadConnectionsAsync([], default));
            Assert.Empty(api.Events);
        }
        finally
        {
            callbackProceed.Set();
            proceed.Set();
            try { await read.WaitAsync(Limit); } catch (OperationCanceledException) { }
            registration.Dispose();
        }
    }
}
