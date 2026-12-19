using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class DeviceLenovoM410Tests
{
    private const ushort LenovoVid = 0x17EF, CablePid = 0x6197, ReceiverPid = 0x6198;

    private static HidDeviceInfo Entry(ushort pid, int iface = 1, ushort page = 0xFF1C, ushort usage = 0x0092) =>
        ScriptedHidTransport.Info($"path-{pid:x4}-{iface}-{page:x4}", LenovoVid, pid, page, usage, iface,
            pid == CablePid ? "Lenovo Legion M410 Wireless RGB Gaming Mouse" : "Lenovo Legion M410 Wireless RGB Gaming Mouse Receiver");

    private static byte[] Reply(byte flag, int level = 56, int state = 0, byte statusByte = 0x00)
    {
        var r = new byte[64];
        r[0] = 0x04;
        r[1] = (byte)((0x1A + flag) & 0xFF);
        r[2] = (byte)(((0x1A + flag) >> 8) & 0xFF);
        r[3] = 0x1A;
        r[4] = flag;
        r[7] = statusByte;
        r[8] = (byte)level;
        r[9] = (byte)state;
        return r;
    }

    private static GenericHidProtocolProvider CreateProvider(IHidTransport hid, IClock clock, IGenericHidReportCaps? caps = null) =>
        new("lenovo_m410", hid, clock, caps);

    [Theory]
    [InlineData(false, 0x32, 0x18)]
    [InlineData(true, 0x52, 0x38)]
    public void RequestPacketsCarryExactLadmHeaderAndSumChecksum(bool cable, byte sumLow, byte flag)
    {
        var provider = CreateProvider(new ScriptedHidTransport(), new ReceiverClock());
        byte[] packet = provider.BuildRequest("status", cable: cable);
        Assert.Equal(64, packet.Length);
        Assert.Equal(new byte[] { 0x04, sumLow, 0x00, 0x1A, flag, 0x00 }, packet[..6]);
        Assert.All(packet[6..], b => Assert.Equal(0, b));
        Assert.Equal(packet[3..].Sum(b => b) & 0xFFFF, packet[1] | (packet[2] << 8));
    }

    [Fact]
    public void ReplyParserHandlesBoundariesSleepingAndMalformedFrames()
    {
        var provider = CreateProvider(new ScriptedHidTransport(), new ReceiverClock());

        var receiver56 = provider.Parse("reply", Reply(0x18, 56, 0), cable: false);
        Assert.Equal((56, false, true), (receiver56?.Level, receiver56?.Charging, receiver56?.ChargingKnown));

        var cable100 = provider.Parse("reply", Reply(0x38, 100, 1), cable: true);
        Assert.Equal((100, true, true), (cable100?.Level, cable100?.Charging, cable100?.ChargingKnown));

        var zero = provider.Parse("reply", Reply(0x18, 0, 0), cable: false);
        Assert.Equal((0, false), (zero?.Level, zero?.Charging));

        // State 2 is accepted as not charging; >=3 or out-of-range level is rejected.
        Assert.False(provider.Parse("reply", Reply(0x18, 80, 2), cable: false)?.Charging);
        Assert.Null(provider.Parse("reply", Reply(0x18, 80, 3), cable: false));
        Assert.Null(provider.Parse("reply", Reply(0x18, 101, 0), cable: false));

        // Sleeping/offline markers in byte 7 are refused.
        Assert.Null(provider.Parse("reply", Reply(0x18, 56, 0, statusByte: 0xFF), cable: false));
        Assert.Null(provider.Parse("reply", Reply(0x18, 56, 0, statusByte: 0xFE), cable: false));

        // Wrong flag for transport, wrong command, nonzero reserved bytes, or truncated frames are refused.
        Assert.Null(provider.Parse("reply", Reply(0x38, 56, 0), cable: false));
        Assert.Null(provider.Parse("reply", Reply(0x18, 56, 0), cable: true));
        var wrongCmd = Reply(0x18, 56, 0); wrongCmd[3] = 0xAA; Assert.Null(provider.Parse("reply", wrongCmd, cable: false));
        var badReserved5 = Reply(0x18, 56, 0); badReserved5[5] = 1; Assert.Null(provider.Parse("reply", badReserved5, cable: false));
        var badReserved6 = Reply(0x18, 56, 0); badReserved6[6] = 1; Assert.Null(provider.Parse("reply", badReserved6, cable: false));
        Assert.Null(provider.Parse("reply", Reply(0x18, 56, 0)[..9], cable: false));
        Assert.Null(provider.Parse("reply", [], cable: false));
    }

    [Fact]
    public async Task ReceiverReadsConfirmedHardwareFrameAndRetainsAsleepReadingThenExpires()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(
            Entry(ReceiverPid, iface: 1, page: 0xFFEF, usage: 0x0000),
            Entry(ReceiverPid, iface: 1, page: 0xFF1C, usage: 0x0092),
            Entry(ReceiverPid, iface: 3, page: 0x0059, usage: 0x0001))
        { Clock = clock };
        var dev = new ScriptedHidDevice(Reply(0x18, 56, 0));
        hid.Next.Enqueue(dev);
        var provider = CreateProvider(hid, clock);

        var online = Assert.Single(await provider.PollAsync());
        Assert.Equal(("lenovo:m410", "Lenovo Legion M410", (int?)56, false, true, "mouse", "2.4 GHz receiver", true),
            (online.Key, online.Name, online.Level, online.Charging, online.Online, online.Kind, online.Via, online.ChargingKnown));
        Assert.Single(hid.Opened);
        Assert.Equal(new byte[] { 0x04, 0x32, 0x00, 0x1A, 0x18, 0x00 }, dev.Writes[0][..6]);

        // Mouse asleep: receiver replies with status byte 0xFF in byte 7.
        var asleepDev = new ScriptedHidDevice(Reply(0x18, 0, 0, statusByte: 0xFF));
        hid.Next.Enqueue(asleepDev);
        clock.Now += 60;
        var sleeping = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)56, false, false, true, false),
            (sleeping.Level, sleeping.Online, sleeping.Charging, sleeping.Asleep, sleeping.ChargingKnown));
        Assert.Single(asleepDev.Writes); // StopAfterReplyChecks ends immediately on matching header.

        // After 300s retention expires, omits the asleep entry.
        hid.Next.Enqueue(new ScriptedHidDevice(Reply(0x18, 0, 0, statusByte: 0xFF)));
        clock.Now += 300;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task CableWinsOverReceiverAndReportsCharging()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(
            Entry(ReceiverPid, iface: 1, page: 0xFF1C, usage: 0x0092),
            Entry(CablePid, iface: 1, page: 0xFF1C, usage: 0x0092))
        { Clock = clock };
        var cableDev = new ScriptedHidDevice(Reply(0x38, 72, 1));
        hid.Next.Enqueue(cableDev);
        var provider = CreateProvider(hid, clock);

        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("lenovo:m410", (int?)72, true, true, "USB cable"),
            (status.Key, status.Level, status.Charging, status.Online, status.Via));
        Assert.Single(hid.Opened);
        Assert.Equal(new byte[] { 0x04, 0x52, 0x00, 0x1A, 0x38, 0x00 }, cableDev.Writes[0][..6]);
    }

    [Fact]
    public async Task UnrelatedCollectionsOrIncompatibleReportLengthsAreNeverOpened()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(
            Entry(ReceiverPid, iface: 0, page: 0xFF1C, usage: 0x0092),
            Entry(ReceiverPid, iface: 1, page: 0xFFEF, usage: 0x0000),
            Entry(ReceiverPid, iface: 3, page: 0x0059, usage: 0x0001))
        { Clock = clock };
        Assert.Empty(await CreateProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);

        var badCapsHid = new ScriptedHidTransport(Entry(ReceiverPid, iface: 1, page: 0xFF1C, usage: 0x0092)) { Clock = clock };
        var caps = new FixedCaps(new HidReportLengths(32, 32, 0));
        Assert.Empty(await CreateProvider(badCapsHid, clock, caps).PollAsync());
        Assert.Empty(badCapsHid.Opened);
    }

    private sealed class FixedCaps(HidReportLengths lengths) : IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path) => lengths;
    }
}
