using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

/// <summary>Rongyuan (RY) receivers ported from qu1ncky/BatteryTray src/providers/rongyuan.rs @0d0cb99
/// (MIT; facts only). Replies count the report-id byte as [0]: [2] keyboard %, [3] mouse %,
/// [4]/[5] keyboard/mouse link (0 = connected), [7] device types (1 keyboard, 2 mouse, 3 both).</summary>
public sealed class RongyuanReceiverTests
{
    private static readonly ushort[] Vids = [0x0db0, 0x145f, 0x14a5, 0x25aa, 0x3151, 0x342d, 0x347a, 0x374a, 0x379a, 0x38a9, 0x38ee, 0x391d, 0x39ab];
    internal static byte[] Status(byte keyboard = 0, byte mouse = 0, byte keyboardLink = 1, byte mouseLink = 1, byte types = 0) => Packet(65, 0, 1, keyboard, mouse, keyboardLink, mouseLink, 1, types);
    private static byte[] MouseOn(byte level = 70) => Status(0, level, 1, 0, 2);
    private static byte[] MouseOff(byte level = 0) => Status(0, level, 1, 1, 0);
    private static void Enums(List<HidReplayStep> s, params HidDeviceInfo[] infos) { foreach (ushort vid in Vids) s.Add(Enum(vid, infos.Where(d => d.VendorId == vid).ToArray())); }
    private static HidDeviceInfo Receiver(int vid = 0x3151, int pid = 0x4014, string path = "r", string? product = "2.4G Wireless Receiver") => Info(vid, pid, path, product: product);
    private static HidDeviceInfo Cable(int vid = 0x3151, int pid = 0x400b, string path = "c") => Info(vid, pid, path, product: "Gaming Mouse");
    private static void Round(List<HidReplayStep> s, HidDeviceInfo receiver, byte[] reply, params HidDeviceInfo[] cables) { Enums(s, [receiver, .. cables]); F7Query(s, receiver, reply); }
    private static (KeyboardTransactionsTransport T, RongyuanReceiverProvider P) Make(List<HidReplayStep> s) { var t = new KeyboardTransactionsTransport(s); t.Clock.AdvanceDelays = false; return (t, new RongyuanReceiverProvider(t, t.Clock)); }

    [Fact]
    public void TablesHoldTheEightyOneMissingReceiversAndThirtyFiveWiredMiceButNoneOfTheShippedSeven()
    {
        Assert.Equal(81, RongyuanReceiverProvider.Receivers.Values.Sum(p => p.Length));
        Assert.Equal(35, RongyuanReceiverProvider.WiredMice.Values.Sum(p => p.Length));
        Assert.Equal(Vids, RongyuanReceiverProvider.VendorIds);
        foreach (ushort pid in new ushort[] { 0x4011, 0x5038, 0x5026, 0x5006, 0x402d, 0x5031, 0x5007 }) Assert.False(RongyuanReceiverProvider.IsReceiver(0x3151, pid));
        Assert.True(RongyuanReceiverProvider.IsReceiver(0x3151, 0x5045)); Assert.True(RongyuanReceiverProvider.IsReceiver(0x38ee, 0x0000)); Assert.True(RongyuanReceiverProvider.IsReceiver(0x14a5, 0xc045));
        Assert.False(RongyuanReceiverProvider.IsReceiver(0x3151, 0x400b)); Assert.True(RongyuanReceiverProvider.IsWiredMouse(0x3151, 0x400b)); Assert.True(RongyuanReceiverProvider.IsWiredMouse(0x379a, 0x3357));
        Assert.Empty(RongyuanReceiverProvider.Receivers.SelectMany(r => r.Value.Select(p => (r.Key, p))).Intersect(RongyuanReceiverProvider.WiredMice.SelectMany(w => w.Value.Select(p => (w.Key, p)))));
        Assert.Equal(Packet(65, 0, 0xf7), RongyuanReceiverProvider.MakeRequest(65));
    }

    [Fact]
    public void RegistryAdmitsItUnderTheRoyuanToggleRightAfterTheRoyuanKeyboardReader()
    {
        var providers = ProviderRegistry.Create(hid: new KeyboardTransactionsTransport([])).ToList(); int royuan = providers.FindIndex(x => x is RoyuanProvider);
        Assert.Equal("royuan", Assert.IsType<RongyuanReceiverProvider>(providers[royuan + 1]).Name); Assert.Single(providers.OfType<RongyuanReceiverProvider>());
    }

    [Theory]
    [InlineData(null, "mouse", "Rongyuan 2.4 GHz mouse")]
    [InlineData("2.4G Wireless Mouse", "mouse", "Rongyuan 2.4 GHz mouse")]
    [InlineData("2.4G Wireless Mouse", "keyboard", "Rongyuan 2.4 GHz keyboard")]
    [InlineData(" \u001c2.4G Dongle\u001f ", "keyboard", "Rongyuan 2.4 GHz keyboard")]
    [InlineData("AJAZZ 2.4G 8K", "mouse", "AJAZZ 2.4G 8K (mouse)")]
    [InlineData("ATTACK SHARK Mouse", "mouse", "ATTACK SHARK Mouse")]
    [InlineData("ATTACK SHARK Mouse", "keyboard", "ATTACK SHARK Mouse (keyboard)")]
    public void RowsAreNamedFromTheProductStringOnlyWhenItNamesSomething(string? product, string slot, string expected) => Assert.Equal(expected, RongyuanSlots.SlotName(product, slot));

    [Fact]
    public async Task KeyboardOnlyReplyListsTheKeyboardAndNoMouse()
    {
        // The ROYUAN receivers' own answer shape: mouse link 0 but no mouse level and type 1.
        var r = Receiver(product: "2.4G Wireless Keyboard"); var s = new List<HidReplayStep>(); Round(s, r, Status(80, 0, 0, 0, 1)); var (t, p) = Make(s);
        var row = Assert.Single(await p.PollAsync());
        Assert.Equal(("rongyuan:3151:4014:keyboard", "Rongyuan 2.4 GHz keyboard", (int?)80, true, false, false, "keyboard", "royuan"), (row.Key, row.Name, row.Level, row.Online, row.Charging, row.ChargingKnown, row.Kind, row.Source)); t.Complete();
    }

    [Fact]
    public async Task MouseOnlyReplyOnASharedReceiverIdListsANeutrallyNamedMouse()
    {
        var r = Receiver(pid: 0x5045, product: "2.4G Wireless Mouse"); var s = new List<HidReplayStep>(); Round(s, r, MouseOn(70)); var (t, p) = Make(s);
        var row = Assert.Single(await p.PollAsync());
        Assert.Equal(("rongyuan:3151:5045:mouse", "Rongyuan 2.4 GHz mouse", (int?)70, true, false, false, "mouse"), (row.Key, row.Name, row.Level, row.Online, row.Charging, row.ChargingKnown, row.Kind)); t.Complete();
    }

    [Fact]
    public async Task BothSlotsComeFromOneReplyWithTheirOwnKeys()
    {
        var r = Receiver(0x374a, 0xa205, product: "ATTACK SHARK X68 2.4G"); var s = new List<HidReplayStep>(); Round(s, r, Status(55, 66, 0, 0, 3)); var (t, p) = Make(s);
        var rows = await p.PollAsync(); Assert.Equal(2, rows.Count);
        Assert.Equal(("rongyuan:374a:a205:keyboard", "ATTACK SHARK X68 2.4G (keyboard)", (int?)55, true), (rows[0].Key, rows[0].Name, rows[0].Level, rows[0].Online));
        Assert.Equal(("rongyuan:374a:a205:mouse", "ATTACK SHARK X68 2.4G (mouse)", (int?)66, true), (rows[1].Key, rows[1].Name, rows[1].Level, rows[1].Online)); t.Complete();
    }

    [Theory]
    [InlineData(0, 70, 1, 1, 3)]   // both offline
    [InlineData(0, 70, 1, 0, 1)]   // a mouse level, but the type says keyboard only
    [InlineData(0, 0, 1, 0, 2)]    // mouse online but not reported yet
    [InlineData(0, 101, 1, 0, 2)]  // out of range
    [InlineData(80, 70, 0, 0, 0)]  // no device type
    [InlineData(80, 70, 0, 0, 4)]  // unknown device type
    [InlineData(0, 0, 0, 0, 1)]    // keyboard online but not reported yet
    public async Task ASlotNeverSeenOnlineGetsNoRowAlthoughTheReceiverIsAsked(byte keyboard, byte mouse, byte keyboardLink, byte mouseLink, byte types)
    {
        var r = Receiver(); var s = new List<HidReplayStep>(); Round(s, r, Status(keyboard, mouse, keyboardLink, mouseLink, types)); Round(s, r, MouseOff()); var (t, p) = Make(s);
        Assert.Empty(await p.PollAsync()); Assert.Empty(await p.PollAsync()); t.Complete();
    }

    [Fact]
    public async Task ASlotThatGoesOfflineAfterBeingSeenStaysGreyedForLessThanFiveMinutes()
    {
        var r = Receiver(); var s = new List<HidReplayStep>(); Round(s, r, MouseOn(70)); Round(s, r, MouseOff(70));
        Enums(s, r); s.Add(Open(r)); for (int i = 0; i < 3; i++) { s.Add(Send(F7Request())); s.Add(Feature(new byte[65])); } s.Add(Close()); Round(s, r, MouseOff(70)); var (t, p) = Make(s);
        Assert.Equal(70, Assert.Single(await p.PollAsync()).Level);
        t.Clock.Milliseconds = 200000; var grey = Assert.Single(await p.PollAsync());
        Assert.Equal(("rongyuan:3151:4014:mouse", (int?)70, false, false), (grey.Key, grey.Level, grey.Online, grey.Charging));
        t.Clock.Milliseconds = 299999; var silent = Assert.Single(await p.PollAsync()); Assert.Equal((70, false), (silent.Level, silent.Online)); Assert.Contains("    no 0xF7 answer", p.Diagnostics);
        t.Clock.Milliseconds = 300000; Assert.Empty(await p.PollAsync()); t.Complete();
    }

    [Fact]
    public async Task ShippedReceiversOtherCollectionsForeignVendorsAndWiredMiceAreNeverOpened()
    {
        var shipped = new[] { 0x4011, 0x5038, 0x5026, 0x5006, 0x402d, 0x5031, 0x5007 }.Select((pid, i) => Info(0x3151, pid, $"k{i}")).ToArray();
        var wrong = new[] { Info(0x3151, 0x4014, "i1", iface: 1), Info(0x3151, 0x4014, "pg", page: 0xff00), Info(0x3151, 0x4014, "us", usage: 1), Info(0x374a, 0xa205, "fv"), Cable() };
        var s = Vids.Select(v => Enum(v, v == 0x3151 ? [.. shipped, .. wrong] : [])).ToList(); var (t, p) = Make(s);
        Assert.Empty(await p.PollAsync()); t.Complete();
    }

    [Fact]
    public async Task ASecondReceiverWithTheSameIdIsNotReadUnderTheSameKey()
    {
        var a = Receiver(path: "r1"); var b = Receiver(path: "r2"); var s = new List<HidReplayStep>(); Enums(s, a, b); F7Query(s, a, MouseOn(70)); var (t, p) = Make(s);
        Assert.Equal("rongyuan:3151:4014:mouse", Assert.Single(await p.PollAsync()).Key); t.Complete();
    }

    [Fact]
    public async Task UnfilledRepliesAreAskedAgainUpToThreeTimes()
    {
        var r = Receiver(); var s = new List<HidReplayStep>(); Enums(s, r); s.Add(Open(r));
        foreach (var reply in new[] { new byte[65], new byte[1], Status(80, 0, 0, 1, 1) }) { s.Add(Send(F7Request())); s.Add(Feature(reply)); }
        s.Add(Close()); var (t, p) = Make(s); Assert.Equal(80, Assert.Single(await p.PollAsync()).Level); Assert.Equal(new double[] { 20, 20, 20 }, t.Clock.Delays); t.Complete();
    }

    [Theory]
    [InlineData(33, true)] [InlineData(7, false)]
    public async Task RequestIsZeroFilledToTheCollectionsFeatureLength(int length, bool sent)
    {
        var r = Receiver(); var s = new List<HidReplayStep>(); Enums(s, r);
        if (sent) { s.Add(Open(r)); s.Add(Send(Packet(length, 0, 0xf7))); s.Add(Feature(Status(80, 0, 0, 1, 1)[..length]) with { Length = length }); s.Add(Close()); }
        var t = new KeyboardTransactionsTransport(s); t.Caps.Set(r, feature: length); var p = new RongyuanReceiverProvider(t, t.Clock, t.Caps);
        var rows = await p.PollAsync(); if (sent) Assert.Equal(80, Assert.Single(rows).Level); else { Assert.Empty(rows); Assert.Contains("    feature report too short: nothing sent", p.Diagnostics); }
        t.Complete();
    }

    [Fact]
    public async Task CancellationRestoresWhichSlotsWereSeen()
    {
        // Cancelled at the second receiver's mouse, after the first one's was stored: that store is undone.
        var r = Receiver(); var b = Receiver(pid: 0x4017, path: "b"); var s = new List<HidReplayStep>(); Enums(s, r, b); F7Query(s, r, MouseOn(70)); F7Query(s, b, MouseOn(60)); Round(s, r, MouseOff(70)); var (t, p) = Make(s);
        using var c = new CancellationTokenSource(); int reads = 0; t.Clock.OnTimeRead = () => { if (++reads == 2) c.Cancel(); }; await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token));
        t.Clock.OnTimeRead = null; Assert.Empty(await p.PollAsync()); t.Complete();
    }

    // Wired mice: presence only, folded into the receiver's mouse row only on the observed handoff.
    private static DeviceStatus OneMouse(IReadOnlyList<DeviceStatus> rows) { var row = Assert.Single(rows); Assert.Equal("rongyuan:3151:4014:mouse", row.Key); return row; }
    private static void AssertHandoff(DeviceStatus row) => Assert.Equal(((int?)null, true, true, true, "charging (level not reported while charging)", "state.charging_level_unknown"), (row.Level, row.Online, row.Charging, row.ChargingKnown, row.Approx, row.UiMessage));
    private static void AssertHeld(DeviceStatus row, int level = 70) => Assert.Equal(((int?)level, false, false), (row.Level, row.Online, row.Charging));

    [Fact]
    public async Task WiredMouseAppearingAsTheSlotGoesOfflineShowsChargingUntilTheSlotAnswersAgain()
    {
        var r = Receiver(); var c = Cable(); var s = new List<HidReplayStep>();
        Round(s, r, MouseOn(70)); Round(s, r, MouseOff(), c); Round(s, r, MouseOff(), c); Round(s, r, MouseOn(64), c); Round(s, r, MouseOff(64), c); var (t, p) = Make(s);
        Assert.Equal(70, OneMouse(await p.PollAsync()).Level);
        AssertHandoff(OneMouse(await p.PollAsync())); AssertHandoff(OneMouse(await p.PollAsync()));
        var back = OneMouse(await p.PollAsync()); Assert.Equal(((int?)64, true, false), (back.Level, back.Online, back.Charging));
        AssertHeld(OneMouse(await p.PollAsync()), 64); t.Complete();   // that wired mouse was already there: no handoff
    }

    [Fact]
    public async Task WiredMouseAppearingOnePollLaterStillCounts()
    {
        var r = Receiver(); var c = Cable(); var s = new List<HidReplayStep>(); Round(s, r, MouseOn(70)); Round(s, r, MouseOff()); Round(s, r, MouseOff(), c); var (t, p) = Make(s);
        await p.PollAsync(); AssertHeld(OneMouse(await p.PollAsync())); AssertHandoff(OneMouse(await p.PollAsync())); t.Complete();
    }

    [Fact]
    public async Task WiredMouseAppearingTwoPollsLaterIsNotAHandoff()
    {
        var r = Receiver(); var c = Cable(); var s = new List<HidReplayStep>(); Round(s, r, MouseOn(70)); Round(s, r, MouseOff()); Round(s, r, MouseOff()); Round(s, r, MouseOff(), c); var (t, p) = Make(s);
        await p.PollAsync(); await p.PollAsync(); await p.PollAsync(); AssertHeld(OneMouse(await p.PollAsync())); t.Complete();
    }

    [Fact]
    public async Task WiredMouseAlreadyPresentWhileTheSlotAnsweredIsNotAHandoff()
    {
        var r = Receiver(); var c = Cable(); var s = new List<HidReplayStep>(); Round(s, r, MouseOn(70), c); Round(s, r, MouseOff(), c); var (t, p) = Make(s);
        await p.PollAsync(); AssertHeld(OneMouse(await p.PollAsync())); t.Complete();
    }

    [Fact]
    public async Task TwoNewWiredMiceFoldNeither()
    {
        var r = Receiver(); var s = new List<HidReplayStep>(); Round(s, r, MouseOn(70)); Round(s, r, MouseOff(), Cable(path: "c1"), Cable(pid: 0x4026, path: "c2")); var (t, p) = Make(s);
        await p.PollAsync(); AssertHeld(OneMouse(await p.PollAsync())); Assert.Contains("    rongyuan:3151:4014:mouse: 2 new wired mice; no handoff", p.Diagnostics); t.Complete();
    }

    [Fact]
    public async Task OneNewWiredMouseForTwoSlotsThatWentOfflineFoldsNeither()
    {
        var a = Receiver(path: "r1"); var b = Receiver(pid: 0x4017, path: "r2"); var c = Cable(); var s = new List<HidReplayStep>();
        Enums(s, a, b); F7Query(s, a, MouseOn(70)); F7Query(s, b, MouseOn(60)); Enums(s, a, b, c); F7Query(s, a, MouseOff()); F7Query(s, b, MouseOff()); var (t, p) = Make(s);
        await p.PollAsync(); var rows = await p.PollAsync();
        Assert.Equal(new[] { ("rongyuan:3151:4014:mouse", (int?)70, false, false), ("rongyuan:3151:4017:mouse", (int?)60, false, false) }, rows.Select(x => (x.Key, x.Level, x.Online, x.Charging))); t.Complete();
    }

    [Fact]
    public async Task WiredMouseOfAnotherVendorIdIsNotAHandoff()
    {
        var r = Receiver(); var s = new List<HidReplayStep>(); Round(s, r, MouseOn(70)); Round(s, r, MouseOff(), Cable(0x374a, 0xa310)); var (t, p) = Make(s);
        await p.PollAsync(); AssertHeld(OneMouse(await p.PollAsync())); t.Complete();
    }

    [Fact]
    public async Task HandoffEndsWhenTheWiredMouseLeavesAndIsDecidedOnlyOnce()
    {
        var r = Receiver(); var c = Cable(); var s = new List<HidReplayStep>(); Round(s, r, MouseOn(70)); Round(s, r, MouseOff(), c); Round(s, r, MouseOff()); Round(s, r, MouseOff(), c); var (t, p) = Make(s);
        await p.PollAsync(); AssertHandoff(OneMouse(await p.PollAsync())); AssertHeld(OneMouse(await p.PollAsync())); AssertHeld(OneMouse(await p.PollAsync())); t.Complete();
    }

    [Fact]
    public async Task AHandoffIsDecidedOnlyOnce()
    {
        var r = Receiver(); var s = new List<HidReplayStep>(); Round(s, r, MouseOn(70)); Round(s, r, MouseOff(), Cable(path: "c1")); Round(s, r, MouseOff(), Cable(pid: 0x4026, path: "c2")); var (t, p) = Make(s);
        await p.PollAsync(); AssertHandoff(OneMouse(await p.PollAsync())); AssertHeld(OneMouse(await p.PollAsync())); t.Complete();
    }

    [Fact]
    public async Task HandoffEndsWhenTheReceiverChangesPath()
    {
        // The kept 70 belongs to the old path too, so the moved receiver lists no mouse until it answers.
        var r = Receiver(); var moved = Receiver(path: "moved"); var c = Cable(); var s = new List<HidReplayStep>(); Round(s, r, MouseOn(70)); Round(s, r, MouseOff(), c); Round(s, moved, MouseOff(), c); var (t, p) = Make(s);
        await p.PollAsync(); AssertHandoff(OneMouse(await p.PollAsync())); Assert.Empty(await p.PollAsync()); t.Complete();
    }

    // Kept slot levels belong to the receiver they were read from, not just to its id.
    private static void NoAnswer(List<HidReplayStep> s, HidDeviceInfo r) { s.Add(Open(r)); for (int i = 0; i < 3; i++) { s.Add(Send(F7Request())); s.Add(Feature(new byte[65])); } s.Add(Close()); }
    private static void BothOnline(IReadOnlyList<DeviceStatus> rows) => Assert.Equal(new[] { ("rongyuan:374a:a205:keyboard", "ATTACK SHARK X68 2.4G (keyboard)", (int?)76, true), ("rongyuan:374a:a205:mouse", "ATTACK SHARK X68 2.4G (mouse)", (int?)66, true) }, rows.Select(x => (x.Key, x.Name, x.Level, x.Online)));

    [Theory]
    [InlineData(false, "rb", false)]   // A gone and B present in one poll, B reports both slots offline
    [InlineData(false, "rb", true)]    // the same, B not answering at all
    [InlineData(true, "rb", false)]    // an empty poll between, B at another path
    [InlineData(true, "ra", false)]    // an empty poll between, B in A's port (the same path)
    public async Task AReplacementReceiverWithTheSameIdDoesNotShowTheOldReceiversKeptLevels(bool emptyPollBetween, string bPath, bool bSilent)
    {
        var a = Receiver(0x374a, 0xa205, "ra", "ATTACK SHARK X68 2.4G"); var b = Receiver(0x374a, 0xa205, bPath, "AKKO MOUSE 2.4G");
        var s = new List<HidReplayStep>(); Round(s, a, Status(76, 66, 0, 0, 3)); if (emptyPollBetween) Enums(s);
        Enums(s, b); if (bSilent) NoAnswer(s, b); else F7Query(s, b, Status(0, 0, 1, 1, 0)); var (t, p) = Make(s);
        BothOnline(await p.PollAsync()); if (emptyPollBetween) Assert.Empty(await p.PollAsync());
        Assert.Empty(await p.PollAsync()); t.Complete();
    }

    [Fact]
    public async Task TheSameReceiverKeepsItsGreyedLevelsAcrossAFailedEnumeration()
    {
        var a = Receiver(0x374a, 0xa205, "ra", "ATTACK SHARK X68 2.4G"); var s = new List<HidReplayStep>(); Round(s, a, Status(76, 66, 0, 0, 3));
        foreach (ushort vid in Vids) s.Add(vid == 0x374a ? Enum(vid) with { Failure = new IOException("enumerate failed") } : Enum(vid));
        Round(s, a, Status(0, 0, 1, 1, 0)); var (t, p) = Make(s);
        BothOnline(await p.PollAsync()); Assert.Empty(await p.PollAsync()); Assert.Contains("enumerate 374a: enumerate failed", p.Diagnostics);
        Assert.Equal(new[] { ("rongyuan:374a:a205:keyboard", (int?)76, false), ("rongyuan:374a:a205:mouse", (int?)66, false) }, (await p.PollAsync()).Select(x => (x.Key, x.Level, x.Online))); t.Complete();
    }

    [Fact]
    public async Task WiredMouseWithoutAReceiverShowsNothingAndIsNeverOpened()
    {
        var s = new List<HidReplayStep>(); Enums(s, Cable()); var (t, p) = Make(s); Assert.Empty(await p.PollAsync()); t.Complete();
    }
}
