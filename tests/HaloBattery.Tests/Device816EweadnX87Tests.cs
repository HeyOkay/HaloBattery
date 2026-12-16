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

    // One physical receiver: Windows names the same composite USB device for every collection.
    private static ScriptedHidTransport OneReceiver(ReceiverClock clock, params HidDeviceInfo[] infos)
    {
        var hid = new ScriptedHidTransport(infos) { Clock = clock };
        foreach (var info in infos) hid.Parents[System.Text.Encoding.ASCII.GetString(info.Path)] = @"USB\VID_0C45&PID_FEFE\6&2B1C&0&3";
        return hid;
    }

    // The receiver is drained before the request; an empty first read ends the drain.
    private static ScriptedHidDevice Device(params byte[][] replies) => new([[], .. replies]);

    // Test build 2: the request as EWEADN's web driver sends it, with the last-packet flag set.
    private static readonly byte[] Request = [0x00, 0xaa, 0x10, 0x18, 0x00, 0x00, 0x00, 0x01];

    [Fact]
    public async Task TheReportersReceiverIsAskedOnceOnItsInterface3VendorCollection()
    {
        var clock = new ReceiverClock();
        var hid = OneReceiver(clock, Reporter());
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
        var hid = OneReceiver(clock, Reporter());
        hid.Next.Enqueue(Device(Reply(80, charge)));
        var status = Assert.Single(await Provider(hid, clock).PollAsync());
        Assert.Equal(((int?)80, charging, true), (status.Level, status.Charging, status.ChargingKnown));
    }

    [Fact]
    public async Task TheLastPacketFlagMayBeEchoed()
    {
        var clock = new ReceiverClock();
        var hid = OneReceiver(clock, Reporter());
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
        var hid = OneReceiver(clock, Reporter());
        var reply = Reply(64); reply[offset] = (byte)value;
        hid.Next.Enqueue(Device(reply));
        Assert.Empty(await Provider(hid, clock).PollAsync());
    }

    [Fact]
    public async Task AReceiverWithoutTheInterface4SiblingIsNeverOpened()
    {
        // e.g. a "2.4G Dongle" mouse receiver that lists FF60:0061 on interfaces 3 and 4.
        var clock = new ReceiverClock();
        var hid = OneReceiver(clock, [.. Reporter(sibling: false), Info(4, 0xff60, 0x0061)]);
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
        var hid = OneReceiver(clock, Reporter(product));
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
        var hid = OneReceiver(clock, [.. Reporter(sibling: false), Info(2, 0xff59, 0x0061)]);
        hid.Next.Enqueue(Device(Reply(64)));
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task OnlyTheInterface3VendorCollectionIsAsked()
    {
        // The same page and usage on another interface is not the status channel.
        var clock = new ReceiverClock();
        var hid = OneReceiver(clock, Info(2, 0xff60, 0x0061), Info(4, 0xff59, 0x0061));
        hid.Next.Enqueue(Device(Reply(64)));
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task AStaleReportIsDrainedBeforeTheRequest()
    {
        var clock = new ReceiverClock();
        var hid = OneReceiver(clock, Reporter());
        var stale = Reply(12);
        var device = new ScriptedHidDevice(stale, [], Reply(64)); hid.Next.Enqueue(device);
        Assert.Equal(64, Assert.Single(await Provider(hid, clock).PollAsync()).Level);
        Assert.Single(device.Writes);
    }

    [Fact]
    public async Task TheRequestAndRepliesAreWrittenToDiagnostics()
    {
        var clock = new ReceiverClock();
        var hid = OneReceiver(clock, Reporter());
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
        var hid = OneReceiver(clock, Reporter());
        hid.Next.Enqueue(new ScriptedHidDevice());
        var provider = Provider(hid, clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[eweadn_x87] no reply of the expected shape within 1500 ms", provider.Diagnostics);
    }

    [Fact]
    public async Task NoAnswerGivesNoIconAndOneWrite()
    {
        var clock = new ReceiverClock();
        var hid = OneReceiver(clock, Reporter());
        var device = new ScriptedHidDevice(); hid.Next.Enqueue(device);
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Single(device.Writes);
    }

    // #850 review: two physical receivers on the same id. Every collection's path starts with its
    // receiver's tag, and the transport names each receiver's composite USB device when asked.
    private static HidDeviceInfo At(string receiver, int iface, ushort page, ushort usage) =>
        ScriptedHidTransport.Info($"{receiver}-{iface}-{page:x4}-{usage:x4}", Sonix, Dongle, page, usage, iface, "2.4G Dongle");
    private static HidDeviceInfo[] X87(string receiver) =>
    [
        At(receiver, 0, 0x0001, 0x0006), At(receiver, 1, 0x0001, 0x0002), At(receiver, 2, 0x000c, 0x0001),
        At(receiver, 3, 0xff60, 0x0061), At(receiver, 4, 0xff59, 0x0061),
    ];
    // A "2.4G Dongle" mouse receiver: FF60:0061 on interfaces 3 and 4, no FF59.
    private static HidDeviceInfo[] Mouse(string receiver) =>
        [At(receiver, 0, 0x0001, 0x0002), At(receiver, 1, 0x000c, 0x0001), At(receiver, 3, 0xff60, 0x0061), At(receiver, 4, 0xff60, 0x0061)];
    // A receiver that lists only the FF59 collection on interface 4.
    private static HidDeviceInfo[] SiblingOnly(string receiver) => [At(receiver, 0, 0x0001, 0x0006), At(receiver, 4, 0xff59, 0x0061)];

    private static ScriptedHidTransport Receivers(ReceiverClock clock, string? knownParents, params HidDeviceInfo[][] receivers)
    {
        var hid = new ScriptedHidTransport([.. receivers.SelectMany(r => r)]) { Clock = clock };
        foreach (var info in hid.Devices)
        {
            string path = System.Text.Encoding.ASCII.GetString(info.Path), receiver = path.Split('-')[0];
            if (knownParents is not null && knownParents.Contains(receiver)) hid.Parents[path] = @"USB\VID_0C45&PID_FEFE\6&" + receiver + "&0&2";
        }
        return hid;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NextToAMouseReceiverOnlyTheX87sOwnInterface3IsAsked(bool x87First)
    {
        var clock = new ReceiverClock();
        var hid = Receivers(clock, "ab", x87First ? [X87("a"), Mouse("b")] : [Mouse("b"), X87("a")]);
        hid.ByPath["a-3-ff60-0061"] = Device(Reply(64));
        hid.ByPath["b-3-ff60-0061"] = Device(Reply(17));
        var provider = Provider(hid, clock);

        var status = Assert.Single(await provider.PollAsync());

        Assert.Equal(("eweadn:x87", (int?)64), (status.Key, status.Level));
        Assert.Equal("a-3-ff60-0061", Assert.Single(hid.Opened));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("USB receiver", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheReceiverWithTheSiblingIsAskedEvenWhenTheMouseReceiverIsUnknown(bool x87First)
    {
        // The X87's receiver is known; the mouse receiver's isn't, so it alone is skipped.
        var clock = new ReceiverClock();
        var hid = Receivers(clock, "a", x87First ? [X87("a"), Mouse("b")] : [Mouse("b"), X87("a")]);
        hid.ByPath["a-3-ff60-0061"] = Device(Reply(64));
        hid.ByPath["b-3-ff60-0061"] = Device(Reply(17));

        Assert.Equal(64, Assert.Single(await Provider(hid, clock).PollAsync()).Level);
        Assert.Equal("a-3-ff60-0061", Assert.Single(hid.Opened));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoX87ReceiversGiveOneIconFromTheFirstListed(bool aFirst)
    {
        // The definition's selection is "first": one "eweadn:x87" icon, read from the X87 listed
        // first; the second X87 is not asked.
        var clock = new ReceiverClock();
        var hid = Receivers(clock, "ab", aFirst ? [X87("a"), X87("b")] : [X87("b"), X87("a")]);
        hid.ByPath["a-3-ff60-0061"] = Device(Reply(64));
        hid.ByPath["b-3-ff60-0061"] = Device(Reply(31));

        var status = Assert.Single(await Provider(hid, clock).PollAsync());

        Assert.Equal(("eweadn:x87", aFirst ? 64 : 31), (status.Key, status.Level!.Value));
        Assert.Equal(aFirst ? "a-3-ff60-0061" : "b-3-ff60-0061", Assert.Single(hid.Opened));
    }

    [Theory]
    [InlineData("mouse", true)]
    [InlineData("mouse", false)]
    [InlineData("x87", true)]
    [InlineData("x87", false)]
    public async Task WithoutReceiverIdentitiesTwoReceiversAreNeitherAsked(string other, bool x87First)
    {
        var clock = new ReceiverClock();
        var second = other == "mouse" ? Mouse("b") : X87("b");
        var hid = Receivers(clock, null, x87First ? [X87("a"), second] : [second, X87("a")]);
        hid.ByPath["a-3-ff60-0061"] = Device(Reply(64));
        hid.ByPath["b-3-ff60-0061"] = Device(Reply(17));
        var provider = Provider(hid, clock);

        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
        Assert.Single(provider.Diagnostics, line => line == UnknownReceiverLine);
    }

    private const string UnknownReceiverLine = "[eweadn_x87] 0c45:fefe \"2.4G Dongle\": Windows didn't say which USB receiver " +
        "a candidate collection or its ff59:0061 sibling belongs to; not asking it";

    // A receiver that lists the FF60:0061 collection on interface 3 but no FF59 sibling.
    private static HidDeviceInfo[] Interface3Only(string receiver) => [At(receiver, 0, 0x0001, 0x0006), At(receiver, 3, 0xff60, 0x0061)];

    [Theory]
    [InlineData("b", true)]    // A's receiver unknown
    [InlineData("b", false)]
    [InlineData("a", true)]    // B's receiver unknown
    [InlineData("a", false)]
    [InlineData("", true)]     // neither known
    [InlineData("", false)]
    public async Task ASplitOneCandidatePlusOneSiblingOnTwoReceiversIsNotAsked(string known, bool aFirst)
    {
        // #850 review: A lists only the interface-3 FF60:0061 collection, B only the interface-4
        // FF59:0061 one. By count that is "one candidate, one sibling", but they are two
        // receivers; with either receiver unknown, A must not borrow B's sibling.
        var clock = new ReceiverClock();
        var hid = Receivers(clock, known, aFirst ? [Interface3Only("a"), SiblingOnly("b")] : [SiblingOnly("b"), Interface3Only("a")]);
        hid.ByPath["a-3-ff60-0061"] = Device(Reply(64));
        var provider = Provider(hid, clock);

        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
        Assert.Single(provider.Diagnostics, line => line == UnknownReceiverLine);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASplitOneCandidatePlusOneSiblingOnTwoKnownReceiversIsNotAsked(bool aFirst)
    {
        var clock = new ReceiverClock();
        var hid = Receivers(clock, "ab", aFirst ? [Interface3Only("a"), SiblingOnly("b")] : [SiblingOnly("b"), Interface3Only("a")]);
        hid.ByPath["a-3-ff60-0061"] = Device(Reply(64));
        var provider = Provider(hid, clock);

        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("USB receiver", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheUnknownReceiverLineIsWrittenOncePerPoll()
    {
        var clock = new ReceiverClock();
        var hid = Receivers(clock, null, X87("a"), Mouse("b"), X87("c"));
        var provider = Provider(hid, clock);
        // Three receivers, five unresolved candidate collections: still one line per poll (the
        // provider's Diagnostics hold the latest poll).
        await provider.PollAsync();
        Assert.Single(provider.Diagnostics, line => line == UnknownReceiverLine);
        await provider.PollAsync();
        Assert.Single(provider.Diagnostics, line => line == UnknownReceiverLine);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithoutReceiverIdentitiesTwoSiblingCollectionsAreAmbiguousToo(bool x87First)
    {
        var clock = new ReceiverClock();
        var hid = Receivers(clock, null, x87First ? [X87("a"), SiblingOnly("b")] : [SiblingOnly("b"), X87("a")]);
        hid.ByPath["a-3-ff60-0061"] = Device(Reply(64));
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task WithoutReceiverIdentitiesTheReportersSingleReceiverIsNotAsked()
    {
        // #850 review: one candidate plus one sibling is no proof of one receiver, so the
        // reporter's layout with the device-tree lookup failing asks nothing (the cost of the
        // fix: the X87 reads only where Windows names the receiver).
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Reporter()) { Clock = clock };
        hid.Next.Enqueue(Device(Reply(88, last: 1)));
        var provider = Provider(hid, clock);

        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
        Assert.Contains("x87-fefe-3-ff60-0061-2.4G Dongle", hid.ParentQueries);   // asked, and unknown
        Assert.Single(provider.Diagnostics, line => line == UnknownReceiverLine);
    }

    [Fact]
    public async Task TheReportersSingleReceiverReadsWhenBothInterfacesResolveToIt()
    {
        // The reporter's layout and test build 3 reply (88 %), with both collections resolving
        // to the same composite USB device.
        var clock = new ReceiverClock();
        var hid = OneReceiver(clock, Reporter());
        var device = Device(Reply(88, last: 1)); hid.Next.Enqueue(device);
        var provider = Provider(hid, clock);

        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("eweadn:x87", (int?)88), (status.Key, status.Level));
        Assert.Equal("x87-fefe-3-ff60-0061-2.4G Dongle", Assert.Single(hid.Opened));
        Assert.Single(device.Writes);
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("USB receiver", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EachPathIsLookedUpAtMostOncePerPoll()
    {
        var clock = new ReceiverClock();
        var hid = Receivers(clock, "abc", X87("a"), Mouse("b"), X87("c"));
        var provider = Provider(hid, clock);
        string[] expected = ["a-3-ff60-0061", "a-4-ff59-0061", "b-3-ff60-0061", "c-3-ff60-0061", "c-4-ff59-0061"];

        await provider.PollAsync();
        Assert.Equal(expected, hid.ParentQueries.Order(StringComparer.Ordinal));
        await provider.PollAsync();   // a receiver can be replugged between polls: asked again
        Assert.Equal(expected.Concat(expected).Order(StringComparer.Ordinal), hid.ParentQueries.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task OtherDefinitionsNeverLookUpAReceiver()
    {
        var clock = new ReceiverClock();
        var hid = Receivers(clock, "ab", X87("a"), Mouse("b"));
        await new GenericHidProtocolProvider("gs3075t", hid, clock).PollAsync();
        Assert.Empty(hid.ParentQueries);
    }

    [Fact]
    public void TheDefinitionKeepsTheGs3075tExchangeAndTheSiblingGate()
    {
        var x87 = GenericHidDefinitions.Get("eweadn_x87");
        var gs = GenericHidDefinitions.Get("gs3075t");
        Assert.Equal("00 AA 10 18 00 00 00 01", x87.Exchanges.Single().Packet.Prefix);
        // gs3075t.json also carries the WEIKAV NUT75 exchange (#726), with the same request: every one keeps it.
        Assert.All(gs.Exchanges, exchange => Assert.Equal((x87.Exchanges.Single().Packet.Length, "00 AA 10 18"), (exchange.Packet.Length, exchange.Packet.Prefix)));
        Assert.Equal(new[] { 3141 }, x87.VendorIds);
        var group = Assert.Single(x87.Groups);
        Assert.Equal((0xff59, 0x61, (int?)4), (group.RequireSibling!.Page, group.RequireSibling.Usage, group.RequireSibling.Interface));
        Assert.Equal("2.4G Dongle", Assert.Single(group.Bindings).Filter.ProductEquals);
    }
}

// #850 review: the physical receiver of a HID collection, from its Windows path and device tree.
public sealed class HidPhysicalParentTests
{
    [Theory]
    [InlineData(@"\\?\hid#vid_0c45&pid_fefe&mi_03#8&2a1b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", @"HID\VID_0C45&PID_FEFE&MI_03\8&2A1B3C4D&0&0000")]
    [InlineData(@"\\?\HID#VID_0C45&PID_FEFE&MI_02&Col01#8&11aa22&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", @"HID\VID_0C45&PID_FEFE&MI_02&COL01\8&11AA22&0&0000")]
    [InlineData("x87-fefe-3-ff60-0061", null)]
    [InlineData(@"\\?\hid#vid_0c45&pid_fefe#{4d1e55b2-f16f-11cf-88cb-001111000030}", null)]
    [InlineData(@"\\?\hid#vid_0c45&pid_fefe&mi_03#8&2a1b3c4d&0&0000", null)]
    public void TheInstanceIdComesFromTheHidPath(string path, string? expected) =>
        Assert.Equal(expected, HidPhysicalParent.InstanceIdFromPath(path));

    [Fact]
    public void BothInterfacesOfOneReceiverNameTheSameCompositeDevice()
    {
        string[] interface3 = [@"USB\VID_0C45&PID_FEFE&MI_03\7&3A4B&0&0003", @"USB\VID_0C45&PID_FEFE\6&1F2E&0&2", @"USB\ROOT_HUB30\4&ABC&0&0"];
        string[] interface4 = [@"USB\VID_0C45&PID_FEFE&MI_04\7&3A4B&0&0004", @"USB\VID_0C45&PID_FEFE\6&1F2E&0&2", @"USB\ROOT_HUB30\4&ABC&0&0"];
        Assert.Equal(@"USB\VID_0C45&PID_FEFE\6&1F2E&0&2", HidPhysicalParent.PickComposite(interface3));
        Assert.Equal(@"USB\VID_0C45&PID_FEFE\6&1F2E&0&2", HidPhysicalParent.PickComposite(interface4));
        Assert.Equal(@"USB\VID_0C45&PID_FEFE\6&5D6E&0&4",
            HidPhysicalParent.PickComposite([@"usb\vid_0c45&pid_fefe&mi_03\7&9&0&0003", @"usb\vid_0c45&pid_fefe\6&5d6e&0&4"]));
    }

    [Fact]
    public void ADeviceWithoutInterfacesIsItsOwnParent() =>
        Assert.Equal(@"USB\VID_1234&PID_5678\SN01", HidPhysicalParent.PickComposite([@"USB\VID_1234&PID_5678\SN01", @"USB\ROOT_HUB30\4&ABC&0&0"]));

    [Fact]
    public void AnAdapterOrHubFurtherUpIsNeverTheReceiver()
    {
        // Bluetooth: the USB node above is the PC's Bluetooth adapter, shared by every paired device.
        Assert.Null(HidPhysicalParent.PickComposite([@"BTHLEDEVICE\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&02046D_PID&B023\8&1&0&0016",
            @"BTHLE\DEV_D1A2B3C4D5E6\7&2&0&D1A2B3C4D5E6", @"BTH\MS_BTHLE\6&3&0&2", @"USB\VID_8087&PID_0029\5&4&0&10"]));
        Assert.Null(HidPhysicalParent.PickComposite([@"USB\VID_0C45&PID_FEFE&MI_03\7&3A4B&0&0003"]));
        Assert.Null(HidPhysicalParent.PickComposite([]));
    }

    [Fact]
    public void APathThatIsNotAWindowsHidPathResolvesToUnknown() =>
        Assert.Null(HidPhysicalParent.Resolve(System.Text.Encoding.ASCII.GetBytes("x87-fefe-3-ff60-0061")));
}
