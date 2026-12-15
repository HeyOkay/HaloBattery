using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.HeldStatefulMouseWire;

namespace HaloBattery.Tests;

// Finalmouse Starlight X dongles 361D:0300 / 0301, from BatteryHub 1.1.4 src/drivers/finalmouse.cpp
// (krisgfx9/Wireless-Device-Battery-Monitor @ 1f964ae1, GPL-3.0; protocol reference only). Layout:
// a usage page FF00 vendor collection (usage 1 tried first), output report 01, input report 02.
// The burst frames below are built from BatteryHub's Decode layout
// [02][inner length = 2 + n][command][n][payload]; no capture bytes are published.
public sealed class BatteryHubFinalmousePortTests
{
    private static byte[] Frame(int command, params byte[] payload) => [2, (byte)(2 + payload.Length), (byte)command, (byte)payload.Length, .. payload];
    private static void Gets(List<HidReplayStep> s, string id = "a") { s.Add(Write(FinalmouseProvider.StarlightGet(57), id: id)); s.Add(Write(FinalmouseProvider.StarlightGet(96), id: id)); }
    private static HidDeviceInfo Slx(int pid = 0x0300, string path = "vendor", int usage = 1) => Info(0x361d, pid, path, 0xff00, usage);

    [Fact]
    public void GetFramesAreTheBareXpanelGetsOnReportOne()
    {
        Assert.Equal(new byte[] { 1, 2, 0x80 | 57, 0 }, FinalmouseProvider.StarlightGet(57));
        Assert.Equal(new byte[] { 1, 2, 0x80 | 96, 0 }, FinalmouseProvider.StarlightGet(96));
    }

    [Theory]
    [InlineData(0x0300)] [InlineData(0x0301)]
    public async Task StatusBurstGivesTheStarlightsOwnPercentageAndChargingOnTheVendorCollectionOnly(int pid)
    {
        var vendor = Slx(pid); var standard = Info(0x361d, pid, "mouse", 0x0001, 2, 0); var s = new List<HidReplayStep> { Enum(0x361d, standard, vendor), Open(vendor) };
        Gets(s); s.Add(Read(Frame(36, 1), 100)); s.Add(Read(Frame(38, 81, 0x10, 0x0f), 100)); s.Add(Read(Frame(37, 1), 100)); s.Add(Close());
        var t = new HeldStatefulMouseTransport(s); var r = Assert.Single(await new FinalmouseProvider(t, t.Clock).PollAsync()); t.Complete();
        Assert.Equal(($"finalmouse:{pid:x4}", "Finalmouse Starlight X", (int?)81, true, true, true), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.ChargingKnown));
    }

    [Fact]
    public async Task ChargingIsWaitedForOnlyOneHundredFiftyMillisecondsAfterThePercentage()
    {
        var vendor = Slx(); var s = new List<HidReplayStep> { Enum(0x361d, vendor), Open(vendor) };
        Gets(s); s.Add(Read(Frame(38, 64, 0, 0), 100)); s.Add(Read(null, 100)); s.Add(Read(null, 50)); s.Add(Close());
        var t = new HeldStatefulMouseTransport(s); var r = Assert.Single(await new FinalmouseProvider(t, t.Clock).PollAsync()); t.Complete();
        Assert.Equal(((int?)64, false, false), (r.Level, r.Charging, r.ChargingKnown));
    }

    [Fact]
    public async Task VoltageOnlyBurstWaitsTheFullSecondThenUsesTheXpanelCurve()
    {
        // 3880 mV is the curve's 50 % knot (finalmouse.cpp PercentFromMillivolts).
        var vendor = Slx(); var s = new List<HidReplayStep> { Enum(0x361d, vendor), Open(vendor) };
        Gets(s); s.Add(Read(Frame(5, 0x28, 0x0f), 100)); for (int i = 0; i < 9; i++) s.Add(Read(null, 100)); s.Add(Close());
        var t = new HeldStatefulMouseTransport(s); var r = Assert.Single(await new FinalmouseProvider(t, t.Clock).PollAsync()); t.Complete();
        Assert.Equal(50, r.Level);
    }

    [Fact]
    public async Task LinkDownKeepsTheLastLevelGreyForAtMostThreeHundredSecondsAndNothingBefore()
    {
        var vendor = Slx(); var s = new List<HidReplayStep>();
        void LinkDown() { s.Add(Enum(0x361d, vendor)); s.Add(Open(vendor)); Gets(s); s.Add(Read(Frame(36, 0), 100)); for (int i = 0; i < 9; i++) s.Add(Read(null, 100)); s.Add(Close()); }
        LinkDown();
        s.Add(Enum(0x361d, vendor)); s.Add(Open(vendor)); Gets(s); s.Add(Read(Frame(38, 70, 0, 0), 100)); s.Add(Read(Frame(37, 0), 100)); s.Add(Close());
        LinkDown(); LinkDown();
        var t = new HeldStatefulMouseTransport(s); var p = new FinalmouseProvider(t, t.Clock);
        Assert.Empty(await p.PollAsync());
        Assert.Equal(70, Assert.Single(await p.PollAsync()).Level); long at = t.Clock.Milliseconds;
        var grey = Assert.Single(await p.PollAsync()); Assert.Equal((70, false, true), (grey.Level.GetValueOrDefault(), grey.Online, grey.Asleep));
        t.Clock.Milliseconds = at + 300_000; Assert.Empty(await p.PollAsync()); t.Complete();
        Assert.Contains("  the mouse is not connected to the dongle (off or asleep)", p.Diagnostics);
    }

    [Fact]
    public async Task UnlistedSiblingAndTheUncoveredCableAreNeverOpened()
    {
        // finalmouse.cpp: the mouse on its own cable (0310 / 0311) is not covered.
        var s = new List<HidReplayStep> { Enum(0x361d, Slx(0x0310, "cable"), Slx(0x0302, "other")) };
        var t = new HeldStatefulMouseTransport(s); Assert.Empty(await new FinalmouseProvider(t, t.Clock).PollAsync()); t.Complete();
    }
}
