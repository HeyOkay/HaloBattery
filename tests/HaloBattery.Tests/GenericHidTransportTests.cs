using System.Text;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using NSubstitute;

namespace HaloBattery.Tests;

public sealed class GenericHidTransportTests
{
    public static IEnumerable<object[]> Names => GenericHidDefinitions.Names.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(Names))]
    public async Task AuthoritativeCfgMgrAbsenceDoesNotTouchHidApiOrReadMetadata(string name)
    {
        var native = Substitute.For<IHidTransport>();
        var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" });
        var caps = Substitute.For<IGenericHidReportCaps>();
        var cache = new HidEnumerationCache(native, presence);
        var provider = new GenericHidProtocolProvider(name, cache, reportCaps: caps);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(native.ReceivedCalls());
        Assert.Empty(caps.ReceivedCalls());
        Assert.Equal(0, cache.NativeEnumerations);
        Assert.Equal(provider.Definition.VendorIds.Length, cache.AbsentSkips);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task ForeignPidCannotOpenADataOrMetadataHandle(string name)
    {
        var hid = Substitute.For<IHidTransport>();
        var caps = Substitute.For<IGenericHidReportCaps>();
        var definition = GenericHidDefinitions.Get(name);
        ushort vid = (ushort)definition.VendorIds[0];
        hid.Enumerate(vid, 0).Returns([Info(vid, 0xffff, 0xffff, 1, "convincing name")]);
        Assert.Empty(await new GenericHidProtocolProvider(name, hid, reportCaps: caps).PollAsync());
        Assert.Single(hid.ReceivedCalls());
        Assert.Empty(caps.ReceivedCalls());
    }

    [Theory]
    [InlineData("ninjutso_sora_v3", 0x093a, 0xeb02, 0xff00, 1, "Ninjutso Sora V3")]
    [InlineData("redsquare", 0x342d, 0xe411, 0xff60, 0x61, "another keyboard")]
    [InlineData("machenike", 0x248a, 0xff4c, 0x8c, 1, "l7 wrong case")]
    [InlineData("am_infinity", 0x3151, 0x5007, 0xffff, 1, "AM INFINITY 8K MOUSE")]
    [InlineData("ninjutso_sprime", 0x1915, 0xac1c, 0xffff, 1, "Sprime PM1")]
    public async Task WrongProductOrSecureCollectionReceivesNoCommand(string name, int vendor, int pid, int page, int usage, string product)
    {
        var hid = Substitute.For<IHidTransport>();
        var caps = Substitute.For<IGenericHidReportCaps>();
        hid.Enumerate((ushort)vendor, 0).Returns([Info((ushort)vendor, (ushort)pid, (ushort)page, (ushort)usage, product)]);
        _ = await new GenericHidProtocolProvider(name, hid, reportCaps: caps).PollAsync();
        Assert.Single(hid.ReceivedCalls());
        Assert.Empty(caps.ReceivedCalls());
    }

    [Theory]
    [InlineData("gwolves", 0x33e4, 0x3854, 0xffff, 0, "G-Wolves", 0)]
    public async Task MissingRequiredReportCapsNeverAuthorizeADataOpen(string name, int vid, int pid, int page, int usage, string product, int iface)
    {
        var hid = Substitute.For<IHidTransport>();
        var caps = Substitute.For<IGenericHidReportCaps>();
        hid.Enumerate((ushort)vid, 0).Returns([Info((ushort)vid, (ushort)pid, (ushort)page, (ushort)usage, product, iface)]);
        _ = await new GenericHidProtocolProvider(name, hid, reportCaps: caps).PollAsync();
        Assert.Single(hid.ReceivedCalls());
        Assert.NotEmpty(caps.ReceivedCalls());
    }

    // #687 (831e1aee): these readers use hidlist.length_is / length_at_least, so a length Windows
    // could not tell is not zero and the collection is still opened; a known wrong one is not.
    [Theory]
    [InlineData("arbiter", 0x373e, 9, 0xffff, 0, "Akitsu", 0)]
    [InlineData("machenike", 0x248a, 0xff4c, 0x8c, 1, "L7 Mix", 1)]
    [InlineData("ninjutso_sprime", 0x1915, 0xac1c, 0xffa0, 1, "Sprime", 0)]
    [InlineData("royal_kludge", 0x2e3c, 0xa6, 0xff00, 1, "RK MG6 Pro", 0)]
    [InlineData("jbl_hidv3", 0x0ecb, 0x2125, 0xff12, 1, "fixture", 0)]
    public async Task UnknownReportCapsAreNotZeroAndStillOpenTheCollection(string name, int vid, int pid, int page, int usage, string product, int iface)
    {
        var hid = Substitute.For<IHidTransport>();
        var caps = Substitute.For<IGenericHidReportCaps>();
        caps.Get(Arg.Any<byte[]>()).Returns((HidReportLengths?)null);
        hid.Enumerate((ushort)vid, 0).Returns([Info((ushort)vid, (ushort)pid, (ushort)page, (ushort)usage, product, iface)]);
        hid.OpenPath(Arg.Any<byte[]>()).Returns(_ => throw new IOException("gone"));
        _ = await new GenericHidProtocolProvider(name, hid, reportCaps: caps).PollAsync();
        hid.Received().OpenPath(Arg.Any<byte[]>());
        Assert.NotEmpty(caps.ReceivedCalls());
    }

    [Theory]
    [InlineData("arbiter", 0x373e, 9, 0xffff, 0, "Akitsu", 0, 65, 65, 64)]
    [InlineData("arbiter", 0x373e, 9, 0xffff, 0, "Akitsu", 0, 65, 65, 0)]
    [InlineData("machenike", 0x248a, 0xff4c, 0x8c, 1, "L7 Mix", 1, 32, 33, 0)]
    [InlineData("machenike", 0x248a, 0xff4c, 0x8c, 1, "L7 Mix", 1, 33, 0, 0)]
    [InlineData("ninjutso_sprime", 0x1915, 0xac1c, 0xffa0, 1, "Sprime", 0, 64, 64, 31)]
    [InlineData("royal_kludge", 0x2e3c, 0xa6, 0xff00, 1, "RK MG6 Pro", 0, 65, 64, 0)]
    [InlineData("royal_kludge", 0x2e3c, 0xa6, 0xff00, 1, "RK MG6 Pro", 0, 64, 65, 0)]
    [InlineData("jbl_hidv3", 0x0ecb, 0x2125, 0xff12, 1, "fixture", 0, 64, 0, 10)]
    public async Task AKnownWrongReportLengthNeverAuthorizesADataOpen(string name, int vid, int pid, int page, int usage, string product, int iface, int input, int output, int feature)
    {
        var hid = Substitute.For<IHidTransport>();
        var caps = Substitute.For<IGenericHidReportCaps>();
        caps.Get(Arg.Any<byte[]>()).Returns(new HidReportLengths(input, output, feature));
        hid.Enumerate((ushort)vid, 0).Returns([Info((ushort)vid, (ushort)pid, (ushort)page, (ushort)usage, product, iface)]);
        _ = await new GenericHidProtocolProvider(name, hid, reportCaps: caps).PollAsync();
        Assert.Single(hid.ReceivedCalls());
        Assert.NotEmpty(caps.ReceivedCalls());
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void EmptyShortAndForeignRepliesDoNotEscapeBoundsOrBecomeBatteryReadings(string name)
    {
        var hid = Substitute.For<IHidTransport>();
        var provider = new GenericHidProtocolProvider(name, hid);
        foreach (var exchange in provider.Definition.Exchanges)
        for (int length = 0; length < exchange.ReadLength + 3; length++)
        {
            var bytes = Enumerable.Repeat((byte)0xff, length).ToArray();
            var parsed = provider.Parse(exchange.Parser, bytes, command: exchange.Command is int command ? (byte)command : null);
            // Cloud Flight's sourced parser has no header gate: exact 15/20-byte
            // frames with BE voltage >0x100B mean charging with no known level.
            // Keep the old sixteen definitions' null assertions unchanged. The HP-era
            // sibling (03F0:0E90) carries the same parser unchanged.
            if (name is "hyperx_cloud_flight" or "hyperx_cloud_flight_hp" && length is 15 or 20)
            {
                Assert.NotNull(parsed); Assert.Null(parsed.Level);
                Assert.True(parsed.Charging); Assert.Equal(65535, parsed.Voltage);
            }
            else Assert.Null(parsed);
        }
        Assert.Empty(hid.ReceivedCalls());
    }

    [Fact]
    public async Task DeviceDisappearingDuringReadClosesItsHandleAndDoesNotInventLevelOrCharging()
    {
        var hid = Substitute.For<IHidTransport>();
        var device = new DisappearingDevice();
        var info = Info(0x342d, 0xe411, 0xff60, 0x61, "RSQ_20055_2.4G");
        hid.Enumerate(0x342d, 0).Returns([info]);
        hid.OpenPath(info.Path).Returns(device);
        var result = Assert.Single(await new GenericHidProtocolProvider("redsquare", hid).PollAsync());
        Assert.Null(result.Level); Assert.False(result.Online); Assert.False(result.Charging); Assert.False(result.ChargingKnown);
        Assert.Equal(1, device.DisposeCount);
        Assert.Equal(1, device.Reads);
    }

    [Fact]
    public void UnknownExternalDefinitionCannotBeUsedForDeviceCommands()
    {
        var hid = Substitute.For<IHidTransport>();
        Assert.Throws<KeyNotFoundException>(() => new GenericHidProtocolProvider("../untrusted", hid));
        Assert.Empty(hid.ReceivedCalls());
    }

    private sealed class DisappearingDevice : IHidDevice
    {
        public int Reads, DisposeCount;
        public int Write(ReadOnlySpan<byte> report) { Assert.Equal(33, report.Length); Assert.Equal(new byte[] { 7, 5, 1, 1, 10, 7, 139 }, report[..7].ToArray()); return report.Length; }
        public byte[] Read(int length, int timeoutMilliseconds) { Assert.Equal((33, 120), (length, timeoutMilliseconds)); Reads++; throw new IOException("removed in the middle of reply"); }
        public void Dispose() => DisposeCount++;
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No feature writes in this sourced exchange.");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No feature reads in this sourced exchange.");
        public void SetNonBlocking(bool value) => throw new InvalidOperationException("No nonblocking change in this sourced exchange.");
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No descriptor query in this exchange.");
        public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("This definition requires no caps data handle.");
    }
    private static HidDeviceInfo Info(ushort vid, ushort pid, ushort page, ushort usage, string name, int iface = 0) =>
        new(Encoding.ASCII.GetBytes("fake-collection"), vid, pid, null, 0, null, name, page, usage, iface);
}

