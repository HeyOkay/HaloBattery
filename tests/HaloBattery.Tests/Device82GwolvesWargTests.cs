using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// #82 / #297: the G-Wolves 8K receiver (33E4:3854) is read with the Compx power query on ff02:0002.
// The answer is the WARG owner's own read-only probe output (#82, probe-output.txt), which the owner
// later confirmed matches mouse.xyz in Halo Battery 2.0.0 (issuecomment-7681644362).
public sealed class Device82GwolvesWargTests
{
    private static readonly byte[] ProbeAnswer =
        [0x08, 0x04, 0x00, 0x00, 0x00, 0x02, 0x50, 0x00, 0x0f, 0xad, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x3b];

    [Fact]
    public void TheProbeAnswerIsAWellFormedPowerFrame() => Assert.Equal(Power(80, 0, 4013), ProbeAnswer);

    [Fact]
    public async Task TheWargOwnersReceiverAnswerIsShownAsEightyPercentOnTheGwolvesIcon()
    {
        var other = Info(0x33e4, 0x3854, "other", page: 0xff04, usage: 2, iface: 1);
        var a = Info(0x33e4, 0x3854, page: 0xff02, usage: 2, iface: 1);
        var steps = new List<HidReplayStep>();
        Poll(steps, [other, a], (vid, sonix) => { if (vid == 0x33e4 && !sonix) Query(steps, a, ProbeAnswer); });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync());
        Assert.Equal(("pulsar:33e43854", "G-Wolves mouse (8K receiver)", 80, false, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging, r.Online));
        t.Complete();
    }
}
