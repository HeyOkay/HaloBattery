using HaloBattery.Core.Providers.Vendors;
using static HaloBattery.Tests.BhPortTransport;

namespace HaloBattery.Tests;

// Keychron receivers and states taken from OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0, facts only):
// src/keychron/index.ts (Launcher's receiver and 8K Nordic tables), src/drivers/keychron/mouse-8k-hid.ts (B3 06),
// mouse-4k-hid.ts (4K state byte) and mouse-8k-nordic-hid.ts (Nordic handshake, routed status, resends).
// None of it is hardware-tested there; the frames below follow the documented layouts.
public sealed class KeychronOpenMouseTests
{
    private static KeychronProvider Provider(BhPortTransport t) => new(t, t.Clock, nativeWriteErrorsAsNegative: false, monotonicSeconds: t.Clock.Monotonic);

    private static byte[] B4Status(int level, bool charging)
    { var r = new byte[64]; r[0] = 0xb4; r[1] = 0x06; r[20] = (byte)(level | (charging ? 0x80 : 0)); return r; }

    private static byte[] Hello(int vid, int mouse)
    {
        var b = new byte[64]; b[0] = 0x01; b[2] = 0x81; b[3] = 0x01;
        b[6] = (byte)vid; b[7] = (byte)(vid >> 8); b[8] = (byte)mouse; b[9] = (byte)(mouse >> 8);
        return b;
    }

    private static byte[] NordicStatus(int level, int state, bool routed = true)
    { var b = new byte[64]; b[0] = (byte)(routed ? 0x41 : 0x01); b[2] = 0x81; b[3] = 0x01; b[4] = 1; b[10] = (byte)state; b[11] = (byte)level; return b; }

    private static byte[] FourKStatus(int level, int state)
    { var b = new byte[64]; b[0] = 0x41; b[3] = 0x01; b[5] = (byte)state; b[6] = (byte)level; return b; }

    [Theory]
    [InlineData(0xd05a, "Keychron TurboLink 8K")]
    [InlineData(0xd027, "Keychron Receiver")]
    [InlineData(0xd024, "CANDYSIGN Link")]
    public async Task BridgeReceiversTakeTheB3StatusOnFfc1(int pid, string name)
    {
        var info = Info(0x3434, (ushort)pid, "rx", 0xffc1, 0x0001, 1);
        var t = new BhPortTransport(Info(0x3434, (ushort)pid, "kbd", 0x0001, 0x0006, 0), info, Info(0x3434, (ushort)pid, "via", 0xff60, 0x0061, 3));
        var dev = t.Device("rx", [B4Status(57, true)]);
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(($"keychron:{pid:x4}:{KeychronProvider.Identity(info)}", name, 57, true), (s.Key, s.Name, s.Level!.Value, s.Charging));
        Assert.Equal(["rx"], t.Opened);
        Assert.Equal(KeychronProvider.MakeRequest(), Assert.Single(dev.Features));
        Assert.Empty(dev.Writes);
    }

    // Review: the new Bridge ids are asked on FFC1:0001 only. The shared Picks() also takes any non-FF60 vendor page
    // on interface 4 and returns only those when one exists, so it sent B3 06 as a feature report to an unrelated
    // collection and never reached the real FFC1:0001 sibling on another interface.
    [Theory]
    [InlineData(0xd05a)]
    [InlineData(0xd027)]
    [InlineData(0xd024)]
    public async Task BridgeReceiverSkipsAnUnrelatedInterface4CollectionForItsFfc1Sibling(int pid)
    {
        var real = Info(0x3434, (ushort)pid, "rx", 0xffc1, 0x0001, 1);
        var t = new BhPortTransport(
            Info(0x3434, (ushort)pid, "other4", 0xff00, 0x0001, 4),
            Info(0x3434, (ushort)pid, "ffc1-2", 0xffc1, 0x0002, 4),
            real);
        var other = t.Device("other4", [B4Status(11, false)]);
        var nearMiss = t.Device("ffc1-2", [B4Status(12, false)]);
        var dev = t.Device("rx", [B4Status(64, false)]);
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(($"keychron:{pid:x4}:{KeychronProvider.Identity(real)}", 64, false), (s.Key, s.Level!.Value, s.Charging));
        Assert.Equal(["rx"], t.Opened);
        Assert.Empty(other.Features);
        Assert.Empty(nearMiss.Features);
        Assert.Equal(KeychronProvider.MakeRequest(), Assert.Single(dev.Features));
    }

    [Theory]
    [InlineData(0xd05a)]
    [InlineData(0xd027)]
    [InlineData(0xd024)]
    public async Task BridgeReceiverWithoutFfc1IsNotAskedOnAnUnrelatedInterface4Collection(int pid)
    {
        var t = new BhPortTransport(Info(0x3434, (ushort)pid, "kbd", 0x0001, 0x0006, 0), Info(0x3434, (ushort)pid, "other4", 0xff00, 0x0001, 4));
        var other = t.Device("other4", [B4Status(11, false)]);
        var provider = Provider(t);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(t.Opened);
        Assert.Empty(other.Features);
        Assert.Contains(provider.Diagnostics, line => line.Contains($"pid={pid:x4}", StringComparison.Ordinal)
            && line.Contains("no battery collection (ffc1:0001) among 2; nothing opened", StringComparison.Ordinal));
    }

    // The ids that were there before keep the legacy fallback to a vendor page on interface 4.
    [Fact]
    public async Task ExistingKeychronIdsKeepTheInterface4Fallback()
    {
        var other = Info(0x3434, 0xd028, "other4", 0xff00, 0x0001, 4);
        var t = new BhPortTransport(Info(0x3434, 0xd028, "kbd", 0x0001, 0x0006, 0), other);
        var dev = t.Device("other4", [B4Status(42, true)]);
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(($"keychron:d028:{KeychronProvider.Identity(other)}", "Keychron Ultra-Link 8K", 42, true), (s.Key, s.Name, s.Level!.Value, s.Charging));
        Assert.Equal(["other4"], t.Opened);
        Assert.Single(dev.Features);
    }

    [Fact]
    public void BridgeReceiversStayOutOfTheOriginalTable()
    {
        Assert.Equal([0xd028, 0xd048, 0xd026, 0xd029], KeychronProvider.Pids.Keys.Select(k => (int)k).Take(4));
        Assert.DoesNotContain((ushort)0xd05a, KeychronProvider.Pids.Keys);
    }

    [Theory]
    [InlineData(1, true, false)]
    [InlineData(2, true, true)]
    [InlineData(3, false, false)]   // the source counts 3 as no charge state on this family
    [InlineData(0, false, false)]
    public async Task NordicReceiverHandshakesThenAsksTheRoutedStatus(int state, bool charging, bool full)
    {
        var info = Info(0x3434, 0xd05b, "nordic", 0xff0a, 0x0001, 2);
        var t = new BhPortTransport(Info(0x3434, 0xd05b, "mouse", 0x0001, 0x0002, 0), info);
        var dev = t.Device("nordic", [Hello(0x3434, 0xd077)]).Then(NordicStatus(73, state));
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(($"keychron:d05b:{KeychronProvider.Identity(info)}", "Keychron G3 Air", 73, charging, full, "mouse", ""),
            (s.Key, s.Name, s.Level!.Value, s.Charging, s.Full, s.Kind, s.Via));
        Assert.Equal(new[] { KeychronProvider.Make4kRequest(0x01), KeychronProvider.Make4kRequest(0x41) }, dev.Writes);
        Assert.Equal(new byte[] { 0x00, 0x41, 0x00, 0x81, 0x01 }, dev.Writes[1][..5]);
    }

    [Fact]
    public async Task NordicReceiverAcceptsLemokeyAndNamesAnUnknownMouseNeutrally()
    {
        var t = new BhPortTransport(Info(0x3434, 0xd078, "nordic", 0xff0a, 0x0001, 2));
        t.Device("nordic", [Hello(0x362d, 0x1234)]).Then(NordicStatus(44, 0));
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(("Keychron 8K mouse", 44, false), (s.Name, s.Level!.Value, s.Charging));
        var lm7 = new BhPortTransport(Info(0x3434, 0xd078, "nordic", 0xff0a, 0x0001, 2));
        lm7.Device("nordic", [Hello(0x3434, 0x2801)]).Then(NordicStatus(45, 0));
        Assert.Equal("Keychron LM7 Air", Assert.Single(await Provider(lm7).PollAsync()).Name);
    }

    [Fact]
    public async Task NordicReceiverWithoutAPairedNordicMouseGetsNoBatteryRequest()
    {
        var t = new BhPortTransport(Info(0x3434, 0xd05b, "nordic", 0xff0a, 0x0001, 2));
        var dev = t.Device("nordic", [Hello(0xd038, 0x0621)]).Then(NordicStatus(50, 1));
        var provider = Provider(t);
        Assert.Empty(await provider.PollAsync());
        Assert.Single(dev.Writes);
        Assert.Contains(provider.Diagnostics, line => line.Contains("no paired 8K Nordic mouse", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NordicRoutedStatusIsResentThreeTimesThenGivenUp()
    {
        var t = new BhPortTransport(Info(0x3434, 0xd05b, "nordic", 0xff0a, 0x0001, 2));
        var dev = t.Device("nordic", [Hello(0x3434, 0xd077)]);
        var provider = Provider(t);
        double before = t.Clock.Now;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(new[] { 0x01, 0x41, 0x41, 0x41, 0x41 }, dev.Writes.Select(w => (int)w[1]));
        Assert.True(t.Clock.Now - before <= 5 * 0.5 + 0.2);
        Assert.Contains("  [8K Nordic] no 41 status reply after 4 send(s)", provider.Diagnostics);

        var late = new BhPortTransport(Info(0x3434, 0xd05b, "nordic", 0xff0a, 0x0001, 2));
        var lateDev = late.Device("nordic", [Hello(0x3434, 0xd077)]).Then().Then().Then(NordicStatus(61, 1));
        Assert.Equal(61, Assert.Single(await Provider(late).PollAsync()).Level);
        Assert.Equal(4, lateDev.Writes.Count);
    }

    [Fact]
    public async Task NordicHandshakeSkipsARoutedReportArrivingFirst()
    {
        var t = new BhPortTransport(Info(0x3434, 0xd05b, "nordic", 0xff0a, 0x0001, 2));
        t.Device("nordic", [NordicStatus(20, 0), Hello(0x3434, 0xd077)]).Then(NordicStatus(62, 0));
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(("Keychron G3 Air", 62), (s.Name, s.Level!.Value));
    }

    [Fact]
    public async Task NordicReceiverIgnoresAnUnroutedStatusEcho()
    {
        var t = new BhPortTransport(Info(0x3434, 0xd05b, "nordic", 0xff0a, 0x0001, 2));
        t.Device("nordic", [Hello(0x3434, 0xd077)]).Then(NordicStatus(30, 1, routed: false)).Then(NordicStatus(31, 0));
        Assert.Equal(31, Assert.Single(await Provider(t).PollAsync()).Level);
        Assert.Null(KeychronProvider.ParseNordic(NordicStatus(30, 1, routed: false), routed: true));
        Assert.Null(KeychronProvider.ParseNordic(NordicStatus(0, 1), routed: true));
        Assert.Null(KeychronProvider.ParseNordic(NordicStatus(101, 1), routed: true));
        Assert.Equal((100, false, false), KeychronProvider.ParseNordic([0x00, .. NordicStatus(100, 3)], routed: true));
    }

    [Theory]
    [InlineData(0xd077, "Keychron G3 Air")]
    [InlineData(0x2801, "Keychron LM7 Air")]
    public async Task NordicMouseOnItsCableAnswersTheUnroutedStatusOnce(int pid, string name)
    {
        var info = Info(0x3434, (ushort)pid, "wired", 0xff0a, 0x0001, 1);
        var t = new BhPortTransport(Info(0x3434, (ushort)pid, "ffc1", 0xffc1, 0x0001, 2), info);
        var dev = t.Device("wired", [NordicStatus(99, 1, routed: false)]);
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(($"keychron:{pid:x4}:{KeychronProvider.Identity(info)}", name, 99, true, "USB cable"), (s.Key, s.Name, s.Level!.Value, s.Charging, s.Via));
        Assert.Equal(new[] { KeychronProvider.Make4kRequest(0x01) }, dev.Writes);
        Assert.Equal(["wired"], t.Opened);
    }

    [Fact]
    public async Task OtherKeychronFf0aIdsAreNotOpened()
    {
        var t = new BhPortTransport(Info(0x3434, 0xd079, "other", 0xff0a, 0x0001, 2), Info(0x3434, 0xd05b, "vendor", 0xff0b, 0x0001, 2));
        Assert.Empty(await Provider(t).PollAsync());
        Assert.Empty(t.Opened);
    }

    // 4K state byte: before, any nonzero value was charging and full never showed; the source maps 1 and 3 to
    // charging, 2 to full and everything else to on battery.
    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, true, false)]
    [InlineData(2, true, true)]
    [InlineData(3, true, false)]
    [InlineData(4, false, false)]
    [InlineData(0x80, false, false)]
    public async Task FourKStateByteFollowsTheSourceMapping(int state, bool charging, bool full)
    {
        Assert.Equal((70, charging, full), KeychronProvider.Parse4kState(FourKStatus(70, state)));
        Assert.Equal((70, charging), KeychronProvider.Parse4k(FourKStatus(70, state)));
        var t = new BhPortTransport(Info(0x3434, KeychronProvider.FourK, "4k", 0xff0a, 0x0001, 2));
        byte[] hello = new byte[64]; hello[0] = 0x01; hello[3] = 0x01; hello[6] = 0x38; hello[7] = 0xd0;
        t.Device("4k", [hello]).Then(FourKStatus(70, state));
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal((70, charging, full), (s.Level!.Value, s.Charging, s.Full));
    }
}
