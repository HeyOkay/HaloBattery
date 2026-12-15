using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// tests/test_bh_batch3.py (#577): Niceboy, Press Play, EVGA and Piao, plus the
// request frames from the Python make_request golden vectors and AGENTS.md edges.
public sealed class BhBatch3Tests
{
    private static HidDeviceInfo NiceboyInfo(int iface = 0) => Info(NiceboyProvider.VendorId, NiceboyProvider.ProductId, "n", 1, 0, iface);
    private static byte[] NiceboyReply(int raw, int charging) => Pad(Bytes(5, 0, 0xfa, 0x48, raw & 0xff, raw >> 8, charging), 33);

    [Fact]
    public void NiceboyMillivoltsTableAndReply()
    {
        Assert.Equal(100, NiceboyProvider.PercentFromMillivolts(4200));
        Assert.Equal(90, NiceboyProvider.PercentFromMillivolts(4133));
        Assert.Equal(10, NiceboyProvider.PercentFromMillivolts(3199));
        Assert.Equal((90, true), NiceboyProvider.ParseReply(NiceboyReply(1002, 1)));
        Assert.Null(NiceboyProvider.ParseReply(NiceboyReply(0, 0)));
        Assert.True(NiceboyProvider.IsAsleepReply(NiceboyReply(0, 0)));
        Assert.Equal((90, true), NiceboyProvider.ParseReply([0, .. NiceboyReply(1002, 1)]));
        Assert.Null(NiceboyProvider.ParseReply(Bytes(5, 0, 0xfa, 0x48, 1, 1)));
        Assert.Null(NiceboyProvider.ParseReply(Bytes(5, 0, 0xfa, 0x49, 1, 1, 1)));
        // charging with no voltage still is a reading (lowest step), never a refusal
        Assert.Equal((10, true), NiceboyProvider.ParseReply(NiceboyReply(0, 1)));
        Assert.Equal(Pad(Bytes(5, 0x24, 0xfa, 0x48), 33), NiceboyProvider.MakeRequest());
    }

    [Fact]
    public async Task NiceboyPoll()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, replies: [NiceboyReply(1002, 0)]);
        var s = Assert.Single(await new NiceboyProvider(new BhFakeTransport([NiceboyInfo()], fake), clock).PollAsync());
        Assert.Equal((90, false), (s.Level, s.Charging));
        Assert.Equal(("niceboy:fa02", "Niceboy MW400", "niceboy", "mouse", true, true), (s.Key, s.Name, s.Source, s.Kind, s.Online, s.ChargingKnown));
        Assert.Equal([NiceboyProvider.MakeRequest()], fake.Sent);
    }

    [Fact]
    public async Task NiceboyAsleepKeepsLastReadingGreyed()
    {
        var clock = new BhFakeClock();
        var transport = new BhFakeTransport([NiceboyInfo()], new BhFakeHid(clock, replies: [NiceboyReply(1002, 0)]));
        var provider = new NiceboyProvider(transport, clock);
        await provider.PollAsync();
        var asleep = new BhFakeHid(clock, replies: [NiceboyReply(0, 0), NiceboyReply(1002, 0)]);
        transport.Device = asleep;
        var s = Assert.Single(await provider.PollAsync());
        Assert.Equal((90, false, true), (s.Level, s.Online, s.WakeOnInput));
        Assert.Equal(1, asleep.ReadsAfterWrite);                // the asleep answer ends the exchange
        transport.Device = new BhFakeHid(clock);
        clock.UnixSeconds += NiceboyProvider.AsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task NiceboyOnlyClaimsItsReceiverInterface()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, replies: [NiceboyReply(1002, 0)]);
        var foreign = new[] { NiceboyInfo(1), NiceboyInfo() with { ProductId = 0xfa01 }, NiceboyInfo() with { UsagePage = 0xff00 } };
        Assert.Empty(await new NiceboyProvider(new BhFakeTransport(foreign, fake), clock).PollAsync());
        Assert.Equal(0, fake.Opens);
    }

    private static GenericHidProtocolProvider PressPlay(BhFakeTransport hid, BhFakeClock clock) => new("pressplay", hid, clock);
    private static byte[] PressPlayReply(int level, int marker = 0x26) { var r = Pad(Bytes(6, 5, marker), 64); r[13] = (byte)level; return r; }

    [Fact]
    public void PressPlayParse()
    {
        var p = PressPlay(new BhFakeTransport([], new(new())), new());
        Assert.Equal(87, p.Parse("reply", PressPlayReply(87))!.Level);
        Assert.Null(p.Parse("reply", PressPlayReply(0, 0x27)));
        Assert.Equal(87, p.Parse("reply", [0, .. PressPlayReply(87)])!.Level);
        Assert.Equal(100, p.Parse("reply", PressPlayReply(100))!.Level);
        Assert.Null(p.Parse("reply", PressPlayReply(101)));
        Assert.Null(p.Parse("reply", PressPlayReply(50)[..13]));
        Assert.Equal(Pad(Bytes(6, 5), 64), p.BuildRequest("battery"));
    }

    [Fact]
    public async Task PressPlayPoll()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, replies: [PressPlayReply(64)]);
        var info = Info(0x7768, 0x6434, "p", 0xffb2, 1);
        var s = Assert.Single(await PressPlay(new BhFakeTransport([info], fake), clock).PollAsync());
        Assert.Equal((64, false), (s.Level, s.ChargingKnown));
        Assert.Equal(("pressplay:icarus-v2", "Press Play ICARUS V2 Nearlink", "pressplay", "mouse", true, false), (s.Key, s.Name, s.Source, s.Kind, s.Online, s.Charging));
        Assert.Equal([Pad(Bytes(6, 5), 64)], fake.Sent);
    }

    [Fact]
    public async Task PressPlaySilenceReadsEightTimesThenShowsNothing()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock);
        Assert.Empty(await PressPlay(new BhFakeTransport([Info(0x7768, 0x6434, "p", 0xffb2, 1)], fake), clock).PollAsync());
        Assert.Equal(8, fake.ReadsAfterWrite);
        var other = new BhFakeHid(clock);
        Assert.Empty(await PressPlay(new BhFakeTransport([Info(0x7768, 0x6425, "p", 0xffb2, 1)], other), clock).PollAsync());
        Assert.Equal(0, other.Opens);                            // the AJAZZ AJ159NL P is not claimed
    }

    private static byte[] EvgaReply(byte status, byte link, int level = 0, bool charging = false, bool reportId = true)
    {
        var payload = Bytes(status, 0, link, 2, 0, 0x83, charging ? 1 : 0, level);
        return Pad(reportId ? [0, .. payload] : payload, reportId ? 65 : 64);
    }
    private static HidDeviceInfo EvgaInfo(ushort pid, string path, int iface = 2) => Info(EvgaProvider.VendorId, pid, path, 0xffff, 0, iface);

    [Fact]
    public void EvgaParse()
    {
        Assert.Equal((EvgaProvider.StatusOk, 97, true), EvgaProvider.ParseReply(EvgaReply(EvgaProvider.StatusOk, EvgaProvider.LinkWired, 97, true), EvgaProvider.LinkWired));
        Assert.Equal((EvgaProvider.StatusNotReady, -1, false), EvgaProvider.ParseReply(EvgaReply(EvgaProvider.StatusNotReady, EvgaProvider.LinkWireless), EvgaProvider.LinkWireless));
        Assert.Null(EvgaProvider.ParseReply(EvgaReply(EvgaProvider.StatusOk, EvgaProvider.LinkWired, 50), EvgaProvider.LinkWireless));
        Assert.Equal((EvgaProvider.StatusOk, 50, false), EvgaProvider.ParseReply(EvgaReply(EvgaProvider.StatusOk, EvgaProvider.LinkWireless, 50, reportId: false), EvgaProvider.LinkWireless));
        Assert.Equal((EvgaProvider.StatusAsleep, -1, false), EvgaProvider.ParseReply(EvgaReply(EvgaProvider.StatusAsleep, EvgaProvider.LinkWireless), EvgaProvider.LinkWireless));
        Assert.Null(EvgaProvider.ParseReply(EvgaReply(EvgaProvider.StatusOk, EvgaProvider.LinkWired, 101), EvgaProvider.LinkWired));
        Assert.Null(EvgaProvider.ParseReply(EvgaReply(0xa2, EvgaProvider.LinkWired, 50), EvgaProvider.LinkWired));
        Assert.Null(EvgaProvider.ParseReply(Bytes(0, 0xa1, 0, 0, 2, 0, 0x83, 0), EvgaProvider.LinkWired));
        Assert.Equal(Pad(Bytes(0, 0, 0, 0, 2, 0, 0x83), 65), EvgaProvider.MakeRequest(EvgaProvider.LinkWired));
        Assert.Equal(Pad(Bytes(0, 0, 0, 2, 2, 0, 0x83), 65), EvgaProvider.MakeRequest(EvgaProvider.LinkWireless));
    }

    [Fact]
    public async Task EvgaCableWinsAndReceiverIsNotDuplicated()
    {
        var clock = new BhFakeClock();
        var infos = new[] { EvgaInfo(EvgaProvider.Cable, "cable"), EvgaInfo(EvgaProvider.Receiver, "rx") };
        var fake = new BhFakeHid(clock, features: [EvgaReply(EvgaProvider.StatusOk, EvgaProvider.LinkWired, 97, true)]);
        var found = await new EvgaProvider(new BhFakeTransport(infos, fake), clock).PollAsync();
        Assert.Equal((1, 97, true), (found.Count, found[0].Level, found[0].Charging));
        Assert.Equal(("evga:x20", "EVGA X20", "evga", "mouse", true), (found[0].Key, found[0].Name, found[0].Source, found[0].Kind, found[0].Online));
        Assert.Equal([EvgaProvider.MakeRequest(EvgaProvider.LinkWired)], fake.Sent);
        Assert.Equal([((byte)0, 65)], fake.FeatureReads);
    }

    [Fact]
    public async Task EvgaReceiverAsleepKeepsLastReadingGreyed()
    {
        var clock = new BhFakeClock();
        var transport = new BhFakeTransport([EvgaInfo(EvgaProvider.Receiver, "rx")], new BhFakeHid(clock, features: [EvgaReply(EvgaProvider.StatusOk, EvgaProvider.LinkWireless, 56)]));
        var provider = new EvgaProvider(transport, clock);
        await provider.PollAsync();
        transport.Device = new BhFakeHid(clock, features: [EvgaReply(EvgaProvider.StatusAsleep, EvgaProvider.LinkWireless)]);
        var s = Assert.Single(await provider.PollAsync());
        Assert.Equal((56, false, true), (s.Level, s.Online, s.WakeOnInput));
        (transport.Infos, transport.Device) = ([], new BhFakeHid(clock));
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task EvgaNotReadyIsRepeatedUntilTheDeadlineAndRejectedLinkFallsThrough()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, features: [EvgaReply(EvgaProvider.StatusNotReady, EvgaProvider.LinkWireless), [], EvgaReply(EvgaProvider.StatusOk, EvgaProvider.LinkWireless, 40)]);
        Assert.Equal(40, Assert.Single(await new EvgaProvider(new BhFakeTransport([EvgaInfo(EvgaProvider.Receiver, "rx")], fake), clock).PollAsync()).Level);
        Assert.Equal(3, fake.Sent.Count);
        var silent = new BhFakeHid(clock);
        double before = clock.UnixSeconds;
        Assert.Empty(await new EvgaProvider(new BhFakeTransport([EvgaInfo(EvgaProvider.Receiver, "rx", -1)], silent), clock).PollAsync());
        Assert.True(clock.UnixSeconds - before >= EvgaProvider.DeadlineSeconds);
        var garbage = new BhFakeHid(clock, features: [Bytes(1, 2, 3, 4, 5, 6, 7, 8, 9), EvgaReply(EvgaProvider.StatusOk, EvgaProvider.LinkWireless, 40)]);
        Assert.Empty(await new EvgaProvider(new BhFakeTransport([EvgaInfo(EvgaProvider.Receiver, "rx")], garbage), clock).PollAsync());
        Assert.Single(garbage.Sent);                             // an unexpected reply ends the exchange
        var wrongIface = new BhFakeHid(clock);
        Assert.Empty(await new EvgaProvider(new BhFakeTransport([EvgaInfo(EvgaProvider.Receiver, "rx", 1)], wrongIface), clock).PollAsync());
        Assert.Equal(0, wrongIface.Opens);
    }

    private static byte[] PiaoBattery(int value)
    {
        var frame = new byte[64];
        (frame[0], frame[1], frame[2], frame[3]) = (3, 0x50, 0, 1);
        (frame[5], frame[6]) = (0x81, (byte)value);
        return frame;
    }
    private static byte[] PiaoLink(bool up)
    {
        var frame = new byte[64];
        (frame[0], frame[1], frame[2], frame[3]) = (3, 0x50, 0, 1);
        frame[5] = 0x47; frame[7] = (byte)(up ? 1 : 0);
        return frame;
    }
    private static HidDeviceInfo PiaoInfo(ushort pid = PiaoProvider.Wireless) => Info(PiaoProvider.VendorId, pid, "p", 0xff00, 1);

    [Fact]
    public void PiaoParseDataAndBattery()
    {
        Assert.Equal(Bytes(0xe4), PiaoProvider.ParseData(PiaoBattery(0xe4), PiaoProvider.BatteryCommand, PiaoProvider.BatterySub));
        Assert.Equal((100, true), PiaoProvider.ParseBattery(Bytes(0xe4)));
        Assert.Equal((75, false), PiaoProvider.ParseBattery(Bytes(0x4b)));
        Assert.Null(PiaoProvider.ParseBattery(Bytes(0xff)));
        Assert.Null(PiaoProvider.ParseBattery([]));
        Assert.Equal(Bytes(1), PiaoProvider.ParseData(PiaoLink(true), PiaoProvider.LinkCommand, 0));
        Assert.Equal(Bytes(0xe4), PiaoProvider.ParseData([0, .. PiaoBattery(0xe4)], PiaoProvider.BatteryCommand, PiaoProvider.BatterySub));
        Assert.Null(PiaoProvider.ParseData(PiaoBattery(0xe4)[..6], PiaoProvider.BatteryCommand, PiaoProvider.BatterySub));
        var zero = PiaoBattery(0xe4); zero[3] = 0;
        Assert.Null(PiaoProvider.ParseData(zero, PiaoProvider.BatteryCommand, PiaoProvider.BatterySub));
        Assert.Null(PiaoProvider.ParseData(PiaoBattery(0xe4), PiaoProvider.LinkCommand, 0));
        Assert.Equal(Pad(Bytes(3, 0x20, 0x50, 0, 0, 0x4f, 0x81), 64), PiaoProvider.MakeRequest(PiaoProvider.BatteryCommand, PiaoProvider.BatterySub));
        Assert.Equal(Pad(Bytes(3, 0x97, 0x50, 0, 0, 0x47, 0), 64), PiaoProvider.MakeRequest(PiaoProvider.LinkCommand, 0));
    }

    [Fact]
    public async Task PiaoPoll()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, features: [PiaoLink(true), PiaoBattery(0xe4)]);
        var s = Assert.Single(await new PiaoProvider(new BhFakeTransport([PiaoInfo()], fake), clock).PollAsync());
        Assert.Equal((100, true), (s.Level, s.Charging));
        Assert.Equal(("piao:1014", "IPI PIAO mouse", "piao", "mouse", true), (s.Key, s.Name, s.Source, s.Kind, s.Online));
        Assert.Equal([PiaoProvider.MakeRequest(PiaoProvider.LinkCommand, 0), PiaoProvider.MakeRequest(PiaoProvider.BatteryCommand, PiaoProvider.BatterySub)], fake.Sent);
        Assert.All(fake.FeatureReads, read => Assert.Equal(((byte)3, 64), read));
    }

    // #659: the exact 12-byte replies a PIAO-2.4G receiver (link check) and its cable
    // (battery query) sent. Windows returns only the bytes sent, and the length byte (0b)
    // counts from byte 1, so it runs past the end of the reply.
    private static readonly byte[] PiaoShortLink = Bytes(0x03, 0x50, 0x00, 0x0b, 0x00, 0x47, 0x00, 0x09, 0x00, 0x00, 0x00, 0x00);
    private static readonly byte[] PiaoShortBattery = Bytes(0x03, 0x50, 0x00, 0x0b, 0x00, 0x01, 0xe4, 0x21, 0x07, 0x01, 0x90, 0x65);
    private static readonly byte[] PiaoIdle = Bytes(0x03, 0x00, 0x02, 0x00, 0x00);

    [Fact]
    public void PiaoShortRepliesAreCutToTheBytesReceived()
    {
        Assert.Equal(Bytes(0x09, 0x00, 0x00, 0x00, 0x00), PiaoProvider.ParseData(PiaoShortLink, PiaoProvider.LinkCommand, 0));
        var battery = PiaoProvider.ParseData(PiaoShortBattery, PiaoProvider.BatteryCommand, PiaoProvider.BatterySub);
        Assert.Equal(Bytes(0xe4, 0x21, 0x07, 0x01, 0x90, 0x65), battery);
        Assert.Equal((100, true), PiaoProvider.ParseBattery(battery!));
        Assert.Null(PiaoProvider.ParseData(PiaoIdle, PiaoProvider.LinkCommand, 0));        // the asleep/idle frame
        Assert.Null(PiaoProvider.ParseData(PiaoShortLink[..7], PiaoProvider.LinkCommand, 0)); // no data byte at all
        Assert.Equal(Bytes(0x09), PiaoProvider.ParseData(PiaoShortLink[..8], PiaoProvider.LinkCommand, 0));
        var shortLength = PiaoShortBattery.ToArray(); shortLength[3] = 2;                    // a smaller length still wins
        Assert.Equal(Bytes(0xe4, 0x21), PiaoProvider.ParseData(shortLength, PiaoProvider.BatteryCommand, PiaoProvider.BatterySub));
    }

    [Fact]
    public async Task PiaoReceiverWithTheReportersShortRepliesShowsTheLevel()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, features: [PiaoIdle, PiaoShortLink, PiaoShortBattery]);
        var s = Assert.Single(await new PiaoProvider(new BhFakeTransport([PiaoInfo()], fake), clock).PollAsync());
        Assert.Equal(("piao:1014", 100, true, true), (s.Key, s.Level, s.Charging, s.Online));
    }

    [Fact]
    public async Task PiaoCableWithTheReportersShortReplyShowsTheLevel()
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, features: [PiaoIdle, PiaoShortBattery]);
        var s = Assert.Single(await new PiaoProvider(new BhFakeTransport([PiaoInfo(0x1015)], fake), clock).PollAsync());
        Assert.Equal(("piao:1015", 100, true, true), (s.Key, s.Level, s.Charging, s.Online));
        Assert.Equal([PiaoProvider.MakeRequest(PiaoProvider.BatteryCommand, PiaoProvider.BatterySub)], fake.Sent);
    }

    [Fact]
    public async Task PiaoLinkDownKeepsLastReadingGreyed()
    {
        var clock = new BhFakeClock();
        var transport = new BhFakeTransport([PiaoInfo()], new BhFakeHid(clock, features: [PiaoLink(true), PiaoBattery(0x4b)]));
        var provider = new PiaoProvider(transport, clock);
        await provider.PollAsync();
        var down = new BhFakeHid(clock, features: [PiaoLink(false)]);
        transport.Device = down;
        var s = Assert.Single(await provider.PollAsync());
        Assert.Equal((75, false, true), (s.Level, s.Online, s.WakeOnInput));
        Assert.Single(down.Sent);                                // no battery query while the link is down
        transport.Device = new BhFakeHid(clock, features: [PiaoLink(false)]);
        clock.UnixSeconds += PiaoProvider.AsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task PiaoWiredSkipsLinkCheckAndSilentBatteryPokesTheLinkOnce()
    {
        var clock = new BhFakeClock();
        var wired = new BhFakeHid(clock, features: [PiaoBattery(0x32)]);
        var s = Assert.Single(await new PiaoProvider(new BhFakeTransport([PiaoInfo(0x1028)], wired), clock).PollAsync());
        Assert.Equal(("piao:1028", 50, false), (s.Key, s.Level, s.Charging));
        Assert.Equal([PiaoProvider.MakeRequest(PiaoProvider.BatteryCommand, PiaoProvider.BatterySub)], wired.Sent);
        var silent = new BhFakeHid(clock);
        Assert.Empty(await new PiaoProvider(new BhFakeTransport([PiaoInfo(0x1015)], silent), clock).PollAsync());
        Assert.Equal([PiaoProvider.MakeRequest(PiaoProvider.BatteryCommand, PiaoProvider.BatterySub), PiaoProvider.MakeRequest(PiaoProvider.LinkCommand, 0)], silent.Sent);
        Assert.Equal(6, silent.FeatureReads.Count);
        var gone = new BhFakeHid(clock) { ReadFailure = new IOException("device disappeared") };
        Assert.Empty(await new PiaoProvider(new BhFakeTransport([PiaoInfo(0x1056)], gone), clock).PollAsync());
        Assert.Equal(1, gone.Closes);
        var foreign = new BhFakeHid(clock);
        Assert.Empty(await new PiaoProvider(new BhFakeTransport([PiaoInfo(0x1020)], foreign), clock).PollAsync());
        Assert.Equal(0, foreign.Opens);
    }

    // A reader that keeps a silent device's last level greyed out reports it asleep with no
    // charging state: a cable pulled before the device went quiet must not show charging.
    private static void AssertKept(HaloBattery.Core.Abstractions.DeviceStatus s, int level) =>
        Assert.Equal((level, false, false, false, true, true), (s.Level!.Value, s.Online, s.Charging, s.ChargingKnown, s.Asleep, s.WakeOnInput));

    [Fact]
    public async Task KeptReadingsAreAsleepWithoutTheirChargingState()
    {
        var clock = new BhFakeClock();
        var nb = new BhFakeTransport([NiceboyInfo()], new BhFakeHid(clock, replies: [NiceboyReply(1002, 1)]));
        var niceboy = new NiceboyProvider(nb, clock);
        Assert.True(Assert.Single(await niceboy.PollAsync()).Charging);
        nb.Device = new BhFakeHid(clock, replies: [NiceboyReply(0, 0)]);
        AssertKept(Assert.Single(await niceboy.PollAsync()), 90);

        var ev = new BhFakeTransport([EvgaInfo(EvgaProvider.Receiver, "rx")], new BhFakeHid(clock, features: [EvgaReply(EvgaProvider.StatusOk, EvgaProvider.LinkWireless, 56, charging: true)]));
        var evga = new EvgaProvider(ev, clock);
        Assert.True(Assert.Single(await evga.PollAsync()).Charging);
        ev.Device = new BhFakeHid(clock, features: [EvgaReply(EvgaProvider.StatusAsleep, EvgaProvider.LinkWireless)]);
        AssertKept(Assert.Single(await evga.PollAsync()), 56);

        var pi = new BhFakeTransport([PiaoInfo()], new BhFakeHid(clock, features: [PiaoLink(true), PiaoBattery(0x80 | 75)]));
        var piao = new PiaoProvider(pi, clock);
        Assert.True(Assert.Single(await piao.PollAsync()).Charging);
        pi.Device = new BhFakeHid(clock, features: [PiaoLink(false)]);
        AssertKept(Assert.Single(await piao.PollAsync()), 75);
    }
}
