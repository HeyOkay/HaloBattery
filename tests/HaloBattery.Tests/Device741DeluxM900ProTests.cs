using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.ReceiverSelectorsTestWire;

namespace HaloBattery.Tests;

// #741: a Delux M900 Pro on its 8K receiver 1d57:fa65 announces model byte 0x30, not the 0x3f
// of the PR #407 unit, so its frames were refused and no icon appeared. The frame below is the
// reporter's own sample (03 30 40 01 4f = discharging, 79 %); coderlife-book/delux-m900-pro-battery
// (MIT) records the same 0x30 byte for this receiver.
public sealed class Device741DeluxM900ProTests
{
    private static readonly byte[] ReporterFrame = [0x03, 0x30, 0x40, 0x01, 0x4f];

    [Fact]
    public void TheReportersFrameIsAReadingOnFa65Only()
    {
        Assert.Equal(((int?)79, false), InphicProvider.ParseFrame(ReporterFrame, InphicProvider.Pids[0xfa65].Models));
        Assert.Null(InphicProvider.ParseFrame(ReporterFrame, InphicProvider.Pids[0xfa60].Models));
        Assert.Equal("Delux M900 Pro", InphicProvider.ModelNames[(0xfa65, 0x30)]);
    }

    [Fact]
    public async Task TheReceiverShowsTheDeluxM900ProAtSeventyNinePercent()
    {
        var a = Inphic(); var s = new List<HidReplayStep> { Enum(0x1d57, a) }; Passive(s, a, 100, ReporterFrame);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        var status = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa65", "Delux M900 Pro", 79, false, true), (status.Key, status.Name, status.Level.GetValueOrDefault(), status.Charging, status.Online));
        t.Complete();
    }

    [Fact]
    public void WhileChargingTheFrozenLevelIsNotShownAsANewReading()
    {
        // b3 = 3: charging; the level byte is the last measurement, frozen (AeonArcHQ/omarchy-delux-m900 findings).
        Assert.Equal(((int?)null, true), InphicProvider.ParseFrame([0x03, 0x30, 0x40, 0x03, 0x64], InphicProvider.Pids[0xfa65].Models));
    }
}
