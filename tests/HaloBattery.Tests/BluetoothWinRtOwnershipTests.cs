using System.Runtime.InteropServices;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class BluetoothWinRtOwnershipTests
{
    private sealed class Api : IBluetoothWinRtApi
    {
        public readonly List<string> Events = [];
        public readonly HashSet<nint> Owned = [];
        public readonly Queue<int> Statuses = new([1]);
        public string? FailAt;
        public readonly Dictionary<string, Exception> Failures = [];
        public Action? OnWait;
        public bool NullDevice, CancelThrows, EarlyClose, WrongThread;
        public int ThreadId, Cancels, Reads;
        public ulong Address;
        public bool LowEnergy;
        private bool terminal;
        private void Step(string name)
        {
            if (ThreadId != 0 && ThreadId != Environment.CurrentManagedThreadId) WrongThread = true;
            Events.Add(name);
            if (Failures.TryGetValue(name, out var error)) throw error;
            if (FailAt == name) throw new IOException(name);
        }
        private nint Acquire(string name, nint pointer) { Step(name); Assert.True(Owned.Add(pointer)); return pointer; }
        public void Initialize() { Step("initialize"); ThreadId = Environment.CurrentManagedThreadId; }
        public void Uninitialize() { Step("uninitialize"); Assert.Empty(Owned); }
        public nint GetFactory(bool lowEnergy) { LowEnergy = lowEnergy; return Acquire("factory", 1); }
        public nint Start(nint factory, ulong address, bool lowEnergy) { Assert.Contains(factory, Owned); Address = address; Assert.Equal(LowEnergy, lowEnergy); return Acquire("start", 2); }
        public nint GetAsyncInfo(nint operation) { Assert.Contains(operation, Owned); return Acquire("info", 3); }
        public int GetStatus(nint info)
        {
            Assert.Contains(info, Owned); Step("status");
            int result = Statuses.Count > 1 ? Statuses.Dequeue() : Statuses.Peek();
            terminal = result is >= 1 and <= 3;
            return result;
        }
        public int GetError(nint info) { Assert.Contains(info, Owned); Step("error"); return unchecked((int)0x80004005); }
        public void Cancel(nint info) { Assert.Contains(info, Owned); Step("cancel"); Cancels++; if (CancelThrows) throw new IOException("cancel failed"); }
        public void WaitPending() { Step("wait"); OnWait?.Invoke(); }
        public nint GetResults(nint operation) { Assert.Contains(operation, Owned); if (NullDevice) { Step("result-null"); return 0; } return Acquire("result", 4); }
        public BluetoothConnection ReadDevice(nint device, string address, bool lowEnergy)
        { Assert.Contains(device, Owned); Step("read"); Reads++; return new(address, true, "fixture", lowEnergy ? 961u : 0x580u, lowEnergy); }
        public void CloseDevice(nint device) { Assert.Contains(device, Owned); Step("close-device"); }
        public void CloseOperation(nint info) { Assert.Contains(info, Owned); if (!terminal) EarlyClose = true; Step("close-operation"); }
        public void Release(nint pointer) { Step("release:" + pointer); Assert.True(Owned.Remove(pointer)); }
    }

    [Theory]
    [InlineData(false, 0x580u)]
    [InlineData(true, 961u)]
    public async Task PrimitiveSnapshotAndEveryOwnedReferenceStayOnOneInitializedWorker(bool lowEnergy, uint deviceClass)
    {
        var api = new Api();
        await using var source = new BluetoothWinRtSource(api);
        var result = await source.ReadAsync("AABBCCDDEEFF", lowEnergy, default);
        await source.DisposeAsync();
        Assert.Equal(new BluetoothConnection("AABBCCDDEEFF", true, "fixture", deviceClass, lowEnergy), result);
        Assert.Equal(0xAABBCCDDEEFFul, api.Address);
        Assert.False(api.WrongThread);
        Assert.False(api.EarlyClose);
        Assert.Equal(new[] { "initialize", "factory", "start", "info", "status", "result", "read", "close-device", "release:4",
            "close-operation", "release:3", "release:2", "release:1", "uninitialize" }, api.Events);
        Assert.Empty(api.Owned);
    }

    [Theory]
    [InlineData("factory", false)]
    [InlineData("start", false)]
    [InlineData("info", false)]
    [InlineData("status", false)]
    [InlineData("result", true)]
    [InlineData("error", true)]
    [InlineData("read", true)]
    [InlineData("close-device", true)]
    [InlineData("close-operation", true)]
    public void FailureAtEachOwnershipStageStillReleasesEveryAcquiredReference(string failAt, bool shouldCloseOperation)
    {
        var api = new Api { FailAt = failAt };
        if (failAt == "error") { api.Statuses.Clear(); api.Statuses.Enqueue(3); }
        var error = Assert.Throws<IOException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, default));
        string expectedStep = failAt switch
        {
            "factory" => "RoGetActivationFactory(BluetoothDevice)",
            "start" => "BluetoothDevice.FromBluetoothAddressAsync",
            "info" => "QueryInterface(IAsyncInfo)",
            "status" => "IAsyncInfo.Status",
            "result" => "IAsyncOperation.GetResults",
            "error" => "IAsyncInfo.ErrorCode",
            "read" => "BluetoothDevice properties",
            "close-device" => "IClosable.Close(BluetoothDevice)",
            "close-operation" => "IAsyncInfo.Close",
            _ => throw new InvalidOperationException("Unknown ownership fixture stage.")
        };
        Assert.Equal(expectedStep, error.Data[BluetoothNativeFailure.ApiStepKey]);
        Assert.Equal(shouldCloseOperation, api.Events.Contains("close-operation"));
        Assert.Equal("uninitialize", api.Events[^1]);
        Assert.Empty(api.Owned);
        Assert.False(api.EarlyClose);
        Assert.False(api.WrongThread);
    }

    [Fact]
    public void FailedApartmentInitializationDoesNotUninitializeOrAcquireReferences()
    {
        var api = new Api { FailAt = "initialize" };
        Assert.Throws<IOException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, default));
        Assert.Equal(new[] { "initialize" }, api.Events);
        Assert.Empty(api.Owned);
    }

    [Theory]
    [InlineData("read", "close-device", "BluetoothDevice properties")]
    [InlineData("read", "close-operation", "BluetoothDevice properties")]
    [InlineData("result", "close-operation", "IAsyncOperation.GetResults")]
    [InlineData("read", "uninitialize", "BluetoothDevice properties")]
    public void PairedNativeAndCleanupFailuresPreserveThePrimaryObjectAndHResult(string primaryStep, string cleanupStep, string expectedApi)
    {
        var primary = new COMException("fixture primary native error", unchecked((int)0x80070005));
        var cleanup = new IOException("fixture cleanup error", unchecked((int)0x8007001F));
        var api = new Api();
        api.Failures[primaryStep] = primary;
        api.Failures[cleanupStep] = cleanup;

        var thrown = Assert.Throws<COMException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, default));

        Assert.Same(primary, thrown);
        Assert.Equal(unchecked((int)0x80070005), thrown.HResult);
        Assert.Equal(expectedApi, thrown.Data[BluetoothNativeFailure.ApiStepKey]);
        var failures = Assert.IsType<List<Exception>>(thrown.Data[BluetoothNativeFailure.CleanupFailuresKey]);
        Assert.Same(cleanup, Assert.Single(failures));
        Assert.Equal(unchecked((int)0x8007001F), cleanup.HResult);
        Assert.NotNull(cleanup.Data[BluetoothNativeFailure.ApiStepKey]);
        Assert.Empty(api.Owned);
        Assert.False(api.EarlyClose);
        Assert.Equal("uninitialize", api.Events[^1]);
    }

    [Fact]
    public void NativeCompletionErrorSurvivesFailedOperationCloseAndApartmentExit()
    {
        var close = new IOException("fixture close failure");
        var apartment = new IOException("fixture apartment failure");
        var api = new Api();
        api.Statuses.Clear(); api.Statuses.Enqueue(3);
        api.Failures["close-operation"] = close;
        api.Failures["uninitialize"] = apartment;

        var thrown = Assert.Throws<COMException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, default));

        Assert.Equal(unchecked((int)0x80004005), thrown.HResult);
        Assert.Equal("BluetoothDevice.FromBluetoothAddressAsync completion", thrown.Data[BluetoothNativeFailure.ApiStepKey]);
        var failures = Assert.IsType<List<Exception>>(thrown.Data[BluetoothNativeFailure.CleanupFailuresKey]);
        Assert.Equal(new Exception[] { close, apartment }, failures);
        Assert.Empty(api.Owned);
        Assert.DoesNotContain("result", api.Events);
    }

    [Fact]
    public void MultipleCleanupErrorsAreRetainedWithoutReplacingPrimaryAndMetadataIsBounded()
    {
        var primary = new COMException("fixture primary", unchecked((int)0x80070005));
        var api = new Api();
        api.Failures["read"] = primary;
        foreach (string step in new[] { "close-device", "close-operation", "uninitialize" })
            api.Failures[step] = new IOException(step);

        Assert.Same(primary, Assert.Throws<COMException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, default)));
        var failures = Assert.IsType<List<Exception>>(primary.Data[BluetoothNativeFailure.CleanupFailuresKey]);
        Assert.Equal(new[] { "close-device", "close-operation", "uninitialize" }, failures.Select(error => error.Message));
        Assert.Empty(api.Owned);

        Exception? retained = primary;
        for (int index = 0; index < 20; index++)
            Assert.True(BluetoothNativeFailure.PreserveCleanup(ref retained, new IOException("extra " + index), "fixture cleanup"));
        Assert.Equal(4, failures.Count);
        Assert.Same(primary, retained);
    }

    [Fact]
    public void AlreadyCancelledCallerDoesNotInitializeOrStartNativeWork()
    {
        var api = new Api();
        Assert.ThrowsAny<OperationCanceledException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, new CancellationToken(true)));
        Assert.Empty(api.Events);
    }

    [Fact]
    public void CancellationRequestsOnceThenDrainsAndReleasesLateSuccessfulResultWithoutReadingIt()
    {
        using var cancellation = new CancellationTokenSource();
        var api = new Api();
        api.Statuses.Clear();
        foreach (int status in new[] { 0, 0, 0, 1 }) api.Statuses.Enqueue(status);
        api.OnWait = () => cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, cancellation.Token));
        Assert.Equal(1, api.Cancels);
        Assert.Equal(0, api.Reads);
        Assert.Contains("result", api.Events);
        Assert.Contains("close-device", api.Events);
        Assert.False(api.EarlyClose);
        Assert.Empty(api.Owned);
        Assert.True(api.Events.IndexOf("close-device") < api.Events.IndexOf("close-operation"));
    }

    [Fact]
    public void FailedCancellationStillDrainsNativeTerminalStateAndCleansUp()
    {
        using var cancellation = new CancellationTokenSource();
        var api = new Api { CancelThrows = true };
        api.Statuses.Clear();
        foreach (int status in new[] { 0, 0, 0, 2 }) api.Statuses.Enqueue(status);
        api.OnWait = () => cancellation.Cancel();
        var error = Assert.ThrowsAny<OperationCanceledException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, cancellation.Token));
        var cancelError = Assert.IsType<IOException>(error.InnerException);
        Assert.Equal("cancel failed", cancelError.Message);
        Assert.Equal("IAsyncInfo.Cancel", cancelError.Data[BluetoothNativeFailure.ApiStepKey]);
        Assert.Equal(1, api.Cancels);
        Assert.False(api.EarlyClose);
        Assert.DoesNotContain("result", api.Events);
        Assert.Empty(api.Owned);
    }

    [Fact]
    public void TerminalNativeErrorClosesAndReleasesOperationBeforeApartmentExit()
    {
        var api = new Api(); api.Statuses.Clear(); api.Statuses.Enqueue(3);
        Assert.Throws<COMException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, default));
        Assert.DoesNotContain("result", api.Events);
        Assert.Contains("close-operation", api.Events);
        Assert.Empty(api.Owned);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void InvalidNativeStatusReleasesReferencesWithoutClosingUnprovenTerminalOperation(int status)
    {
        var api = new Api(); api.Statuses.Clear(); api.Statuses.Enqueue(status);
        Assert.Throws<IOException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, default));
        Assert.DoesNotContain("close-operation", api.Events);
        Assert.DoesNotContain("result", api.Events);
        Assert.Empty(api.Owned);
        Assert.Equal("uninitialize", api.Events[^1]);
    }

    [Fact]
    public void NativeCancellationWithoutCallerCancellationStillClosesAndReleases()
    {
        var api = new Api(); api.Statuses.Clear(); api.Statuses.Enqueue(2);
        Assert.ThrowsAny<OperationCanceledException>(() => BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", false, default));
        Assert.Contains("close-operation", api.Events);
        Assert.DoesNotContain("result", api.Events);
        Assert.Empty(api.Owned);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NullNativeResultRemainsUnknownWithoutInventingAnError(bool lowEnergy)
    {
        var api = new Api { NullDevice = true };
        Assert.Equal(new BluetoothConnection("AABBCCDDEEFF", null, LowEnergy: lowEnergy),
            BluetoothWinRtOwnership.Read(api, "AABBCCDDEEFF", lowEnergy, default));
        Assert.DoesNotContain("close-device", api.Events);
        Assert.Empty(api.Owned);
    }

    [Fact]
    public async Task CancelledExternalWaitCannotReleaseOwnedNativePointersBeforeCompletion()
    {
        using var release = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var api = new Api();
        api.Statuses.Clear(); api.Statuses.Enqueue(0); api.Statuses.Enqueue(1);
        api.OnWait = () => { entered.Set(); release.Wait(); };
        await using var source = new BluetoothWinRtSource(api);
        var owned = source.ReadAsync("AABBCCDDEEFF", false, cancellation.Token);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2)));
            var caller = owned.WaitAsync(cancellation.Token);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => caller);
            Assert.False(owned.IsCompleted);
            Assert.Equal(3, api.Owned.Count);
            Assert.DoesNotContain("close-operation", api.Events);
        }
        finally { release.Set(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owned);
        await source.DisposeAsync();
        Assert.False(api.WrongThread);
        Assert.Empty(api.Owned);
        Assert.Contains("close-device", api.Events);
        Assert.Equal("uninitialize", api.Events[^1]);
    }
}
