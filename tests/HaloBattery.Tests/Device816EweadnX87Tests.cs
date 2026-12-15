using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// #816: EWEADN X87 on the shared Sonix receiver 0C45:FEFE ("2.4G Dongle"). The HID list is the
// reporter's Diagnostics; the reply layout is the Huafenda status read Halo uses for the GS3075T.
public sealed class Device816EweadnX87Tests
{
    private const ushort Sonix = 0x0c45, Dongle = 0xfefe;

    private static HidDeviceInfo Info(int iface, ushort page, ushort usage, string product = "2.4G Dongle", ushort pid = Dongle) =>
        ScriptedHidTransport.Info($"x87-{pid:x4}-{iface}-{page:x4}-{usage:x4}-{product}", Sonix, pid, page, usage, iface, product);

    // The reporter's receiver, every collection as listed in the Diagnostics file.
    private static HidDeviceInfo[] Reporter(string product = "2.4G Dongle", bool sibling = true) =>
    [
        Info(0, 0x0001, 0x0006, product), Info(1, 0x0001, 0x0002, product), Info(2, 0x0001, 0x0006, product),
        Info(2, 0x000c, 0x0001, product), Info(2, 0x0001, 0x0080, product), Info(2, 0x0001, 0x000e, product),
        Info(2, 0xffff, 0x0001, product), Info(3, 0xff60, 0x0061, product),
        .. sibling ? new[] { Info(4, 0xff59, 0x0061, product) } : [],
    ];

    private static byte[] Reply(int level, int charge = 0, int last = 0)
    {
        var r = new byte[32];
        r[0] = 0x55; r[1] = 0x10; r[2] = 0x18; r[6] = (byte)last;
        r[25] = (byte)level; r[26] = (byte)charge;
        return r;
    }

    private static GenericHidProtocolProvider Provider(IHidTransport hid, IClock clock) => new("eweadn_x87", hid, clock);

    // The receiver is drained before the request; an empty first read ends the drain.
    private static ScriptedHidDevice Device(params byte[][] replies) => new([[], .. replies]);

    // Test build 2: the request as EWEADN's web driver sends it, with the last-packet flag set.
    private static readonly byte[] Request = [0x00, 0xaa, 0x10, 0x18, 0x00, 0x00, 0x00, 0x01];

    [Fact]
    public async Task TheReportersReceiverIsAskedOnceOnItsInterface3VendorCollection()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Reporter()) { Clock = clock };
        var device = Device(Reply(64)); hid.Next.Enqueue(device);

        var status = Assert.Single(await Provider(hid, clock).PollAsync());

        Assert.Equal(("eweadn:x87", (int?)64, false, true, "keyboard"), (status.Key, status.Level, status.Charging, status.Online, status.Kind));
        Assert.Equal("x87-fefe-3-ff60-0061-2.4G Dongle", Assert.Single(hid.Opened));
        var write = Assert.Single(device.Writes);
        Assert.Equal(33, write.Length);
        Assert.Equal(Request, write[..8]);
        Assert.All(write[8..], value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public async Task ChargeStatesFollowTheGs3075tMeasurements(int charge, bool charging)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Reporter()) { Clock = clock };
        hid.Next.Enqueue(Device(Reply(80, charge)));
        var status = Assert.Single(await Provider(hid, clock).PollAsync());
        Assert.Equal(((int?)80, charging, true), (status.Level, status.Charging, status.ChargingKnown));
    }

    [Fact]
    public async Task TheLastPacketFlagMayBeEchoed()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Reporter()) { Clock = clock };
        hid.Next.Enqueue(Device(Reply(47, last: 1)));
        Assert.Equal(47, Assert.Single(await Provider(hid, clock).PollAsync()).Level);
    }

    [Theory]
    [InlineData(2, 0x19)]   // another command's answer
    [InlineData(3, 0x01)]   // reserved byte set
    [InlineData(6, 0x02)]   // not a last-packet echo
    [InlineData(7, 0x01)]
    [InlineData(25, 0)]     // no level
    [InlineData(25, 101)]
    public async Task OnlyAReplyOfTheExactShapeCounts(int offset, int value)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Reporter()) { Clock = clock };
        var reply = Reply(64); reply[offset] = (byte)value;
        hid.Next.Enqueue(Device(reply));
        Assert.Empty(await Provider(hid, clock).PollAsync());
    }

    [Fact]
    public async Task AReceiverWithoutTheInterface4SiblingIsNeverOpened()
    {
        // e.g. a "2.4G Dongle" mouse receiver that lists FF60:0061 on interfaces 3 and 4.
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport([.. Reporter(sibling: false), Info(4, 0xff60, 0x0061)]) { Clock = clock };
        hid.Next.Enqueue(Device(Reply(64)));
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Theory]
    [InlineData("GS3075T 2.4G")]
    [InlineData("AK980 V2 2.4G")]
    [InlineData("SMART875")]
    [InlineData("2.4G Dongle V2")]
    public async Task OtherBoardsOnTheSameReceiverIdAreNeverOpened(string product)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Reporter(product)) { Clock = clock };
        hid.Next.Enqueue(Device(Reply(64)));
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task TheSiblingMustBelongToTheSameReceiver()
    {
        // An FF59 collection on another product string or receiver id doesn't count.
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport([.. Reporter(sibling: false), Info(4, 0xff59, 0x0061, "AK980 V2 2.4G"),
            Info(4, 0xff59, 0x0061, pid: 0xfef9)]) { Clock = clock };
        hid.Next.Enqueue(Device(Reply(64)));
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task TheSiblingMustBeOnInterface4()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport([.. Reporter(sibling: false), Info(2, 0xff59, 0x0061)]) { Clock = clock };
        hid.Next.Enqueue(Device(Reply(64)));
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task OnlyTheInterface3VendorCollectionIsAsked()
    {
        // The same page and usage on another interface is not the status channel.
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Info(2, 0xff60, 0x0061), Info(4, 0xff59, 0x0061)) { Clock = clock };
        hid.Next.Enqueue(Device(Reply(64)));
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task AStaleReportIsDrainedBeforeTheRequest()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Reporter()) { Clock = clock };
        var stale = Reply(12);
        var device = new ScriptedHidDevice(stale, [], Reply(64)); hid.Next.Enqueue(device);
        Assert.Equal(64, Assert.Single(await Provider(hid, clock).PollAsync()).Level);
        Assert.Single(device.Writes);
    }

    [Fact]
    public async Task TheRequestAndRepliesAreWrittenToDiagnostics()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Reporter()) { Clock = clock };
        var other = new byte[32]; other[0] = 0x0f; other[1] = 0x10;
        hid.Next.Enqueue(Device(other, Reply(64)));
        var provider = Provider(hid, clock);
        await provider.PollAsync();
        Assert.Contains("[eweadn_x87] sent 00aa10180000000100000000 (33 bytes)", provider.Diagnostics);
        Assert.Contains("[eweadn_x87] reply 0f1000000000000000000000 (32 bytes)", provider.Diagnostics);
        Assert.Contains("[eweadn_x87] reply 551018000000000000000000 (32 bytes)", provider.Diagnostics);
        Assert.Contains("[eweadn_x87] read: 64%", provider.Diagnostics);
    }

    [Fact]
    public async Task NoAnswerIsWrittenToDiagnostics()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Reporter()) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice());
        var provider = Provider(hid, clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[eweadn_x87] no reply of the expected shape within 1500 ms", provider.Diagnostics);
    }

    [Fact]
    public async Task NoAnswerGivesNoIconAndOneWrite()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Reporter()) { Clock = clock };
        var device = new ScriptedHidDevice(); hid.Next.Enqueue(device);
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Single(device.Writes);
    }

    [Fact]
    public void TheDefinitionKeepsTheGs3075tExchangeAndTheSiblingGate()
    {
        var x87 = GenericHidDefinitions.Get("eweadn_x87");
        var gs = GenericHidDefinitions.Get("gs3075t");
        Assert.Equal("00 AA 10 18 00 00 00 01", x87.Exchanges.Single().Packet.Prefix);
        Assert.Equal(gs.Exchanges.Single().Packet.Length, x87.Exchanges.Single().Packet.Length);
        Assert.Equal("00 AA 10 18", gs.Exchanges.Single().Packet.Prefix); // the GS3075T's request is unchanged
        Assert.Equal(new[] { 3141 }, x87.VendorIds);
        var group = Assert.Single(x87.Groups);
        Assert.Equal((0xff59, 0x61, (int?)4), (group.RequireSibling!.Page, group.RequireSibling.Usage, group.RequireSibling.Interface));
        Assert.Equal("2.4G Dongle", Assert.Single(group.Bindings).Filter.ProductEquals);
    }
}
