using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// SonixDongleProvider: BatteryHub 1.1.4 src/drivers/sonix.cpp (1f964ae1) kDongles, ported as a
// protocol reference. Reply bytes are the ones BatteryHub's tests/sonix_driver_test.cpp feeds its
// reader ([20 01 00 49] = 73 %, the AK820 Max Plus GET_DEVICE_INFO capture); Halo has no capture.
public sealed class SonixDongleTests
{
    private static byte[] LevelReply(int level) => Pad(Bytes(0x20, 1, 0, level), 32);

    // BatteryHub's info(addr, mode, level, charge) builder: data block from byte 8.
    private static byte[] InfoReply(int address, int mode = 0, int level = 0, int charge = 0)
    {
        var r = new byte[32]; r[0] = 0x55; r[1] = 0x10; r[2] = 24; r[3] = (byte)address;
        if (address == 0) { r[8 + 16] = (byte)mode; r[8 + 17] = (byte)level; r[8 + 18] = (byte)charge; }
        return r;
    }

    // A SONiX dongle as Windows lists it: keyboard + consumer collections on interface 0, the
    // FF60:0061 raw channel on the dongle's own interface (BatteryHub: 3 on 0C45, 2 on the
    // Galaxy100, 1 elsewhere), and a sibling vendor collection that must not be touched.
    private static HidDeviceInfo[] Layout(ushort vid, ushort pid, int iface, string product = "Keyboard 2.4G", string raw = "raw") =>
    [
        Info(vid, pid, raw + "-kbd", 0x0001, 0x0006, 0, product),
        Info(vid, pid, raw + "-consumer", 0x000c, 0x0001, 0, product),
        Info(vid, pid, raw + "-vendor", 0xff00, 0x0001, iface == 1 ? 2 : 1, product),
        Info(vid, pid, raw, 0xff60, 0x0061, iface, product),
    ];

    private static int RawInterface(SonixDongleProvider.Dongle d) => d.Interface >= 0 ? d.Interface : 1;

    public static TheoryData<int> Rows() { var data = new TheoryData<int>(); for (int i = 0; i < SonixDongleProvider.Dongles.Count; i++) data.Add(i); return data; }

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task EveryTableRowReadsItsRawCollectionOnly(int row)
    {
        var d = SonixDongleProvider.Dongles[row];
        var clock = new BhFakeClock(); var raw = new BhScriptHid(clock, [LevelReply(73)]);
        var hid = new BhPathTransport(Layout(d.VendorId, d.ProductId, RawInterface(d)), new Dictionary<string, IHidDevice> { ["raw"] = raw });
        var s = Assert.Single(await new SonixDongleProvider(hid, clock).PollAsync());
        Assert.Equal((SonixDongleProvider.KeyOf(d), d.Name, 73, true, false, "keyboard", "sonix_kb"), (s.Key, s.Name, s.Level, s.Online, s.ChargingKnown, s.Kind, s.Source));
        Assert.Equal(["raw"], hid.Opened);
        Assert.Equal([SonixDongleProvider.LevelRequest()], raw.Sent);
        Assert.Equal(1, raw.Closes);
    }

    [Fact]
    public void RequestIsTheSummedTwentyOneFrame()
    {
        Assert.Equal(Pad(Bytes(0, 0x20, 1), 32).Concat(new byte[] { 0x21 }).ToArray(), SonixDongleProvider.LevelRequest());
        Assert.Equal(73, SonixDongleProvider.ParseLevel(LevelReply(73)));
        Assert.Equal(73, SonixDongleProvider.ParseLevel([0, .. LevelReply(73)]));   // report id 0 kept
        Assert.Null(SonixDongleProvider.ParseLevel(Bytes(0x20, 2, 0, 73)));
        Assert.Null(SonixDongleProvider.ParseLevel(Bytes(0x20, 1, 1, 73)));
        Assert.Null(SonixDongleProvider.ParseLevel(Bytes(0x20, 1, 0)));
        Assert.Equal(Pad(Bytes(0, 0xaa, 0x10, 24, 24, 0, 0, 1), 33), SonixDongleProvider.InfoRequest(24, true));
    }

    [Theory]
    [InlineData(0x342d, 0xe411, 1)]   // RSQ_20055: Red Square's own reader owns it
    [InlineData(0x0c45, 0xfefe, 3)]   // shared receiver (X66, GS3075T)
    [InlineData(0x05ac, 0x024f, 3)]   // shared receiver (F108 Pro, Lofree Flow Lite84)
    [InlineData(0x36b0, 0x3002, 1)]   // URX / PMO shared dongle
    [InlineData(0x342d, 0xe47a, 1)]   // sibling of the EPOMAKER P75
    [InlineData(0x342d, 0xe489, 1)]   // Galaxy100 only on interface 2
    [InlineData(0x0c45, 0xfdfd, 2)]   // AK820 Pro only on interface 3
    public async Task OtherIdsAndInterfacesAreNotOpened(int vid, int pid, int iface)
    {
        var clock = new BhFakeClock(); var raw = new BhScriptHid(clock, [LevelReply(73)]);
        var hid = new BhPathTransport(Layout((ushort)vid, (ushort)pid, iface), new Dictionary<string, IHidDevice> { ["raw"] = raw });
        Assert.Empty(await new SonixDongleProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task WrongUsageOnTheRightIdIsNotOpened()
    {
        var clock = new BhFakeClock();
        var infos = new[] { Info(0x342d, 0xe479, "raw", 0xff60, 0x0062, 1), Info(0x342d, 0xe479, "raw2", 0xff61, 0x0061, 1) };
        var hid = new BhPathTransport(infos, new Dictionary<string, IHidDevice>());
        Assert.Empty(await new SonixDongleProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task UnrelatedReportsAreSkippedAndALostFirstRequestIsAskedOnce()
    {
        var clock = new BhFakeClock();
        var noisy = new BhScriptHid(clock, [Bytes(0x20), Bytes(0x20, 2, 0, 73), Bytes(0x20, 1, 1, 73), LevelReply(64)]);
        var hid = new BhPathTransport(Layout(0x342d, 0xe479, 1), new Dictionary<string, IHidDevice> { ["raw"] = noisy });
        Assert.Equal(64, Assert.Single(await new SonixDongleProvider(hid, clock).PollAsync()).Level);
        Assert.Single(noisy.Sent);

        var waking = new BhScriptHid(clock, [], [LevelReply(55)]);
        hid.Devices = new Dictionary<string, IHidDevice> { ["raw"] = waking };
        Assert.Equal(55, Assert.Single(await new SonixDongleProvider(hid, clock).PollAsync()).Level);
        Assert.Equal(2, waking.Sent.Count);
    }

    [Fact]
    public async Task LevelZeroOrSilenceShowsNothingUntilALevelWasRead()
    {
        var clock = new BhFakeClock();
        // An answer (0 = keyboard off or in another mode, or out of range) ends the query; only
        // silence is asked once more. Neither sends the AJAZZ info request on this dongle.
        foreach (var (script, writes) in new[] { (new BhScriptHid(clock, [LevelReply(0)]), 1), (new BhScriptHid(clock), 2), (new BhScriptHid(clock, [LevelReply(101)]), 1), (new BhScriptHid(clock, [LevelReply(255)]), 1) })
        {
            var hid = new BhPathTransport(Layout(0x19f5, 0x3245, 1), new Dictionary<string, IHidDevice> { ["raw"] = script });
            Assert.Empty(await new SonixDongleProvider(hid, clock).PollAsync());
            Assert.Equal(writes, script.Sent.Count);
            Assert.All(script.Sent, r => Assert.Equal(0x20, r[1]));
        }
    }

    [Fact]
    public async Task ASleepingKeyboardKeepsItsLastLevelGreyedForThirtyMinutes()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x342d, 0xe471, 1), new Dictionary<string, IHidDevice> { ["raw"] = new BhScriptHid(clock, [LevelReply(81)]) });
        var provider = new SonixDongleProvider(hid, clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        hid.Devices = new Dictionary<string, IHidDevice> { ["raw"] = new BhScriptHid(clock, [LevelReply(0)], [LevelReply(0)]) };
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal((81, false, true, false, false), (kept.Level, kept.Online, kept.Asleep, kept.Charging, kept.ChargingKnown));
        clock.UnixSeconds += SonixDongleProvider.AsleepKeepSeconds + 1;
        hid.Devices = new Dictionary<string, IHidDevice> { ["raw"] = new BhScriptHid(clock) };
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task AnUnpluggedDongleForgetsItsLevel()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x342d, 0xe471, 1), new Dictionary<string, IHidDevice> { ["raw"] = new BhScriptHid(clock, [LevelReply(81)]) });
        var provider = new SonixDongleProvider(hid, clock);
        Assert.Single(await provider.PollAsync());
        hid.Infos = [];
        Assert.Empty(await provider.PollAsync());
        hid.Infos = Layout(0x342d, 0xe471, 1);
        hid.Devices = new Dictionary<string, IHidDevice> { ["raw"] = new BhScriptHid(clock) };
        Assert.Empty(await provider.PollAsync());
    }

    // Dongle A answers 81 %, then between two polls it is replaced by dongle B of the same model at
    // another HID path, and B stays silent. A's level must not show for B as asleep.
    [Fact]
    public async Task DongleReplacedBySilentOneAtAnotherPathDoesNotShowTheOldLevel()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x342d, 0xe471, 1, raw: "raw-a"), new Dictionary<string, IHidDevice> { ["raw-a"] = new BhScriptHid(clock, [LevelReply(81)]) });
        var provider = new SonixDongleProvider(hid, clock);
        Assert.Equal(81, Assert.Single(await provider.PollAsync()).Level);
        var b = new BhScriptHid(clock);
        hid.Infos = Layout(0x342d, 0xe471, 1, raw: "raw-b"); hid.Devices = new Dictionary<string, IHidDevice> { ["raw-b"] = b };
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(2, b.Sent.Count);   // B was asked (twice, as silence is) and stayed silent
        hid.Infos = Layout(0x342d, 0xe471, 1, raw: "raw-a"); hid.Devices = new Dictionary<string, IHidDevice> { ["raw-a"] = new BhScriptHid(clock) };
        Assert.Empty(await provider.PollAsync());   // A's level went with the swap; A back silent shows nothing
    }

    [Fact]
    public async Task SameDongleAtTheSamePathKeepsItsGreyedLevelWhileSilent()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x342d, 0xe471, 1, raw: "raw-a"), new Dictionary<string, IHidDevice> { ["raw-a"] = new BhScriptHid(clock, [LevelReply(81)]) });
        var provider = new SonixDongleProvider(hid, clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        for (int i = 0; i < 2; i++)
        {
            hid.Devices = new Dictionary<string, IHidDevice> { ["raw-a"] = new BhScriptHid(clock) };
            var kept = Assert.Single(await provider.PollAsync());
            Assert.Equal((81, false, true), (kept.Level, kept.Online, kept.Asleep));
        }
    }

    // A failed enumeration says nothing about the dongle: its held level stays, and the next good
    // poll carries on from it (greyed while silent, live once it answers).
    [Fact]
    public async Task FailedEnumerationKeepsTheHeldLevel()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x342d, 0xe471, 1), new Dictionary<string, IHidDevice> { ["raw"] = new BhScriptHid(clock, [LevelReply(81)]) });
        var provider = new SonixDongleProvider(hid, clock);
        Assert.Single(await provider.PollAsync());
        hid.EnumerateFailure = new IOException("enumeration failed");
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened.Skip(1));
        hid.EnumerateFailure = null; hid.Devices = new Dictionary<string, IHidDevice> { ["raw"] = new BhScriptHid(clock) };
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal((81, false, true), (kept.Level, kept.Online, kept.Asleep));
        hid.Devices = new Dictionary<string, IHidDevice> { ["raw"] = new BhScriptHid(clock, [LevelReply(77)]) };
        var live = Assert.Single(await provider.PollAsync());
        Assert.Equal((77, true, false), (live.Level, live.Online, live.Asleep));
    }

    [Fact]
    public async Task Ak820ProFallsBackToGetDeviceInfo()
    {
        // BatteryHub's #2854 capture (AK820 Max Plus, same request): 20 01 echoes level 0, then
        // GET_DEVICE_INFO addr 0 carries mode 2, level 0x63, not charging; addr 24 closes it.
        var capture = InfoReply(0, 2, 0x63, 0);
        Bytes(0, 0, 0, 0, 0, 0, 0, 0, 0x92, 0x45, 0x0c, 0x44, 0x80, 0x49, 0x01).CopyTo(capture, 3);
        var clock = new BhFakeClock(); var raw = new BhScriptHid(clock, [LevelReply(0)], [capture], [InfoReply(24)]);
        var hid = new BhPathTransport(Layout(0x0c45, 0xfdfd, 3, "2.4G Dongle"), new Dictionary<string, IHidDevice> { ["raw"] = raw });
        var s = Assert.Single(await new SonixDongleProvider(hid, clock).PollAsync());
        Assert.Equal((99, false, true, "AJAZZ AK820 Pro"), (s.Level, s.Charging, s.ChargingKnown, s.Name));
        Assert.Equal([SonixDongleProvider.LevelRequest(), SonixDongleProvider.InfoRequest(0, false), SonixDongleProvider.InfoRequest(24, true)], raw.Sent);

        raw = new BhScriptHid(clock, [LevelReply(0)], [InfoReply(0, 2, 40, 1)], [InfoReply(24)]);
        hid.Devices = new Dictionary<string, IHidDevice> { ["raw"] = raw };
        s = Assert.Single(await new SonixDongleProvider(hid, clock).PollAsync());
        Assert.Equal((40, true, true), (s.Level, s.Charging, s.ChargingKnown));
    }

    [Fact]
    public async Task Ak820ProRefusesImplausibleInfoAndOtherDonglesNeverGetIt()
    {
        var clock = new BhFakeClock();
        foreach (var bad in new[] { InfoReply(0, 4, 50), InfoReply(0, 2, 0), InfoReply(0, 2, 101) })
        {
            var raw = new BhScriptHid(clock, [LevelReply(0)], [bad], [InfoReply(24)]);
            var hid = new BhPathTransport(Layout(0x0c45, 0xfdfd, 3), new Dictionary<string, IHidDevice> { ["raw"] = raw });
            Assert.Empty(await new SonixDongleProvider(hid, clock).PollAsync());
        }
        var p75 = new BhScriptHid(clock, [LevelReply(0)], [InfoReply(0, 2, 40, 1)], [InfoReply(24)]);
        var other = new BhPathTransport(Layout(0x342d, 0xe479, 1), new Dictionary<string, IHidDevice> { ["raw"] = p75 });
        Assert.Empty(await new SonixDongleProvider(other, clock).PollAsync());
        Assert.Equal([SonixDongleProvider.LevelRequest()], p75.Sent);
    }

    [Fact]
    public async Task OpenOrWriteFailuresSkipTheDongle()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x342d, 0xe479, 1), new Dictionary<string, IHidDevice>());
        Assert.Empty(await new SonixDongleProvider(hid, clock).PollAsync());   // OpenPath throws IOException
        var refusing = new BhScriptHid(clock) { WriteFailure = new IOException("refused") };
        hid.Devices = new Dictionary<string, IHidDevice> { ["raw"] = refusing };
        Assert.Empty(await new SonixDongleProvider(hid, clock, nativeWriteErrorsAsNegative: true).PollAsync());
        Assert.Equal(1, refusing.Closes);
    }
}
