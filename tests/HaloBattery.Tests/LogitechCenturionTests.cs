using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

public sealed class LogitechCenturionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task All1686GoldenRecordsReplayInEitherOrder(bool reverse)
    {
        var records = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository()).Observations.Where(r => r.Provider == "logitech_centurion").ToArray();
        Assert.Equal(1686, records.Length); if (reverse) Array.Reverse(records);
        var grouped = await LogitechCenturionAdapters.ReplayGroupsAsync(records); Assert.Equal(2, grouped.Count);
        Assert.All(grouped, r => Assert.Contains(r, records)); Assert.Equal(grouped.Count, grouped.Distinct().Count());
        var coverage = await new GoldenReplayRunner(new GoldenAdapterRegistry(LogitechCenturionAdapters.Create())).ReplayAsync(records.Except(grouped));
        Assert.Equal(0, coverage.Pending); Assert.Equal(1686, coverage.Replayed + grouped.Count);
    }
    [Fact]
    public async Task DiscoveryCacheOfflineAndRecoveryUseActualProtocol()
    {
        var clock = new LogitechCenturionAdapters.Clock(); var bus = new LogitechCenturionAdapters.ReceiverTransport(clock); var provider = new LogitechCenturionProvider(bus, clock);
        Assert.Equal(0, bus.Opens); Assert.Equal(80, (await provider.PollAsync()).Single().Level); int before = bus.Writes;
        Assert.Equal(80, (await provider.PollAsync()).Single().Level); Assert.Equal(1, bus.Writes - before);
        bus.Off = true; Assert.Empty(await provider.PollAsync()); bus.Off = false;
        before = bus.Writes; Assert.Equal(80, (await provider.PollAsync()).Single().Level); Assert.Equal(1, bus.Writes - before);
        bus.Reject = true; Assert.Empty(await provider.PollAsync());
        bus.Reject = false; bus.BatteryIndex = 7; before = bus.Writes; Assert.Equal(80, (await provider.PollAsync()).Single().Level); Assert.True(bus.Writes - before > 1); Assert.Equal(bus.Opens, bus.Closes);
    }
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public async Task DynamicBridgeAndChargingStates(int state, bool charging)
    {
        var clock = new LogitechCenturionAdapters.Clock(); var bus = new LogitechCenturionAdapters.ReceiverTransport(clock) { BridgeIndex = 6, BatteryIndex = 7, State = state, Level = 0 };
        var provider = new LogitechCenturionProvider(bus, clock); var status = (await provider.PollAsync()).Single(); Assert.Equal(0, status.Level); Assert.Equal(charging, status.Charging);
        bus.Level = 100; Assert.Equal(100, (await provider.PollAsync()).Single().Level); bus.Level = 101; Assert.Empty(await provider.PollAsync());
    }
    [Fact]
    public async Task LegacyFallbackAndPowerOffAreBounded()
    {
        var clock = new LogitechCenturionAdapters.Clock(); var bus = new LogitechCenturionAdapters.ReceiverTransport(clock) { LegacyMode = true, Level = 55, State = 1 };
        var provider = new LogitechCenturionProvider(bus, clock); var status = (await provider.PollAsync()).Single(); Assert.Equal(55, status.Level); Assert.True(status.Charging);
        bus.PowerOff = true; Assert.Empty(await provider.PollAsync()); Assert.Contains(provider.Diagnostics, s => s.Contains("headset off", StringComparison.Ordinal)); Assert.Equal(bus.Opens, bus.Closes);
    }
    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public async Task LegacyConsumesAtMostFourMatchingReportIds(int noiseCount, bool readable)
    {
        var clock = new LogitechCenturionAdapters.Clock(); var bus = new LogitechCenturionAdapters.ReceiverTransport(clock) { LegacyMode = true, LegacyNoiseCount = noiseCount };
        var output = await new LogitechCenturionProvider(bus, clock).PollAsync(); Assert.Equal(readable ? 1 : 0, output.Count); Assert.Equal(bus.Opens, bus.Closes);
    }
    private static HidDeviceInfo X3(string path = "X3") => new(Encoding.UTF8.GetBytes(path), 0x046d, 0x0b45, null, 0, null, null, 0xffa0, 1, 3);
    [Fact]
    public async Task X3IsReadDuringNormalPollWithThe5023Exchange()
    {
        // The three 50/23 exchanges in HeadsetControl's layout, with the indexes reported for a
        // 046D:0B45 receiver (bridge index 3, battery feature 5): level 78 and a discharging
        // state. The reply frame is built for the test (software id 01, as Halo sends), not a
        // hardware capture.
        var steps = new List<HidReplayStep> { new(HidReplayOperation.Enumerate) { VendorId = 0x046d, Devices = [X3("x3")] } };
        steps.AddRange(BatteryExchange());
        steps.Add(new(HidReplayOperation.Read) { Length = 64, TimeoutMilliseconds = 100, Response = Wire("50 23 0b 00 03 10 00 06 00 05 01 4e 50 00") });
        steps.Add(new(HidReplayOperation.Close));
        var bus = new MockHidTransport(steps);
        var status = Assert.Single(await new LogitechCenturionProvider(bus).PollAsync());
        Assert.Equal("logitech-centurion:0b45", status.Key); Assert.Equal("Logitech PRO X 3 LIGHTSPEED", status.Name);
        Assert.Equal(78, status.Level); Assert.False(status.Charging); Assert.True(status.ChargingKnown); Assert.Equal("headset", status.Kind);
        bus.AssertComplete();
    }
    [Fact]
    public async Task X3DisconnectedAndNonX3DevicePathsAreRefusedWithoutLevel()
    {
        var disconnected = new List<HidReplayStep> { new(HidReplayOperation.Enumerate) { VendorId = 0x046d, Devices = [X3("x3")] } };
        disconnected.AddRange(BatteryExchange());
        disconnected.Add(new(HidReplayOperation.Read) { Length = 64, TimeoutMilliseconds = 100, Response = Wire("50 23 0b 00 03 00 00 00 00") });
        disconnected.Add(new(HidReplayOperation.Close));
        var bus = new MockHidTransport(disconnected); var provider = new LogitechCenturionProvider(bus);
        Assert.Empty(await provider.PollAsync()); Assert.Contains(provider.Diagnostics, s => s.Contains("headset disconnected", StringComparison.Ordinal));
        bus.AssertComplete();
        // Normal polling filters on the vendor collection (as it does for the PRO X 2);
        // the strict interface check belongs to the diagnostic path.
        foreach (var entries in new HidDeviceInfo[][] { [X3() with { UsagePage = 0xff13 }], [X3() with { Usage = 2 }] })
        {
            var other = new MockHidTransport([new(HidReplayOperation.Enumerate) { VendorId = 0x046d, Devices = entries }]);
            Assert.Empty(await new LogitechCenturionProvider(other).PollAsync()); other.AssertComplete();
        }
    }
    [Fact]
    public async Task X3DiagnosticNeedsAcknowledgementAndSingleStrictTarget()
    {
        var empty = new MockHidTransport([]); Assert.Null(await new LogitechCenturionProvider(empty).ProbeX3DiagnosticAsync(false)); empty.AssertComplete();
        foreach (var entries in new HidDeviceInfo[][] { [X3("a"), X3("b")], [X3() with { VendorId = 0x1234 }], [X3() with { InterfaceNumber = 2 }], [X3() with { UsagePage = 0xff13 }], [X3() with { Usage = 2 }], [X3() with { Path = [] }] })
        {
            var bus = new MockHidTransport([new(HidReplayOperation.Enumerate) { VendorId = 0x046d, Devices = entries }]); Assert.Null(await new LogitechCenturionProvider(bus).ProbeX3DiagnosticAsync(true)); bus.AssertComplete();
        }
    }
    private static byte[] Wire(string hex, int size = 64) { var result = new byte[size]; Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal)).CopyTo(result, 0); return result; }
    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    public async Task DiagnosticCapsAndDuplicateReceiverUseCapturedThreeRequests(int size)
    {
        var steps = new List<HidReplayStep>
        {
            new(HidReplayOperation.Enumerate) { VendorId = 0x046d, Devices = [X3("A"), X3("a")] },
            new(HidReplayOperation.OpenPath) { Request = Encoding.UTF8.GetBytes("A") },
            new(HidReplayOperation.GetReportLengths) { ReportLengths = new(size, size, 0) }
        };
        void Write(string hex) => steps.Add(new(HidReplayOperation.Write) { Request = Wire(hex, size), Result = size });
        void Read(string hex) => steps.Add(new(HidReplayOperation.Read) { Length = size, TimeoutMilliseconds = 100, Response = Wire(hex, size) });
        Write("50 23 05 00 00 01 00 03"); Read("50 23 06 00 00 01 03 00 01");
        Write("50 23 0a 00 03 11 00 05 00 00 01 01 04"); Read("50 23 03 00 03 11"); Read("50 23 0b 00 03 10 00 06 00 00 01 05 00 03");
        Write("50 23 08 00 03 11 00 03 00 05 01"); Read("50 23 03 00 03 11"); Read("50 23 0b 00 03 10 00 06 00 05 01 4e 50 00");
        steps.Add(new(HidReplayOperation.Close)); var bus = new MockHidTransport(steps); var status = await new LogitechCenturionProvider(bus).ProbeX3DiagnosticAsync(true);
        Assert.NotNull(status); Assert.Equal(78, status.Level); Assert.False(status.Charging); Assert.True(status.ChargingKnown); bus.AssertComplete();
    }
    [Theory]
    [InlineData(0, 64)]
    [InlineData(63, 64)]
    [InlineData(64, 63)]
    [InlineData(32769, 64)]
    [InlineData(64, 32769)]
    public async Task InvalidCapsRefuseBeforeOutputAndAlwaysClose(int input, int output)
    {
        var bus = new MockHidTransport([
            new(HidReplayOperation.OpenPath) { Request = Encoding.UTF8.GetBytes("x3") },
            new(HidReplayOperation.GetReportLengths) { ReportLengths = new(input, output, 0) },
            new(HidReplayOperation.Close)
        ]);
        await Assert.ThrowsAsync<ArgumentException>(() => new LogitechCenturionProvider(bus).ReadX3Async(Encoding.UTF8.GetBytes("x3"))); bus.AssertComplete();
    }
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(66)]
    public async Task IncompletePaddedOutputNeverReads(int count)
    {
        var bus = new MockHidTransport([
            new(HidReplayOperation.OpenPath) { Request = Encoding.UTF8.GetBytes("x3") },
            new(HidReplayOperation.GetReportLengths) { ReportLengths = new(65, 65, 0) },
            new(HidReplayOperation.Write) { Request = Wire("50 23 05 00 00 01 00 03", 65), Result = count },
            new(HidReplayOperation.Close)
        ]);
        await Assert.ThrowsAsync<IOException>(() => new LogitechCenturionProvider(bus).ReadX3Async(Encoding.UTF8.GetBytes("x3"))); bus.AssertComplete();
    }
    [Fact]
    public async Task AlreadyCancelledPollAndDiagnosticNeverEnumerateOrOpen()
    {
        var bus = new MockHidTransport([]); var provider = new LogitechCenturionProvider(bus); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.ProbeX3DiagnosticAsync(true, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.ReadX3Async(Encoding.UTF8.GetBytes("x3"), cancellation.Token)); bus.AssertComplete();
    }
    private static List<HidReplayStep> BatteryExchange()
    {
        HidReplayStep Write(string hex) => new(HidReplayOperation.Write) { Request = Wire(hex), Result = 64 };
        HidReplayStep Read(string hex) => new(HidReplayOperation.Read) { Length = 64, TimeoutMilliseconds = 100, Response = Wire(hex) };
        return [
            new(HidReplayOperation.OpenPath) { Request = Encoding.UTF8.GetBytes("x3") },
            new(HidReplayOperation.GetReportLengths),
            Write("50 23 05 00 00 01 00 03"), Read("50 23 06 00 00 01 03 00 01"),
            Write("50 23 0a 00 03 11 00 05 00 00 01 01 04"), Read("50 23 03 00 03 11"), Read("50 23 0b 00 03 10 00 06 00 00 01 05 00 03"),
            Write("50 23 08 00 03 11 00 03 00 05 01")
        ];
    }
    [Fact]
    public async Task DiagnosticIgnoresForeignAcksAndFunctionsAndStopsAfterEightReadsWithoutFallback()
    {
        var steps = BatteryExchange();
        foreach (string frame in new[] {
            "50 23 03 00 03 11", // receiver ACK
            "50 23 0b 00 04 10 00 06 00 05 01 4e 50 00", // other bridge
            "50 23 0b 00 03 10 00 06 00 06 01 4e 50 00", // other battery feature
            "50 23 0b 00 03 10 00 06 00 05 02 4e 50 00", // other function
            "50 23 0b 01 03 10 00 06 00 05 01 4e 50 00", // fragmented
            "50 23 0b 00 03 10 00 05 00 05 01 4e 50 00", // size mismatch
            "50 23 0b 00 03 10 00 06 01 05 01 4e 50 00", // notification
            "51 0b 00 03 10 00 06 00 05 01 4e 50 00" // X2 cannot answer X3
        }) steps.Add(new(HidReplayOperation.Read) { Length = 64, TimeoutMilliseconds = 100, Response = Wire(frame) });
        steps.Add(new(HidReplayOperation.Close)); var bus = new MockHidTransport(steps);
        await Assert.ThrowsAsync<TimeoutException>(() => new LogitechCenturionProvider(bus).ReadX3Async(Encoding.UTF8.GetBytes("x3"))); bus.AssertComplete();
    }
    [Theory]
    [InlineData("50 23 0b 00 03 10 00 06 00 05 01 4e 50 03", 78, false, false)]
    [InlineData("50 23 09 00 03 10 00 04 00 05 01 4e", 78, false, false)]
    [InlineData("50 23 0b 00 03 10 00 06 00 05 01 64 50 02", 100, true, true)]
    public async Task DiagnosticPreservesLevelWhenChargingUnknown(string frame, int level, bool charging, bool known)
    {
        var steps = BatteryExchange(); steps.Add(new(HidReplayOperation.Read) { Length = 64, TimeoutMilliseconds = 100, Response = Wire(frame) }); steps.Add(new(HidReplayOperation.Close));
        var bus = new MockHidTransport(steps); Assert.Equal((level, charging, known), await new LogitechCenturionProvider(bus).ReadX3Async(Encoding.UTF8.GetBytes("x3"))); bus.AssertComplete();
    }
    [Fact]
    public async Task CancellationAfterOutputClosesBeforeAnyRead()
    {
        using var cancellation = new CancellationTokenSource();
        var bus = new MockHidTransport([
            new(HidReplayOperation.OpenPath) { Request = Encoding.UTF8.GetBytes("x3") },
            new(HidReplayOperation.GetReportLengths),
            new(HidReplayOperation.Write) { Request = Wire("50 23 05 00 00 01 00 03"), Result = 64 },
            new(HidReplayOperation.Close)
        ]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new LogitechCenturionProvider(new CancelOnWrite(bus, cancellation)).ReadX3Async(Encoding.UTF8.GetBytes("x3"), cancellation.Token)); bus.AssertComplete();
    }
    private sealed class CancelOnWrite(IHidTransport inner, CancellationTokenSource cancellation) : IHidTransport
    {
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => new Device(inner.OpenPath(path), cancellation);
        private sealed class Device(IHidDevice inner, CancellationTokenSource cancellation) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) { int count = inner.Write(report); cancellation.Cancel(); return count; }
            public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
            public byte[] Read(int length, int timeoutMilliseconds) => inner.Read(length, timeoutMilliseconds);
            public void Dispose() => inner.Dispose();
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
            public void SetNonBlocking(bool value) => throw new InvalidOperationException();
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
        }
    }
}
