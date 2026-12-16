using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0, facts only). ATK HUB catalog mice on the CompX
// 08 04 frame (src/drivers/atk/device-catalog.generated.ts, hid.ts AtkHidClient, docs/atk-testing.md) and
// BITMOUSE NearLink ids (src/bitmouse/index.ts BITMOUSE_PRODUCTS, docs/vxe-r1-nk-testing.md). The frames
// below are the source's own captures: captures/atk-x1-pro-max/wired.json (45 %, charging),
// captures/atk-a9-plus-nk/wired.json (collection layout) and captures/vxe-r1-nk/wired.json (target 0).
public sealed class OpenMouseAtkBitmouseTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));

    // captures/atk-x1-pro-max/wired.json: the battery reply on the cable, 45 % and charging.
    private static readonly byte[] X1ProMaxCable = Hex("08 04 00 00 00 02 2d 01 0f 06 00 00 00 00 00 00 04");

    // captures/atk-a9-plus-nk/wired.json: consumer control, FF02:0002 with report 13 (19 bytes, 20 with the
    // id), FF02:0002 with report 08 (16 bytes, 17 with the id) and a feature-only FF04:0002.
    private static (HidDeviceInfo[] Infos, HidDeviceInfo Control) HubLayout(int pid)
    {
        var consumer = Info(0x373b, pid, "consumer", page: 0x000c, usage: 1);
        var report13 = Info(0x373b, pid, "report13");
        var control = Info(0x373b, pid, "report08");
        var feature = Info(0x373b, pid, "ff04", page: 0xff04, usage: 2);
        return ([consumer, report13, control, feature], control);
    }

    private static void Lengths(PulsarTestTransport t, params (HidDeviceInfo Info, int? Output)[] items)
    { foreach (var (info, output) in items) t.Caps.Answers[Convert.ToHexString(info.Path)] = output; }

    [Theory]
    [InlineData(0x1014, "ATK F1 PRO")]
    [InlineData(0x10c7, "VXE R1 NK")]
    [InlineData(0x11d2, "VXE R1 Ultra")]
    [InlineData(0x124e, "ATK ZERO")]
    [InlineData(0x12f7, "ATK mouse")]
    [InlineData(0x1363, "ATK mouse")]
    public async Task HubCatalogIdIsReadOnlyOnTheSeventeenByteFf02Collection(int pid, string name)
    {
        var (infos, control) = HubLayout(pid); var steps = new List<HidReplayStep>();
        Poll(steps, infos, (v, sonix) => { if (v == 0x373b && !sonix) Query(steps, control, X1ProMaxCable); });
        var t = new PulsarTestTransport(steps); Lengths(t, (infos[1], 20), (control, 17), (infos[3], 0));
        var status = Assert.Single(await t.Provider().PollAsync()); t.Complete();
        Assert.Equal(($"pulsar:373b{pid:x4}", name, (int?)45, true, true, "mouse"), (status.Key, status.Name, status.Level, status.Charging, status.Online, status.Kind));
    }

    // The A9 Plus NK cable's own battery reply (100 %, charging) through a catalog id on the same layout.
    [Fact]
    public async Task HubCatalogIdDecodesTheA9PlusNkCableReply()
    {
        var (infos, control) = HubLayout(0x1116); var steps = new List<HidReplayStep>();
        Poll(steps, infos, (v, sonix) => { if (v == 0x373b && !sonix) Query(steps, control, Hex("08 04 00 00 00 02 64 01 10 8e 00 00 00 00 00 00 44")); });
        var t = new PulsarTestTransport(steps); Lengths(t, (infos[1], 20), (control, 17), (infos[3], 0));
        var status = Assert.Single(await t.Provider().PollAsync()); t.Complete();
        Assert.Equal(("ATK A9 NK", (int?)100, true), (status.Name, status.Level, status.Charging));
    }

    public static TheoryData<string> GateCases => new() { "unknown length", "one collection of unknown length", "twenty bytes only", "two seventeen-byte collections", "ff04 only", "ff02 usage 1 only" };

    // No fallback for these untested ids: unlike PickCore, nothing is sent unless exactly one FF02:0002
    // collection has a known 17-byte output report.
    [Theory]
    [MemberData(nameof(GateCases))]
    public async Task HubCatalogIdWithoutExactlyOneSeventeenByteFf02CollectionIsNeverOpened(string layout)
    {
        var a = Info(0x373b, 0x1015, "a"); var b = Info(0x373b, 0x1015, "b"); var feature = Info(0x373b, 0x1015, "f", page: 0xff04, usage: 2);
        var usage1 = Info(0x373b, 0x1015, "u", page: 0xff02, usage: 1);
        HidDeviceInfo[] infos = layout switch { "ff04 only" => [feature], "ff02 usage 1 only" => [usage1], "one collection of unknown length" => [a], _ => [a, b] };
        var steps = new List<HidReplayStep>(); Poll(steps, infos);
        var t = new PulsarTestTransport(steps);
        switch (layout)
        {
            case "unknown length": Lengths(t, (a, null), (b, null)); break;
            case "one collection of unknown length": Lengths(t, (a, null)); break;
            case "twenty bytes only": Lengths(t, (a, 20), (b, 20)); break;
            case "two seventeen-byte collections": Lengths(t, (a, 17), (b, 17)); break;
            case "ff02 usage 1 only": Lengths(t, (usage1, 17)); break;
            default: Lengths(t, (feature, 17)); break;
        }
        var p = t.Provider(); Assert.Empty(await p.PollAsync()); t.Complete();
        Assert.Contains("[Pulsar] pid=373b:1015: no collection to read among " + infos.Length, p.Diagnostics);
    }

    // Catalog ids left out on purpose: HUB hides their battery (noShowPower), lists them on another page
    // (FF10, FFB2, FFA0, FF05, the Waizowl FF02 controller) or on none. They stay unread even on a layout the
    // CompX gate would accept.
    [Theory]
    [InlineData(0x10e7)]
    [InlineData(0x10e8)]
    [InlineData(0x129b)]
    [InlineData(0x10d8)]
    [InlineData(0x1156)]
    [InlineData(0x1147)]
    [InlineData(0x1282)]
    [InlineData(0x1319)]
    [InlineData(0x12f5)]
    public async Task HubCatalogIdsLeftOutAreNeverOpened(int pid)
    {
        var control = Info(0x373b, pid); var steps = new List<HidReplayStep>(); Poll(steps, [control]);
        var t = new PulsarTestTransport(steps); Lengths(t, (control, 17));
        Assert.Empty(await t.Provider().PollAsync()); t.Complete();
        Assert.False(PulsarProvider.AtkHubPids.ContainsKey((ushort)pid));
    }

    [Fact]
    public void HubTableIsDisjointFromTheShippedTablesAndLeavesTheOpenPrIdsAlone()
    {
        Assert.Equal(126, PulsarProvider.AtkHubPids.Count);
        Assert.Empty(PulsarProvider.AtkHubPids.Keys.Intersect(PulsarProvider.Pids[0x373b].Keys));
        Assert.DoesNotContain(PulsarProvider.AtkHubPids.Keys, pid => BitMouseProtocol.Pids.ContainsKey((0x373b, pid)));
        // 373B:1017, 1115, 103F, 11E4 and 128E are added to the CompX table by another open change.
        foreach (ushort pid in new ushort[] { 0x1017, 0x1115, 0x103f, 0x11e4, 0x128e }) Assert.False(PulsarProvider.AtkHubPids.ContainsKey(pid));
    }

    // ---------------------------------------------------------------- BITMOUSE (FF05:0001)

    private static HidDeviceInfo Bit(int pid, string path) => Info(0x373b, pid, path, page: 0xff05, usage: 1, iface: 2);
    private static byte[] BitFrame(int length, string prefix) { var r = new byte[length]; Hex(prefix).CopyTo(r, 0); return r; }

    // captures/vxe-r1-nk/wired.json: target 0 requests (checksum = low byte of the sum) and the cable's replies,
    // 88 % (0x58) and charging 01.
    private static void CableTargetZeroQuery(List<HidReplayStep> steps, HidDeviceInfo info, string id)
    {
        steps.AddRange([Open(info, id), Read(64, 30, id: id),
            Write(BitFrame(64, "08 7c 72 02 00 00 07 01"), id), Read(64, 100, BitFrame(64, "08 72 00 3b 00 07 01 58 f9 0f"), id),
            Write(BitFrame(64, "08 84 72 02 00 00 0f 01"), id), Read(64, 100, BitFrame(64, "08 72 00 3b 00 0f 01 01"), id), Close(id)]);
    }

    [Fact]
    public async Task NearLinkCableIsAskedOnTargetZeroWithTheCapturedFrames()
    {
        var cable = Bit(0x1263, "cable"); var steps = new List<HidReplayStep>();
        Poll(steps, [Info(0x373b, 0x1263, "mouse", page: 1, usage: 2, iface: 0), cable], (v, sonix) => { if (v == 0x373b && !sonix) CableTargetZeroQuery(steps, cable, "cable"); });
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        var status = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal(("pulsar:373b1263", "ATK A9 Plus 2.0+ (wired)", (int?)88, true, true), (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown));
        Assert.Contains("  target 0 (the mouse on its own cable)", p.Diagnostics);
    }

    // A generic receiver relays to its mouse on target 1, the same frames as the 1216 NANO dongle.
    [Theory]
    [InlineData(0x1290, "ATK VXE mouse (8K receiver)")]
    [InlineData(0x12d1, "ATK VXE mouse (8K TOWER receiver)")]
    [InlineData(0x133f, "ATK VXE NK mouse (NANO receiver)")]
    [InlineData(0x1375, "ATK VXE mouse (8K receiver)")]
    public async Task NearLinkGenericReceiverIsAskedOnTargetOne(int pid, string name)
    {
        var receiver = Bit(pid, "rx"); var steps = new List<HidReplayStep>();
        Poll(steps, [receiver], (v, sonix) => { if (v == 0x373b && !sonix) BitQuery(steps, receiver, 61, 0, "rx"); });
        var t = new PulsarTestTransport(steps); var status = Assert.Single(await t.Provider().PollAsync()); t.Complete();
        Assert.Equal(($"pulsar:373b{pid:x4}", name, (int?)61, false), (status.Key, status.Name, status.Level, status.Charging));
    }

    // Cable/receiver key rule: a generic receiver can carry other mice, so a cable never takes its icon.
    [Fact]
    public async Task NearLinkCableAndGenericReceiverKeepTheirOwnIcons()
    {
        var cable = Bit(0x1305, "cable"); var receiver = Bit(0x1302, "rx"); var steps = new List<HidReplayStep>();
        Poll(steps, [cable, receiver], (v, sonix) =>
        {
            if (v != 0x373b || sonix) return;
            // BitMouseProtocol.Pids order: the receivers first, then the cables.
            BitQuery(steps, receiver, 40, 0, "rx"); CableTargetZeroQuery(steps, cable, "cable");
        });
        var t = new PulsarTestTransport(steps); var statuses = await t.Provider().PollAsync(); t.Complete();
        Assert.Equal(
            new[] { ("pulsar:373b1302", "ATK VXE mouse (8K receiver)", (int?)40, false), ("pulsar:373b1305", "ATK A9 3.0 NK (wired)", (int?)88, true) },
            statuses.Select(s => (s.Key, s.Name, s.Level, s.Charging)).OrderBy(s => s.Key, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void OnlyTheNewCablesUseTargetZero()
    {
        Assert.Equal(0, BitMouseProtocol.Target(0x1263));
        Assert.Equal(0, BitMouseProtocol.Target(0x1385));
        Assert.Equal(1, BitMouseProtocol.Target(0x124c));   // BatteryHub's target 01, kept
        Assert.Equal(1, BitMouseProtocol.Target(0x1216));
        Assert.Equal(1, BitMouseProtocol.Target(0x1290));
        Assert.All(BitMouseProtocol.Pids.Keys, id => Assert.Equal(0x373b, id.Vid));
        Assert.Equal(102, BitMouseProtocol.Pids.Count);
        Assert.Equal(80, BitMouseProtocol.CableTargetZero.Count);
        Assert.All(BitMouseProtocol.CableTargetZero, pid => Assert.EndsWith("(wired)", BitMouseProtocol.Pids[(0x373b, pid)], StringComparison.Ordinal));
    }
}
