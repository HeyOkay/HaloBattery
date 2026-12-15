using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// BY keyboard receiver 3554:FB40 on the MCHOSE/BY reader: BatteryHub 1.1.4 src/drivers/aula.cpp
// kReceivers (1f964ae1). The reply is the G75 Pro frame Halo measured on 3554:FA09
// (13 4A 01 00 02 2F 01 .. 90 = 47 %), the same BY 0x4A battery reply on the same collection.
public sealed class MchoseKbFb40Tests
{
    private static byte[] Reply() { var r = Pad(Bytes(0x13, 0x4a, 0x01, 0x00, 0x02, 0x2f, 0x01), 20); r[19] = 0x90; return r; }

    // Interface 1 BY collection FF02:0002 next to the FF04:0002 feature collection, as BatteryHub
    // documents for these receivers; a keyboard collection sits on interface 0.
    private static HidDeviceInfo[] Layout() =>
    [
        Info(0x3554, 0xfb40, "kbd", 0x0001, 0x0006, 0),
        Info(0x3554, 0xfb40, "feature", 0xff04, 0x0002, 1),
        Info(0x3554, 0xfb40, "by", 0xff02, 0x0002, 1),
    ];

    [Fact]
    public async Task TwentyByteReceiverReadsTheBatteryFrame()
    {
        var clock = new BhFakeClock(); var by = new BhScriptHid(clock, [Reply()]);
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["by"] = by });
        var s = Assert.Single(await new MchoseKbProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0))).PollAsync());
        Assert.Equal(("mchose_kb:3554fb40", "Compx 2.4 GHz keyboard", 47, false, true, "keyboard"), (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Kind));
        Assert.Equal([MchoseKbProvider.Request()], by.Sent);
        Assert.Equal(["by"], hid.Opened);
    }

    [Fact]
    public async Task SeventeenByteReceiverIsAnIoMouseAndGetsNothing()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock, [Reply()]) });
        Assert.Empty(await new MchoseKbProvider(hid, clock, new BhBatch456Caps(new(17, 17, 0))).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task SilentReceiverGetsNoPlaceholder()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock) });
        Assert.Empty(await new MchoseKbProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0))).PollAsync());
    }

    // MCHOSE K87 / K99 on 05AC:024F (BatteryHub aula.cpp, issue #1417 there): the BY collection on
    // interface 1 next to an interface-1 FF04:0002 feature collection.
    private static HidDeviceInfo[] AppleLayout(bool companion = true, string by = "a-by") =>
    [
        Info(0x05ac, 0x024f, by + "-kbd", 0x0001, 0x0006, 0),
        .. companion ? [Info(0x05ac, 0x024f, by + "-feature", 0xff04, 0x0002, 1)] : Array.Empty<HidDeviceInfo>(),
        Info(0x05ac, 0x024f, by, 0xff02, 0x0002, 1, "MCHOSE K87"),
    ];

    [Fact]
    public async Task MchoseLayoutOnTheAppleIdIsRead()
    {
        var clock = new BhFakeClock(); var by = new BhScriptHid(clock, [Reply()]);
        var hid = new BhPathTransport(AppleLayout(), new Dictionary<string, IHidDevice> { ["a-by"] = by });
        var s = Assert.Single(await new MchoseKbAppleProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0))).PollAsync());
        Assert.Equal(("mchose_kb:05ac024f", "MCHOSE wireless keyboard", 47, false, true, "mchose_kb"), (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Source));
        Assert.Equal([MchoseKbProvider.Request()], by.Sent);
        Assert.Equal(["a-by"], hid.Opened);
        hid.Devices = new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock) };
        var provider = new MchoseKbAppleProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0)));
        hid.Devices = new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock, [Reply()]) };
        Assert.Single(await provider.PollAsync());
        hid.Devices = new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock) };
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal((47, false, true), (kept.Level, kept.Online, kept.Asleep));
        clock.UnixSeconds += MchoseKbAppleProvider.AsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
    }

    // MCHOSE receiver A reports 47 %, then is replaced between polls by MCHOSE receiver B at another
    // HID path whose keyboard stays silent: B must not show A's level as asleep.
    [Fact]
    public async Task AppleIdReceiverReplacedBySilentOneAtAnotherPathDoesNotShowTheOldLevel()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(AppleLayout(by: "a-by"), new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock, [Reply()]) });
        var provider = new MchoseKbAppleProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0)));
        Assert.Equal(47, Assert.Single(await provider.PollAsync()).Level);
        var b = new BhScriptHid(clock);
        hid.Infos = AppleLayout(by: "b-by"); hid.Devices = new Dictionary<string, IHidDevice> { ["b-by"] = b };
        Assert.Empty(await provider.PollAsync());
        Assert.NotEmpty(b.Sent);   // B was asked and stayed silent
    }

    // A leaves and another device on the shared 05AC:024F id (a Lofree layout, never asked) is all
    // that is listed: A is absent, so its level goes, and A coming back silent shows nothing.
    [Fact]
    public async Task AppleIdReceiverAbsentWhileAnotherDeviceUsesTheIdForgetsItsLevel()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(AppleLayout(), new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock, [Reply()]) });
        var provider = new MchoseKbAppleProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0)));
        Assert.Single(await provider.PollAsync());
        hid.Infos = AppleLayout(companion: false, by: "lofree");
        Assert.Empty(await provider.PollAsync());
        hid.Infos = AppleLayout(); hid.Devices = new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock) };
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task AppleIdReceiverAtTheSamePathKeepsItsGreyedLevelWhileSilent()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(AppleLayout(), new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock, [Reply()]) });
        var provider = new MchoseKbAppleProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0)));
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        for (int i = 0; i < 2; i++)
        {
            hid.Devices = new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock) };
            var kept = Assert.Single(await provider.PollAsync());
            Assert.Equal((47, false, true), (kept.Level, kept.Online, kept.Asleep));
        }
    }

    [Fact]
    public async Task TheMchoseKeyboardReaderItselfStillLeavesTheAppleIdAlone()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(AppleLayout(), new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock, [Reply()]) });
        Assert.Empty(await new MchoseKbProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0))).PollAsync());
        Assert.DoesNotContain((ushort)0x05ac, hid.Enumerated);
    }

    [Fact]
    public async Task AppleIdWithoutTheCompanionOrWithLofreesSeventeenByteReportIsNotAsked()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(AppleLayout(companion: false), new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock, [Reply()]) });
        Assert.Empty(await new MchoseKbAppleProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0))).PollAsync());
        Assert.Empty(hid.Opened);
        hid = new BhPathTransport(AppleLayout(), new Dictionary<string, IHidDevice> { ["a-by"] = new BhScriptHid(clock, [Reply()]) });
        Assert.Empty(await new MchoseKbAppleProvider(hid, clock, new BhBatch456Caps(new(17, 17, 0))).PollAsync());
        Assert.Empty(hid.Opened);
    }
}
