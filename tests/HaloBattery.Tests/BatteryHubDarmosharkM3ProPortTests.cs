using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.MouseActivityWire;

namespace HaloBattery.Tests;

// Darmoshark M3 PRO from BatteryHub 1.1.4 src/drivers/darmoshark.cpp PollDarmosharkNrf / NrfReadBattery
// (krisgfx9/Wireless-Device-Battery-Monitor @ 1f964ae1, GPL-3.0; protocol reference only). Layout:
// the 65-byte FF0A:0001 vendor collection of receivers 1915:0725 / 0734 and of the cable 1915:072D.
// Replies are built from BatteryHub's parser: [op][00][8C][01][00][charging][percent] ... and, on a
// receiver, the 0xA1 frame sum in byte 63.
public sealed class BatteryHubDarmosharkM3ProPortTests
{
    private static HidDeviceInfo M3(int pid, string path) => Info(0x1915, pid, path, 0xff0a, 1, 2);
    private static byte[] Reply(byte level, byte charging, bool wired)
    {
        var r = new byte[64]; r[0] = wired ? (byte)0x01 : (byte)0x41; r[2] = 0x8c; r[3] = 1; r[5] = charging; r[6] = level;
        if (!wired) r[63] = (byte)DarmosharkProvider.Checksum(r); return r;
    }
    private static void Ask(List<HidReplayStep> s, HidDeviceInfo d, byte[]? reply, bool wired)
    {
        s.Add(Open(d, d.ProductId.ToString("x4"))); s.Add(Write(DarmQuery(!wired), id: d.ProductId.ToString("x4")));
        if (reply is not null) s.Add(Read(reply, 100, d.ProductId.ToString("x4")));
        else for (int i = 0; i < 6; i++) s.Add(Read(null, 100, d.ProductId.ToString("x4")));
        s.Add(Close(d.ProductId.ToString("x4")));
    }
    private static MouseActivityTransport Transport(List<HidReplayStep> s) => new(s) { AdvanceReadTime = true };

    [Theory]
    [InlineData(0x0725)] [InlineData(0x0734)]
    public async Task ReceiverAnswersTheChecksummedQueryOnItsVendorCollectionOnly(int pid)
    {
        var vendor = M3(pid, "vendor"); var mouse = Info(0x1915, pid, "mouse", 0x0001, 2, 0);
        var s = new List<HidReplayStep> { Enum(0x1915, mouse, vendor) }; Ask(s, vendor, Reply(58, 0, false), false);
        var t = Transport(s); var r = Assert.Single(await new DarmosharkProvider(t, t.Clock).PollAsync()); t.Complete();
        Assert.Equal(("darmoshark:m3pro", "Darmoshark M3 PRO", (int?)58, false, true, true), (r.Key, r.Name, r.Level, r.Charging, r.ChargingKnown, r.Online));
    }

    [Fact]
    public async Task CableIsAskedFirstWithOpcodeOneAndItsReceiversAreNotAsked()
    {
        var cable = M3(0x072d, "cable"); var receiver = M3(0x0725, "receiver");
        var s = new List<HidReplayStep> { Enum(0x1915, receiver, cable) }; Ask(s, cable, Reply(61, 1, true), true);
        var t = Transport(s); var r = Assert.Single(await new DarmosharkProvider(t, t.Clock).PollAsync()); t.Complete();
        Assert.Equal(("darmoshark:m3pro", (int?)61, true), (r.Key, r.Level, r.Charging));
    }

    [Theory]
    [InlineData(false, 63, true)]   // receiver reply with a wrong frame sum
    [InlineData(true, 0, false)]    // a zero level on the cable
    [InlineData(false, 101, false)] // out of range
    public async Task InvalidRepliesAreSkippedUntilTheDeadline(bool wired, int level, bool breakSum)
    {
        var d = M3(wired ? 0x072d : 0x0734, "d"); var reply = Reply((byte)level, 0, wired); if (breakSum) reply[63] ^= 0xff;
        var s = new List<HidReplayStep> { Enum(0x1915, d), Open(d, "x"), Write(DarmQuery(!wired), id: "x") };
        s.Add(Read(reply, 100, "x")); for (int i = 0; i < 5; i++) s.Add(Read(null, 100, "x")); s.Add(Close("x"));
        var t = Transport(s); var p = new DarmosharkProvider(t, t.Clock); Assert.Empty(await p.PollAsync()); t.Complete();
        Assert.Contains("  no power reply", p.Diagnostics);
    }

    [Fact]
    public async Task SilentMouseKeepsItsLastLevelGreyForAtMostThreeHundredSecondsWhileTheReceiverIsPlugged()
    {
        var d = M3(0x0725, "r"); var s = new List<HidReplayStep> { Enum(0x1915, d) }; Ask(s, d, Reply(44, 0, false), false);
        s.Add(Enum(0x1915, d)); Ask(s, d, null, false); s.Add(Enum(0x1915, d)); Ask(s, d, null, false);
        var t = Transport(s); var p = new DarmosharkProvider(t, t.Clock);
        Assert.Equal(44, Assert.Single(await p.PollAsync()).Level); long at = t.Clock.Milliseconds;
        var grey = Assert.Single(await p.PollAsync()); Assert.Equal((44, false, true, false), (grey.Level.GetValueOrDefault(), grey.Online, grey.Asleep, grey.Charging));
        t.Clock.Milliseconds = at + 300_000; Assert.Empty(await p.PollAsync()); t.Complete();
    }

    [Fact]
    public void ParserFollowsBatteryHubsChecks()
    {
        Assert.Equal((70, true), DarmosharkProvider.ParseM3Pro(Reply(70, 2, false), false));
        Assert.Null(DarmosharkProvider.ParseM3Pro(Reply(70, 0, false), true));   // receiver opcode on the cable
        Assert.Null(DarmosharkProvider.ParseM3Pro(Reply(70, 0, true), false));   // cable opcode on a receiver
        var other = Reply(70, 0, false); other[2] = 0x8e; other[63] = (byte)DarmosharkProvider.Checksum(other); Assert.Null(DarmosharkProvider.ParseM3Pro(other, false));
        Assert.Null(DarmosharkProvider.ParseM3Pro(Reply(70, 0, false)[..63], false));
    }
}
