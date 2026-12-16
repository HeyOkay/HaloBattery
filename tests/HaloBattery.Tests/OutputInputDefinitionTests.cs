using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class OutputInputDefinitionTests
{
    // Independent byte literals from the named Python capture fixtures, never BuildRequest output.
    [Theory]
    [InlineData("alienware", "000EA1", 65)]
    [InlineData("astro", "020C0300060C", 64)]
    [InlineData("attackshark_r5", "00000002020083", 65)]
    [InlineData("aula", "00AA10", 33)]
    [InlineData("coolermaster", "00468100", 32)]
    [InlineData("gs3075t", "00AA1018", 33)]
    [InlineData("hyperx_alpha2", "5002", 64)]
    [InlineData("logitech_g325", "50230B00031A000300070A", 64)]
    public void RequestsContainOnlyTheSourcedStatusCommand(string name, string hex, int length)
    {
        var expected = new byte[length];
        Convert.FromHexString(hex).CopyTo(expected, 0);
        Assert.Equal(expected, Provider(name).BuildRequest("status"));
    }

    [Fact]
    public void AlienwareOptionalStateByteStillRequiresFourTotalBytes()
    {
        // providers/alienware.py permits a missing state only in the shifted four-byte layout.
        var provider = Provider("alienware");
        Assert.Null(provider.Parse("reply", [0x0e, 0xa1, 37]));
        var shortShift = provider.Parse("reply", [0, 0x0e, 0xa1, 37]);
        Assert.Equal(37, shortShift?.Level);
        Assert.False(shortShift?.Charging);
        Assert.True(provider.Parse("reply", [0x0e, 0xa1, 37, 4])?.Charging);
        Assert.False(provider.Parse("reply", [0x0e, 0xa1, 37, 255])?.Charging);
        Assert.Null(provider.Parse("reply", [0, 0x0e, 0xa1, 0, 4]));
    }

    [Fact]
    public void AstroBatteryAndDockHelpersHaveIndependentLengthAndLevelChecks()
    {
        var provider = Provider("astro");
        byte[] response = [2, 12, 6, 0, 6, 0, 0];
        Assert.Equal(0, provider.Parse("battery", response)?.Level);
        Assert.Null(provider.Parse("dock", response));
        Assert.False(provider.Parse("reply", response)?.Charging);
        response = [2, 12, 6, 0, 6, 0, 255, 0, 7];
        Assert.Null(provider.Parse("battery", response));
        Assert.True(provider.Parse("dock", response)?.Charging);
        Assert.Null(provider.Parse("reply", response));
        response[6] = 100;
        Assert.Equal(100, provider.Parse("reply", response)?.Level);
        Assert.True(provider.Parse("reply", response)?.Charging);
        // No handle/header-length/byte3 validation exists in Python's battery parser.
        response[2] = 255; response[3] = 255; response[5] = 255;
        Assert.Equal(100, provider.Parse("battery", response)?.Level);
    }

    [Fact]
    public void AttackSharkPairNormalizationKeepsChargeFirstPreferenceAndRejectsBadPairs()
    {
        var provider = Provider("attackshark_r5");
        var ambiguous = provider.Parse("normalize", [1, 0]);
        Assert.Equal(0, ambiguous?.Level);
        Assert.True(ambiguous?.Charging);
        Assert.Equal(100, provider.Parse("normalize", [100, 1])?.Level);
        foreach (byte[] pair in new byte[][] { [0, 255], [255, 0], [1, 101], [2, 73], [73, 2] })
            Assert.Null(provider.Parse("normalize", pair));
        Assert.Null(provider.Parse("reply", [0xa1, 0, 0, 2, 0, 0x83, 66, 0]));
        // A malformed first layout commits the branch even if the second header also matches.
        Assert.Null(provider.Parse("reply", [0xa1, 0xa1, 0, 2, 2, 0x83, 0x83, 0x83, 0]));
        Assert.Equal(66, provider.Parse("reply", [0xa1, 0, 0, 2, 0, 0x83, 66, 0, 0])?.Level);
    }

    [Fact]
    public void AulaAcceptsFullAndIncrementalFramesWithoutInventingAChargeField()
    {
        var provider = Provider("aula");
        foreach (byte type in new byte[] { 0, 0x18, 255 })
        {
            var response = new byte[33];
            response[1] = 0x55; response[2] = 0x10; response[3] = type; response[26] = 96;
            var reading = provider.Parse("reply", response);
            Assert.Equal(96, reading?.Level);
            Assert.False(reading?.Charging);
            Assert.Equal(96, provider.Parse("reply", response[1..])?.Level);
            response[26] = 0;
            Assert.Null(provider.Parse("reply", response));
        }
        Assert.Empty(provider.SelectCandidates([Info(0x2712, 0xff67, 1)]));
    }

    [Fact]
    public void CoolerMasterReadsFullTransportAndModelBytesWithoutConstrainingTheirValues()
    {
        var provider = Provider("coolermaster");
        byte[] response = [0x47, 0x81, 255, 0, 0, 0, 0, 0, 0, 0, 55, 255, 254];
        var reading = provider.Parse("reply", response);
        Assert.Equal(55, reading?.Level);
        Assert.True(reading?.Charging);
        Assert.Equal(255, reading?.Model);
        Assert.Equal(254, reading?.Transport);
        Assert.Equal("coolermaster:mm712", provider.Model(0x169, 255)?.Key);
        Assert.Equal("coolermaster:mm731", provider.Model(0x1b7, 0x70)?.Key);
        Assert.Equal("coolermaster:01b7", provider.Model(0x1b7, 255)?.Key);
        response[10] = 0;
        Assert.Null(provider.Parse("reply", response));
    }

    [Fact]
    public void Gs3075tDoesNotAddAnInterfaceGateOrRequireFullFrameType()
    {
        var provider = Provider("gs3075t");
        var accepted = Info(0xfefe, 0xff60, 0x61, 9, "  gS3075t 2.4G  ");
        Assert.Single(provider.SelectCandidates([accepted]));
        Assert.Empty(provider.SelectCandidates([accepted with { Product = "ATTACKSHARK X66" }]));
        Assert.Empty(provider.SelectCandidates([accepted with { Usage = 1 }]));
        byte[] reply = new byte[27];
        reply[0] = 0x55; reply[1] = 0x10; reply[2] = 255; reply[25] = 100;
        foreach (byte charge in new byte[] { 0, 1, 2, 255 })
        {
            reply[26] = charge;
            Assert.Equal(charge is 1 or 2, provider.Parse("reply", reply)?.Charging);
        }
    }

    [Fact]
    public void WeikavReplyChargesOnlyOnStateOneWhileGs3075tKeepsStateTwo()
    {
        // #726 review: WEIKAV's driver (battery-hub table.js 380f3ff5, SONIX_INFO_STEPS) reports
        // charging only for byte 26 == 1; the GS3075T's own parser keeps 1 and 2 as charging.
        var provider = Provider("gs3075t");
        byte[] reply = new byte[27];
        reply[0] = 0x55; reply[1] = 0x10; reply[2] = 0x18; reply[25] = 84;
        foreach (byte charge in new byte[] { 0, 1, 2, 255 })
        {
            reply[26] = charge;
            var weikav = provider.Parse("weikav_reply", reply);
            Assert.Equal(((int?)84, (bool?)(charge == 1), (bool?)true), (weikav?.Level, weikav?.Charging, weikav?.ChargingKnown));
        }
        reply[26] = 2;
        Assert.True(provider.Parse("reply", reply)?.Charging);
        Assert.Equal(new byte[] { 0, 0xaa, 0x10, 0x18 }, provider.BuildRequest("weikav_status")[..4]);
        Assert.Equal(33, provider.BuildRequest("weikav_status").Length);
    }

    [Fact]
    public void Alpha2OnlyAcceptsItsBatteryFrameAndBitSeven()
    {
        var provider = Provider("hyperx_alpha2");
        byte[] reply = [0x61, 2, 67, 0, 0x1a, 0, 0x80];
        Assert.Null(provider.Parse("reply", reply));
        reply[0] = 0x51;
        foreach (byte level in new byte[] { 0, 100 })
        {
            reply[2] = level;
            Assert.Equal(level, provider.Parse("reply", reply)?.Level);
            Assert.True(provider.Parse("reply", reply)?.Charging);
        }
        reply[6] = 0x7f;
        Assert.False(provider.Parse("reply", reply)?.Charging);
        Assert.Empty(provider.SelectCandidates([Info(0x0abe, 0xff13, 0xff00)]));
    }

    [Fact]
    public void G325AckCannotBecomeAReadingAndUnknownChargingKeepsItsLevel()
    {
        var provider = Provider("logitech_g325");
        byte[] reply = [0x50, 0x23, 3, 0, 3, 0x1a, 0, 0, 0, 0, 0, 0, 75, 2];
        Assert.Null(provider.Parse("reply", reply));
        reply[2] = 0x0b; reply[5] = 0x10; reply[13] = 9;
        var reading = provider.Parse("reply", reply);
        Assert.Equal(75, reading?.Level);
        Assert.False(reading?.Charging);
        Assert.False(reading?.ChargingKnown);
        reply[13] = 2;
        Assert.True(provider.Parse("reply", reply)?.ChargingKnown);
        Assert.True(provider.Parse("reply", reply)?.Charging);
        reply[12] = 0;
        Assert.Null(provider.Parse("reply", reply));
    }

    [Fact]
    public async Task G325MissingCollectionRetainsFreshLevelAndChargingButNotExpiredCache()
    {
        var transport = new G325Transport();
        var clock = new MutableClock();
        var provider = new GenericHidProtocolProvider("logitech_g325", transport, clock);
        var online = Assert.Single(await provider.PollAsync());
        Assert.True(online.Online);
        transport.HasCollection = false;
        clock.Now += 299;
        var sleeping = Assert.Single(await provider.PollAsync());
        Assert.Equal(75, sleeping.Level);
        Assert.True(sleeping.Charging);
        Assert.False(sleeping.Online);
        Assert.True(sleeping.WakeOnInput);
        clock.Now += 1;
        var expired = Assert.Single(await provider.PollAsync());
        Assert.Null(expired.Level);
        Assert.False(expired.Charging);
        Assert.False(expired.WakeOnInput);
        Assert.Equal(1, transport.Opens);
    }

    private sealed class MutableClock : IClock
    {
        public double Now { get; set; } = 1000;
        public double UnixSeconds => Now;
    }
    private sealed class G325Transport : IHidTransport
    {
        public bool HasCollection { get; set; } = true;
        public int Opens { get; private set; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) =>
            [Info(0x0b21, HasCollection ? 0xffa0 : 1, 1, 3) with { VendorId = 0x046d }];
        public IHidDevice OpenPath(byte[] path) { Opens++; return new G325Device(); }
    }
    private sealed class G325Device : IHidDevice
    {
        public int Write(ReadOnlySpan<byte> report) => report.Length;
        public byte[] Read(int length, int timeoutMilliseconds) =>
            [0x50, 0x23, 0x0b, 0, 3, 0x10, 0, 6, 0, 7, 0x0a, 0, 75, 2];
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
        public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException();
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() { }
    }

    private static GenericHidProtocolProvider Provider(string name) => new(name, new NoIoTransport());
    private static HidDeviceInfo Info(ushort pid, int page, int usage, int number = -1, string? product = null) =>
        new([1], 0, pid, null, 0, null, product, (ushort)page, (ushort)usage, number);
    private sealed class NoIoTransport : IHidTransport
    {
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => throw new InvalidOperationException("Pure definition tests must not enumerate hardware.");
        public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("Pure definition tests must not open hardware.");
    }
}
