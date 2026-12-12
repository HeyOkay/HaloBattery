using System.ComponentModel;
using System.Runtime.InteropServices;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class BluetoothRuntimeRegressionTests
{
    private sealed class Clock : IClock
    {
        public double UnixSeconds { get; private set; }
        public int Delays;
        public Action? OnDelay;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default)
        {
            UnixSeconds += delay.TotalSeconds;
            Delays++;
            OnDelay?.Invoke();
            token.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Source(Func<int, BluetoothSnapshot> read, Exception? cleanup = null) : IBluetoothWatchSource
    {
        public int Reads, Disposals;
        public bool WinRtAvailable => false;
        public Task<BluetoothSnapshot> ReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(read(++Reads));
        }
        public Task<IReadOnlyList<BluetoothConnection>> ReadConnectionsAsync(IReadOnlyList<(string Address, bool LowEnergy)> roots, CancellationToken token)
            => throw new InvalidOperationException("No connection-only reads in this fixture.");
        public ValueTask DisposeAsync() { Disposals++; return cleanup is null ? ValueTask.CompletedTask : ValueTask.FromException(cleanup); }
    }

    [Fact]
    public async Task WatchFailureRetainsOriginalExceptionHResultAndNativeStep()
    {
        var original = new COMException("fixture native API failure", unchecked((int)0x80070005));
        BluetoothNativeFailure.At(original, "RoGetActivationFactory(BluetoothDevice)");
        var source = new Source(_ => throw original);
        var provider = new BluetoothPnpProvider(source, new Clock());

        var error = await Assert.ThrowsAsync<IOException>(() => provider.WatchAsync(_ => { }, default));

        Assert.Same(original, error.InnerException);
        Assert.Equal(unchecked((int)0x80070005), original.HResult);
        Assert.Equal("RoGetActivationFactory(BluetoothDevice)", original.Data[BluetoothNativeFailure.ApiStepKey]);
        Assert.Equal(3, source.Reads);
        Assert.Equal(1, source.Disposals);
        Assert.DoesNotContain("IOException:", error.Message);
        Assert.DoesNotContain("IOException:", original.Message);
    }

    [Fact]
    public async Task ConsecutiveAdmissionErrorsDoNotOverwriteTheCausalSnapshotFailure()
    {
        var timeout = new TimeoutException("fixture snapshot deadline");
        var source = new Source(call => throw (call == 1 ? (Exception)timeout : new IOException("An earlier Bluetooth native read is still running.")));
        var provider = new BluetoothPnpProvider(source, new Clock());
        var error = await Assert.ThrowsAsync<IOException>(() => provider.WatchAsync(_ => { }, default));
        Assert.Same(timeout, error.InnerException);
        Assert.Equal(3, source.Reads);
        Assert.Equal(1, source.Disposals);
    }

    [Fact]
    public async Task WatcherSourceRetirementCannotReplaceTheOriginalNativeFailure()
    {
        var primary = new COMException("fixture native failure", unchecked((int)0x80070005));
        var cleanup = new IOException("fixture source retirement failure");
        var source = new Source(_ => throw primary, cleanup);
        var provider = new BluetoothPnpProvider(source, new Clock());

        var thrown = await Assert.ThrowsAsync<IOException>(() => provider.WatchAsync(_ => { }, default));

        Assert.Same(primary, thrown.InnerException);
        Assert.Equal(unchecked((int)0x80070005), primary.HResult);
        var failures = Assert.IsType<List<Exception>>(primary.Data[BluetoothNativeFailure.CleanupFailuresKey]);
        Assert.Same(cleanup, Assert.Single(failures));
        Assert.Equal("Bluetooth source retirement", cleanup.Data[BluetoothNativeFailure.ApiStepKey]);
        Assert.Equal(3, source.Reads);
        Assert.Equal(1, source.Disposals);
    }

    [Fact]
    public async Task TransientEnumerationFailuresRecoverInTheSameWatcherAndReleaseOnce()
    {
        using var cancellation = new CancellationTokenSource();
        var source = new Source(call => call < 3 ? throw new IOException("fixture enumeration churn") : new([], []));
        var clock = new Clock();
        clock.OnDelay = () => { if (clock.Delays == 3) cancellation.Cancel(); };
        var provider = new BluetoothPnpProvider(source, clock);
        var watcher = new NativeBluetoothWatcher(provider, _ => { }, source, clock);

        await watcher.RunAsync(cancellation.Token);

        Assert.Equal(3, source.Reads);
        Assert.Equal(1, watcher.Snapshots);
        Assert.False(watcher.Failed);
        Assert.Null(watcher.LastFailure);
        Assert.False(watcher.IsRunning);
        Assert.Equal(1, source.Disposals);
        watcher.Stop();
        watcher.Stop();
        await Assert.ThrowsAsync<InvalidOperationException>(() => watcher.RunAsync());
    }

    [Fact]
    public void EnumerationFailureRetainsConfigRetWin32AndApiWithoutHardware()
    {
        var error = PnpCfgMgr32.CreateEnumerationError("CM_Get_Device_ID_ListW", "BTHLE", 0x1A, 122);
        Assert.Equal("CM_Get_Device_ID_ListW(BTHLE)", error.Data[BluetoothNativeFailure.ApiStepKey]);
        Assert.Equal(0x1Au, error.Data["CONFIGRET"]);
        Assert.Equal(122, Assert.IsType<Win32Exception>(error.InnerException).NativeErrorCode);
        Assert.Contains("CONFIGRET=0x0000001A", error.Message);
    }

    [Fact]
    public async Task PerRootErrorDetailsReachHealthWithoutDiscardingTheOriginalCode()
    {
        var original = new COMException("fixture activation failure", unchecked((int)0x80040154));
        BluetoothNativeFailure.At(original, "RoGetActivationFactory(BluetoothDevice)");
        await using var native = new BluetoothNativeSource(_ =>
            [new(@"BTHENUM\DEV_AABBCCDDEEFF\1", "fixture", "OK", 75, true)], new FailingConnection(original));
        var provider = new BluetoothPnpProvider(native);

        Assert.Single(await provider.PollAsync());
        string error = Assert.Single(provider.ReadErrors);
        Assert.Contains("0x80040154", error);
        Assert.Contains("System.Runtime.InteropServices.COMException", error);
        Assert.Contains("RoGetActivationFactory(BluetoothDevice)", error);
        Assert.Equal(unchecked((int)0x80040154), original.HResult);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PerRootCancellationRetainsFailedNativeCancelButOrdinaryDeadlineRemainsQuiet(bool failedNativeCancel)
    {
        var cancellationFailure = new COMException("fixture failed native Cancel", unchecked((int)0x80070005));
        BluetoothNativeFailure.At(cancellationFailure, "IAsyncInfo.Cancel");
        var cancellation = new OperationCanceledException("fixture root deadline",
            failedNativeCancel ? cancellationFailure : null, new CancellationToken(true));
        await using var native = new BluetoothNativeSource(_ => [], new FailingConnection(cancellation));

        var connection = Assert.Single(await native.ReadConnectionsAsync([("AABBCCDDEEFF", true)], default));

        Assert.True(connection.Error);
        Assert.Null(connection.Connected);
        if (failedNativeCancel)
        {
            Assert.NotNull(connection.NativeError);
            Assert.Contains("IAsyncInfo.Cancel", connection.NativeError);
            Assert.Contains("System.Runtime.InteropServices.COMException", connection.NativeError);
            Assert.Contains("0x80070005", connection.NativeError);
            Assert.Contains("fixture failed native Cancel", connection.NativeError);
        }
        else Assert.Null(connection.NativeError);
    }

    private sealed class FailingConnection(Exception error) : IBluetoothConnectionSource
    {
        public Task<BluetoothConnection> ReadAsync(string address, bool lowEnergy, CancellationToken cancellationToken)
            => Task.FromException<BluetoothConnection>(error);
    }
}
