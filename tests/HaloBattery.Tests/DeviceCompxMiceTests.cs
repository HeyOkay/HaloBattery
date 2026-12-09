using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// tests/test_device_compx_mice.py: Sharkoon Skiller SGM50W and Zenith Pro on the Compx reader.
// Wire shapes: BatteryHub 1.1.2 src/drivers/dareu.cpp (Sharkoon 260D:1125, the EM901X
// feature/input pair) and src/drivers/zenith.cpp (Zenith Pro, output report on one collection).
public sealed class DeviceCompxMiceTests
{
    private static byte[] Reply09(int level = 63, int charging = 0)
    { var r = new byte[17]; r[0] = 0x09; r[1] = 0x04; r[6] = (byte)level; r[7] = (byte)charging; return r; }
    private static byte[] Reply08(int level = 71, int charging = 1)
    {
        var r = new byte[17]; r[0] = 0x08; r[1] = 0x04; r[6] = (byte)level; r[7] = (byte)charging; r[8] = 0x0F; r[9] = 0xA0;
        r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 0xFF); return r;
    }
    private static HidDeviceInfo[] Entries(ushort pid, bool feature = true)
    {
        string path = $"p-{pid:x4}-{(feature ? "True" : "False")}";
        return feature
            ? [ScriptedHidTransport.Info(path, 0x260D, pid, 0xFF02, 0x0002, 1, "2.4G Receiver"), ScriptedHidTransport.Info("rep", 0x260D, pid, 0xFF01, 0x0000, 1, "2.4G Receiver")]
            : [ScriptedHidTransport.Info(path, 0x260D, pid, 0xFF02, 0x0002, 1, "2.4G Receiver")];
    }
    private readonly ReceiverClock clock = new();
    // One provider instance keeps its cache across polls, as in the Python test; only the fake
    // transport behind it changes between polls.
    private readonly SwitchTransport transport = new();
    private CompxMiceProvider? shared;
    private Task<IReadOnlyList<DeviceStatus>> Poll(IEnumerable<HidDeviceInfo> infos, params ScriptedHidDevice[] devices)
    {
        var hid = new ScriptedHidTransport([.. infos]) { Clock = clock };
        foreach (var device in devices) hid.Next.Enqueue(device);
        transport.Inner = hid;
        shared ??= new CompxMiceProvider(transport, clock);
        return shared.PollAsync();
    }
    private sealed class SwitchTransport : IHidTransport
    {
        public ScriptedHidTransport Inner = new();
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => Inner.OpenPath(path);
    }

    [Fact]
    public void TheSharkoonReply()
    {
        Assert.Equal((63, true), CompxMiceProvider.ParseReply09(Reply09(63, 1)));
        Assert.Null(CompxMiceProvider.ParseReply09(Reply09(101)));
        Assert.Null(CompxMiceProvider.ParseReply09([0x08, 0x04, 0, .. new byte[14]]));
        Assert.Null(CompxMiceProvider.ParseReply09([]));
    }

    [Fact]
    public async Task TheSharkoonIsReadThroughItsFeatureReport()
    {
        ScriptedHidDevice cmd = new(), rep = new(Reply09(63, 0));
        var res = await Poll(Entries(CompxMiceProvider.SharkoonPid), cmd, rep);
        Assert.Equal(new[] { ("compx:1125", "Sharkoon Skiller SGM50W", (int?)63, false) }, res.Select(s => (s.Key, s.Name, s.Level, s.Charging)));
        Assert.Equal(new byte[] { 0x08, 0x04 }, cmd.Features[0][..2]);
        Assert.Equal(17, cmd.Features[0].Length);
        Assert.Empty(cmd.Writes);
        Assert.Equal(1, cmd.Closed); Assert.Equal(1, rep.Closed);
    }

    [Fact]
    public async Task TheZenithReplyMustCarryTheSum()
    {
        var dev = new ScriptedHidDevice(Reply08(71, 1));
        var res = await Poll(Entries(CompxMiceProvider.ZenithReceiverPid, feature: false), dev);
        Assert.Equal(new[] { ("compx:zenith", "Zenith Pro", (int?)71, true) }, res.Select(s => (s.Key, s.Name, s.Level, s.Charging)));
        Assert.Equal(new byte[] { 0x08, 0x04 }, dev.Writes[0][..2]);

        var bad = Reply08(); bad[16] ^= 1;
        shared = null;                    // a fresh reader: a checksum-failing reply is not a reading
        Assert.Empty(await Poll(Entries(CompxMiceProvider.ZenithReceiverPid, feature: false), new ScriptedHidDevice(bad)));
    }

    [Fact]
    public async Task TheZenithCableWinsAndIsReadOnce()
    {
        ScriptedHidDevice cable = new(Reply08(80, 1)), receiver = new(Reply08(75, 0));
        var infos = Entries(CompxMiceProvider.ZenithCablePid, feature: false).Concat(Entries(CompxMiceProvider.ZenithReceiverPid, feature: false));
        var res = await Poll(infos, cable, receiver);
        Assert.Equal(new[] { ((int?)80, true) }, res.Select(s => (s.Level, s.Charging)));
        Assert.Empty(receiver.Writes);
    }

    [Fact]
    public async Task AmbiguousCollectionsAreNotOpened()
    {
        ScriptedHidDevice cmd = new(), rep = new(Reply09());
        var infos = Entries(CompxMiceProvider.SharkoonPid).Concat(Entries(CompxMiceProvider.SharkoonPid));
        Assert.Empty(await Poll(infos, cmd, rep));
        Assert.Empty(cmd.Features);
    }

    [Fact]
    public async Task AnotherPidIsLeftAlone()
    {
        var dev = new ScriptedHidDevice();
        Assert.Empty(await Poll(Entries(0x1074), dev));
        Assert.Empty(dev.Features);
    }

    [Fact]
    public async Task SilenceKeepsTheLastLevelGreyed()
    {
        var first = Assert.Single(await Poll(Entries(CompxMiceProvider.ZenithReceiverPid, feature: false), new ScriptedHidDevice(Reply08(64, 0))));
        Assert.Equal(((int?)64, true), (first.Level, first.Online));
        var late = Assert.Single(await Poll(Entries(CompxMiceProvider.ZenithReceiverPid, feature: false), new ScriptedHidDevice()));
        Assert.Equal(((int?)64, false), (late.Level, late.Online));
        clock.Now += CompxMiceProvider.AsleepKeepSeconds + 1;
        Assert.Empty(await Poll(Entries(CompxMiceProvider.ZenithReceiverPid, feature: false), new ScriptedHidDevice()));
    }

    [Fact]
    public async Task AKnownShortCollectionIsNotOpened()
    {
        var hid = new ScriptedHidTransport(Entries(CompxMiceProvider.ZenithReceiverPid, feature: false)) { Clock = clock };
        var reader = new CompxMiceProvider(hid, clock, _ => new HidReportLengths(17, 8, 0));
        Assert.Empty(await reader.PollAsync());
        Assert.Empty(hid.Opened);
    }
}
