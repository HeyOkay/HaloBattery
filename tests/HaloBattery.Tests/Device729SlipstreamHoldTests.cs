using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

// #729 follow-up (test build 3): the reporter's VANGUARD 96 icon vanished after a long idle while the keyboard still
// typed. His Diagnostics before restarting the keyboard: `battery reply (14 ms): 01 0f 01 02 00 00 00 00` and nothing
// else asked; after the restart `01 00 01 02 00 76 02 00` (63 %), charge `01 00 01 02 00 02 00 00`, product id
// `01 00 01 02 00 0f 2b 00`. Halo now keeps the last level greyed on the receiver's icon instead of dropping it, and
// asks the charge and product id once more on that zero answer for the Diagnostics. Reuses the #729 fakes in
// CorsairTests.cs (Replay, Slipstream2, Vanguard96Cable, AddSlipAsk, AddCableAsk).
public sealed partial class CorsairTests
{
    // The receiver's replies as hidapi returns them (64 bytes); the reporter's files show their first 8.
    private static byte[] Reply729(string hex) => Packet(64, Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal)));
    private const string Battery63 = "01 00 01 02 00 76 02 00", Charge729 = "01 00 01 02 00 02 00 00", Pid729 = "01 00 01 02 00 0f 2b 00";
    private const string ZeroAnswer = "01 0f 01 02 00 00 00 00";
    private const string Vanguard = "Corsair VANGUARD 96 Wireless";

    private static void AddGood729(List<HidReplayStep> steps, HidDeviceInfo[] d, string battery = Battery63, HidDeviceInfo[]? cable = null)
    {
        steps.Add(Enumerate([.. cable ?? [], .. d])); steps.Add(Open(d[1]));
        AddSlipAsk(steps, 15, Reply729(battery)); AddSlipAsk(steps, 16, Reply729(Charge729)); AddSlipAsk(steps, 0x12, Reply729(Pid729)); steps.Add(Close());
    }
    // The zero answer: the charge and product id are asked once more, for the Diagnostics only.
    private static void AddZero729(List<HidReplayStep> steps, HidDeviceInfo[] d, HidDeviceInfo[]? cable = null)
    {
        steps.Add(Enumerate([.. cable ?? [], .. d])); steps.Add(Open(d[1]));
        AddSlipAsk(steps, 15, Reply729(ZeroAnswer)); AddSlipAsk(steps, 16, Reply729(Charge729)); AddSlipAsk(steps, 0x12, Reply729(Pid729)); steps.Add(Close());
    }
    private static void AddCable729(List<HidReplayStep> steps, HidDeviceInfo[] cable, ushort level)
    { steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(level)); AddCableAsk(steps, 16, CableSlipReply(1)); steps.Add(Close("cable")); }
    private static (string Key, string Name, string Kind, int? Level, bool Online, bool Asleep, bool Charging, bool ChargingKnown, string Via) Shape(DeviceStatus s) =>
        (s.Key, s.Name, s.Kind, s.Level, s.Online, s.Asleep, s.Charging, s.ChargingKnown, s.Via);

    [Fact]
    public async Task Slipstream729ZeroAnswerAfterAGoodPollKeepsTheLastLevelGreyedUntilALevelComesBack()
    {
        var d = Slipstream2(); var steps = new List<HidReplayStep>();
        AddGood729(steps, d); AddZero729(steps, d); AddGood729(steps, d, "01 00 01 02 00 6c 02 00");
        var test = new Replay(steps); var provider = test.Provider();

        var live = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", Vanguard, "keyboard", (int?)63, true, false, false, true, "2.4 GHz receiver"), Shape(live));
        Assert.Equal(["  battery reply (0 ms): 01 00 01 02 00 76 02 00 00 00 00 00", "  charge reply (0 ms): 01 00 01 02 00 02 00 00 00 00 00 00",
            "  product id reply (0 ms): 01 00 01 02 00 0f 2b 00 00 00 00 00", "  paired product id: 2b0f"], provider.Diagnostics.Skip(1));

        // 15 min, not the reporter's 20+: the fake's clock lands the 600 ms read window exactly only for some sizes.
        test.Time.Milliseconds += 15 * 60_000;
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", Vanguard, "keyboard", (int?)63, false, true, false, false, "2.4 GHz receiver"), Shape(held));
        Assert.Same(held, held.WithPowerState());
        Assert.Equal(["[Corsair Slipstream v2] pid=2b1b iface=1",
            "  battery reply (0 ms): 01 0f 01 02 00 00 00 00 00 00 00 00",
            "  charge reply (0 ms): 01 00 01 02 00 02 00 00 00 00 00 00",
            "  product id reply (0 ms): 01 00 01 02 00 0f 2b 00 00 00 00 00",
            "  battery: answered 0 (byte 1 = 0f), not a level; keeping 63% greyed (last answered 15 min ago)"], provider.Diagnostics);

        var back = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", Vanguard, "keyboard", (int?)62, true, false, false, true, "2.4 GHz receiver"), Shape(back));
        test.Complete();
    }

    // The hold has no time limit: it lasts while the same receiver stays plugged in (here a day of zero answers).
    [Fact]
    public async Task Slipstream729HoldLastsWhileTheReceiverStaysPluggedIn()
    {
        var d = Slipstream2(); var steps = new List<HidReplayStep>();
        AddGood729(steps, d); AddZero729(steps, d); AddZero729(steps, d);
        var test = new Replay(steps); var provider = test.Provider();
        await provider.PollAsync();
        test.Time.Milliseconds += 4 * 3_600_000; Assert.Equal((int?)63, Assert.Single(await provider.PollAsync()).Level);
        test.Time.Milliseconds += 20 * 3_600_000;
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", (int?)63, false, true), (held.Key, held.Level, held.Online, held.Asleep));
        Assert.Contains("  battery: answered 0 (byte 1 = 0f), not a level; keeping 63% greyed (last answered 1440 min ago)", provider.Diagnostics);
        test.Complete();
    }

    // No reply, a refusal status and a too-short answer hold the same way. Only the zero answer with byte 1 set (the
    // reporter's) asks the charge and product id again; a status-0 answer with byte 1 = 00 asks nothing more.
    [Theory]
    [InlineData("", "  battery: no level from the receiver; keeping 63% greyed (last answered 0 min ago)")]
    [InlineData("01 00 01 02 06 52 03 00", "  battery: no level from the receiver; keeping 63% greyed (last answered 0 min ago)")]
    [InlineData("01 00 01 02 00 05", "  battery: answered 5 (byte 1 = 00), not a level; keeping 63% greyed (last answered 0 min ago)")]
    public async Task Slipstream729NoLevelOfAnyOtherKindKeepsTheLastLevelGreyedToo(string reply, string note)
    {
        var d = Slipstream2(); var steps = new List<HidReplayStep>();
        AddGood729(steps, d);
        steps.Add(Enumerate(d)); steps.Add(Open(d[1]));
        AddSlipAsk(steps, 15, reply.Length == 0 ? [] : Convert.FromHexString(reply.Replace(" ", "", StringComparison.Ordinal))); steps.Add(Close());
        var test = new Replay(steps); var provider = test.Provider();
        await provider.PollAsync();
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", Vanguard, "keyboard", (int?)63, false, true, false, false, "2.4 GHz receiver"), Shape(held));
        Assert.Equal(note, provider.Diagnostics[^1]);
        test.Complete();
    }

    [Fact]
    public async Task Slipstream729ZeroAnswerWithoutAnEarlierLevelShowsNothing()
    {
        var d = Slipstream2(); var steps = new List<HidReplayStep>(); AddZero729(steps, d);
        var test = new Replay(steps); var provider = test.Provider();
        Assert.Empty(await provider.PollAsync());
        Assert.Equal("  battery: answered 0 (byte 1 = 0f), not a level; no earlier level from this receiver to keep", provider.Diagnostics[^1]);
        test.Complete();
    }

    // Unplugged (even when it comes back at the same path) or replaced by a receiver at another path: forgotten.
    [Fact]
    public async Task Slipstream729UnpluggedReceiverForgetsTheHeldLevel()
    {
        var d = Slipstream2(); var steps = new List<HidReplayStep>();
        AddGood729(steps, d); steps.Add(Enumerate()); AddZero729(steps, d);
        var test = new Replay(steps); var provider = test.Provider();
        Assert.Single(await provider.PollAsync()); Assert.Empty(await provider.PollAsync()); Assert.Empty(await provider.PollAsync());
        test.Complete();
    }

    [Fact]
    public async Task Slipstream729ReceiverAtAnotherPathDoesNotGetTheHeldLevel()
    {
        var d = Slipstream2(); var other = Slipstream2("r2"); var steps = new List<HidReplayStep>();
        AddGood729(steps, d); AddZero729(steps, other); AddZero729(steps, d);
        var test = new Replay(steps); var provider = test.Provider();
        Assert.Single(await provider.PollAsync()); Assert.Empty(await provider.PollAsync()); Assert.Empty(await provider.PollAsync());
        test.Complete();
    }

    // The cable rules are unchanged by a hold. The VANGUARD 96's cable appearing as the receiver gives the zero answer
    // right after a level is the handoff (the reporter's single keyboard): the cable takes the receiver's icon, live,
    // exactly as without the hold, and the held level is not shown beside it. Only this replaces the held level: the
    // cable's reading is newer, so the held level is forgotten, and after unplugging a zero answer shows nothing.
    [Fact]
    public async Task Slipstream729HeldReceiverDoesNotChangeTheCableHandoff()
    {
        var d = Slipstream2(); var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        AddGood729(steps, d); AddZero729(steps, d, cable); AddCable729(steps, cable, 520); AddZero729(steps, d);
        var test = new Replay(steps); var provider = test.Provider();
        await provider.PollAsync();
        var folded = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", Vanguard, "keyboard", (int?)52, true, false, true, true, "USB cable"), Shape(folded));
        Assert.Contains("  battery: answered 0 (byte 1 = 0f), not a level; not kept: the cable took the receiver's icon, and its reading is newer", provider.Diagnostics);
        Assert.Empty(await provider.PollAsync());
        test.Complete();
    }

    // #956 review: a cable that appears polls after the receiver's last level (the receiver greyed meanwhile) keeps its
    // own icon, as before, but nothing says it is the receiver's keyboard: the product id names the model, so it can be
    // a second one. The receiver's greyed 63 % stays next to it, and stays after the cable is unplugged.
    [Fact]
    public async Task Slipstream729LateCableKeepsItsOwnIconAndTheHeldLevelStays()
    {
        var d = Slipstream2(); var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        AddGood729(steps, d); AddZero729(steps, d); AddZero729(steps, d); AddZero729(steps, d, cable); AddCable729(steps, cable, 520); AddZero729(steps, d);
        var test = new Replay(steps); var provider = test.Provider();
        await provider.PollAsync();
        Assert.Equal((int?)63, Assert.Single(await provider.PollAsync()).Level); Assert.Equal((int?)63, Assert.Single(await provider.PollAsync()).Level);
        var both = (await provider.PollAsync()).OrderBy(s => s.Key, StringComparer.Ordinal).ToArray();
        Assert.Equal([("corsair:2b0f", Vanguard, "keyboard", (int?)52, true, false, true, true, "USB cable"),
            ("corsair:2b1b", Vanguard, "keyboard", (int?)63, false, true, false, false, "2.4 GHz receiver")], both.Select(Shape));
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", Vanguard, "keyboard", (int?)63, false, true, false, false, "2.4 GHz receiver"), Shape(held));
        test.Complete();
    }

    // #956 review: a cable whose first answer hasn't come yet has no decided identity, so it doesn't touch the held level
    // (greyed 63 %, no cable row). When it does answer in the next poll and that answer completes the handoff (the
    // receiver named this model one poll before the cable appeared, is still silent, no other cable), the cable takes
    // the receiver's icon and only then replaces the held level, which is forgotten: unplugged, nothing is shown.
    [Fact]
    public async Task Slipstream729CableNotAnsweringYetLeavesTheHeldLevelUntilItsHandoff()
    {
        var d = Slipstream2(); var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        AddGood729(steps, d);
        AddZero729(steps, d, cable); steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, []); steps.Add(Close("cable"));
        AddZero729(steps, d, cable); AddCable729(steps, cable, 520);
        AddZero729(steps, d);
        var test = new Replay(steps); var provider = test.Provider();
        await provider.PollAsync();
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", Vanguard, "keyboard", (int?)63, false, true, false, false, "2.4 GHz receiver"), Shape(held));
        var folded = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", Vanguard, "keyboard", (int?)52, true, false, true, true, "USB cable"), Shape(folded));
        Assert.Empty(await provider.PollAsync());
        test.Complete();
    }
}
