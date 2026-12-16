using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.Golden.WLmouseAdapters;

namespace HaloBattery.Tests;

// WLmouse ids from qu1ncky/BatteryTray src/providers/devices/compx_page.rs @0d0cb99 (MIT; facts
// only, untested there): the same 0x83 feature query on ffff:0000, each id on its own icon.
public sealed class BatteryTrayWLmousePortTests
{
    private static (string Key, string Name, int Level, bool Charging, bool Online, bool Asleep) Row(DeviceStatus r) =>
        (r.Key, r.Name, r.Level ?? -1, r.Charging, r.Online, r.Asleep);

    [Theory]
    [InlineData(0xa857, "WLmouse Beast X V2 (wired)")]
    [InlineData(0xa863, "WLmouse Huan / Huan M (receiver)")]
    [InlineData(0xa864, "WLmouse Huan / Huan M (wired)")]
    [InlineData(0xa859, "WLmouse Huan / Huan M (wired)")]
    [InlineData(0xa872, "WLmouse Strider (receiver)")]
    [InlineData(0xa873, "WLmouse Strider (wired)")]
    [InlineData(0xa874, "WLmouse Ying (receiver)")]
    [InlineData(0xa875, "WLmouse Ying (wired)")]
    public async Task OwnIconIdIsAskedOnlyOnItsFeatureCollection(int pid, string name)
    {
        var fixture = new Fixture();
        var battery = fixture.Add(Entry((ushort)pid, 2, product: "WLMOUSE"), new() { Feature = Feature(64, 1) });
        var other = fixture.Add(Entry((ushort)pid, 1, 0xffff, 1, "WLMOUSE"), new() { Feature = Feature(10) });
        var r = Assert.Single(await new WLmouseProvider(fixture, fixture.Clock).PollAsync());
        Assert.Equal(($"wlmouse:36a7{pid:x4}", name, 64, true, true, false), Row(r)); Assert.Equal("mouse", r.Kind);
        Assert.Equal(Query(), Assert.Single(battery.Sent)); Assert.Empty(other.Sent); Assert.Equal(0, other.InputReads); Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task StriderReceiverAndCableAreBothAskedAndKeepTheirOwnIcons()
    {
        // The receiver is asked even while the cable reports charging, and the cable never takes its icon.
        var fixture = new Fixture();
        var rx = fixture.Add(Entry(0xa872, 2, product: "WLMOUSE STRIDER 8K RECEIVER"), new() { Feature = Feature(70) });
        var cable = fixture.Add(Entry(0xa873, 2, product: "WLMOUSE STRIDER"), new() { Feature = Feature(71, 1) });
        var rows = (await new WLmouseProvider(fixture, fixture.Clock).PollAsync()).Select(Row).ToArray();
        Assert.Equal([("wlmouse:36a7a872", "WLmouse Strider (receiver)", 70, false, true, false), ("wlmouse:36a7a873", "WLmouse Strider (wired)", 71, true, true, false)], rows);
        Assert.Single(rx.Sent); Assert.Single(cable.Sent);
    }

    [Fact]
    public async Task OwnIconIdNextToABeastXMaxLeavesTheSharedIconAsItWas()
    {
        var fixture = new Fixture();
        fixture.Add(Entry(0xa880, 2, product: "WLMOUSE BEAST MAX 8K RECEIVER"), new() { Feature = Feature(90) });
        fixture.Add(Entry(0xa874, 2, product: "WLMOUSE YING 8K RECEIVER"), new() { Feature = Feature(33) });
        var rows = (await new WLmouseProvider(fixture, fixture.Clock).PollAsync()).Select(Row).ToArray();
        Assert.Equal([("wlmouse", "WLmouse Beast X Max", 90, false, true, false), ("wlmouse:36a7a874", "WLmouse Ying (receiver)", 33, false, true, false)], rows);
    }

    [Fact]
    public async Task SilentOwnIconIdIsKeptAsleepBelowThreeHundredSecondsAndForgottenWhenUnplugged()
    {
        var fixture = new Fixture(); var info = Entry(0xa863, 2, product: "WLMOUSE HUAN 8K RECEIVER");
        var puck = fixture.Add(info, new() { Feature = Feature(55, 1) }); var provider = new WLmouseProvider(fixture, fixture.Clock);
        Assert.Equal(("wlmouse:36a7a863", "WLmouse Huan / Huan M (receiver)", 55, true, true, false), Row(Assert.Single(await provider.PollAsync())));
        double at = fixture.Clock.Now; puck.Feature = null;
        Assert.Equal(("wlmouse:36a7a863", "WLmouse Huan / Huan M (receiver)", 55, false, false, true), Row(Assert.Single(await provider.PollAsync())));
        fixture.Clock.Now = at + 300; Assert.Empty(await provider.PollAsync());
        // Read again, then unplugged for one poll: the reading is forgotten, so a silent receiver
        // plugged back in at once shows nothing.
        puck.Feature = Feature(54); Assert.Equal(54, Assert.Single(await provider.PollAsync()).Level);
        fixture.Entries = []; Assert.Empty(await provider.PollAsync());
        fixture.Entries = [info]; puck.Feature = null; Assert.Empty(await provider.PollAsync());
        Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public void TheOneKReceiverStaysUnlistedAndTheBeastXKeepsItsEntry()
    {
        // A882 is the recorded Python tests' unlisted id; A887 stays from mouse-battery-tray although
        // BatteryTray leaves it out (it says the first Beast X never answers this query).
        Assert.False(WLmouseProvider.IsFeatureCollection(0xa882, 0xffff, 0));
        Assert.True(WLmouseProvider.IsFeatureCollection(0xa887, 0xffff, 0));
        Assert.False(WLmouseProvider.IsFeatureCollection(0xa872, 0xffff, 1));
    }
}
