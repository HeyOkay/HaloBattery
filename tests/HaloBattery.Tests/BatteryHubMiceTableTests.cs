using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;

namespace HaloBattery.Tests;

/// <summary>Mouse ids added to existing readers from BatteryHub @ 1f964ae1 (GPL-3.0, protocol
/// reference only). Every test runs a full provider poll with the collection layout BatteryHub
/// documents and the reply layout it parses; none of these ids is hardware-tested in Halo.</summary>
public sealed class BatteryHubMiceTableTests
{
    // glorious.cpp: 64-byte feature report 0 (65 with the id) on the receiver's vendor collection,
    // reply [1]=A1 awake, [6]=83, [7]=charging, [8]=percent. Frames built from that layout.
    [Theory]
    [InlineData(0x2033, 0, "Glorious Model O 2 Wireless")]
    [InlineData(0x2034, 0x201a, "Glorious Model D 2 PRO")]
    [InlineData(0x2036, 0x201a, "Glorious Model D 2 PRO")]
    public async Task GloriousSecondGenerationReceiversAreReadWithTheReportZeroQuery(int pid, int cable, string name)
    {
        var receiver = AuroraMouseWire.Glorious(pid: pid);
        var steps = new List<HidReplayStep> { AuroraMouseWire.Enum(0x258a, receiver) };
        AuroraMouseWire.GloriousQuery(steps, receiver, AuroraMouseWire.AuroraReply(64, 0));
        var t = new AuroraMouseTransport(steps);
        var r = Assert.Single(await new GloriousProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(($"glorious:{pid:x4}", name, (int?)64, false, true), (r.Key, r.Name, r.Level, r.Charging, r.Online));
        t.Complete();
        if (cable == 0) return;
        // With the Model D 2 PRO cable (201A) enumerated next to the receiver the mouse is charging.
        var wired = AuroraMouseWire.Glorious("c", cable);
        steps = [AuroraMouseWire.Enum(0x258a, receiver, wired)];
        AuroraMouseWire.GloriousQuery(steps, receiver, AuroraMouseWire.AuroraReply(64, 0));
        t = new AuroraMouseTransport(steps);
        r = Assert.Single(await new GloriousProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.True(r.Charging); t.Complete();
    }

    [Fact]
    public async Task GloriousModelDTwoProCableAloneIsNotQueried()
    {
        var t = new AuroraMouseTransport([AuroraMouseWire.Enum(0x258a, AuroraMouseWire.Glorious(pid: 0x201a))]);
        Assert.Empty(await new GloriousProvider(t, t.Clock, t.Caps).PollAsync()); t.Complete();
    }

    // rog.cpp: receiver/wired mice answer the unnumbered 00 12 07 query on interface 0 (any vendor
    // page), level in percent at byte 5 counting the report id, charging at byte 10.
    [Theory]
    [InlineData(0x1b16, "ROG Keris II Ace")]
    [InlineData(0x1b63, "ROG Harpe Ace Mini")]
    [InlineData(0x1b67, "ROG Harpe Ace Extreme")]
    [InlineData(0x1c0c, "ROG Keris II Origin")]
    [InlineData(0x1d4c, "ROG Keris II Origin KJP")]
    public async Task RogReceiverMiceUseTheInterfaceZeroQuery(int pid, string name)
    {
        var info = AsusTestWire.Info(pid, iface: 0, page: 0xff01, path: "mouse");
        var other = AsusTestWire.Info(pid, iface: 1, page: 0xff00, path: "keyboard-side");
        var steps = new List<HidReplayStep> { AsusTestWire.Enumerate(info, other) };
        AsusTestWire.Ask(steps, info, AsusTestWire.Packet(65, 0, 0x12, 7), AsusTestWire.Mouse(58, charging: true));
        var test = new AsusTestTransport(steps);
        var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(("asus:" + name.ToLowerInvariant().Replace(' ', '-'), name, (int?)58, true, "mouse"), (status.Key, status.Name, status.Level, status.Charging, status.Kind));
        test.Complete();
    }

    [Theory]
    [InlineData(0x1b17)] // sibling id, not in the table
    [InlineData(0x1b18)] // an Omni-only id: never asked on its own interface 0
    public async Task RogNeighbourIdsAreNotQueried(int pid)
    {
        var test = new AsusTestTransport([AsusTestWire.Enumerate(AsusTestWire.Info(pid))]);
        Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    // hyperx.cpp: Haste 2 Core Wireless (0AB5), Haste 2 Mini (0DA0) and Saga Pro (06BF) take the
    // same 52 01 link / 50 02 battery pair as the Haste 2 Wireless on the dongle's vendor
    // collection (interface 2, FF00:0001, 64-byte reports). Reply 51 02 <level> <charge> ...
    [Theory]
    [InlineData(0x0ab5, "HyperX Pulsefire Haste 2 Core Wireless")]
    [InlineData(0x0da0, "HyperX Pulsefire Haste 2 Mini")]
    [InlineData(0x06bf, "HyperX Pulsefire Saga Pro")]
    public async Task HyperXNgenuityMiceUseTheLinkThenBatteryPair(int pid, string name)
    {
        var info = Info(0x03f0, pid, 0xff00, 1, 2, path: "vendor");
        var keyboard = Info(0x03f0, pid, 1, 2, 0, path: "mouse-input");
        var steps = new List<HidReplayStep> { Enumerate(0x03f0, keyboard, info), Open(info) };
        steps.Add(Send(false, Packet(64, 0x52, 1))); steps.Add(Read(64, 50, Packet(64, 0x53, 1, 1)));
        steps.Add(Send(false, Packet(64, 0x50, 2))); steps.Add(Read(64, 50, Packet(64, 0x51, 2, 81, 0, 27, 0, 0x3c, 0x0f)));
        steps.Add(Close());
        var test = new Replay(steps);
        var status = Assert.Single(await test.Provider("hyperx_ngenuity").PollAsync());
        Assert.Equal(($"hyperx_ngenuity:{pid:x4}", name, (int?)81, false, true, "mouse"), (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Kind));
        test.Complete();
    }

    [Fact]
    public async Task HyperXNgenuityDongleOffGivesNoDevice()
    {
        var info = Info(0x03f0, 0x0ab5, 0xff00, 1, 2);
        var steps = new List<HidReplayStep> { Enumerate(0x03f0, info), Open(info), Send(false, Packet(64, 0x52, 1)), Read(64, 50, Packet(64, 0x53, 1, 0)), Close() };
        var test = new Replay(steps); Assert.Empty(await test.Provider("hyperx_ngenuity").PollAsync()); test.Complete();
    }

    [Theory]
    [InlineData(0x0ab4)]
    [InlineData(0x0da1)]
    public async Task HyperXNgenuitySiblingIdsAreNotQueried(int pid)
    {
        var test = new Replay([Enumerate(0x03f0, Info(0x03f0, pid, 0xff00, 1, 2))]);
        Assert.Empty(await test.Provider("hyperx_ngenuity").PollAsync()); test.Complete();
    }

    // rapoo.cpp / docs/rapoo.md: captured report 07 frames (VT3 Max Gen 2 receiver at 25 %, its
    // cable charging at 25 %, VT9 Gen 2 receiver at 100 %) on interface 1 FF00:0002.
    private static readonly byte[] Vt3MaxGen2Receiver = Convert.FromHexString("0720032003200301190004840017460002 03BC".Replace(" ", ""));
    private static readonly byte[] Vt3MaxGen2Cable = Convert.FromHexString("072203200320030219000484001746000203 00".Replace(" ", ""));
    // VT1 Pro Max: the owner's USB captures quoted in rapoo.cpp (receiver 100 %, cable charging 95 %).
    private static readonly byte[] Vt1ProMaxReceiver = Convert.FromHexString("BBB0718403 0164".Replace(" ", ""));
    private static readonly byte[] Vt1ProMaxCable = Convert.FromHexString("BBB07184030 25F".Replace(" ", ""));

    [Theory]
    [InlineData(0x1417, "Rapoo VT3 Max (Gen-2)", "0720032003200301190004840017460002 03BC", 25)]
    [InlineData(0x1414, "Rapoo VT9 (Gen-2)", "07100340064006016400030100144601", 100)]
    [InlineData(0x1233, "Rapoo VT1 Pro Max", "BBB07184030164", 100)]
    [InlineData(0x1244, "Rapoo VT3 Pro Max", "BBB08120030125", 37)] // rapoo_protocol_test.cpp legacy frame
    public async Task RapooReceiverPushReadsOnlyTheVendorCollection(int pid, string name, string frame, int level)
    {
        var vendor = ReceiverSelectorsTestWire.Rapoo("vendor", pid); var pointer = ReceiverSelectorsTestWire.Rapoo("pointer", pid, page: 1, usage: 2, iface: 0);
        var s = new List<HidReplayStep> { KeyboardTransactionsWire.Enum(0x24ae, pointer, vendor) };
        ReceiverSelectorsTestWire.Passive(s, vendor, 64, Convert.FromHexString(frame.Replace(" ", "")));
        var t = new KeyboardTransactionsTransport(s);
        var r = Assert.Single(await new RapooProvider(t, t.Clock).PollAsync());
        Assert.Equal(($"rapoo:{pid:x4}", name, (int?)level, false, true, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Kind));
        t.Complete();
    }

    [Theory]
    [InlineData(0x1417, 0x4617, true)]
    [InlineData(0x1233, 0x4433, false)]
    public async Task RapooReceiverAndChargingCableShareOneIcon(int receiver, int cable, bool gen2)
    {
        var a = ReceiverSelectorsTestWire.Rapoo("r", receiver); var c = ReceiverSelectorsTestWire.Rapoo("c", cable);
        var s = new List<HidReplayStep> { KeyboardTransactionsWire.Enum(0x24ae, a, c) };
        ReceiverSelectorsTestWire.Passive(s, a, 64, gen2 ? Vt3MaxGen2Receiver : Vt1ProMaxReceiver);
        ReceiverSelectorsTestWire.Passive(s, c, 64, gen2 ? Vt3MaxGen2Cable : Vt1ProMaxCable);
        var t = new KeyboardTransactionsTransport(s);
        var r = Assert.Single(await new RapooProvider(t, t.Clock).PollAsync());
        Assert.Equal(($"rapoo:{receiver:x4}", (int?)(gen2 ? 25 : 95), true), (r.Key, r.Level, r.Charging));
        t.Complete();
    }

    [Theory]
    [InlineData(0x1417, "BBB07184030164")]                          // a legacy frame on a report 07 id
    [InlineData(0x1233, "0720032003200301190004840017460002 03BC")]  // a report 07 frame on a legacy id
    [InlineData(0x1233, "BBB0718403007F")]                           // state 0 (transition)
    [InlineData(0x1233, "BBB071840302 7F")]                          // 7F while charging: no level
    public async Task RapooFrameOfTheOtherFamilyIsNotAReading(int pid, string frame)
    {
        var a = ReceiverSelectorsTestWire.Rapoo("r", pid);
        var s = new List<HidReplayStep> { KeyboardTransactionsWire.Enum(0x24ae, a) };
        ReceiverSelectorsTestWire.Passive(s, a, 64, Convert.FromHexString(frame.Replace(" ", "")), attempts: 12);
        var t = new KeyboardTransactionsTransport(s);
        Assert.Empty(await new RapooProvider(t, t.Clock).PollAsync()); t.Complete();
    }

    [Fact]
    public async Task RapooSiblingIdIsNotListened()
    {
        var t = new KeyboardTransactionsTransport([KeyboardTransactionsWire.Enum(0x24ae, ReceiverSelectorsTestWire.Rapoo("r", 0x1419))]);
        Assert.Empty(await new RapooProvider(t, t.Clock).PollAsync()); t.Complete();
    }

    // misc_mice.cpp PollXenta + docs/inphic.md: the receiver pushes [03][model][event][state][level]
    // on its status collection (interface 2, 000A:0000, 5-byte input; FF00:0001 on the FA65 "8K HS
    // Receiver" variant). Frames below are the ones quoted there.
    private static List<HidReplayStep> XentaWindow(HidDeviceInfo a, params string[] frames)
    {
        var s = new List<HidReplayStep> { KeyboardTransactionsWire.Open(a) };
        foreach (string f in frames) s.Add(KeyboardTransactionsWire.Read(100, 250, f.Length == 0 ? [] : Convert.FromHexString(f.Replace(" ", ""))));
        s.Add(KeyboardTransactionsWire.Close()); return s;
    }

    [Theory]
    [InlineData(0xfa65, 0x0a, 0, "03 73 41 01 64", "Inphic IN10R MAX", 100)]
    [InlineData(0xfa65, 0x0a, 0, "03 74 41 01 3C", "Inphic IN10 MAX", 60)]          // built from the IN10R frame
    [InlineData(0xfa65, 0xff00, 1, "03 08 40 01 41", "Attack Shark X8 Pro", 65)]
    [InlineData(0xfa60, 0x0a, 0, "03 24 41 01 64", "Attack Shark V6", 100)]
    [InlineData(0xfa60, 0x0a, 0, "03 47 40 01 64", "IO Nova SE", 100)]
    [InlineData(0xfa61, 0x0a, 0, "03 10 40 01 07", "Attack Shark X6", 70)]          // level in tens
    public async Task XentaModelLevelNeedsTwoMatchingFrames(int pid, int page, int usage, string frame, string name, int level)
    {
        var a = ReceiverSelectorsTestWire.Inphic("status", pid, page, usage);
        var s = new List<HidReplayStep> { KeyboardTransactionsWire.Enum(0x1d57, a) };
        s.AddRange(XentaWindow(a, frame, frame));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var r = Assert.Single(await new InphicProvider(t, t.Clock).PollAsync());
        Assert.Equal((name, (int?)level, false, true, "mouse"), (r.Name, r.Level, r.Charging, r.Online, r.Kind));
        t.Complete();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task XentaConfirmationIsScopedToOneConnection(bool unplug, bool previouslyConfirmed)
    {
        const string frame = "03 73 41 01 64";
        var a = ReceiverSelectorsTestWire.Inphic("status", 0xfa65);
        var b = unplug ? a : ReceiverSelectorsTestWire.Inphic("replacement", 0xfa65);
        var s = new List<HidReplayStep> { KeyboardTransactionsWire.Enum(0x1d57, a) };
        if (previouslyConfirmed) s.AddRange(XentaWindow(a, frame, frame));
        else s.AddRange(XentaWindow(a, [frame, .. Enumerable.Repeat("", 11)]));
        if (unplug) s.Add(KeyboardTransactionsWire.Enum(0x1d57));
        s.Add(KeyboardTransactionsWire.Enum(0x1d57, b));
        s.AddRange(XentaWindow(b, [frame, .. Enumerable.Repeat("", 11)]));
        s.Add(KeyboardTransactionsWire.Enum(0x1d57, b));
        s.AddRange(XentaWindow(b, frame));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var p = new InphicProvider(t, t.Clock);
        if (previouslyConfirmed) Assert.Equal(100, Assert.Single(await p.PollAsync()).Level);
        else Assert.Empty(await p.PollAsync());
        if (unplug) Assert.Empty(await p.PollAsync());
        Assert.Empty(await p.PollAsync());
        Assert.Equal(100, Assert.Single(await p.PollAsync()).Level);
        t.Complete();
    }

    [Fact]
    public async Task XentaInphicLevelIsConfirmedByTheNextPollsFrame()
    {
        var a = ReceiverSelectorsTestWire.Inphic("status", 0xfa65);
        var s = new List<HidReplayStep> { KeyboardTransactionsWire.Enum(0x1d57, a) };
        s.AddRange(XentaWindow(a, ["03 73 41 01 64", .. Enumerable.Repeat("", 11)]));
        s.Add(KeyboardTransactionsWire.Enum(0x1d57, a));
        s.AddRange(XentaWindow(a, "03 73 41 01 64"));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        Assert.Empty(await p.PollAsync());
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa65", "Inphic IN10R MAX", (int?)100), (r.Key, r.Name, r.Level)); t.Complete();
    }

    [Fact]
    public async Task XentaDifferentFramesDoNotConfirmButChargingNeedsNoSecondFrame()
    {
        var a = ReceiverSelectorsTestWire.Inphic("status", 0xfa65);
        var s = new List<HidReplayStep> { KeyboardTransactionsWire.Enum(0x1d57, a) };
        s.AddRange(XentaWindow(a, ["03 73 41 01 64", "03 73 41 01 63", .. Enumerable.Repeat("", 10)]));
        s.Add(KeyboardTransactionsWire.Enum(0x1d57, a));
        s.AddRange(XentaWindow(a, ["03 73 41 03 63", .. Enumerable.Repeat("", 11)]));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        Assert.Empty(await p.PollAsync());
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)null, true), (r.Level, r.Charging)); t.Complete();
    }

    // PR #787 review: a frame confirmed before the receiver left (or before its HID path changed)
    // must not confirm the new link's first frame, which can be the false 100 %.
    [Theory]
    [InlineData(true, "a")]    // absent for one poll, back on the same path
    [InlineData(true, "b")]    // absent for one poll, back on another path
    [InlineData(false, "b")]   // never seen absent, but the path changed between polls
    public async Task XentaReconnectNeedsASecondFrameOnTheNewLink(bool absentPoll, string newPath)
    {
        var a = ReceiverSelectorsTestWire.Inphic("a", 0xfa65); var b = ReceiverSelectorsTestWire.Inphic(newPath, 0xfa65);
        var s = new List<HidReplayStep> { KeyboardTransactionsWire.Enum(0x1d57, a) };
        s.AddRange(XentaWindow(a, "03 73 41 01 64", "03 73 41 01 64"));
        if (absentPoll) s.Add(KeyboardTransactionsWire.Enum(0x1d57));
        s.Add(KeyboardTransactionsWire.Enum(0x1d57, b));
        s.AddRange(XentaWindow(b, ["03 73 41 01 64", .. Enumerable.Repeat("", 11)]));
        s.Add(KeyboardTransactionsWire.Enum(0x1d57, b));
        s.AddRange(XentaWindow(b, "03 73 41 01 64"));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        Assert.Equal(100, Assert.Single(await p.PollAsync()).Level);
        if (absentPoll) Assert.Empty(await p.PollAsync());
        t.Clock.Milliseconds = 400000;     // past the 300 s the old reading is kept for
        Assert.Empty(await p.PollAsync());
        Assert.Contains("    waiting for a second matching frame before showing this level", p.Diagnostics);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa65", (int?)100, false, true), (r.Key, r.Level, r.Charging, r.Online)); t.Complete();
    }

    [Theory]
    [InlineData("03 95 41 01 64")] // event 41 stays refused for the In9 Pro codes
    [InlineData("03 08 41 01 41")] // and for the X8 Pro, captured with 40
    [InlineData("03 74 42 01 64")]
    public void XentaEventByteIsOnlyWidenedForTheCapturedModels(string frame)
    {
        Assert.Null(InphicProvider.ParseFrame(Convert.FromHexString(frame.Replace(" ", "")), InphicProvider.Pids[0xfa65].Models));
    }

    // dareu.cpp: the EM901X cable (260D:1090) takes the receiver's feature 08 query on FF02:0002 with
    // the 09 reply on FF01:0000 (frame from the shared Compx reply layout).
    [Fact]
    public async Task DareuEm901xCableUsesTheSplitCompxQuery()
    {
        var c = ReceiverSelectorsTestWire.Dareu("c", 0x1090); var r = ReceiverSelectorsTestWire.Dareu("r", 0x1090, reply: true);
        var s = new List<HidReplayStep> { KeyboardTransactionsWire.Enum(0x260d, c, r) };
        ReceiverSelectorsTestWire.DareuQuery(s, c, r, ReceiverSelectorsTestWire.CompxReply(64, 1));
        var t = new KeyboardTransactionsTransport(s);
        var row = Assert.Single(await new DareuProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(("dareu:260d1090", "DAREU EM901X (USB cable)", (int?)64, true), (row.Key, row.Name, row.Level, row.Charging)); t.Complete();
    }

    internal static HidDeviceInfo Info(int vid, int pid, int page, int usage, int iface = 0, string product = "fixture", string path = "fixture") =>
        new(Encoding.ASCII.GetBytes(path), (ushort)vid, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);
    internal static byte[] Packet(int length, params byte[] prefix) { var result = new byte[length]; prefix.CopyTo(result, 0); return result; }
    internal static HidReplayStep Enumerate(ushort vid, params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = infos };
    internal static HidReplayStep Open(HidDeviceInfo info, string id = "device") => new(HidReplayOperation.OpenPath) { Request = info.Path, DeviceId = id };
    internal static HidReplayStep Send(bool feature, byte[] request, string id = "device") => new(feature ? HidReplayOperation.SendFeatureReport : HidReplayOperation.Write) { DeviceId = id, Request = request, Result = request.Length };
    internal static HidReplayStep Read(int length, int timeout, byte[]? response = null, string id = "device") => new(HidReplayOperation.Read) { DeviceId = id, Length = length, TimeoutMilliseconds = timeout, Response = response ?? [] };
    internal static HidReplayStep Feature(byte reportId, int length, byte[] response, string id = "device") => new(HidReplayOperation.GetFeatureReport) { DeviceId = id, ReportId = reportId, Length = length, Response = response };
    internal static HidReplayStep Close(string id = "device") => new(HidReplayOperation.Close) { DeviceId = id };

    internal sealed class TestClock : IClock
    {
        public long Milliseconds { get; set; }
        public List<double> Delays { get; } = [];
        public double UnixSeconds => 1000 + Milliseconds / 1000d;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); Milliseconds += (long)delay.TotalMilliseconds; return ValueTask.CompletedTask; }
    }

    internal sealed class Replay(IEnumerable<HidReplayStep> steps) : IHidTransport
    {
        private readonly MockHidTransport inner = new(steps);
        public TestClock Clock { get; } = new();
        public GenericHidProtocolProvider Provider(string name, IGenericHidReportCaps? caps = null) => new(name, this, Clock, caps, () => Clock.UnixSeconds);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => new TimedDevice(inner.OpenPath(path), this);
        public void Complete() => inner.AssertComplete();
        private sealed class TimedDevice(IHidDevice device, Replay replay) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) => device.Write(report);
            public int SendFeatureReport(ReadOnlySpan<byte> report) => device.SendFeatureReport(report);
            public byte[] GetFeatureReport(byte reportId, int length) => device.GetFeatureReport(reportId, length);
            public byte[] Read(int length, int timeoutMilliseconds) { var result = device.Read(length, timeoutMilliseconds); replay.Clock.Milliseconds += result.Length == 0 ? timeoutMilliseconds : 1; return result; }
            public void SetNonBlocking(bool nonBlocking) => device.SetNonBlocking(nonBlocking);
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => device.GetReportDescriptor(maximumLength);
            public HidReportLengths? GetReportLengths() => device.GetReportLengths();
            public void Dispose() => device.Dispose();
        }
    }
}
