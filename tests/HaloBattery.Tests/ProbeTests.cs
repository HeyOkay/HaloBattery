using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Transport;
using HaloBattery.Tray;
using NSubstitute;

namespace HaloBattery.Tests;

public sealed class ProbeTests
{
    private static readonly AppPaths Paths = new(
        @"D:\ProbeTests\Application",
        @"D:\ProbeTests\Profile",
        @"D:\ProbeTests\AppData",
        Portable: false,
        PortableRequested: false,
        ExplicitProfile: true);

    private sealed class FakeHidTransport : IHidTransport
    {
        public IReadOnlyList<HidDeviceInfo> Interfaces { get; set; } = [];
        public FakeHidDevice Device { get; } = new();
        public List<byte[]> OpenedPaths { get; } = [];
        public Exception? EnumerationError { get; set; }
        public int EnumerationCount { get; private set; }

        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            EnumerationCount++;
            if (EnumerationError is not null)
                throw EnumerationError;
            return Interfaces;
        }

        public IHidDevice OpenPath(byte[] path)
        {
            OpenedPaths.Add(path.ToArray());
            return Device;
        }
    }

    private sealed class FakeHidDevice : IHidDevice
    {
        public byte[] Input { get; set; } = [0, 0x11, 0x22];
        public Exception? ReadError { get; set; }
        public int ReadLength { get; private set; }
        public int ReadTimeout { get; private set; }
        public int ReadCount { get; private set; }
        public int DisposeCount { get; private set; }
        public int ActiveRequestCount { get; private set; }

        public byte[] Read(int length, int timeoutMilliseconds)
        {
            ReadCount++;
            ReadLength = length;
            ReadTimeout = timeoutMilliseconds;
            if (ReadError is not null)
                throw ReadError;
            return Input.ToArray();
        }

        public int Write(ReadOnlySpan<byte> report)
        {
            ActiveRequestCount++;
            throw new InvalidOperationException("Probe must not send an output report.");
        }

        public int SendFeatureReport(ReadOnlySpan<byte> report)
        {
            ActiveRequestCount++;
            throw new InvalidOperationException("Probe must not send a feature report.");
        }

        public byte[] GetFeatureReport(byte reportId, int length)
        {
            ActiveRequestCount++;
            throw new InvalidOperationException("Probe must not request a feature report.");
        }

        public void SetNonBlocking(bool nonBlocking)
        {
            throw new InvalidOperationException("Probe must use the requested bounded input read.");
        }

        public byte[]? GetReportDescriptor(int maximumLength = 4096)
        {
            throw new InvalidOperationException("Probe must not query extra HID metadata.");
        }

        public HidReportLengths? GetReportLengths()
        {
            throw new InvalidOperationException("Probe must not query extra HID metadata.");
        }

        public void Dispose()
        {
            DisposeCount++;
        }
    }

    private sealed class HealthProvider : IDeviceProvider, IProviderHealth
    {
        public string Name => "health";
        public IReadOnlyList<string> Diagnostics { get; set; } = ["A normal diagnostic line"];
        public IReadOnlyList<string> ReadErrors { get; set; } = [];
        public IReadOnlyList<DeviceStatus> Devices { get; set; } = [];

        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Devices);
        }
    }

    private sealed class CancelledProvider : IDeviceProvider
    {
        public string Name => "cancelled";
        public IReadOnlyList<string> Diagnostics => [];

        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromException<IReadOnlyList<DeviceStatus>>(
                new OperationCanceledException("Cancelled by fake provider."));
        }
    }

    private static HidDeviceInfo Interface(byte[] path, ushort usagePage = 0xFF00)
    {
        return new(path, 0x1234, 0x5678, null, 0, "Fake manufacturer", "Fake device",
            usagePage, 1, 2);
    }

    public static IEnumerable<object[]> InvalidArguments()
    {
        yield return new object[] { Array.Empty<string>() };
        yield return new object[] { new[] { "--json" } };
        yield return new object[] { new[] { "--probe", "--unknown" } };
        yield return new object[] { new[] { "--probe", "--probe" } };
        yield return new object[] { new[] { "--probe", "--timeout" } };
        yield return new object[] { new[] { "--probe", "--timeout", "--json" } };
        yield return new object[] { new[] { "--probe", "--profile-dir" } };
        yield return new object[] { new[] { "--probe", "--timeout", "0" } };
        yield return new object[] { new[] { "--probe", "--timeout", "121" } };
        yield return new object[] { new[] { "--probe", "--read-timeout", "-1" } };
        yield return new object[] { new[] { "--probe", "--read-timeout", "5001" } };
        yield return new object[] { new[] { "--probe", "--read-input" } };
        yield return new object[] { new[] { "--probe", "--hid-path-hex", "ABCD" } };
        yield return new object[] { new[] { "--probe", "--read-input", "--hid-path-hex", "00" } };
        yield return new object[] { new[] { "--probe", "--read-input", "--hid-path-hex", "" } };
    }

    [Theory]
    [MemberData(nameof(InvalidArguments))]
    public void InvalidArgumentsAreRejectedBeforeAnyTransportIsCreated(string[] arguments)
    {
        Assert.Throws<ArgumentException>(() => ProbeOptions.Parse(arguments));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("GG")]
    public void InvalidHexIsAFormatError(string hex)
    {
        Assert.Throws<FormatException>(() => ProbeOptions.Parse(
            ["--probe", "--read-input", "--hid-path-hex", hex]));
    }

    [Theory]
    [InlineData("--timeout")]
    [InlineData("--read-timeout")]
    public void IntegerOverflowRemainsDistinctForMainToReportAsInvalidArguments(string option)
    {
        Assert.Throws<OverflowException>(() => ProbeOptions.Parse(
            ["--probe", option, "999999999999999999999999"]));
    }

    [Fact]
    public void DefaultsAndExplicitHexBytesArePreserved()
    {
        var defaults = ProbeOptions.Parse(["--probe"]);
        Assert.False(defaults.Json);
        Assert.False(defaults.ReadInput);
        Assert.Null(defaults.HidPath);
        Assert.Equal(500, defaults.ReadTimeout);
        Assert.Equal(15, defaults.Timeout);

        var selected = ProbeOptions.Parse(
            ["--probe", "--json", "--read-input", "--hid-path-hex", "AB CD"]);
        Assert.True(selected.Json);
        Assert.True(selected.ReadInput);
        Assert.Equal(new byte[] { 0xAB, 0xCD }, selected.HidPath);
    }

    [Theory]
    [InlineData("0", "1")]
    [InlineData("5000", "120")]
    public void TimeoutBoundariesAreAccepted(string readTimeout, string timeout)
    {
        var options = ProbeOptions.Parse(
            ["--probe", "--read-input", "--hid-path-hex", "41",
             "--read-timeout", readTimeout, "--timeout", timeout]);
        Assert.Equal(int.Parse(readTimeout), options.ReadTimeout);
        Assert.Equal(int.Parse(timeout), options.Timeout);
    }

    [Fact]
    public async Task EnumerationOnlyNeverOpensADeviceAndPollsAnInjectedProvider()
    {
        var hid = new FakeHidTransport
        {
            Interfaces = [Interface([0x41])]
        };
        var provider = Substitute.For<IDeviceProvider>();
        provider.Name.Returns("substitute");
        provider.Diagnostics.Returns(new[] { "Fake provider diagnostic" });
        provider.PollAsync(Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<IReadOnlyList<DeviceStatus>>(
                [new("fake:one", "Fake mouse", 65, Source: "substitute")]));

        var result = await ProbeRunner.RunAsync(
            ProbeOptions.Parse(["--probe"]), Paths, hid, [provider]);

        Assert.Empty(result.Errors);
        Assert.Equal(65, Assert.Single(result.Devices).Level);
        Assert.Single(result.Hid);
        Assert.Equal(1, hid.EnumerationCount);
        Assert.Empty(hid.OpenedPaths);
        await provider.Received(1).PollAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TypedHealthErrorsCannotBeHiddenByNormalDiagnosticsOrRetainedReadings()
    {
        var provider = new HealthProvider
        {
            ReadErrors = ["Native snapshot failed"],
            Devices = [new("fake:cached", "Retained mouse", 75,
                Online: false, Source: "health", PollingStale: true)]
        };

        var failed = await ProbeRunner.RunAsync(
            ProbeOptions.Parse(["--probe"]), Paths, new FakeHidTransport(), [provider]);

        Assert.Equal(new[] { "health: Native snapshot failed" }, failed.Errors);
        Assert.Equal(75, Assert.Single(failed.Devices).Level);

        provider.ReadErrors = [];
        provider.Diagnostics = ["FAILURE is just fixture text, not typed health"];
        var recovered = await ProbeRunner.RunAsync(
            ProbeOptions.Parse(["--probe"]), Paths, new FakeHidTransport(), [provider]);
        Assert.Empty(recovered.Errors);
    }

    [Fact]
    public async Task PassiveReadUsesOnlyExactEnumeratedVendorPathAndDisposesIt()
    {
        byte[] selectedPath = [0x80, 0xFE, 0x41];
        var hid = new FakeHidTransport
        {
            Interfaces = [Interface([0x42]), Interface(selectedPath)]
        };
        var options = ProbeOptions.Parse(
            ["--probe", "--read-input", "--hid-path-hex", "80FE41", "--read-timeout", "123"]);

        var result = await ProbeRunner.RunAsync(options, Paths, hid, []);

        Assert.Empty(result.Errors);
        Assert.Equal(selectedPath, Assert.Single(hid.OpenedPaths));
        Assert.NotNull(result.Read);
        Assert.Equal("80FE41", result.Read.PathHex);
        Assert.Equal("001122", result.Read.DataHex);
        Assert.Equal(3, result.Read.Length);
        Assert.Equal(64, hid.Device.ReadLength);
        Assert.Equal(123, hid.Device.ReadTimeout);
        Assert.Equal(1, hid.Device.ReadCount);
        Assert.Equal(1, hid.Device.DisposeCount);
        Assert.Equal(0, hid.Device.ActiveRequestCount);
    }

    [Theory]
    [InlineData(false, 0xFF00)]
    [InlineData(true, 0x0001)]
    [InlineData(true, 0x000C)]
    [InlineData(true, 0xFEFF)]
    public async Task MissingOrNonVendorCollectionCannotBeOpened(bool selectedExists, ushort usagePage)
    {
        var hid = new FakeHidTransport
        {
            Interfaces = [Interface(selectedExists ? [0x41] : [0x42], usagePage)]
        };
        var options = ProbeOptions.Parse(
            ["--probe", "--read-input", "--hid-path-hex", "41"]);

        var result = await ProbeRunner.RunAsync(options, Paths, hid, []);

        Assert.Single(result.Errors);
        Assert.Null(result.Read);
        Assert.Empty(hid.OpenedPaths);
        Assert.Equal(0, hid.Device.ReadCount);
        Assert.Equal(0, hid.Device.ActiveRequestCount);
    }

    [Fact]
    public async Task PassiveReadFailureStillDisposesWithoutSendingFeatureOrOutputReports()
    {
        var hid = new FakeHidTransport
        {
            Interfaces = [Interface([0x41])]
        };
        hid.Device.ReadError = new IOException("Fake input failure");

        var result = await ProbeRunner.RunAsync(
            ProbeOptions.Parse(["--probe", "--read-input", "--hid-path-hex", "41"]),
            Paths, hid, []);

        Assert.Single(result.Errors);
        Assert.Null(result.Read);
        Assert.Equal(1, hid.Device.DisposeCount);
        Assert.Equal(0, hid.Device.ActiveRequestCount);
    }

    [Fact]
    public async Task PassiveReadSilenceIsAnEmptySuccessfulRead()
    {
        var hid = new FakeHidTransport
        {
            Interfaces = [Interface([0x41])]
        };
        hid.Device.Input = [];

        var result = await ProbeRunner.RunAsync(
            ProbeOptions.Parse(["--probe", "--read-input", "--hid-path-hex", "41"]),
            Paths, hid, []);

        Assert.Empty(result.Errors);
        Assert.NotNull(result.Read);
        Assert.Equal(0, result.Read.Length);
        Assert.Equal("", result.Read.DataHex);
        Assert.Equal(1, hid.Device.DisposeCount);
    }

    [Fact]
    public async Task ProviderCancellationProducesAnErroredReport()
    {
        var result = await ProbeRunner.RunAsync(
            ProbeOptions.Parse(["--probe"]), Paths, new FakeHidTransport(),
            [new CancelledProvider()]);

        Assert.Empty(result.Devices);
        Assert.Contains(result.Errors, error => error.StartsWith("cancelled: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HidEnumerationFailureProducesAnErroredReportWithoutOpeningAPath()
    {
        var hid = new FakeHidTransport
        {
            EnumerationError = new IOException("Fake enumeration failure")
        };

        var result = await ProbeRunner.RunAsync(
            ProbeOptions.Parse(["--probe"]), Paths, hid, []);

        Assert.Equal(new[] { "HID: Fake enumeration failure" }, result.Errors);
        Assert.Empty(result.Hid);
        Assert.Empty(hid.OpenedPaths);
    }

    [Fact]
    public async Task SourceGeneratedJsonPreservesNumericBooleanAndStringUiParameters()
    {
        var provider = new HealthProvider
        {
            Devices = [new("fake:json", "Fake controller", 55,
                Charging: false, Source: "health", ChargingKnown: false,
                UiParams: new Dictionary<string, object?>
                {
                    ["level"] = 55,
                    ["bluetooth"] = true,
                    ["grade"] = "medium"
                })]
        };
        var result = await ProbeRunner.RunAsync(
            ProbeOptions.Parse(["--probe", "--json"]), Paths,
            new FakeHidTransport(), [provider]);

        string json = JsonSerializer.Serialize(result, ProbeJsonContext.Default.ProbeReport);
        using var document = JsonDocument.Parse(json);
        var device = document.RootElement.GetProperty("Devices")[0];
        var parameters = device.GetProperty("UiParams");

        Assert.Equal(55, device.GetProperty("Level").GetInt32());
        Assert.False(device.GetProperty("ChargingKnown").GetBoolean());
        Assert.Equal(JsonValueKind.Number, parameters.GetProperty("level").ValueKind);
        Assert.Equal(55, parameters.GetProperty("level").GetInt32());
        Assert.True(parameters.GetProperty("bluetooth").GetBoolean());
        Assert.Equal("medium", parameters.GetProperty("grade").GetString());
    }
}
