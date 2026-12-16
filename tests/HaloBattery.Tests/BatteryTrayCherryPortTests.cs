using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// CHERRY PIXIU 75 and MX 2.0S / MX 2.0S WL Pro on the CHERRY reader, from qu1ncky/BatteryTray
// src/providers/devices/keyboards.rs @0d0cb99 (MIT, facts only). The replies are built from the layout
// the source gives (PIXIU 75: the MX 3.0S frame; MX 2.0S: argument 06, word and argument echoed, power
// state 0..2). All Unverified.
public sealed class BatteryTrayCherryPortTests
{
    private sealed class Caps : HaloBattery.Core.Providers.Generic.IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path) => System.Text.Encoding.ASCII.GetString(path).EndsWith("-short") ? new(9, 9, 0) : new(64, 64, 0);
    }

    private static HidDeviceInfo[] Layout(ushort pid, string name, int iface = 2) =>
    [
        Info(0x046a, pid, name + "-kbd", 0x0001, 0x0006, 0),
        Info(0x046a, pid, name + "-short", 0xff1c, 0x0092, iface),
        Info(0x046a, pid, name, 0xff1c, 0x0092, iface),
    ];
    private static byte[] Mx2(int level, int power = 0) { var r = CherryProvider.BuildMx2Query(); r[8] = (byte)level; r[9] = (byte)power; return r; }
    private static byte[] Mx30s(int level, int usb = 0) { var r = CherryProvider.BuildQuery(); r[8] = (byte)level; r[9] = (byte)usb; return r; }

    [Fact]
    public void Mx2QueryCarriesArgumentSixAndItsSum()
    {
        Assert.Equal(Pad(Bytes(0x04, 0x20, 0x00, 0x1a, 0x06), 64), CherryProvider.BuildMx2Query());
        Assert.Equal(Pad(Bytes(0x04, 0x72, 0x00, 0x1a, 0x03, 0x00, 0x00, 0x55), 64), CherryProvider.BuildQuery());
    }

    [Theory]
    [InlineData(new[] { 4, 0x20, 0, 0x1a, 6, 0, 0, 0, 77, 0 }, 77, false)]
    [InlineData(new[] { 4, 0x20, 0, 0x1a, 6, 0, 0, 0, 100, 1 }, 100, true)]
    [InlineData(new[] { 4, 0x20, 0, 0x1a, 6, 0, 0, 0, 51, 2 }, 51, true)]
    [InlineData(new[] { 4, 0x20, 0, 0x1a, 6, 0, 0, 0, 51, 3 }, null, false)]     // no such power state
    [InlineData(new[] { 4, 0x20, 0, 0x1a, 6, 0, 0, 0, 0, 0 }, null, false)]      // zeros: no level
    [InlineData(new[] { 4, 0x20, 0, 0x1a, 6, 0, 0, 0, 101, 0 }, null, false)]
    [InlineData(new[] { 4, 0x20, 0, 0xff, 6, 0, 0, 0, 77, 0 }, null, false)]     // asleep
    [InlineData(new[] { 4, 0x72, 0, 0x1a, 6, 0, 0, 0, 77, 0 }, null, false)]     // another request's word
    [InlineData(new[] { 4, 0x20, 1, 0x1a, 6, 0, 0, 0, 77, 0 }, null, false)]
    [InlineData(new[] { 4, 0x20, 0, 0x1a, 3, 0, 0, 0, 77, 0 }, null, false)]     // the MX 3.0S argument
    [InlineData(new[] { 4, 0x20, 0, 0x1a, 6, 1, 0, 0, 77, 0 }, null, false)]
    [InlineData(new[] { 4, 0x20, 0, 0x1a, 6, 0, 1, 0, 77, 0 }, null, false)]
    [InlineData(new[] { 5, 0x20, 0, 0x1a, 6, 0, 0, 0, 77, 0 }, null, false)]
    [InlineData(new[] { 4, 0x20, 0, 0x1a, 6, 0, 0, 0, 77 }, null, false)]        // too short
    public void Mx2ReplyNeedsItsEchoAndAKnownPowerState(int[] reply, int? level, bool charging)
    {
        var r = CherryProvider.ParseMx2Reply(Bytes(reply));
        Assert.Equal(level, r?.Level); if (r is { } got) Assert.Equal(charging, got.Charging);
    }

    [Fact]
    public async Task Pixiu75TakesTheMx30sQueryUnderItsOwnKey()
    {
        var clock = new BhFakeClock(); var dev = new BhScriptHid(clock, [Mx30s(64, 1)]);
        var hid = new BhPathTransport(Layout(0x01e4, "px"), new Dictionary<string, IHidDevice> { ["px"] = dev });
        var s = Assert.Single(await new CherryProvider(hid, clock, new Caps()).PollAsync());
        Assert.Equal(("cherry:pixiu75", "CHERRY PIXIU 75", (int?)64, true, "keyboard"), (s.Key, s.Name, s.Level, s.Charging, s.Kind));
        Assert.Equal([CherryProvider.BuildQuery()], dev.Sent); Assert.Equal(["px"], hid.Opened);
    }

    [Fact]
    public async Task Mx20sSendsOneQueryAndWaitsUpToOneAndAHalfSeconds()
    {
        var clock = new BhFakeClock(); var dev = new BhScriptHid(clock, [Mx30s(64), Mx2(46)]);
        var hid = new BhPathTransport(Layout(0x01ac, "mx2"), new Dictionary<string, IHidDevice> { ["mx2"] = dev });
        var s = Assert.Single(await new CherryProvider(hid, clock, new Caps()).PollAsync());
        Assert.Equal(("cherry:mx20s", "CHERRY MX 2.0S Wireless", (int?)46, false), (s.Key, s.Name, s.Level, s.Charging));
        Assert.Equal([CherryProvider.BuildMx2Query()], dev.Sent);
        // silent: one request, reads until 1.5 s, no icon
        clock = new BhFakeClock(); dev = new BhScriptHid(clock);
        hid = new BhPathTransport(Layout(0x01ac, "mx2"), new Dictionary<string, IHidDevice> { ["mx2"] = dev });
        double start = clock.UnixSeconds;
        Assert.Empty(await new CherryProvider(hid, clock, new Caps()).PollAsync());
        Assert.Single(dev.Sent); Assert.Equal(6, dev.Reads); Assert.Equal(1.5, clock.UnixSeconds - start, 3);
    }

    [Fact]
    public async Task Mx20sWlProReceiverAndCableAreBothAskedOnInterfaceOneWithTheirOwnKeys()
    {
        var clock = new BhFakeClock(); var rx = new BhScriptHid(clock, [Mx2(70)]); var cable = new BhScriptHid(clock, [Mx2(71, 1)]);
        var hid = new BhPathTransport([.. Layout(0x01e0, "rx-if0", 0), .. Layout(0x01e0, "rx", 1), .. Layout(0x01de, "cable", 1)],
            new Dictionary<string, IHidDevice> { ["rx"] = rx, ["cable"] = cable });
        var got = await new CherryProvider(hid, clock, new Caps()).PollAsync();
        Assert.Equal(2, got.Count);
        Assert.Equal(("cherry:mx20swlpro", "CHERRY MX 2.0S WL Pro", (int?)70, false), (got[0].Key, got[0].Name, got[0].Level, got[0].Charging));
        Assert.Equal(("cherry:mx20swlpro-wired", "CHERRY MX 2.0S WL Pro (wired)", (int?)71, true), (got[1].Key, got[1].Name, got[1].Level, got[1].Charging));
        Assert.Equal(["rx", "cable"], hid.Opened);
    }

    [Fact]
    public async Task UnknownCherryIdIsNeverOpened()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x01e5, "other"), new Dictionary<string, IHidDevice>());
        Assert.Empty(await new CherryProvider(hid, clock, new Caps()).PollAsync()); Assert.Empty(hid.Opened);
    }
}
