using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.AsusTestWire;

namespace HaloBattery.Tests;

/// <summary>ASUS ids from qu1ncky/BatteryTray src/providers/devices/asus.rs @0d0cb99 (MIT, facts only):
/// mice whose control collection is on another interface than 0 (MD200, ProArt MD301, Gladius II
/// Wireless, Strix Carry) and the ROG keyboards on their own dongle or cable (ROG Azoth 0B05:1A83
/// and 0B05:1A85 confirmed on hardware; the rest remain Unverified).</summary>
public sealed class BatteryTrayAsusPortTests
{
    private static byte[] Reply(params byte[] head) { var r = new byte[64]; head.CopyTo(r, 0); return r; }

    [Theory]
    [InlineData(0x1a24, 2, 57, false, "asus:asus-md200", "ASUS MD200", 57, "")]
    [InlineData(0x1cd3, 3, 80, true, "asus:asus-proart-mouse-md301", "ASUS ProArt Mouse MD301", 80, "")]
    [InlineData(0x1cd5, 3, 41, false, "asus:asus-proart-mouse-md301", "ASUS ProArt Mouse MD301", 41, "")]
    [InlineData(0x18a0, 2, 3, false, "asus:rog-gladius-ii-wireless", "ROG Gladius II Wireless", 75, "about 75%")]
    public async Task MouseOnItsOwnInterfaceIsAskedAndInterfaceZeroIsNot(int pid, int iface, int raw, bool charging, string key, string name, int level, string approx)
    {
        var wrong = Info(pid, 0, 0xff01, path: "if0-vendor"); var pointer = Info(pid, iface, 0x0001, 2, "pointer");
        var right = Info(pid, iface, 0xff01, path: "control");
        var steps = new List<HidReplayStep> { Enumerate(wrong, pointer, right) };
        Ask(steps, right, Packet(65, 0, 0x12, 7), Mouse((byte)raw, charging));
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal((key, name, (int?)level, charging, approx, "mouse"), (status.Key, status.Name, status.Level, status.Charging, status.Approx, status.Kind));
        test.Complete();
    }

    [Fact]
    public async Task StrixCarryReadsQuartersAtByteSixAndNeverCharges()
    {
        var right = Info(0x18b4, 1, 0xff01, path: "control");
        // 12 07 echo, 99 where the other mice keep the level, 2 quarters at byte 6, byte 9 set
        var reply = Reply(0x12, 7, 0, 0, 99, 0, 2, 0, 0, 1);
        var steps = new List<HidReplayStep> { Enumerate(Info(0x18b4, 0, 0xff01, path: "if0"), right) };
        Ask(steps, right, Packet(65, 0, 0x12, 7), reply);
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(("asus:rog-strix-carry", "ROG Strix Carry", (int?)50, false, "about 50%"), (status.Key, status.Name, status.Level, status.Charging, status.Approx));
        test.Complete();
        Assert.Null(AsusProvider.ParseReply(Reply(0x12, 7, 0, 0, 2, 0, 5), 25, AsusProvider.StrixCarryLevelAt, true));
        Assert.Equal(2 * 25, AsusProvider.ParseReply(Reply(0x12, 7, 0, 0, 0, 0, 2, 0, 0, 1), 25, 6, true)?.Level);
        // the other quarter mice keep byte 4 and byte 9
        var keris = AsusProvider.ParseReply(Reply(0x12, 7, 0, 0, 2, 0, 4, 0, 0, 1), 25);
        Assert.Equal((50, true), (keris?.Level, keris?.Charging));
    }

    [Theory]
    // Azoth on its cable: OpenAzoth layout, 77 % at byte 5, charging byte 8 = 1
    [InlineData(0x1a83, "ROG Azoth", new byte[] { 0x12, 1, 0, 0, 0, 0x4d, 2, 0, 1, 0x14 }, 77, true)]
    // Azoth on its standalone 2.4 GHz dongle (hardware capture): 96 % at byte 5, not charging
    [InlineData(0x1a85, "ROG Azoth", new byte[] { 0x12, 1, 0, 0, 0, 0x60, 2, 1, 0, 0x14, 0x60, 0xcb, 0x10 }, 96, false)]
    [InlineData(0x1b3f, "ROG Azoth Extreme", new byte[] { 0x12, 1, 0, 0, 0, 0x30, 2, 0, 0, 0x14 }, 48, false)]
    [InlineData(0x1cef, "ROG Azoth Extreme SE", new byte[] { 0x12, 1, 0, 0, 0, 0x30, 2, 0, 0, 0x14 }, 48, false)]
    [InlineData(0x1c24, "ROG Azoth X", new byte[] { 0x12, 1, 0, 0, 0, 0x64, 2, 0, 1, 0x14 }, 100, true)]
    [InlineData(0x1aae, "ROG Strix Scope II 96 Wireless", new byte[] { 0x12, 1, 0, 0, 0, 0x21, 2, 0, 0, 0x14 }, 33, false)]
    [InlineData(0x1b78, "ROG Strix Scope II 96 RX Wireless", new byte[] { 0x12, 1, 0, 0, 0, 0x21, 2, 0, 2, 0x14 }, 33, false)]
    // Falchion RX Low Profile on its cable (rogctl's capture): 52 % at byte 10, charging
    [InlineData(0x1b04, "ROG Falchion RX Low Profile", new byte[] { 0x12, 1, 0, 0, 0, 0x34, 2, 1, 1, 0x14, 0x34, 0x84, 0x0f }, 52, true)]
    // the first Falchion: a 7-of-10 gauge at byte 5, 70 % at byte 10
    [InlineData(0x193e, "ROG Falchion", new byte[] { 0x12, 1, 0, 0, 0, 7, 2, 1, 0, 0x14, 0x46 }, 70, false)]
    [InlineData(0x193c, "ROG Falchion", new byte[] { 0x12, 1, 0, 0, 0, 7, 2, 1, 1, 0x14, 0x46 }, 70, true)]
    public async Task KeyboardOnItsOwnDongleOrCableIsReadOnItsVendorCollection(int pid, string name, byte[] head, int level, bool charging)
    {
        var keys = Info(pid, 0, 0x0001, 6, "keys"); var other = Info(pid, 1, 0xff00, 2, "ff00-2"); var control = Info(pid, 1, 0xff00, 1, "control");
        var steps = new List<HidReplayStep> { Enumerate(keys, other, control) };
        Ask(steps, control, Packet(65, 0, 0x12, 1), Reply(head));
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync());
        string key = "asus:" + name.ToLowerInvariant().Replace(' ', '-');
        Assert.Equal((key, name, (int?)level, charging, "keyboard"), (status.Key, status.Name, status.Level, status.Charging, status.Kind));
        test.Complete();
    }

    [Fact]
    public void FalchionLevelByteIsTenAndOthersFive()
    {
        Assert.Equal(10, AsusProvider.DirectKeyboardLevelAt(0x193e));
        Assert.Equal(10, AsusProvider.DirectKeyboardLevelAt(0x193c));
        Assert.Equal(10, AsusProvider.DirectKeyboardLevelAt(0x1b04));
        Assert.Equal(5, AsusProvider.DirectKeyboardLevelAt(0x1a83));
        Assert.Equal(5, AsusProvider.DirectKeyboardLevelAt(0x1a85));
        Assert.Equal(5, AsusProvider.DirectKeyboardLevelAt(0x1a07));
        // a reply that ends before byte 10 or holds more than 100 there is no reading
        Assert.Null(AsusProvider.ParseDirectKeyboard(new byte[] { 0x12, 1, 0, 0, 0, 7, 2, 1, 0, 0x14 }, 10));
        Assert.Null(AsusProvider.ParseDirectKeyboard(Reply(0x12, 1, 0, 0, 0, 7, 2, 1, 0, 0x14, 101), 10));
        Assert.Equal(7, AsusProvider.ParseDirectKeyboard(Reply(0x12, 1, 0, 0, 0, 7, 2, 1, 0, 0x14, 0x46))?.Level); // default stays byte 5
    }

    [Fact]
    public async Task AzothOnItsCableAndOnTheOmniReceiverKeepsOneIconAndAsksBoth()
    {
        // The cable id names the model as the OMNI pair list does: one key, both asked, charging wins.
        var cable = Info(0x1a83, 1, 0xff00, 1, @"\\?\hid#vid_0b05&pid_1a83&mi_01#cable#{guid}");
        var pairs = Receiver("a", 0xff02); var keyboard = Receiver("a", 0xff00);
        var steps = new List<HidReplayStep> { Enumerate(cable, pairs, keyboard) };
        Ask(steps, cable, Packet(65, 0, 0x12, 1), Reply(0x12, 1, 0, 0, 0, 0x40, 2, 0, 1, 0x14), "cable");
        Ask(steps, pairs, Packet(64, 1, 0xa0, 0, 0), Pairs(0x1a85), "pairs");
        Ask(steps, keyboard, Packet(64, 2, 0x12, 1), Keyboard(0x3c), "kbd");
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(("asus:rog-azoth", 64, true), (status.Key, status.Level, status.Charging));
        test.Complete();
    }

    [Fact]
    public async Task AzothOnItsStandaloneDongleAndCableKeepsOneIconAndChargingWins()
    {
        var dongle = Info(0x1a85, 1, 0xff00, 1, @"\\?\hid#vid_0b05&pid_1a85&mi_01#dongle#{guid}");
        var cable = Info(0x1a83, 1, 0xff00, 1, @"\\?\hid#vid_0b05&pid_1a83&mi_01#cable#{guid}");
        var steps = new List<HidReplayStep> { Enumerate(dongle, cable) };
        Ask(steps, dongle, Packet(65, 0, 0x12, 1), Reply(0x12, 1, 0, 0, 0, 0x60, 2, 1, 0, 0x14, 0x60, 0xcb, 0x10), "dongle");
        Ask(steps, cable, Packet(65, 0, 0x12, 1), Reply(0x12, 1, 0, 0, 0, 0x60, 2, 1, 1, 0x14, 0x60, 0xcb, 0x10), "cable");
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(("asus:rog-azoth", "ROG Azoth", (int?)96, true, "keyboard"),
            (status.Key, status.Name, status.Level, status.Charging, status.Kind));
        test.Complete();
    }

    [Fact]
    public async Task AzothStandaloneDongleHandlesAsleepAndBoundaryReplies()
    {
        var dongle = Info(0x1a85, 1, 0xff00, 1, @"\\?\hid#vid_0b05&pid_1a85&mi_01#dongle#{guid}");
        var asleep = new List<HidReplayStep> { Enumerate(dongle) };
        Ask(asleep, dongle, Packet(65, 0, 0x12, 1), Packet(64, 0xff, 0xaa), "asleep");
        var test = new AsusTestTransport(asleep);
        Assert.Empty(await test.Provider().PollAsync());
        Assert.Empty(test.Clock.Delays);
        test.Complete();

        Assert.Null(AsusProvider.ParseDirectKeyboard(new byte[] { 0x12, 1, 0, 0, 0, 0x60 }));
        Assert.Null(AsusProvider.ParseDirectKeyboard(Reply(0x12, 1, 0, 0, 0, 101, 2, 1, 0, 0x14)));
        var zero = AsusProvider.ParseDirectKeyboard(Reply(0x12, 1, 0, 0, 0, 0, 2, 1, 0, 0x14));
        Assert.Equal((0, false), (zero?.Level, zero?.Charging));
        var full = AsusProvider.ParseDirectKeyboard(Reply(0x12, 1, 0, 0, 0, 100, 2, 1, 1, 0x14));
        Assert.Equal((100, true), (full?.Level, full?.Charging));
    }
}
