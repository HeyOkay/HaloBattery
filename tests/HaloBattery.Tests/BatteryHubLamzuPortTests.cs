using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.AuroraMouseWire;

namespace HaloBattery.Tests;

// LAMZU Maya X (373E:001D) and Maya X V2 (373E:0016) receivers from BatteryHub 1.1.4
// src/drivers/lamzu.cpp ModelName (krisgfx9/Wireless-Device-Battery-Monitor @ 1f964ae1, GPL-3.0;
// protocol reference only; ids from lamzu.net Config/env-models.json). Same Aurora exchange as the
// confirmed Maya X 001E: feature report 0 [00 00 00 02 02 00 83 ..], reply
// [a1 .. 02 .. 83 <charging> <percent>], on the ffff:0000 collection of interface 2.
public sealed class BatteryHubLamzuPortTests
{
    [Theory]
    [InlineData(0x001d, "LAMZU Maya X")]
    [InlineData(0x0016, "LAMZU Maya X V2")]
    public async Task PortedReceiverIsReadOnItsInterfaceTwoVendorCollectionOnly(int pid, string name)
    {
        var vendor = Maya("vendor", pid); var mouse = Info(0x373e, pid, "mouse", 0x0001, 2, 0);
        var s = new List<HidReplayStep> { Enum(0x373e, mouse, vendor) }; MayaQuery(s, vendor, AuroraReply(68));
        var t = new AuroraMouseTransport(s); var r = Assert.Single(await new LamzuProvider(t, t.Clock).PollAsync()); t.Complete();
        Assert.Equal(("lamzu", name, 68, false, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging, r.Online));
    }

    [Fact]
    public async Task SilentMayaXV2KeepsItsOwnNameWhileGreyAndDropsAfterThreeHundredSeconds()
    {
        var vendor = Maya("vendor", 0x0016); var s = new List<HidReplayStep> { Enum(0x373e, vendor) }; MayaQuery(s, vendor, AuroraReply(55));
        s.Add(Enum(0x373e, vendor)); MayaQuery(s, vendor, null); s.Add(Enum(0x373e, vendor)); MayaQuery(s, vendor, null);
        var t = new AuroraMouseTransport(s); var p = new LamzuProvider(t, t.Clock);
        Assert.Equal(55, Assert.Single(await p.PollAsync()).Level);
        var grey = Assert.Single(await p.PollAsync()); Assert.Equal(("LAMZU Maya X V2", false, true), (grey.Name, grey.Online, grey.Asleep));
        t.Clock.Milliseconds += 300_000; Assert.Empty(await p.PollAsync()); t.Complete();
    }
}
