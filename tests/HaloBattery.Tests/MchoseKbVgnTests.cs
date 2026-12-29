using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// VGN / iLovBee keyboard receivers on the M HUB BY frame, from qu1ncky/BatteryTray src/providers/aula_mchose.rs
// @0d0cb99 (MIT, facts only). The 258A:024F and 258A:01BB replies are the ones owners captured (quoted there);
// the other receivers reuse them. All Unverified.
public sealed class MchoseKbVgnTests
{
    private static readonly byte[] V98 = Bytes(0x13, 0x4a, 0x01, 0x00, 0x02, 0x63, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xc3);
    private static readonly byte[] V98Cable = Bytes(0x13, 0x4a, 0x01, 0x00, 0x02, 0x63, 0x10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xd3);
    private static readonly byte[] B75 = Bytes(0x13, 0x4a, 0x01, 0x00, 0x02, 0x64, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xc5);
    private static readonly byte[] Off = Bytes(0x13, 0x4a, 0x01, 0x00, 0x02, 0x00, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x60);

    private static HidDeviceInfo[] Layout(ushort vid, ushort pid, string by = "by") =>
    [
        Info(vid, pid, by + "-kbd", 0x0001, 0x0006, 0),
        Info(vid, pid, by + "-other", 0xff02, 0x0001, 1),
        Info(vid, pid, by, 0xff02, 0x0002, 1, "2.4G Wireless Receiver"),
    ];
    private static MchoseKbVgnProvider Provider(BhPathTransport hid, BhFakeClock clock, int length = 20) =>
        new(hid, clock, new BhBatch456Caps(new(length, length, 0)));

    [Theory]
    [InlineData(0x258a, 0x024f, "VGN V98 Pro V3")]
    [InlineData(0x258a, 0x027f, "VGN V98 Pro V3")]
    [InlineData(0x258a, 0x027b, "VGN V87 V2")]
    [InlineData(0x391d, 0x2a01, "VGN N75 V2")]
    [InlineData(0x391d, 0x2a02, "VGN V108")]
    public async Task VgnReceiverReadsTheCapturedFrame(int vid, int pid, string name)
    {
        var clock = new BhFakeClock(); var by = new BhScriptHid(clock, [V98]);
        var hid = new BhPathTransport(Layout((ushort)vid, (ushort)pid), new Dictionary<string, IHidDevice> { ["by"] = by });
        var s = Assert.Single(await Provider(hid, clock).PollAsync());
        Assert.Equal(($"mchose_kb:{vid:x4}{pid:x4}", name, (int?)99, false, true, "keyboard", "mchose_kb"),
            (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Kind, s.Source));
        Assert.Equal([MchoseKbProvider.Request()], by.Sent); Assert.Equal(["by"], hid.Opened);
        Assert.Equal([(ushort)0x258a, (ushort)0x391d], hid.Enumerated);
    }

    [Fact]
    public async Task CapturedCableFrameIsChargingAndTheIlovbeeReceiverReadsItsOwnCapture()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport([.. Layout(0x258a, 0x024f, "vgn"), .. Layout(0x258a, 0x01bb, "b75")],
            new Dictionary<string, IHidDevice> { ["vgn"] = new BhScriptHid(clock, [V98Cable]), ["b75"] = new BhScriptHid(clock, [B75]) });
        var got = (await Provider(hid, clock).PollAsync()).ToDictionary(s => s.Key);
        Assert.Equal(2, got.Count);
        Assert.Equal((99, true, true), (got["mchose_kb:258a024f"].Level, got["mchose_kb:258a024f"].Charging, got["mchose_kb:258a024f"].ChargingKnown));
        var b75 = got["mchose_kb:258a01bb"];
        Assert.Equal(("2.4 GHz keyboard (iLovBee receiver)", (int?)100, false, true), (b75.Name, b75.Level, b75.Charging, b75.ChargingKnown));
    }

    [Theory]
    [InlineData(17)]
    [InlineData(64)]
    public async Task OtherReportLengthsOnTheSharedIdsAreNeverOpened(int length)
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x258a, 0x024f), new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock, [V98]) });
        Assert.Empty(await Provider(hid, clock, length).PollAsync()); Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task InputLengthMattersToo()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x391d, 0x2a01), new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock, [V98]) });
        Assert.Empty(await new MchoseKbVgnProvider(hid, clock, new BhBatch456Caps(new(64, 20, 0))).PollAsync()); Assert.Empty(hid.Opened);
        Assert.Empty(await new MchoseKbVgnProvider(hid, clock, new BhBatch456Caps(new(20, 64, 0))).PollAsync()); Assert.Empty(hid.Opened);
    }

    [Theory]
    [InlineData(0x258a, 0x2022)]   // a Glorious receiver on the same vendor id
    [InlineData(0x391d, 0x1a20)]   // a VGN Turbo mouse receiver
    [InlineData(0x258a, 0x2a01)]   // the right pid under the other vendor id
    [InlineData(0x391d, 0x024f)]
    public async Task OtherIdsAreNeverOpened(int vid, int pid)
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout((ushort)vid, (ushort)pid), new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock, [V98]) });
        Assert.Empty(await Provider(hid, clock).PollAsync()); Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task LevelZeroIsNoReadingAndHoldsNothing()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x258a, 0x027b), new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock, [Off]) });
        var provider = Provider(hid, clock);
        Assert.Empty(await provider.PollAsync());
        hid.Devices = new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock) };
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(0, MchoseKbProvider.ParseReply(Off)?.Level);   // the MCHOSE parser itself still takes 0
    }

    [Fact]
    public async Task SilentReceiverKeepsItsLevelAsleepForThirtyMinutesOnTheSamePathOnly()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x391d, 0x2a02), new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock, [V98]) });
        var provider = Provider(hid, clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        hid.Devices = new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock) };
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_kb:391d2a02", (int?)99, false, true, false), (kept.Key, kept.Level, kept.Online, kept.Asleep, kept.ChargingKnown));
        clock.UnixSeconds += MchoseKbVgnProvider.AsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
        // a held level does not follow the receiver to another path
        hid.Devices = new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock, [V98]) };
        Assert.Single(await provider.PollAsync());
        hid.Infos = Layout(0x391d, 0x2a02, "moved"); hid.Devices = new Dictionary<string, IHidDevice> { ["moved"] = new BhScriptHid(clock) };
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task FailedEnumerationKeepsTheHeldLevelForTheNextPoll()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x258a, 0x024f), new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock, [V98]) });
        var provider = Provider(hid, clock);
        Assert.Single(await provider.PollAsync());
        hid.EnumerateFailure = new IOException("enumeration failed");
        Assert.Empty(await provider.PollAsync());
        hid.EnumerateFailure = null; hid.Devices = new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock) };
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal((99, true), (kept.Level, kept.Asleep));
    }

    [Fact]
    public void ReceiverTableIsTheSevenIdsUnderTwoVendors()
    {
        Assert.Equal(7, MchoseKbVgnProvider.Receivers.Count);   // 258A:0233 added for #954 (Device954Sinowealth0233Tests)
        Assert.Equal([(ushort)0x258a, (ushort)0x391d], MchoseKbVgnProvider.Vendors);
        Assert.Equal("mchose_kb:258a01bb", MchoseKbVgnProvider.Key(0x258a, 0x01bb));
    }
}
