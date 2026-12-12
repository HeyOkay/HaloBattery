using System.Runtime.InteropServices;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class WindowsGamingInputNativeTests
{
    private sealed class Api : IWindowsGamingInputApi
    {
        public readonly List<string> Calls = [];
        public readonly HashSet<nint> Owned = [];
        public int EmptySnapshots, Vectors, InitializeThread, UninitializeThread;
        public ApartmentState Apartment;
        public bool InitializationFails, AcquisitionFails, BatteryFails;
        public int CountControllers = 2;
        public Action? OnReport;
        public WgiReading Report = new(0x045e, 0x028e, "Xbox controller", true, "Discharging", 50, 100, null);
        public void Initialize()
        {
            InitializeThread = Environment.CurrentManagedThreadId; Calls.Add("init");
            Apartment = Thread.CurrentThread.GetApartmentState();
            if (InitializationFails) throw new COMException();
        }
        public void Uninitialize()
        {
            Assert.Empty(Owned);
            UninitializeThread = Environment.CurrentManagedThreadId; Calls.Add("uninit");
        }
        public nint GetControllers()
        {
            Vectors++; nint vector = 100 + Vectors; Assert.True(Owned.Add(vector));
            return vector;
        }
        public uint Count(nint vector) => Vectors <= EmptySnapshots ? 0 : (uint)CountControllers;
        public nint GetAt(nint vector, uint index)
        {
            if (AcquisitionFails) throw new IOException();
            nint controller = (nint)(index + 1); Assert.True(Owned.Add(controller)); return controller;
        }
        public bool IsGamepad(nint controller) => controller == 1;
        public WgiReading ReadReport(nint controller)
        {
            Calls.Add("report"); OnReport?.Invoke();
            if (BatteryFails) throw new COMException();
            return Report;
        }
        public WgiReading ReadIdentity(nint controller) => Report with { Status = null, Remaining = null, Full = null, Rate = null };
        public void Release(nint pointer) { Assert.True(Owned.Remove(pointer)); Calls.Add("release"); }
    }

    [Fact]
    public void EmptyDiscoveryIsBoundedAndReleasesEverySnapshot()
    {
        var api = new Api { EmptySnapshots = int.MaxValue };
        var delays = new List<TimeSpan>();
        var result = WindowsGamingInputNative.Read(api, default, (duration, _) => delays.Add(duration));
        Assert.Empty(result.Reports); Assert.Empty(result.Errors);
        Assert.Equal(31, api.Vectors);
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromMilliseconds(100), 30)
            .Append(TimeSpan.FromMilliseconds(300)), delays);
        Assert.Empty(api.Owned); Assert.Equal("uninit", api.Calls[^1]);
    }

    [Fact]
    public void DiscoverySettlesThenFiltersNonGamepadsWithoutChangingRawReport()
    {
        var api = new Api { EmptySnapshots = 2 };
        var delays = new List<TimeSpan>();
        var result = WindowsGamingInputNative.Read(api, default, (duration, _) => delays.Add(duration));
        Assert.Equal(api.Report, Assert.Single(result.Reports)); Assert.Empty(result.Errors);
        Assert.Equal(new[] { 100d, 100d, 300d }, delays.Select(duration => duration.TotalMilliseconds));
        Assert.Empty(api.Owned);
    }

    [Fact]
    public void MissingBatteryKeepsIdentityAndUnknownValues()
    {
        var api = new Api { BatteryFails = true };
        var result = WindowsGamingInputNative.Read(api, default, (_, _) => { });
        var report = Assert.Single(result.Reports);
        Assert.Equal(api.Report.VendorId, report.VendorId); Assert.Equal(api.Report.Name, report.Name);
        Assert.Null(report.Status); Assert.Null(report.Remaining); Assert.Null(report.Full); Assert.Null(report.Rate);
        Assert.Equal("WGI battery unavailable: COMException", Assert.Single(result.Errors));
        Assert.Empty(api.Owned);
    }

    [Fact]
    public void ControllerDisappearingReleasesVectorAndPreservesFailureDiagnostic()
    {
        var api = new Api { AcquisitionFails = true };
        var result = WindowsGamingInputNative.Read(api, default, (_, _) => { });
        Assert.Empty(result.Reports);
        Assert.Equal("WGI unavailable: IOException", Assert.Single(result.Errors));
        Assert.Empty(api.Owned); Assert.Equal("uninit", api.Calls[^1]);
    }

    [Fact]
    public void CancelDuringDiscoveryUninitializesAfterReleasingTheVector()
    {
        var api = new Api { EmptySnapshots = int.MaxValue };
        using var stop = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => WindowsGamingInputNative.Read(api, stop.Token,
            (_, token) => { stop.Cancel(); token.ThrowIfCancellationRequested(); }));
        Assert.Empty(api.Owned); Assert.Equal("uninit", api.Calls[^1]);
    }

    [Fact]
    public void CancelBetweenControllersReleasesTheCurrentControllerAndVector()
    {
        var api = new Api();
        using var stop = new CancellationTokenSource();
        api.OnReport = stop.Cancel;
        Assert.ThrowsAny<OperationCanceledException>(() => WindowsGamingInputNative.Read(api, stop.Token, (_, _) => { }));
        Assert.Empty(api.Owned); Assert.Equal("uninit", api.Calls[^1]);
    }

    [Fact]
    public void FailedInitializationDoesNotUninitializeAnUnownedApartment()
    {
        var api = new Api { InitializationFails = true };
        var result = WindowsGamingInputNative.Read(api, default, (_, _) => { });
        Assert.Equal(new[] { "init" }, api.Calls);
        Assert.Equal("WGI unavailable: COMException", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task NativeSessionAndCleanupStayOnOneMtaWorker()
    {
        var api = new Api(); int caller = Environment.CurrentManagedThreadId;
        await WindowsGamingInputNative.ReadAsync(api, default);
        Assert.NotEqual(caller, api.InitializeThread);
        Assert.Equal(api.InitializeThread, api.UninitializeThread);
        Assert.Equal(ApartmentState.MTA, api.Apartment);
        Assert.Empty(api.Owned);
    }

    [Fact]
    public void AlreadyCancelledRequestNeverStartsNativeAcquisition()
    {
        var api = new Api();
        using var stop = new CancellationTokenSource(); stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => { _ = WindowsGamingInputNative.ReadAsync(api, stop.Token); });
        Assert.Empty(api.Calls);
    }

    [Theory]
    [InlineData(0, "NotPresent")]
    [InlineData(1, "Discharging")]
    [InlineData(2, "Idle")]
    [InlineData(3, "Charging")]
    [InlineData(123, "123")]
    public void NativeStatusNamesMatchThePreviousProjection(int value, string expected) =>
        Assert.Equal(expected, WindowsGamingInputAbi.StatusName(value));
}
