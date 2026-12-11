using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// tests/test_device_hyperx_haste.py (+ #686 review): HyperX Pulsefire Haste Wireless (original).
// Frame and reply layout: BatteryHub 1.1.2 src/drivers/hyperx.cpp (HasteOriginal).
public sealed class DeviceHyperXHasteTests
{
    private static byte[] Reply(int level = 76, int state = 0) => [0x51, 0x00, 0x00, 0x03, (byte)level, (byte)state, .. new byte[59]];
    private static HidDeviceInfo Entry(ushort pid = HyperXHasteProvider.ReceiverPid, int iface = 2, ushort page = 0xFF00, ushort usage = 0x0001, string path = "haste") =>
        ScriptedHidTransport.Info(path, 0x03F0, pid, page, usage, iface, "HyperX Pulsefire Haste Wireless");
    private readonly ReceiverClock clock = new();
    private readonly SwitchTransport transport = new();
    private HyperXHasteProvider? shared;
    private sealed class SwitchTransport : IHidTransport
    {
        public ScriptedHidTransport Inner = new();
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => Inner.OpenPath(path);
    }
    private Task<IReadOnlyList<DeviceStatus>> Poll(HidDeviceInfo[] infos, ScriptedHidDevice? device = null, Func<HidDeviceInfo, HidReportLengths?>? lengths = null)
    {
        var hid = new ScriptedHidTransport(infos) { Clock = clock };
        if (device is not null) hid.Next.Enqueue(device);
        transport.Inner = hid;
        shared ??= new HyperXHasteProvider(transport, clock, lengths);
        return shared.PollAsync();
    }

    [Fact]
    public void TheRequestIsGetBatteryOnReportZero()
    {
        Assert.Equal(0x00, HyperXHasteProvider.MakeRequest()[0]);
        Assert.Equal(0x51, HyperXHasteProvider.MakeRequest()[1]);
        Assert.Equal(65, HyperXHasteProvider.MakeRequest().Length);
    }

    [Fact]
    public void TheReplyLevelAndState()
    {
        Assert.Equal(((int?)76, false), HyperXHasteProvider.ParseReply(Reply(76, 0)));
        Assert.Equal(((int?)76, true), HyperXHasteProvider.ParseReply(Reply(76, 1)));
        Assert.Equal(((int?)76, true), HyperXHasteProvider.ParseReply(Reply(76, 2)));
    }

    [Fact]
    public void UnavailableLevelsAreNotZeroPercent()
    {
        Assert.Equal(((int?)null, false), HyperXHasteProvider.ParseReply(Reply(0, 0)));
        Assert.Equal(((int?)null, false), HyperXHasteProvider.ParseReply(Reply(0xFF, 0)));
    }

    [Fact]
    public void AForeignReplyIsIgnored()
    {
        Assert.Null(HyperXHasteProvider.ParseReply([0x50, 0, 0, 3, 50, 0, .. new byte[59]]));
        Assert.Null(HyperXHasteProvider.ParseReply([]));
    }

    [Fact]
    public async Task TheReceiverIsRead()
    {
        var dev = new ScriptedHidDevice(Reply(76, 0));
        var res = await Poll([Entry()], dev);
        Assert.Equal(new[] { ("hyperx:haste", "HyperX Pulsefire Haste Wireless", (int?)76, false, "mouse", "hyperx_haste") },
            res.Select(s => (s.Key, s.Name, s.Level, s.Charging, s.Kind, s.Source)));
        Assert.Equal(65, dev.Writes[0].Length);
    }

    [Fact]
    public async Task TheCableIdentityIsReadToo()
    {
        var res = await Poll([Entry(pid: HyperXHasteProvider.CablePid)], new ScriptedHidDevice(Reply(100, 2)));
        Assert.Equal(new[] { ((int?)100, true) }, res.Select(s => (s.Level, s.Charging)));
    }

    public static TheoryData<int> Foreign => new() { 0, 1, 2, 3 };
    [Theory]
    [MemberData(nameof(Foreign))]
    public async Task AnotherCollectionOrPidIsNotOpened(int which)
    {
        HidDeviceInfo[] infos = which switch
        {
            0 => [Entry(page: 0xFF13, usage: 0x0001)],
            1 => [Entry(pid: 0x0F98)],
            2 => [Entry(iface: 1)],
            _ => [Entry()],
        };
        var dev = new ScriptedHidDevice();
        Func<HidDeviceInfo, HidReportLengths?>? lengths = which == 3 ? _ => new HidReportLengths(64, 64, 0) : null;
        Assert.Empty(await Poll(infos, dev, lengths));
        Assert.Empty(dev.Writes);
    }

    [Fact]
    public async Task AReplyWithoutALevelStillShowsTheDevice()
    {
        var res = await Poll([Entry()], new ScriptedHidDevice(Reply(0, 0)));
        Assert.Equal(new[] { ((int?)null, true, true) }, res.Select(s => (s.Level, s.Online, s.ChargingKnown)));
    }

    [Fact]
    public async Task SilenceKeepsTheLastReadingOffline()
    {
        var first = Assert.Single(await Poll([Entry()], new ScriptedHidDevice(Reply(64, 0))));
        Assert.Equal(((int?)64, true), (first.Level, first.Online));
        var late = Assert.Single(await Poll([Entry()], new ScriptedHidDevice()));
        Assert.Equal(((int?)64, false, true), (late.Level, late.Online, late.Asleep));
    }

    [Fact]
    public async Task AKeptReadingIsAsleepAndDropsItsChargingFlag()
    {
        // Charging on the cable, then the cable is pulled and the mouse goes quiet (PR #1 review).
        var first = Assert.Single(await Poll([Entry()], new ScriptedHidDevice(Reply(64, 1))));
        Assert.Equal((true, true), (first.Charging, first.ChargingKnown));
        var late = Assert.Single(await Poll([Entry()], new ScriptedHidDevice()));
        Assert.Equal(((int?)64, false, false, false, true, true), (late.Level, late.Online, late.Charging, late.ChargingKnown, late.Asleep, late.WakeOnInput));
    }

    [Fact]
    public async Task AKeptReadingExpiresAfterTheAsleepWindow()
    {
        Assert.Single(await Poll([Entry()], new ScriptedHidDevice(Reply(64, 0))));
        clock.Now += HyperXHasteProvider.AsleepKeepSeconds - 5;
        Assert.Equal(64, Assert.Single(await Poll([Entry()], new ScriptedHidDevice())).Level);
        clock.Now += 10;
        Assert.Empty(await Poll([Entry()], new ScriptedHidDevice()));
        Assert.Empty(await Poll([Entry()], new ScriptedHidDevice()));   // forgotten, not revived
    }

    // --- review on #686: a silent receiver listed first must not hide the live cable

    private static HidDeviceInfo[] ReceiverAndCable() => [Entry(path: "rf"), Entry(pid: HyperXHasteProvider.CablePid, path: "usb")];
    private async Task<(IReadOnlyList<DeviceStatus> Res, List<string> Opened)> Routed(HidDeviceInfo[] infos, Dictionary<string, ScriptedHidDevice> devices, Func<HidDeviceInfo, HidReportLengths?>? lengths = null)
    {
        var hid = new ScriptedHidTransport(infos) { Clock = clock };
        foreach (var pair in devices) hid.ByPath[pair.Key] = pair.Value;
        return (await new HyperXHasteProvider(hid, clock, lengths).PollAsync(), hid.Opened);
    }

    [Fact]
    public async Task ASilentReceiverListedFirstDoesNotHideTheCable()
    {
        var (res, opened) = await Routed(ReceiverAndCable(), new() { ["rf"] = new ScriptedHidDevice(), ["usb"] = new ScriptedHidDevice(Reply(93, 1)) });
        Assert.Equal(new[] { ("hyperx:haste", (int?)93, true, true) }, res.Select(s => (s.Key, s.Level, s.Charging, s.Online)));
        Assert.Equal(new[] { "usb" }, opened);    // the cable is asked first
    }

    [Fact]
    public async Task ASilentCableFallsBackToTheReceiver()
    {
        var (res, opened) = await Routed(ReceiverAndCable(), new() { ["rf"] = new ScriptedHidDevice(Reply(71, 0)), ["usb"] = new ScriptedHidDevice() });
        Assert.Equal(new[] { ("hyperx:haste", (int?)71, false) }, res.Select(s => (s.Key, s.Level, s.Charging)));
        Assert.Equal(new[] { "usb", "rf" }, opened);
    }

    [Fact]
    public async Task AZeroReportLengthIsUnknownNotShort()
    {
        var (res, _) = await Routed([Entry(path: "rf")], new() { ["rf"] = new ScriptedHidDevice(Reply(55, 0)) }, _ => new HidReportLengths(0, 0, 0));
        Assert.Equal(new int?[] { 55 }, res.Select(s => s.Level));
    }
}
