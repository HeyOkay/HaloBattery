using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class BluetoothNativeLifetimeTests
{
    private static readonly (string Address, bool LowEnergy)[] Roots = [("AABBCCDDEEFF", false)];

    private sealed class Device : IDisposable
    {
        public int Disposals;
        public void Dispose() => Interlocked.Increment(ref Disposals);
    }

    private sealed class PendingConnection : IBluetoothConnectionSource
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<Device> Native = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Reads, Closes, CancelRequests;
        public bool CompleteOnCancel;
        public async Task<BluetoothConnection> ReadAsync(string address, bool lowEnergy, CancellationToken token)
        {
            Interlocked.Increment(ref Reads);
            Entered.TrySetResult();
            using var registration = token.Register(() =>
            {
                Interlocked.Increment(ref CancelRequests);
                if (CompleteOnCancel) Native.TrySetCanceled(new CancellationToken(true));
            });
            try
            {
                using var device = await Native.Task.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return new BluetoothConnection(address, true);
            }
            finally { Interlocked.Increment(ref Closes); }
        }
    }

    [Fact]
    public async Task CancelledConnectionReadBlocksBothSuccessorsUntilLateNativeCleanup()
    {
        var connection = new PendingConnection();
        int nodeReads = 0;
        var source = new BluetoothNativeSource(_ => { Interlocked.Increment(ref nodeReads); return []; }, connection);
        using var cancellation = new CancellationTokenSource();
        var pending = source.ReadConnectionsAsync(Roots, cancellation.Token);
        await connection.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(default));
        await Assert.ThrowsAsync<IOException>(() => source.ReadConnectionsAsync(Roots, default));
        Assert.Equal(1, connection.Reads);
        Assert.Equal(0, connection.Closes);
        Assert.Equal(0, nodeReads);

        var device = new Device();
        connection.Native.SetResult(device);
        await WaitForGuardReleaseAsync(source);
        Assert.Equal(1, device.Disposals);
        Assert.Equal(1, connection.Closes);
        Assert.Equal(1, nodeReads);
    }

    [Fact]
    public async Task TimedOutFullReadBlocksConnectionOnlyAndFullSuccessorsUntilNativeCompletion()
    {
        var connection = new PendingConnection();
        int nodeReads = 0;
        var source = new BluetoothNativeSource(_ =>
        {
            Interlocked.Increment(ref nodeReads);
            return connection.Native.Task.IsCompleted ? [] :
                [new BluetoothNode(@"BTHENUM\DEV_AABBCCDDEEFF\1", "fixture", "OK", 75, true)];
        }, connection, TimeSpan.FromMilliseconds(30));
        var pending = source.ReadAsync(default);
        await connection.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAsync<TimeoutException>(() => pending);
        await Assert.ThrowsAsync<IOException>(() => source.ReadConnectionsAsync(Roots, default));
        await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(default));
        Assert.Equal(1, connection.Reads);
        Assert.Equal(0, connection.Closes);

        var device = new Device();
        connection.Native.SetResult(device);
        await WaitForGuardReleaseAsync(source);
        Assert.Equal(1, device.Disposals);
        Assert.Equal(1, connection.Closes);
        Assert.Equal(2, nodeReads);
    }

    [Fact]
    public async Task TimedOutConnectionReadObservesLateFailureAndReleasesGuard()
    {
        var connection = new PendingConnection();
        var source = new BluetoothNativeSource(_ => [], connection, TimeSpan.FromMilliseconds(30));
        var pending = source.ReadConnectionsAsync(Roots, default);
        await connection.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAsync<TimeoutException>(() => pending);
        await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(default));
        connection.Native.SetException(new IOException("late native failure"));
        await WaitForGuardReleaseAsync(source);
        Assert.Equal(1, connection.Closes);
        Assert.Equal(1, connection.Reads);
    }

    [Fact]
    public async Task PerRootDeadlineRequestsNativeCancellationAndAllowsSubsequentRound()
    {
        var connection = new PendingConnection { CompleteOnCancel = true };
        var source = new BluetoothNativeSource(_ => [], connection);
        var pending = source.ReadConnectionsAsync(Roots, default);
        await connection.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var result = Assert.Single(await pending.WaitAsync(TimeSpan.FromSeconds(6)));
        Assert.True(result.Error);
        Assert.Null(result.Connected);
        Assert.Equal(1, connection.CancelRequests);
        Assert.Equal(1, connection.Closes);
        Assert.Empty((await source.ReadAsync(default)).Nodes);
    }

    [Fact]
    public async Task SnapshotDeadlineCancelsTheOwnedRoundWithoutWaitingForWatcherRetirement()
    {
        var connection = new PendingConnection { CompleteOnCancel = true };
        var source = new BluetoothNativeSource(_ => [], connection, TimeSpan.FromMilliseconds(30));
        var pending = source.ReadConnectionsAsync(Roots, default);
        await connection.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var error = await Assert.ThrowsAsync<TimeoutException>(() => pending);
        Assert.Equal("Bluetooth snapshot deadline", error.Data[BluetoothNativeFailure.ApiStepKey]);
        await WaitForGuardReleaseAsync(source);
        Assert.Equal(1, connection.Reads);
        Assert.Equal(1, connection.CancelRequests);
        Assert.Equal(1, connection.Closes);
    }

    private static async Task WaitForGuardReleaseAsync(BluetoothNativeSource source)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (true)
        {
            deadline.Token.ThrowIfCancellationRequested();
            try { await source.ReadAsync(deadline.Token); return; }
            catch (IOException) { await Task.Delay(1, deadline.Token); }
        }
    }
}
