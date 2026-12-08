using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class LinksRetentionDefinitionTests
{
    // Capture/reference-driver bytes are independent of the definition builder.
    [Theory]
    [InlineData("hyperx_alpha_wireless", "link", "21BB03", 31)]
    [InlineData("hyperx_alpha_wireless", "charging", "21BB0C", 31)]
    [InlineData("hyperx_alpha_wireless", "battery", "21BB0B", 31)]
    [InlineData("hyperx_cloud_flight", "status", "21FF05", 20)]
    [InlineData("hyperx_ngenuity", "link", "5201", 64)]
    [InlineData("hyperx_ngenuity", "battery", "5002", 64)]
    [InlineData("jbl_hidv3", "status", "8800DD0100010002000D00", 11)]
    [InlineData("nzxt", "status", "4E028100B0", 64)]
    [InlineData("urx", "status", "00080007", 33)]
    [InlineData("vaxee", "battery", "0EA50B0101", 64)]
    [InlineData("vaxee", "charging", "0EA5100101", 64)]
    public void ReadOnlyRequestsMatchTheNamedSourceCapture(string name, string exchange, string prefix, int length)
    {
        var expected = new byte[length];
        Convert.FromHexString(prefix).CopyTo(expected, 0);
        Assert.Equal(expected, Provider(name).BuildRequest(exchange));
    }

    [Fact]
    public void AlphaWirelessSelectorEchoFiltersUnsolicitedReportsAndPreservesUnknownCharge()
    {
        var provider = Provider("hyperx_alpha_wireless");
        Assert.Null(provider.Parse("battery", [0x21, 0xbb, 0x25, 50]));
        Assert.Null(provider.Parse("charging", [0x21, 0xbb, 0x26, 1]));
        Assert.Null(provider.Parse("charging", [0x21, 0xbb, 0x0c, 2]));
        Assert.True(provider.Parse("charging", [0x21, 0xbb, 0x0c, 1])?.Charging);
        Assert.False(provider.Parse("link", [0x21, 0xbb, 3, 1])?.Online);
        Assert.True(provider.Parse("link", [0x21, 0xbb, 3, 255])?.Online);
        Assert.Equal(0, provider.Parse("battery", [0x21, 0xbb, 0x0b, 0])?.Level);
        Assert.Null(provider.Parse("battery", [0x21, 0xbb, 0x0b, 101]));
    }

    [Fact]
    public void CloudFlightChargingThresholdDoesNotInventLevelOrHeaderChecks()
    {
        var provider = Provider("hyperx_cloud_flight");
        byte[] response = new byte[15];
        response[0] = 255; response[1] = 255; response[2] = 255;
        response[3] = 0x10; response[4] = 0x0b;
        var full = provider.Parse("reply", response);
        Assert.Equal(100, full?.Level);
        Assert.False(full?.Charging);
        response[4] = 0x0c;
        var charging = provider.Parse("reply", response);
        Assert.NotNull(charging);
        Assert.Null(charging.Level);
        Assert.True(charging.Charging);
        Assert.Null(provider.Parse("reply", response[..14]));
        Assert.NotNull(provider.Parse("reply", [.. response, 0, 0, 0, 0, 0]));
        Assert.Null(provider.Parse("reply", [.. response, 0, 0, 0, 0, 0, 0]));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(400, 0)]
    [InlineData(1200, 2)]
    [InlineData(2000, 2)]
    [InlineData(3648, 5)]
    [InlineData(3649, 5)]
    [InlineData(3800, 55)]
    [InlineData(3975, 100)]
    [InlineData(3976, 100)]
    public void CloudFlightCurveUsesSourceRoundingWithoutReplacingItWithClamping(int voltage, int level)
    {
        byte[] reply = new byte[15];
        reply[3] = (byte)(voltage >> 8); reply[4] = (byte)voltage;
        Assert.Equal(level, Provider("hyperx_cloud_flight").Parse("reply", reply)?.Level);
    }

    [Fact]
    public void NgenuityChargeErrorsKeepTheLevelAndVoltageWithoutClaimingCharging()
    {
        var provider = Provider("hyperx_ngenuity");
        byte[] reply = [0x51, 2, 70, 3, 0xff, 0xff, 0x3c, 0x0f, 2, 1];
        var parsed = provider.Parse("battery", reply);
        Assert.Equal(70, parsed?.Level);
        Assert.Equal(3900, parsed?.Voltage);
        Assert.False(parsed?.Charging);
        Assert.False(parsed?.ChargingKnown);
        foreach (byte value in new byte[] { 1, 2 })
        {
            reply[3] = value;
            Assert.True(provider.Parse("battery", reply)?.Charging);
            Assert.True(provider.Parse("battery", reply)?.ChargingKnown);
        }
        reply[3] = 0;
        Assert.True(provider.Parse("battery", reply)?.ChargingKnown);
        reply[2] = 101;
        Assert.Null(provider.Parse("battery", reply));
        Assert.Null(provider.Parse("link", [0x53, 1]));
    }

    [Fact]
    public void JblHidV3RequiresFeaturePayloadAndRejectsErrorBit()
    {
        var provider = Provider("jbl_hidv3");
        byte[] reply = [0x86, 0, 0xdd, 1, 0, 1, 0, 2, 0, 0, 0, 0x0d, 0, 1, 0, 0xd5];
        Assert.Equal(85, provider.Parse("reply", reply)?.Level);
        Assert.True(provider.Parse("reply", reply)?.Charging);
        reply[10] = 0x80;
        Assert.Null(provider.Parse("reply", reply));
        reply[10] = 0; reply[13] = 0;
        Assert.Null(provider.Parse("reply", reply));
        reply[14] = 1;
        Assert.Equal(85, provider.Parse("reply", reply)?.Level);
    }

    [Fact]
    public void Quantum350FeatureValueRequiresExactLengthAndRequestedReportId()
    {
        var provider = Provider("jbl_quantum350");
        Assert.Equal(255, provider.Parse("value", [0x49, 255], command: 0x49)?.Level);
        Assert.Null(provider.Parse("value", [0x49, 50, 0], command: 0x49));
        Assert.Null(provider.Parse("value", [0x68, 50], command: 0x49));
        Assert.Null(provider.Parse("value", [0x49], command: 0x49));
        Assert.Equal(0, provider.Parse("battery", [0x49, 0])?.Level);
        Assert.Equal(100, provider.Parse("battery", [0x49, 100])?.Level);
        Assert.Null(provider.Parse("battery", [0x49, 101]));
    }

    [Fact]
    public void NzxtPercentAndVoltageUseTheirDifferentCapturedByteOrders()
    {
        var provider = Provider("nzxt");
        byte[] reply = new byte[27];
        reply[0] = 0x4e; reply[1] = 2; reply[2] = 0x97;
        reply[8] = 0x0f; reply[9] = 0xfd;
        reply[17] = 77; reply[22] = 0x81;
        var parsed = provider.Parse("reply", reply);
        Assert.Equal(77, parsed?.Level);
        Assert.Equal(4093, parsed?.Voltage);
        Assert.True(parsed?.Charging);
        reply[18] = 1;
        Assert.Null(provider.Parse("reply", reply));
        reply[18] = 0; reply[2] = 0xe5;
        Assert.Null(provider.Parse("reply", reply));
    }

    [Theory]
    [InlineData("EVO75 2.4G")]
    [InlineData("URX")]
    [InlineData("Core75")]
    [InlineData("URX Core65 Wireless")]
    [InlineData("Other Core75")]
    [InlineData("URX Core75 Wireless SE")]
    [InlineData("")]
    [InlineData(null)]
    public async Task UrxSharedIdentityDoesNotAuthorizeUnknownOrPartialProductNames(string? product)
    {
        var transport = new NoOpenTransport([Info(0x36b0, 0x3002, 0xff60, 0x61, 1, product)]);
        Assert.Empty(await new GenericHidProtocolProvider("urx", transport).PollAsync());
        Assert.Equal(0, transport.Opens);
    }

    [Fact]
    public void UrxRetainsOnlyCompleteSourcedReplyShapesIncludingRealZero()
    {
        var provider = Provider("urx");
        byte[] reply = new byte[32];
        reply[0] = 8; reply[1] = 0; reply[2] = 7; reply[3] = 0;
        var parsed = provider.Parse("reply", reply);
        Assert.Equal(0, parsed?.Level);
        Assert.False(parsed?.ChargingKnown);
        Assert.Equal(0, provider.Parse("reply", [0, .. reply])?.Level);
        Assert.Null(provider.Parse("reply", reply[..31]));
        Assert.Null(provider.Parse("reply", [0, .. reply[..31]]));
        reply[3] = 101;
        Assert.Null(provider.Parse("reply", reply));
    }

    [Fact]
    public void VaxeeValidatesCommandEchoAndFivePercentStepsWithoutReinterpretingTheChargeByte()
    {
        var provider = Provider("vaxee");
        Assert.Equal(85, provider.Parse("battery", [0x0e, 0xa5, 0x0b, 255, 255, 17])?.Level);
        Assert.Equal(0, provider.Parse("battery", [0x0e, 0xa5, 0x0b, 1, 1, 0])?.Level);
        Assert.Equal(100, provider.Parse("battery", [0x0e, 0xa5, 0x0b, 1, 1, 20])?.Level);
        Assert.Null(provider.Parse("battery", [0x0e, 0xa5, 0x0b, 1, 1, 21]));
        Assert.Equal(255, provider.Parse("value", [0x0e, 0xa5, 0x0b, 1, 1, 255], command: 0x0b)?.Level);
        Assert.Null(provider.Parse("value", [0x0e, 0xa5, 0x10, 1, 1, 17], command: 0x0b));
        Assert.True(provider.Parse("charging", [0x0e, 0xa5, 0x10, 1, 1, 7])?.Charging);
    }

    private static GenericHidProtocolProvider Provider(string name) => new(name, new NoOpenTransport([]));
    private static HidDeviceInfo Info(ushort vid, ushort pid, ushort page, ushort usage, int number, string? product = null) =>
        new([1], vid, pid, null, 0, null, product, page, usage, number);
    private sealed class NoOpenTransport(IReadOnlyList<HidDeviceInfo> infos) : IHidTransport
    {
        public int Opens { get; private set; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => infos;
        public IHidDevice OpenPath(byte[] path) { Opens++; throw new InvalidOperationException("Pure parser/safety tests must not open hardware."); }
    }
}
