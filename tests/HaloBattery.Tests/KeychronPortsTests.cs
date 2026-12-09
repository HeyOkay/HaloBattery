using HaloBattery.Core.Providers.Vendors;
using static HaloBattery.Tests.BhPortTransport;

namespace HaloBattery.Tests;

// tests/test_keychron_ports.py (Python #575: Keychron 4K / 1K / keyboard additions) plus
// provider-level checks of the new read-only exchanges.
public sealed class KeychronPortsTests
{
    private static byte[] FourKReply(int level, bool charging = false)
    { var b = new byte[64]; b[0] = 0x41; b[3] = 0x01; b[5] = (byte)(charging ? 1 : 0); b[6] = (byte)level; return b; }

    private static byte[] LegacyReply(int level, bool charging = false, int mouse = 0xd032)
    {
        var b = new byte[1001]; b[0] = 0x51; b[1] = 0x06; b[2] = 0x01; b[4] = 0x34; b[5] = 0x34;
        b[6] = (byte)(mouse & 0xff); b[7] = (byte)(mouse >> 8); b[11] = (byte)level; b[12] = (byte)(charging ? 1 : 0);
        return b;
    }

    [Fact]
    public void Parses4k()
    {
        Assert.Equal((77, true), KeychronProvider.Parse4k(FourKReply(77, true)));
        Assert.Equal((50, false), KeychronProvider.Parse4k([0x00, .. FourKReply(50)]));
    }

    [Fact]
    public void ParsesLegacy()
    {
        Assert.Equal((0xd032, 64, true), KeychronProvider.ParseLegacy(LegacyReply(64, true)));
        Assert.Equal((0xd03f, 30, false), KeychronProvider.ParseLegacy(LegacyReply(30, false, 0xd03f)));
    }

    [Fact]
    public void ParsesRawKeyboardA4()
    {
        Assert.Equal((80, true), KeychronProvider.ParseRawKeyboard([0x00, 0xa4, 80, 0, 0, 1], 0x0a50));
        Assert.Equal((80, false), KeychronProvider.ParseRawKeyboard([0x00, 0xa4, 80, 0, 0, 2], 0x0a50));
    }

    [Fact]
    public void ParsesRawKeyboardA7() =>
        Assert.Equal((66, true), KeychronProvider.ParseRawKeyboard([0x00, 0xa7, 0x31, 66, 1], 0x1260));

    [Fact]
    public void ReadsReceiverSlot()
    {
        byte[] slots = [0x00, 0xb2, 1, 0x34, 0x34, 0x50, 0x0a, 1, 0, 0];
        Assert.Equal(0x0a50, KeychronProvider.SlotPid(slots, new HashSet<int> { 0x0a50 }));
        Assert.Null(KeychronProvider.SlotPid(slots, new HashSet<int> { 0x1260 }));
    }

    [Fact]
    public void FourKRequestChecksum()
    {
        var request = KeychronProvider.Make4kRequest(0x41);
        Assert.Equal(0x00, request[0]);
        Assert.Equal((byte)((0xa1 - request[1..64].Sum(b => b)) & 0xff), request[64]);
        Assert.Equal(new byte[] { 0x00, 0x41, 0x00, 0x81, 0x01 }, request[..5]);
    }

    [Fact]
    public void ParsersRefuseOutOfRangeAndForeignReplies()
    {
        Assert.Null(KeychronProvider.Parse4k(FourKReply(0)));
        Assert.Null(KeychronProvider.Parse4k(FourKReply(101)));
        Assert.Null(KeychronProvider.Parse4k(FourKReply(50)[..12]));
        Assert.Equal((100, false), KeychronProvider.Parse4k(FourKReply(100)));
        Assert.Null(KeychronProvider.ParseLegacy(LegacyReply(101)));
        var foreign = LegacyReply(50); foreign[4] = 0x35;
        Assert.Null(KeychronProvider.ParseLegacy(foreign));
        Assert.Equal((0xd032, 0, false), KeychronProvider.ParseLegacy(LegacyReply(0)));
        Assert.Null(KeychronProvider.ParseRawKeyboard([0xa4, 101, 0, 0, 1], 0x0a50));
        Assert.Null(KeychronProvider.ParseRawKeyboard([0xa4, 50, 0, 0], 0x0a50));
        Assert.Null(KeychronProvider.ParseRawKeyboard([0xa7, 0x31, 101, 1], 0x1260));
        Assert.Null(KeychronProvider.ParseRawKeyboard([0xa4, 50, 0, 0, 1], 0x1260));
        Assert.Null(KeychronProvider.SlotPid([0xb2, 1, 0x34, 0x34, 0x50, 0x0a, 0], new HashSet<int> { 0x0a50 }));   // slot not connected
        Assert.Null(KeychronProvider.SlotPid([0xb2, 1, 0x34, 0x34, 0x50, 0x0a], new HashSet<int> { 0x0a50 }));      // truncated slot
    }

    [Fact]
    public void NamesFollowTheSource()
    {
        Assert.Equal("Keychron Q6 Ultra 8K", KeychronProvider.KeyboardName(0x1260));
        Assert.Equal("Keychron K5 Max", KeychronProvider.KeyboardName(0x0a50));
        Assert.Equal("Keychron M6", KeychronProvider.LegacyName(0xd03f));
        Assert.Equal("Keychron mouse", KeychronProvider.LegacyName(0xd099));
        Assert.Equal("Keychron Link-KM mouse", KeychronProvider.Pids[0xd029]);
    }

    private static KeychronProvider Provider(BhPortTransport t) => new(t, t.Clock, nativeWriteErrorsAsNegative: false, monotonicSeconds: t.Clock.Monotonic);

    [Fact]
    public async Task FourKReceiverReadsHandshakeThenBattery()
    {
        var info = Info(0x3434, KeychronProvider.FourK, "4k", 0xff0a, 0x0001, 2);
        var t = new BhPortTransport(info);
        byte[] hello = new byte[64]; hello[0] = 0x01; hello[3] = 0x01; hello[6] = 0x38; hello[7] = 0xd0;
        var dev = t.Device("4k", [hello]).Then(FourKReply(61, true));
        var found = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(($"keychron:d038:{KeychronProvider.Identity(info)}", "Keychron 4K mouse", 61, true, "mouse"), (found.Key, found.Name, found.Level!.Value, found.Charging, found.Kind));
        Assert.Equal(new[] { KeychronProvider.Make4kRequest(0x01), KeychronProvider.Make4kRequest(0x41) }, dev.Writes);
    }

    [Theory]
    [InlineData(0x34, 0x34)] [InlineData(0x2d, 0x36)]
    public async Task FourKReceiverAnsweringAs8kIsNotAskedForBattery(byte low, byte high)
    {
        var t = new BhPortTransport(Info(0x3434, KeychronProvider.FourK, "4k", 0xff0a, 0x0001, 2));
        byte[] hello = new byte[64]; hello[0] = 0x01; hello[3] = 0x01; hello[6] = low; hello[7] = high;
        var dev = t.Device("4k", [hello]).Then(FourKReply(61, true));
        var provider = Provider(t);
        Assert.Empty(await provider.PollAsync());
        Assert.Single(dev.Writes);
        Assert.Contains("  [4K] receiver answered as 8K; not the 4K layout", provider.Diagnostics);
    }

    [Fact]
    public async Task OneKReceiverReadsMouseByFeatureAndKeyboardBySlots()
    {
        var t = new BhPortTransport(
            Info(0x3434, 0xd030, "mouse", 0x008c, 0x0001, 1),
            Info(0x3434, 0xd030, "raw", 0xff60, 0x0061, 2));
        var mouse = t.Device("mouse", featureReplies: [LegacyReply(64, true, 0xd03f)]);
        var raw = t.Device("raw", [[0x00, 0xb2, 1, 0x34, 0x34, 0x51, 0x0a, 1, 0, 0]]).Then([0x00, 0xa4, 45, 0, 0, 0]);
        var found = await Provider(t).PollAsync();
        Assert.Equal(new[] { "keychron:d030:d03f", "keychron-kb:0a51" }, found.Select(s => s.Key));
        Assert.Equal(("Keychron M6", 64, true, "mouse"), (found[0].Name, found[0].Level!.Value, found[0].Charging, found[0].Kind));
        Assert.Equal(("Keychron K5 Max", 45, false, "keyboard"), (found[1].Name, found[1].Level!.Value, found[1].Charging, found[1].Kind));
        Assert.Equal(new byte[] { 0x51, 0x06 }, Assert.Single(mouse.Features));
        Assert.Equal((0x51, 1001), mouse.FeatureGets[0]);
        Assert.Equal(new[] { 0.04 }, t.Clock.Delays);
        Assert.Equal(2, raw.Writes.Count);
        Assert.All(raw.Writes, w => Assert.Equal(33, w.Length));
        Assert.Equal(new byte[] { 0x00, 0xb2, 0x00 }, raw.Writes[0][..3]);
        Assert.Equal(new byte[] { 0x00, 0xa4, 0x00 }, raw.Writes[1][..3]);
    }

    [Fact]
    public async Task SilentLegacyFeatureTriesFiveTimesAtBothLengths()
    {
        var t = new BhPortTransport(Info(0x3434, 0xd031, "mouse", 0x008c, 0x0002, 1));
        var mouse = t.Device("mouse");
        var provider = Provider(t);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(Enumerable.Repeat(new[] { (0x51, 1001), (0x51, 65) }, 5).SelectMany(x => x), mouse.FeatureGets.Select(g => ((int)g.ReportId, g.Length)));
        Assert.Contains("  [1K] no 51/06 reply", provider.Diagnostics);
    }

    [Fact]
    public async Task CabledK5MaxRetriesA4OnceAndQ6UsesA731()
    {
        var t = new BhPortTransport(
            Info(0x3434, 0x0a50, "k5", 0xff60, 0x0061, 1),
            Info(0x3434, 0x1260, "q6", 0xff60, 0x0061, 1));
        var k5 = t.Device("k5", [[0x00, 0x11], [0x00, 0x22], [0x00, 0x33], [0x00, 0x44]]).Then([0x00, 0xa4, 80, 0, 0, 1]);
        var q6 = t.Device("q6", [[0x00, 0xa7, 0x31, 66, 1]]);
        var found = await Provider(t).PollAsync();
        Assert.Equal(new[] { "keychron-kb:0a50", "keychron-kb:1260" }, found.Select(s => s.Key));
        Assert.Equal((80, true), (found[0].Level!.Value, found[0].Charging));
        Assert.Equal(("Keychron Q6 Ultra 8K", 66, true), (found[1].Name, found[1].Level!.Value, found[1].Charging));
        Assert.Equal(2, k5.Writes.Count);
        Assert.Equal(new byte[] { 0x00, 0xa7, 0x31, 0x00 }, Assert.Single(q6.Writes)[..4]);
    }

    [Fact]
    public async Task UltraLinkRawCollectionNeedsKeychronProductAndDeduplicatesKeyboard()
    {
        var t = new BhPortTransport(
            Info(0x3434, 0xd028, "ultra", 0xff60, 0x0061, 1, "Keychron Ultra-Link 8K"),
            Info(0x3434, 0x1260, "q6", 0xff60, 0x0061, 1));
        t.Device("ultra", [[0x00, 0xb2, 2, 0x34, 0x34, 0x50, 0x0a, 0, 0x34, 0x34, 0x60, 0x12, 1, 0]]).Then([0x00, 0xa7, 0x31, 70, 0]);
        var q6 = t.Device("q6", [[0x00, 0xa7, 0x31, 71, 0]]);
        var found = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(("keychron-kb:1260", 70), (found.Key, found.Level!.Value));
        Assert.Single(q6.Writes);   // the cable is still asked; the receiver's reading wins the key
        var other = new BhPortTransport(Info(0x3434, 0xd028, "ultra", 0xff60, 0x0061, 1, "VIA receiver"));
        Assert.Empty(await Provider(other).PollAsync());
        Assert.Empty(other.Opened);
    }
}
