using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;
using static HaloBattery.Tests.BhBatch456Hid;

namespace HaloBattery.Tests;

/// <summary>tests/test_bh_batch4.py: AKG N9 Hybrid, Alienware AW920H, AULA A7Pro and
/// PULSE Explore / PULSE Elite (Python #581 b90bf6b8 and b7e2e4f9).</summary>
public sealed class BhBatch4Tests
{
    // ---- AKG ----------------------------------------------------------------------------

    private static byte[] AkgReport(int level = 50)
    {
        var b = new byte[62];
        b[0] = 0x07; b[1] = 9; b[2] = 0x80;
        new byte[] { 0x05, 0x5d, 0x05, 0x00, 0xd6, 0x0c, 0x00, 0x00, (byte)level }.CopyTo(b, 3);
        return b;
    }

    private static HidDeviceInfo AkgInfo() => Info(AkgProvider.Vid, AkgProvider.Pid, 0xff13, 1, iface: 3, path: "a");
    private static AkgProvider Akg(BhBatch456Hid fake) => new(fake, fake.Clock, fake);

    [Fact]
    public void AkgFindLevelRespectsValidWindow()
    {
        Assert.Equal(50, AkgProvider.FindLevel(AkgReport(50)));
        var stale = AkgReport(99);
        stale[1] = 0;  // valid window no longer covers the old frame
        Assert.Null(AkgProvider.FindLevel(stale));
    }

    [Fact]
    public async Task AkgPoll()
    {
        var fake = new BhBatch456Hid([AkgInfo()], inputs: [AkgReport(61)]);
        var found = await Akg(fake).PollAsync();
        Assert.Equal((61, false), (found[0].Level!.Value, found[0].ChargingKnown));
        Assert.Equal(("akg:20d9", "AKG N9 Hybrid", "headset", "akg"), (found[0].Key, found[0].Name, found[0].Kind, found[0].Source));
        Assert.Equal(AkgProvider.MakeRequest(), Assert.Single(fake.Sent));
        Assert.Equal(new byte[] { 0x06, 0x07, 0x80, 0x05, 0x5a, 0x03, 0x00, 0xd6, 0x0c, 0x00 }, fake.Sent[0][..10]);
        Assert.Equal(62, fake.Sent[0].Length);
        Assert.Equal(0, fake.OpenHandles);
    }

    [Fact]
    public async Task AkgReadErrorIsRetriedUntilTheReplyArrives()
    {
        var fake = new BhBatch456Hid([AkgInfo()], inputs: [new IOException("not ready"), new IOException("not ready"), AkgReport(42)]);
        var provider = Akg(fake);
        var found = await provider.PollAsync();
        Assert.Equal(42, found[0].Level);
        Assert.Single(provider.Diagnostics, line => line.StartsWith("  read:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AkgRepeatedReportsAreLoggedOnce()
    {
        var idle = new byte[62]; idle[0] = 0x07; idle[2] = 0x80;
        var fake = new BhBatch456Hid([AkgInfo()], inputs: Enumerable.Repeat<object>(idle, 5));
        var provider = Akg(fake);
        Assert.Empty(await provider.PollAsync());
        Assert.Single(provider.Diagnostics, line => line.StartsWith("  report:", StringComparison.Ordinal));
        Assert.Equal("  no battery frame", provider.Diagnostics[^1]);
    }

    [Fact]
    public async Task AkgKnownWrongReportLengthIsNotOpened()
    {
        var fake = new BhBatch456Hid([AkgInfo()], inputs: [AkgReport(61)]);
        var provider = new AkgProvider(fake, fake.Clock, fake, new BhBatch456Caps(new(64, 62, 0)));
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(0, fake.Opens);
    }

    private sealed class ThrowingCaps : HaloBattery.Core.Providers.Generic.IGenericHidReportCaps
    {
        public int Calls;
        public HidReportLengths? Get(byte[] path) { Calls++; throw new IOException("caps lookup failed"); }
    }

    [Fact]
    public async Task AkgFailedCapsLookupIsUnknownNotAPollFailure()
    {
        var fake = new BhBatch456Hid([AkgInfo()], inputs: [AkgReport(61)]);
        var caps = new ThrowingCaps();
        var found = await new AkgProvider(fake, fake.Clock, fake, caps).PollAsync();
        Assert.Equal(61, Assert.Single(found).Level);
        Assert.Equal(1, caps.Calls);
    }

    // ---- Alienware AW920H -------------------------------------------------------------------

    private static byte[] AlienwareReply(int level = 95, bool charging = false)
    {
        var b = new byte[62];
        new byte[] { 0x07, 0xc0, 0x0a, 0x09 }.CopyTo(b, 0);
        b[4] = 0; b[5] = 1; b[6] = (byte)level; b[7] = (byte)(charging ? 1 : 0);
        b[8] = 0; b[9] = 0x1c; b[10] = 0x10; b[11] = (byte)level; b[12] = 0x02;
        int check = 0;
        for (int i = 3; i < 13; i++) check ^= b[i];
        b[13] = (byte)check;
        return b;
    }

    private static HidDeviceInfo AlienwareInfo() => Info(AlienwareAw920hProvider.Vid, AlienwareAw920hProvider.Pid, 0xff13, 1, iface: 5, path: "w");

    [Fact]
    public void AlienwareParse()
    {
        Assert.Equal((95, false), AlienwareAw920hProvider.ParseReply(AlienwareReply(95)));
        Assert.Equal((80, true), AlienwareAw920hProvider.ParseReply(AlienwareReply(80, true)));
        var bad = AlienwareReply(95);
        bad[13] ^= 0xff;
        Assert.Null(AlienwareAw920hProvider.ParseReply(bad));
        // a reply without its report id is read with 07 put back in front
        Assert.Equal((95, false), AlienwareAw920hProvider.ParseReply(AlienwareReply(95)[1..]));
    }

    [Fact]
    public async Task AlienwarePoll()
    {
        var fake = new BhBatch456Hid([AlienwareInfo()], replies: [AlienwareReply(88, true)]);
        var found = await new AlienwareAw920hProvider(fake, fake.Clock, fake).PollAsync();
        Assert.Equal((88, true), (found[0].Level!.Value, found[0].Charging));
        Assert.Equal(("alienware:a515", "alienware", "headset", true), (found[0].Key, found[0].Source, found[0].Kind, found[0].Online));
        Assert.Equal(new byte[] { 0x06, 0xc0, 0x0a }, Assert.Single(fake.Sent)[..3]);
    }

    [Fact]
    public async Task AlienwareSilentHeadsetKeepsLastReadingThenDrops()
    {
        var fake = new BhBatch456Hid([AlienwareInfo()], replies: [AlienwareReply(70, true)]);
        var provider = new AlienwareAw920hProvider(fake, fake.Clock, fake);
        var fresh = await provider.PollAsync();
        Assert.False(fresh[0].PollingStale);
        fake.Clock.Seconds += 30;
        var held = await provider.PollAsync();
        Assert.Equal((70, true), (held[0].Level!.Value, held[0].PollingStale));
        Assert.Equal((false, false), (held[0].Charging, held[0].ChargingKnown));
        Assert.False(held[0].Online);
        Assert.Equal(3, fake.Sent.Count - 1);  // a silent headset is asked three times
        fake.Clock.Seconds += AlienwareAw920hProvider.HoldSeconds;
        Assert.Empty(await provider.PollAsync());
    }

    // ---- AULA A7Pro ------------------------------------------------------------------------

    private static byte[] Aula(int level, int power) { var b = new byte[64]; b[0] = 0x55; b[1] = 0x65; b[2] = (byte)level; b[3] = (byte)power; return b; }
    private static HidDeviceInfo AulaInfo(string product = "AULA-A7Pro") => Info(AulaA7ProProvider.Vid, AulaA7ProProvider.Pid, 0xff90, 1, iface: 0, product: product, path: "u");
    private static async Task<IReadOnlyList<DeviceStatus>> RunAula(HidDeviceInfo info, params byte[][] replies)
    {
        var fake = new BhBatch456Hid([info], replies: replies);
        return await new AulaA7ProProvider(fake, fake.Clock).PollAsync();
    }

    [Fact]
    public void AulaParse()
    {
        Assert.Equal((80, 0), AulaA7ProProvider.ParseReply(Aula(80, 0)));
        Assert.Null(AulaA7ProProvider.ParseReply(Aula(101, 0)));
        Assert.Null(AulaA7ProProvider.ParseReply(Aula(80, 1)));
    }

    [Fact]
    public async Task AulaPoll()
    {
        var found = await RunAula(AulaInfo(), [], Aula(100, 0));
        Assert.Equal((100, false), (found[0].Level!.Value, found[0].Charging));
        Assert.True(AulaA7ProProvider.IsFull(100, 0));
        Assert.True(found[0].Full);   // Python: found[0].full
        Assert.Equal("", found[0].Approx);
        Assert.Equal(("aula:a7pro", "AULA A7Pro", "aula", "headset"), (found[0].Key, found[0].Name, found[0].Source, found[0].Kind));
    }

    [Fact]
    public async Task AulaCableBelowFullIsCharging()
    {
        var cable = await RunAula(AulaInfo(), [], Aula(80, 0));
        var battery = await RunAula(AulaInfo(), [], Aula(80, 2));
        Assert.True(cable[0].Charging);
        Assert.False(battery[0].Charging);
        Assert.False(AulaA7ProProvider.IsFull(80, 0) || AulaA7ProProvider.IsFull(80, 2));
        Assert.False(cable[0].Full || battery[0].Full);
        var fullOnBattery = await RunAula(AulaInfo(), [], Aula(100, 2));
        Assert.False(fullOnBattery[0].Charging);
        Assert.False(AulaA7ProProvider.IsFull(100, 2));
        Assert.False(fullOnBattery[0].Full);
    }

    [Fact]
    public async Task AulaA700IsNotClaimed()
    {
        var fake = new BhBatch456Hid([AulaInfo("AULA-A700")]);
        Assert.Empty(await new AulaA7ProProvider(fake, fake.Clock).PollAsync());
        Assert.Equal(0, fake.Opens);
    }

    [Fact]
    public async Task AulaProductIsTrimmedAndCaseFolded()
    {
        Assert.Equal(64, (await RunAula(AulaInfo("  aula-a7pro "), [], Aula(64, 2)))[0].Level);
    }

    // ---- PlayStation Link ------------------------------------------------------------------

    private static byte[] Reply(byte reportId, params byte[] payload)
    {
        var b = new byte[64];
        b[0] = reportId; payload.CopyTo(b, 1);
        return b;
    }
    private static byte[] Ascii(string text) => System.Text.Encoding.ASCII.GetBytes(text);
    private static HidDeviceInfo PsInfo() => Info(PsLinkProvider.Vid, PsLinkProvider.Pid, 0xff01, 0x20, iface: 3, path: "p");
    private static byte[] Status(byte levels) { var b = Reply(PsLinkProvider.StatusId); b[PsLinkProvider.LevelsAt] = levels; return b; }

    [Fact]
    public void PsLinkLevels()
    {
        Assert.Equal((93, 67), PsLinkProvider.ParseLevels(Status(0xae)));
        Assert.Equal(100, PsLinkProvider.NibbleToPercent(15));
        Assert.Equal("PULSE Explore", PsLinkProvider.AsciiName(Reply(PsLinkProvider.NameId, Ascii("PULSE Explore"))));
        // bytes after the terminator are leftovers, not part of the name
        Assert.Equal("PULSE Explore", PsLinkProvider.AsciiName(Reply(PsLinkProvider.NameId, Ascii("PULSE Explore\0xyz"))));
    }

    [Fact]
    public async Task PsLinkPoll()
    {
        var fake = new BhBatch456Hid([PsInfo()], features: [Reply(PsLinkProvider.LinkId, 1), Reply(PsLinkProvider.NameId, Ascii("PULSE Explore")), Status(0xae)]);
        var found = await new PsLinkProvider(fake).PollAsync();
        Assert.Equal((67, false), (found[0].Level!.Value, found[0].ChargingKnown));
        Assert.Equal("", found[0].Approx);
        Assert.Equal(("pslink:0ecc", "PULSE Explore", "pslink", "headset"), (found[0].Key, found[0].Name, found[0].Source, found[0].Kind));
        Assert.False(fake.Written);
    }

    [Fact]
    public async Task PsLinkPollNameWithTrailingBytes()
    {
        var fake = new BhBatch456Hid([PsInfo()], features: [Reply(PsLinkProvider.LinkId, 1), Reply(PsLinkProvider.NameId, Ascii("PULSE Explore\0\u0001Q7")), Status(0xff)]);
        var found = await new PsLinkProvider(fake).PollAsync();
        Assert.Equal(100, found[0].Level);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(9, 60)]
    [InlineData(15, 100)]
    [InlineData(16, null)]
    [InlineData(255, null)]
    public void PsLinkEliteLevelIsBounded(int raw, int? level)
    {
        Assert.Equal(level, PsLinkProvider.ParseEliteLevel([PsLinkProvider.LinkId, 1, 0, (byte)raw]));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x82 })]
    [InlineData(new byte[] { 0x82, 0x01, 0x00 })]
    [InlineData(new byte[] { 0x82, 0x00, 0x00, 0x0f })]
    [InlineData(new byte[] { 0x81, 0x01, 0x00, 0x0f })]
    [InlineData(new byte[] { 0x82, 0x02, 0x00, 0x0f })]
    public void PsLinkInvalidEliteLinkReportsHaveNoLevel(byte[] invalid)
    {
        Assert.Null(PsLinkProvider.ParseEliteLevel(invalid));
    }

    [Fact]
    public async Task PsLinkEliteDoesNotNeedEarbudReport()
    {
        var fake = new BhBatch456Hid([PsInfo()], features: [Reply(PsLinkProvider.LinkId, 0x01, 0x00, 0x0f), Reply(PsLinkProvider.NameId, Ascii("PULSE Elite"))]);
        var found = await new PsLinkProvider(fake).PollAsync();
        Assert.Equal((PsLinkProvider.EliteKey, 100, false), (found[0].Key, found[0].Level!.Value, found[0].ChargingKnown));
        Assert.Equal(("PULSE Elite", true, false), (found[0].Name, found[0].Online, found[0].Charging));
        Assert.False(fake.Written);
    }

    [Fact]
    public async Task PsLinkEliteKeepsItsIdentityOnDisconnect()
    {
        var fake = new BhBatch456Hid([PsInfo()], features: [Reply(PsLinkProvider.LinkId, 0x01, 0x00, 0x09), Reply(PsLinkProvider.NameId, Ascii("PULSE Elite")), Reply(PsLinkProvider.LinkId, 0x00)]);
        var provider = new PsLinkProvider(fake);
        var online = Assert.Single(await provider.PollAsync());
        var offline = Assert.Single(await provider.PollAsync());
        Assert.Empty(await provider.PollAsync());
        Assert.Equal((PsLinkProvider.EliteKey, 60), (online.Key, online.Level!.Value));
        Assert.Equal((PsLinkProvider.EliteKey, (int?)null, false, false), (offline.Key, offline.Level, offline.Online, offline.ChargingKnown));
        Assert.Equal("PULSE Elite", offline.Name);
    }

    [Fact]
    public async Task PsLinkEarbudsOffIsOffline()
    {
        var fake = new BhBatch456Hid([PsInfo()], features: [Reply(PsLinkProvider.LinkId, 0x00)]);
        var found = await new PsLinkProvider(fake).PollAsync();
        Assert.Equal(((int?)null, false), (found[0].Level, found[0].Online));
        Assert.Equal(("pslink:0ecc", "PULSE Explore"), (found[0].Key, found[0].Name));
    }

    [Fact]
    public async Task PsLinkOtherDeviceNamesAreNotInterpreted()
    {
        var fake = new BhBatch456Hid([PsInfo()], features: [Reply(PsLinkProvider.LinkId, 0x01), Reply(PsLinkProvider.NameId, Ascii("PULSE 3D")), Status(0xff)]);
        var provider = new PsLinkProvider(fake);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  another PlayStation Link device; layout unknown", provider.Diagnostics);
        Assert.Single(fake.Features);   // the status report is never read
    }
}
