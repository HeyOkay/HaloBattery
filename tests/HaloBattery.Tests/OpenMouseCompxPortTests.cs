using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0, facts only): CompX-family ids and the
// DAREU Jm status byte. Teevolution 3554:F5BB/F522 (src/teevolution/index.ts), GravaStar cable
// 3554:F576 (src/drivers/gravastar/products.ts) and the G-Wolves XVI 0 cables (src/drivers/gwolves
// products.ts + hid.ts: report 8, command 04 on ff02, 16-byte input/output) on the Pulsar/CompX
// reader; DAREU 260D:1117/1196/1154 (src/dareu, src/drivers/dareu/hid.ts) on the Compx mice reader;
// G-Wolves HT-S ACE 33E4:001A/00AA (drivers/gwolves/xvi-hid.ts) on gwolves.json's old exchange.
public sealed class OpenMouseCompxPortTests
{
    [Theory]
    [InlineData(0x3554, 0xf5bb, "Teevolution mouse")]
    [InlineData(0x3554, 0xf522, "Teevolution mouse")]
    [InlineData(0x3554, 0xf576, "GravaStar mouse (wired)")]
    [InlineData(0x33e4, 0x5618, "G-Wolves HTX Ultra (wired)")]
    [InlineData(0x33e4, 0x2619, "G-Wolves HTX Mini Asym (wired)")]
    public async Task NewCompxIdIsAskedOnItsFf02CollectionUnderItsOwnKey(int vid, int pid, string name)
    {
        HidDeviceInfo[] infos =
        [
            Info(vid, pid, "ff04", page: 0xff04, usage: 2, iface: 1),
            Info(vid, pid, "a", page: 0xff02, usage: 2, iface: 1),
        ];
        var steps = new List<HidReplayStep>();
        Poll(steps, infos, (v, sonix) => { if (v == vid && !sonix) Query(steps, infos[1], Power(62, 1, 3900)); });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync());
        Assert.Equal(($"pulsar:{vid:x4}{pid:x4}", name, 62, true, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging, r.Online));
        t.Complete();
    }

    [Fact]
    public async Task AGWolvesCableWithoutAnFf02CollectionIsNeverOpenedByTheCompxReader()
    {
        // The layout gwolves.json reads (a 65-byte feature collection) plus the mouse: no ff02:0002,
        // so the CompX reader sends nothing (no fallback to another collection, unlike other ids).
        HidDeviceInfo[] infos =
        [
            Info(0x33e4, 0x5618, "vendor", page: 0xffff, usage: 0, iface: 1),
            Info(0x33e4, 0x5618, "mouse", page: 0x0001, usage: 2, iface: 1),
        ];
        var steps = new List<HidReplayStep>(); Poll(steps, infos);
        var t = new PulsarTestTransport(steps); Assert.Empty(await t.Provider().PollAsync()); t.Complete();
    }

    [Fact]
    public void FeatureOnlyGWolvesIdsAreNotClaimedByTheCompxReader()
    {
        // 1619 / 2119 (BatteryHub's x19 cables) are not in OpenMouse's XVI 0 list; 3854 stays as shipped.
        Assert.False(PulsarProvider.Pids[0x33e4].ContainsKey(0x1619));
        Assert.False(PulsarProvider.Pids[0x33e4].ContainsKey(0x2119));
        Assert.DoesNotContain((0x33e4, 0x3854), PulsarProvider.ControlOnlyPids.Select(p => ((int)p.Vid, (int)p.Pid)));
    }

    // --- DAREU Jm on CompxMiceProvider -------------------------------------------------------

    /// <summary>A Jm power reply with the report id: declared length 2, level, status, millivolts,
    /// and the CompX 0x55 checksum over bytes 0..15.</summary>
    private static byte[] Jm(int level, int status)
    {
        var r = new byte[17]; r[0] = 0x08; r[1] = 0x04; r[5] = 0x02; r[6] = (byte)level; r[7] = (byte)status; r[8] = 0x0f; r[9] = 0xa0;
        r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 0xff); return r;
    }
    private static HidDeviceInfo[] Dareu(ushort pid, int iface) =>
    [
        ScriptedHidTransport.Info($"svc-{pid:x4}", 0x260d, pid, 0xff05, 0x0000, iface),
        ScriptedHidTransport.Info($"cmd-{pid:x4}", 0x260d, pid, 0xff02, 0x0002, iface),
    ];
    private static readonly byte[] PowerQuery = [0x08, 0x04, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x49];

    [Theory]
    [InlineData(0x1154, "compx:1154", "DAREU mouse (8K receiver)")]
    [InlineData(0x1196, "compx:1196", "DAREU A950 Wing (USB cable)")]
    [InlineData(0x1117, "compx:1117", "DAREU A950 PRO Mg (USB cable)")]
    public async Task DareuJmIdIsAskedWithTheOutputReportOnItsFf02Collection(int pid, string key, string name)
    {
        var clock = new ReceiverClock(); var device = new ScriptedHidDevice(Jm(86, 1));
        // Interface 2: the DAREU sources name no interface, so these ids are found on any.
        var hid = new ScriptedHidTransport(Dareu((ushort)pid, 2)) { Clock = clock };
        hid.ByPath[$"cmd-{pid:x4}"] = device;
        var r = Assert.Single(await new CompxMiceProvider(hid, clock).PollAsync());
        Assert.Equal((key, name, (int?)86, true, true, true), (r.Key, r.Name, r.Level, r.Charging, r.ChargingKnown, r.Online));
        Assert.Equal([$"cmd-{pid:x4}"], hid.Opened);
        Assert.Equal(PowerQuery, Assert.Single(device.Writes));
        Assert.Empty(device.Features);
    }

    [Fact]
    public async Task TheShippedZenithReceiverStaysOnInterfaceOne()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Dareu(CompxMiceProvider.ZenithReceiverPid, 2)) { Clock = clock };
        Assert.Empty(await new CompxMiceProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task DareuCableAndReceiverKeepTheirOwnIconsAndBothAreAsked()
    {
        var clock = new ReceiverClock();
        ScriptedHidDevice cable = new(Jm(90, 1)), receiver = new(Jm(70, 0));
        var hid = new ScriptedHidTransport([.. Dareu(CompxMiceProvider.DareuWingCablePid, 1), .. Dareu(CompxMiceProvider.Dareu8kReceiverPid, 1)]) { Clock = clock };
        hid.ByPath["cmd-1196"] = cable; hid.ByPath["cmd-1154"] = receiver;
        var res = await new CompxMiceProvider(hid, clock).PollAsync();
        Assert.Equal(new[] { ("compx:1196", (int?)90, true), ("compx:1154", (int?)70, false) }, res.Select(s => (s.Key, s.Level, s.Charging)));
        Assert.Single(receiver.Writes);
    }

    // Behaviour change on the shipped 1114 receiver: before, any non-zero status byte was charging
    // (status 3 -> charging). DAREU's Energy page defines only 1 and 2 as charging; 0 is not
    // charging and anything else is unknown (OpenMouse drivers/dareu/hid.ts batteryState).
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(1, true, true)]
    [InlineData(2, true, true)]
    [InlineData(3, false, false)]
    [InlineData(0x80, false, false)]
    public async Task TheJmStatusByteOnlyCountsOneAndTwoAsCharging(int status, bool charging, bool known)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Dareu(CompxMiceProvider.ZenithReceiverPid, 1)) { Clock = clock };
        hid.ByPath["cmd-1114"] = new ScriptedHidDevice(Jm(55, status));
        var r = Assert.Single(await new CompxMiceProvider(hid, clock).PollAsync());
        Assert.Equal(("compx:zenith", "Zenith Pro", (int?)55, charging, known), (r.Key, r.Name, r.Level, r.Charging, r.ChargingKnown));
    }

    [Fact]
    public async Task TheZenithCableKeepsAnyNonZeroFlagAsCharging()
    {
        // Not a DAREU Jm id: its BatteryHub-sourced flag rule is unchanged.
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Dareu(CompxMiceProvider.ZenithCablePid, 1)) { Clock = clock };
        hid.ByPath["cmd-1143"] = new ScriptedHidDevice(Jm(55, 3));
        var r = Assert.Single(await new CompxMiceProvider(hid, clock).PollAsync());
        Assert.Equal(((int?)55, true, true), (r.Level, r.Charging, r.ChargingKnown));
    }

    [Fact]
    public async Task AnUnknownJmStatusStaysUnknownOnTheGreyedIcon()
    {
        var clock = new ReceiverClock(); var transport = new SwitchTransport();
        var provider = new CompxMiceProvider(transport, clock);
        transport.Inner = new ScriptedHidTransport(Dareu(CompxMiceProvider.Dareu8kReceiverPid, 1)) { Clock = clock };
        transport.Inner.ByPath["cmd-1154"] = new ScriptedHidDevice(Jm(40, 5));
        Assert.False(Assert.Single(await provider.PollAsync()).ChargingKnown);
        transport.Inner = new ScriptedHidTransport(Dareu(CompxMiceProvider.Dareu8kReceiverPid, 1)) { Clock = clock };
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)40, false, false, false), (held.Level, held.Online, held.Charging, held.ChargingKnown));
    }

    [Fact]
    public void TheJmParserKeepsTheCompxFrameChecks()
    {
        Assert.Equal((55, (bool?)null), CompxMiceProvider.ParseJmPower(Jm(55, 3)));
        var bad = Jm(55, 1); bad[16] ^= 1;
        Assert.Null(CompxMiceProvider.ParseJmPower(bad));
        Assert.Null(CompxMiceProvider.ParseJmPower(Jm(101, 0)));
    }

    // Follow-up review on #842 (the Wraith key cache), same class on this reader: a poll cancelled after a DAREU id
    // answered must not leave that reading in the asleep-hold cache, or the next poll greys in a level no delivered
    // poll read. The cancellation lands as the answering device is closed: after the poll's last read (the 8K
    // receiver alone, last in Order) or before the next id is asked (the Wing cable alone; 1154 follows it).
    [Theory]
    [InlineData(0x1154, "compx:1154")]
    [InlineData(0x1196, "compx:1196")]
    public async Task AReadingFromACancelledPollIsNotHeldOnTheNextPoll(int pid, string key)
    {
        var clock = new ReceiverClock(); var transport = new SwitchTransport(); var provider = new CompxMiceProvider(transport, clock);
        void Plug(byte[]? reply)
        {
            transport.Inner = new ScriptedHidTransport(Dareu((ushort)pid, 1)) { Clock = clock };
            if (reply is not null) transport.Inner.ByPath[$"cmd-{pid:x4}"] = new ScriptedHidDevice(reply);
        }
        using (var cts = new CancellationTokenSource())
        {
            Plug(Jm(70, 0)); transport.OnClose = cts.Cancel;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cts.Token));
            transport.OnClose = null;
        }
        Plug(null);
        Assert.Empty(await provider.PollAsync());
        // Not cancelled: the reading is delivered and held, greyed, while the mouse is silent.
        Plug(Jm(70, 0));
        var live = Assert.Single(await provider.PollAsync());
        Assert.Equal((key, (int?)70, true), (live.Key, live.Level, live.Online));
        Plug(null);
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal((key, (int?)70, false), (held.Key, held.Level, held.Online));
    }

    private sealed class SwitchTransport : IHidTransport
    {
        public ScriptedHidTransport Inner = new();
        // Runs when a device opened through this transport is closed (a cancellation landing there).
        public Action? OnClose;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => OnClose is null ? Inner.OpenPath(path) : new Closing(Inner.OpenPath(path), OnClose);
        private sealed class Closing(IHidDevice inner, Action onClose) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) => inner.Write(report);
            public int SendFeatureReport(ReadOnlySpan<byte> report) => inner.SendFeatureReport(report);
            public byte[] GetFeatureReport(byte reportId, int length) => inner.GetFeatureReport(reportId, length);
            public byte[] Read(int length, int timeoutMilliseconds) => inner.Read(length, timeoutMilliseconds);
            public void SetNonBlocking(bool nonBlocking) => inner.SetNonBlocking(nonBlocking);
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => inner.GetReportDescriptor(maximumLength);
            public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
            public void Dispose() { inner.Dispose(); onClose(); }
        }
    }

    // --- G-Wolves HT-S ACE on gwolves.json -----------------------------------------------------

    [Theory]
    [InlineData(0x00aa, 1)]
    [InlineData(0x001a, 0)]
    public async Task HtsAceIsReadWithTheOldExchangeOnItsFeatureCollection(int pid, int receiverFlag)
    {
        var hid = new FeatureHid((ushort)pid, [0, 0xa1, 2, 0x8f, 1, 0, 64]);
        var r = Assert.Single(await new GenericHidProtocolProvider("gwolves", hid, new Clock(), new Caps()).PollAsync());
        Assert.Equal(("gwolves:00aa", "G-Wolves HT-S ACE", (int?)64, false, true), (r.Key, r.Name, r.Level, r.Charging, r.Online));
        Assert.Equal(["vendor"], hid.Opened);
        Assert.Equal(new byte[] { 0, 0, 2, 0x8f, (byte)receiverFlag }, hid.Sent.Single()[..5]); Assert.Equal(65, hid.Sent.Single().Length);
    }

    private sealed class Clock : IClock
    {
        public double UnixSeconds { get; private set; } = 1000;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { UnixSeconds += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    private sealed class Caps : IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path) => Encoding.ASCII.GetString(path) == "vendor" ? new(0, 0, 65) : new(8, 0, 0);
    }
    private sealed class FeatureHid(ushort pid, byte[] reply) : IHidTransport
    {
        public List<string> Opened { get; } = [];
        public List<byte[]> Sent { get; } = [];
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x33e4, vendorId);
            return [new("mouse"u8.ToArray(), 0x33e4, pid, null, 0, null, "", 0x0001, 2, 0), new("vendor"u8.ToArray(), 0x33e4, pid, null, 0, null, "", 0xffff, 0, 1)];
        }
        public IHidDevice OpenPath(byte[] path) { Opened.Add(Encoding.ASCII.GetString(path)); return new Device(this, reply); }
        private sealed class Device(FeatureHid owner, byte[] reply) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("feature reports only");
            public int SendFeatureReport(ReadOnlySpan<byte> report) { owner.Sent.Add(report.ToArray()); return report.Length; }
            public byte[] GetFeatureReport(byte reportId, int length) { Assert.Equal(0, reportId); return [.. reply, .. new byte[length - reply.Length]]; }
            public byte[] Read(int length, int timeoutMilliseconds) => [];
            public void SetNonBlocking(bool nonBlocking) { }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
            public HidReportLengths? GetReportLengths() => new(0, 0, 65);
            public void Dispose() { }
        }
    }
}
