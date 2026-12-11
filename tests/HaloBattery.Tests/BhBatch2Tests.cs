using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// tests/test_bh_batch2.py (#576): Zebronics, Semico, CROCIRIS and Scyrox, plus
// the request frames from the Python make_request golden vectors and AGENTS.md edges.
public sealed class BhBatch2Tests
{
    private static GenericHidProtocolProvider Zebronics(IHidTransport hid, BhFakeClock clock) => new("zebronics", hid, clock);
    private static HidDeviceInfo ZebronicsInfo(ushort page = 0xff02, ushort usage = 2) => Info(0x3554, 0xfc0a, "z", page, usage);

    [Fact]
    public void ZebronicsParse()
    {
        var p = Zebronics(new BhFakeTransport([], new(new())), new());
        Assert.Equal(100, p.Parse("level", Bytes(6, 0, 2, 0, 0xdb, 100, 0x14, 0x80))!.Level);
        Assert.Equal(55, p.Parse("level", Bytes(0, 6, 0, 2, 0, 0, 55, 0, 0))!.Level);
        Assert.Null(p.Parse("level", Bytes(6, 1, 2, 0, 0, 55, 0, 0)));
        Assert.Equal(Bytes(6, 0, 2, 0, 0, 55, 0, 0), p.Normalize("level", Bytes(0, 6, 0, 2, 0, 0, 55, 0, 0)));
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(100, 100)] [InlineData(101, null)] [InlineData(255, null)]
    public void ZebronicsRefusesOutOfRangeAndTruncatedReports(int raw, int? expected)
    {
        var p = Zebronics(new BhFakeTransport([], new(new())), new());
        Assert.Equal(expected, p.Parse("level", Bytes(6, 0, 2, 0, 0, raw, 0, 0))?.Level);
        Assert.Null(p.Parse("level", Bytes(6, 0, 2, 0, 0, 55, 0)));
        Assert.Null(p.Parse("level", []));
    }

    [Fact]
    public async Task ZebronicsPollReportsUnknownCharging()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, features: [Bytes(6, 0, 2, 0, 0, 75, 0, 0)]);
        var found = await Zebronics(new BhFakeTransport([ZebronicsInfo()], fake), clock).PollAsync();
        var s = Assert.Single(found);
        Assert.Equal((75, false), (s.Level, s.ChargingKnown));
        Assert.Equal(("zebronics:3554fc0a", "Zebronics wireless mouse", "zebronics", "mouse", true, false), (s.Key, s.Name, s.Source, s.Kind, s.Online, s.Charging));
        Assert.Equal([((byte)6, 8)], fake.FeatureReads);
        Assert.Empty(fake.Sent);                              // read-only: nothing is written
        Assert.Equal(1, fake.Closes);
    }

    [Fact]
    public async Task ZebronicsForeignCollectionOrFailedReadShowsNothing()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, features: [Bytes(6, 0, 2, 0, 0, 75, 0, 0)]);
        Assert.Empty(await Zebronics(new BhFakeTransport([ZebronicsInfo(page: 0xff00), ZebronicsInfo(usage: 1)], fake), clock).PollAsync());
        Assert.Equal(0, fake.Opens);
        var gone = new BhFakeHid(clock) { ReadFailure = new IOException("device disappeared") };
        Assert.Empty(await Zebronics(new BhFakeTransport([ZebronicsInfo()], gone), clock).PollAsync());
        Assert.Equal(1, gone.Closes);
    }

    private static HidDeviceInfo SemicoInfo(ushort pid = SemicoProvider.Dongle, string path = "k", string? product = null) =>
        Info(SemicoProvider.VendorId, pid, path, 0xff02, 2, 0, product);
    private static byte[] SemicoReply(int level, int state) => Pad(Bytes(0xaa, 0x55, 0xcc, 0x33, 0x0e, level, state), 65);

    [Fact]
    public void SemicoParse()
    {
        var reply = Bytes(0xaa, 0x55, 0xcc, 0x33, 0x0e, 77, 1, 0, 0);
        Assert.Equal((true, 77), SemicoProvider.ParseStatus(reply));
        Assert.Equal((true, 77), SemicoProvider.ParseStatus([0, .. reply]));
        Assert.Equal((false, 77), SemicoProvider.ParseStatus([.. reply[..6], 0]));
        Assert.Null(SemicoProvider.ParseStatus(Bytes(0xaa, 0x55)));
        Assert.Null(SemicoProvider.ParseStatus(Bytes(0xaa, 0x55, 0xcc, 0x33, 0x0e, 101, 1)));
        Assert.Null(SemicoProvider.ParseStatus(Bytes(0xaa, 0x55, 0xcc, 0x33, 0x0e, 50, 4)));
        Assert.Equal((true, 100), SemicoProvider.ParseStatus(Bytes(0xaa, 0x55, 0xcc, 0x33, 0x0e, 100, 3)));
        Assert.Equal(Pad(Bytes(0, 0xaa, 0x55, 0xcc, 0x33, 0x0e), 65), SemicoProvider.MakeRequest());
    }

    [Fact]
    public async Task SemicoPoll()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, replies: [SemicoReply(64, 1)]);
        var s = Assert.Single(await new SemicoProvider(new BhFakeTransport([SemicoInfo()], fake), clock).PollAsync());
        Assert.Equal((64, "Wireless keyboard"), (s.Level, s.Name));
        Assert.False(s.ChargingKnown);
        Assert.Equal(("semico:1a2c", "semico", "keyboard", true, false), (s.Key, s.Source, s.Kind, s.Online, s.Charging));
        Assert.Equal([SemicoProvider.MakeRequest()], fake.Sent);
    }

    [Fact]
    public async Task SemicoCableInThisPcMeansCharging()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, replies: [SemicoReply(81, 1)]);
        var infos = new[] { SemicoInfo(), SemicoInfo(SemicoProvider.X98Cable, "c") };
        var s = Assert.Single(await new SemicoProvider(new BhFakeTransport(infos, fake), clock).PollAsync());
        Assert.Equal(("Attack Shark X98", 81, true, true), (s.Name, s.Level, s.Charging, s.ChargingKnown));
    }

    [Fact]
    public async Task SemicoAsleepKeepsLastReadingGreyed()
    {
        var clock = new BhFakeClock();
        var transport = new BhFakeTransport([SemicoInfo()], new BhFakeHid(clock, replies: [SemicoReply(70, 1)]));
        var provider = new SemicoProvider(transport, clock);
        await provider.PollAsync();
        transport.Device = new BhFakeHid(clock, replies: [SemicoReply(0, 0)]);
        var s = Assert.Single(await provider.PollAsync());
        Assert.Equal((70, false, true, false, true), (s.Level, s.Online, s.WakeOnInput, s.ChargingKnown, s.Asleep));
        (transport.Infos, transport.Device) = ([], new BhFakeHid(clock));
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task SemicoKeptReadingDropsTheCableChargingState()
    {
        // Charging on the X98 cable, then the keyboard stops answering while the cable id is still
        // listed: the kept reading is asleep with no charging state (PR #1 review).
        var clock = new BhFakeClock();
        var infos = new[] { SemicoInfo(), SemicoInfo(SemicoProvider.X98Cable, "c") };
        var transport = new BhFakeTransport(infos, new BhFakeHid(clock, replies: [SemicoReply(81, 1)]));
        var provider = new SemicoProvider(transport, clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Charging);
        transport.Device = new BhFakeHid(clock, replies: [SemicoReply(0, 0)]);
        var s = Assert.Single(await provider.PollAsync());
        Assert.Equal((81, false, false, false, true), (s.Level, s.Online, s.Charging, s.ChargingKnown, s.Asleep));
    }

    [Fact]
    public async Task SemicoGreyedReadingExpiresAfterThirtyMinutes()
    {
        var clock = new BhFakeClock();
        var transport = new BhFakeTransport([SemicoInfo()], new BhFakeHid(clock, replies: [SemicoReply(70, 1)]));
        var provider = new SemicoProvider(transport, clock);
        await provider.PollAsync();
        transport.Device = new BhFakeHid(clock);
        clock.UnixSeconds += SemicoProvider.AsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task SemicoProductNameAndForeignCollections()
    {
        var clock = new BhFakeClock();
        var named = new BhFakeHid(clock, replies: [SemicoReply(50, 2)]);
        Assert.Equal("AK820 Pro", Assert.Single(await new SemicoProvider(new BhFakeTransport([SemicoInfo(product: " AK820 Pro ")], named), clock).PollAsync()).Name);
        var generic = new BhFakeHid(clock, replies: [SemicoReply(50, 2)]);
        Assert.Equal("Wireless keyboard", Assert.Single(await new SemicoProvider(new BhFakeTransport([SemicoInfo(product: "2.4 Wireless Device")], generic), clock).PollAsync()).Name);
        var untouched = new BhFakeHid(clock);
        var foreign = new[] { SemicoInfo() with { InterfaceNumber = 1 }, SemicoInfo() with { Usage = 1 }, SemicoInfo(0x1234) };
        Assert.Empty(await new SemicoProvider(new BhFakeTransport(foreign, untouched), clock).PollAsync());
        Assert.Equal(0, untouched.Opens);
    }

    [Fact]
    public async Task SemicoDeviceDisappearsMidPollAndGarbageRepliesAreIgnored()
    {
        var clock = new BhFakeClock();
        var gone = new BhFakeHid(clock) { ReadFailure = new IOException("device disappeared") };
        Assert.Empty(await new SemicoProvider(new BhFakeTransport([SemicoInfo()], gone), clock).PollAsync());
        Assert.Equal(1, gone.Closes);
        var garbage = new BhFakeHid(clock, replies: [Bytes(1, 2, 3), Pad(Bytes(0xaa, 0x55, 0xcc, 0x33, 0x0e, 200, 1), 65)]);
        Assert.Empty(await new SemicoProvider(new BhFakeTransport([SemicoInfo()], garbage), clock).PollAsync());
    }

    [Fact]
    public void CrocirisParse()
    {
        Assert.Equal((88, true), CrocirisProvider.ParseReply(Bytes(0x55, 0x12, 2, 0, 1, 88, 0)));
        Assert.Equal((90, false), CrocirisProvider.ParseReply(Bytes(0, 0x55, 0x12, 2, 0, 0, 90, 0)));
        Assert.Null(CrocirisProvider.ParseReply(Bytes(0x55, 0x12, 2, 0, 1, 0, 0)));
        Assert.Null(CrocirisProvider.ParseReply(Bytes(0x55, 0x12, 2, 0, 2, 50, 0)));
        Assert.Null(CrocirisProvider.ParseReply(Bytes(0x55, 0x12, 2, 0, 1, 101, 0)));
        Assert.Null(CrocirisProvider.ParseReply(Bytes(0x55, 0x12, 2, 0, 1)));
        Assert.Null(CrocirisProvider.ParseReply(Bytes(0x55, 0x12, 3, 0, 1, 50)));
        Assert.Equal((100, false), CrocirisProvider.ParseReply(Bytes(0x55, 0x12, 2, 0, 0, 100)));
        Assert.Equal(Pad(Bytes(0, 0xaa, 0x12), 65), CrocirisProvider.MakeRequest());
    }

    private static HidDeviceInfo CrocirisInfo(string? product) => Info(CrocirisProvider.VendorId, CrocirisProvider.ProductId, "c", 0xff0a, 1, 0, product);

    [Fact]
    public async Task CrocirisPoll()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, replies: [Bytes(0x55, 0x12, 2, 0, 1, 97, 0)]);
        var s = Assert.Single(await new CrocirisProvider(new BhFakeTransport([CrocirisInfo("X7 Receiver 8K")], fake), clock).PollAsync());
        Assert.Equal((97, true, "CROCIRIS X7"), (s.Level, s.Charging, s.Name));
        Assert.Equal(("crociris:x7", "crociris", "mouse", true, true), (s.Key, s.Source, s.Kind, s.Online, s.ChargingKnown));
        Assert.Equal([CrocirisProvider.MakeRequest()], fake.Sent);
        Assert.Equal("CROCIRIS X7 Ultra Max", CrocirisProvider.DisplayName(" CROCIRIS X7 Ultra Max "));
        Assert.Equal("CROCIRIS X7", CrocirisProvider.DisplayName(null));
    }

    [Fact]
    public async Task CrocirisSleepingZeroKeepsLastReadingGreyedThenExpires()
    {
        var clock = new BhFakeClock();
        var transport = new BhFakeTransport([CrocirisInfo("X7")], new BhFakeHid(clock, replies: [Bytes(0x55, 0x12, 2, 0, 1, 61, 0)]));
        var provider = new CrocirisProvider(transport, clock);
        var live = Assert.Single(await provider.PollAsync());
        Assert.Equal((61, true), (live.Level!.Value, live.Charging));
        transport.Device = new BhFakeHid(clock, replies: [Bytes(0x55, 0x12, 2, 0, 0, 0, 0)]);
        var s = Assert.Single(await provider.PollAsync());
        Assert.Equal((61, false, true, "X7", true, false), (s.Level, s.Online, s.WakeOnInput, s.Name, s.Asleep, s.ChargingKnown));
        Assert.False(s.Charging);
        transport.Device = new BhFakeHid(clock);
        clock.UnixSeconds += CrocirisProvider.AsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
    }

    private static byte[] ScyroxFrame(int level = 66, bool active = true)
    {
        var b = new byte[64];
        (b[0], b[1], b[3]) = (0x08, 0x01, (byte)(active ? 1 : 0));
        (b[4], b[5], b[7]) = (2, 2, 3);
        b[20] = (byte)level;
        return b;
    }
    private static HidDeviceInfo ScyroxInfo() => Info(ScyroxProvider.VendorId, ScyroxProvider.ProductId, "s", 0xff00, 2, 2);

    [Fact]
    public void ScyroxParse()
    {
        Assert.Equal(66, ScyroxProvider.ParseProfile(ScyroxFrame()));
        Assert.Null(ScyroxProvider.ParseProfile(ScyroxFrame(active: false)));
        var bad = ScyroxFrame(); bad[4] = 3;
        Assert.Null(ScyroxProvider.ParseProfile(bad));
        Assert.Equal(66, ScyroxProvider.ParseProfile([0, .. ScyroxFrame()]));
        Assert.Null(ScyroxProvider.ParseProfile(ScyroxFrame(101)));
        Assert.Equal(100, ScyroxProvider.ParseProfile(ScyroxFrame(100)));
        Assert.Equal(0, ScyroxProvider.ParseProfile(ScyroxFrame(0)));
        Assert.Null(ScyroxProvider.ParseProfile(ScyroxFrame()[..63]));
        var error = ScyroxFrame(); error[62] = 1;
        Assert.Null(ScyroxProvider.ParseProfile(error));
        var stages = ScyroxFrame(); stages[7] = 6;
        Assert.Null(ScyroxProvider.ParseProfile(stages));
        var request = new byte[64]; (request[0], request[1], request[63]) = (8, 1, 9);
        Assert.Equal(request, ScyroxProvider.MakeRequest());
        Assert.True(ScyroxProvider.IsStreamEnd(ScyroxProvider.MakeRequest()));
    }

    [Fact]
    public async Task ScyroxPoll()
    {
        var clock = new BhFakeClock();
        var s = Assert.Single(await new ScyroxProvider(new BhFakeTransport([ScyroxInfo()], new BhFakeHid(clock, replies: [ScyroxFrame(55)])), clock).PollAsync());
        Assert.Equal((55, false), (s.Level, s.ChargingKnown));
        Assert.Equal(("scyrox:v12m", "Scyrox V12M", "scyrox", "mouse", true), (s.Key, s.Name, s.Source, s.Kind, s.Online));
    }

    [Fact]
    public async Task ScyroxStreamEndStopsEarlyAndKeepsLastReading()
    {
        var clock = new BhFakeClock();
        var transport = new BhFakeTransport([ScyroxInfo()], new BhFakeHid(clock, replies: [ScyroxFrame(48)]));
        var provider = new ScyroxProvider(transport, clock) { DeadlineSeconds = 30 };
        await provider.PollAsync();
        Assert.True(ScyroxProvider.IsStreamEnd(ScyroxFrame(active: false)));
        var end = new BhFakeHid(clock, replies: [ScyroxFrame(active: false)]);
        transport.Device = end;
        double before = clock.UnixSeconds;
        var s = Assert.Single(await provider.PollAsync());     // would wait 30 s without the early stop
        Assert.Equal((48, false, true), (s.Level, s.Online, s.WakeOnInput));
        Assert.Equal(1, end.ReadsAfterWrite);
        Assert.True(clock.UnixSeconds - before < 1);
    }
}
