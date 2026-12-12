using System.ComponentModel;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class ProviderFailureTextTests
{
    [Fact]
    public void OriginalNativeTypeHResultWin32AndApiSurviveWrapperWithoutAnotherIOException()
    {
        var original = new Win32Exception(5, "Device enumeration denied");
        BluetoothNativeFailure.At(original, "CM_Get_Device_Interface_ListW");
        string text = ProviderFailureText.Describe(new IOException("Bluetooth watcher failed", original));
        Assert.StartsWith("IOException: Bluetooth watcher failed", text);
        Assert.DoesNotContain("IOException: IOException:", text);
        Assert.Contains("System.ComponentModel.Win32Exception", text);
        Assert.Contains($"HRESULT=0x{original.HResult:X8}", text);
        Assert.Contains("Win32=5", text);
        Assert.Contains("API=CM_Get_Device_Interface_ListW", text);
    }

    [Fact]
    public void LargeMessagesStayBoundedWithoutDroppingShortNativeCause()
    {
        var original = new Win32Exception(6, "Closed handle");
        BluetoothNativeFailure.At(original, "Bluetooth native operation");
        string text = ProviderFailureText.Describe(new IOException(new string('x', 5000), original));
        Assert.True(text.Length <= 1024);
        Assert.Contains("Win32=6", text);
        Assert.Contains("API=Bluetooth native operation", text);
    }

    [Fact]
    public async Task BackgroundFailureSnapshotPreservesOriginalNativeContext()
    {
        var original = new Win32Exception(5, "fixture native access failure");
        BluetoothNativeFailure.At(original, "CM_Get_Device_ID_ListW(BTHLE)");
        using var coordinator = new PollingCoordinator([new(new FailedWatch(original))]);
        var snapshot = await coordinator.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(5));
        string text = Assert.Single(snapshot.Errors).Value;
        Assert.StartsWith("IOException: Bluetooth watcher failed", text);
        Assert.DoesNotContain("IOException: IOException:", text);
        Assert.Contains("System.ComponentModel.Win32Exception", text);
        Assert.Contains("Win32=5", text);
        Assert.Contains("API=CM_Get_Device_ID_ListW(BTHLE)", text);
    }

    [Fact]
    public void CleanupFailureDoesNotReplaceTheOriginalNativeCodeInDiagnostics()
    {
        var original = new Win32Exception(5, "fixture primary failure");
        var cleanup = new Win32Exception(6, "fixture close failure");
        BluetoothNativeFailure.At(original, "BluetoothDevice properties");
        BluetoothNativeFailure.At(cleanup, "IClosable.Close(BluetoothDevice)");
        original.Data[BluetoothNativeFailure.CleanupFailuresKey] = new List<Exception> { cleanup };
        string text = ProviderFailureText.Describe(original);
        Assert.Contains("Win32=5", text);
        Assert.Contains("API=BluetoothDevice properties", text);
        Assert.Contains("cleanup:", text);
        Assert.Contains("Win32=6", text);
        Assert.Contains("IClosable.Close(BluetoothDevice)", text);
    }

    private sealed class FailedWatch(Exception original) : IBackgroundDeviceProvider
    {
        public string Name => "fixture-native-failure";
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken token = default)
            => throw new InvalidOperationException("Background provider must not use a second poller.");
        public Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken token)
            => Task.FromException(new IOException("Bluetooth watcher failed", original));
        public void RequestBackgroundRefresh() { }
    }
}
