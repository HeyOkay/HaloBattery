using HaloBattery.Core.Transport;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using KT = HaloBattery.Tests.KeyboardTransactionsWire;
using RP = HaloBattery.Tests.ReceiverPushWire;

namespace HaloBattery.Tests;

/// <summary>The second slot of the F7 status reply on the receivers Halo already read: a mouse
/// beside the ROYUAN and MonsGeek keyboards, a keyboard beside the AJAZZ-path mice. The existing
/// slot keeps its key, name, requests and retries.</summary>
public sealed class RongyuanSlotTests
{
    // [0] report id, [2] keyboard %, [3] mouse %, [4]/[5] links (0 = connected), [7] device types.
    private static byte[] Ry(byte keyboard, byte mouse, byte keyboardLink, byte mouseLink, byte types) => KT.Packet(65, 0, 1, keyboard, mouse, keyboardLink, mouseLink, 1, types);
    private static byte[] Mg(byte keyboard, byte mouse, byte keyboardLink, byte mouseLink, byte types) => KT.Packet(65, 0, 0, keyboard, mouse, keyboardLink, mouseLink, 1, types);
    private static void Thrice(List<HidReplayStep> s, HidDeviceInfo d, byte[] reply, bool checksum) { s.Add(KT.Open(d)); for (int i = 0; i < 3; i++) { s.Add(KT.Send(KT.F7Request(checksum))); s.Add(KT.Feature(reply)); } s.Add(KT.Close()); }

    [Fact]
    public async Task RoyuanReadsBothSlotsOfOneReplyAndKeepsTheKeyboardRowUnchanged()
    {
        var a = KT.Info(0x3151, 0x4011, product: "2.4G Wireless Keyboard"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a) }; KT.F7Query(s, a, Ry(80, 60, 0, 0, 3), true);
        var t = new KeyboardTransactionsTransport(s); var rows = await new RoyuanProvider(t, t.Clock).PollAsync(); Assert.Equal(2, rows.Count);
        Assert.Equal(("royuan:4011", "ROYUAN 2.4G keyboard", (int?)80, true, "keyboard"), (rows[0].Key, rows[0].Name, rows[0].Level, rows[0].Online, rows[0].Kind));
        Assert.Equal(("royuan:4011:mouse", "Rongyuan 2.4 GHz mouse", (int?)60, true, false, false, "mouse", "royuan"), (rows[1].Key, rows[1].Name, rows[1].Level, rows[1].Online, rows[1].Charging, rows[1].ChargingKnown, rows[1].Kind, rows[1].Source)); t.Complete();
    }

    [Fact]
    public async Task RoyuanMouseOnlyReplyKeepsTheThreeKeyboardAttemptsAndAddsTheMouse()
    {
        var a = KT.Info(0x3151, 0x5038); var s = new List<HidReplayStep> { KT.Enum(0x3151, a) }; Thrice(s, a, Ry(0, 60, 1, 0, 2), true);
        var t = new KeyboardTransactionsTransport(s); var rows = await new RoyuanProvider(t, t.Clock).PollAsync(); Assert.Equal(2, rows.Count);
        Assert.Equal(("royuan:5038", (int?)null, false), (rows[0].Key, rows[0].Level, rows[0].Online));
        Assert.Equal(("royuan:5038:mouse", (int?)60, true), (rows[1].Key, rows[1].Level, rows[1].Online)); t.Complete();
    }

    [Theory]
    [InlineData(0, 0, 1)] [InlineData(60, 1, 3)] [InlineData(60, 0, 1)]
    public async Task RoyuanMouseNeverSeenOnlineGetsNoRow(byte mouse, byte mouseLink, byte types)
    {
        var a = KT.Info(0x3151, 0x4011); var s = new List<HidReplayStep> { KT.Enum(0x3151, a) }; KT.F7Query(s, a, Ry(80, mouse, 0, mouseLink, types), true);
        var t = new KeyboardTransactionsTransport(s); Assert.Equal("royuan:4011", Assert.Single(await new RoyuanProvider(t, t.Clock).PollAsync()).Key); t.Complete();
    }

    [Fact]
    public async Task RoyuanMouseGoingOfflineAfterBeingSeenStaysGreyedForLessThanFiveMinutes()
    {
        var a = KT.Info(0x3151, 0x4011); var s = new List<HidReplayStep> { KT.Enum(0x3151, a) }; KT.F7Query(s, a, Ry(80, 60, 0, 0, 3), true);
        for (int i = 0; i < 2; i++) { s.Add(KT.Enum(0x3151, a)); KT.F7Query(s, a, Ry(80, 60, 0, 1, 1), true); }
        var t = new KeyboardTransactionsTransport(s); t.Clock.AdvanceDelays = false; var p = new RoyuanProvider(t, t.Clock); await p.PollAsync();
        t.Clock.Milliseconds = 299999; var rows = await p.PollAsync(); Assert.Equal(2, rows.Count); Assert.Equal(("royuan:4011:mouse", (int?)60, false), (rows[1].Key, rows[1].Level, rows[1].Online));
        t.Clock.Milliseconds = 300000; Assert.Equal("royuan:4011", Assert.Single(await p.PollAsync()).Key); t.Complete();
    }

    [Fact]
    public async Task MonsgeekReadsBothSlotsOfOneReplyAndKeepsTheKeyboardRowUnchanged()
    {
        var a = KT.Info(0x3151, 0x5026); var s = new List<HidReplayStep> { KT.Enum(0x3151, a) }; KT.F7Query(s, a, Mg(54, 66, 0, 0, 3));
        var t = new KeyboardTransactionsTransport(s); var rows = await new MonsgeekProvider(t, t.Clock).PollAsync(); Assert.Equal(2, rows.Count);
        Assert.Equal(("monsgeek:5026", "MonsGeek FUN60 Pro", (int?)54, true), (rows[0].Key, rows[0].Name, rows[0].Level, rows[0].Online));
        Assert.Equal(("monsgeek:5026:mouse", "Rongyuan 2.4 GHz mouse", (int?)66, true, false, "mouse", "monsgeek"), (rows[1].Key, rows[1].Name, rows[1].Level, rows[1].Online, rows[1].ChargingKnown, rows[1].Kind, rows[1].Source)); t.Complete();
    }

    [Fact]
    public async Task MonsgeekMouseOnlyReplyKeepsTheThreeKeyboardAttemptsAndListsOnlyTheMouse()
    {
        var a = KT.Info(0x3151, 0x5006, product: "2.4G Wireless Keyboard"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a) }; Thrice(s, a, Mg(0, 66, 1, 0, 2), true);
        var t = new KeyboardTransactionsTransport(s); var row = Assert.Single(await new MonsgeekProvider(t, t.Clock).PollAsync());
        Assert.Equal(("monsgeek:5006:mouse", "Rongyuan 2.4 GHz mouse", (int?)66, true), (row.Key, row.Name, row.Level, row.Online)); t.Complete();
    }

    [Fact]
    public async Task MonsgeekKeyboardOnlyReplyHasNoMouseRow()
    {
        var a = KT.Info(0x3151, 0x5026); var s = new List<HidReplayStep> { KT.Enum(0x3151, a) }; KT.F7Query(s, a, Mg(54, 0, 0, 0, 1));
        var t = new KeyboardTransactionsTransport(s); Assert.Equal("monsgeek:5026", Assert.Single(await new MonsgeekProvider(t, t.Clock).PollAsync()).Key); t.Complete();
    }

    [Fact]
    public async Task MonsgeekMouseGoingOfflineAfterBeingSeenStaysGreyedForLessThanFiveMinutes()
    {
        var a = KT.Info(0x3151, 0x5026); var s = new List<HidReplayStep> { KT.Enum(0x3151, a) }; KT.F7Query(s, a, Mg(54, 66, 0, 0, 3));
        for (int i = 0; i < 2; i++) { s.Add(KT.Enum(0x3151, a)); KT.F7Query(s, a, Mg(54, 66, 0, 1, 1)); }
        var t = new KeyboardTransactionsTransport(s); t.Clock.AdvanceDelays = false; var p = new MonsgeekProvider(t, t.Clock); await p.PollAsync();
        t.Clock.Milliseconds = 299999; var rows = await p.PollAsync(); Assert.Equal(2, rows.Count); Assert.Equal(("monsgeek:5026:mouse", (int?)66, false), (rows[1].Key, rows[1].Level, rows[1].Online));
        t.Clock.Milliseconds = 300000; Assert.Equal("monsgeek:5026", Assert.Single(await p.PollAsync()).Key); t.Complete();
    }

    [Fact]
    public async Task CancelledPollsRestoreTheSeenMouseSlot()
    {
        // Two mouse-only receivers (three refused keyboard attempts each): the poll is cancelled at
        // the second receiver's mouse, after the first one's was stored; that store is undone.
        var a = KT.Info(0x3151, 0x5026, "a"); var b = KT.Info(0x3151, 0x5006, "b"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a, b) }; Thrice(s, a, Mg(0, 66, 1, 0, 2), false); Thrice(s, b, Mg(0, 55, 1, 0, 2), true);
        s.Add(KT.Enum(0x3151, a)); Thrice(s, a, Mg(0, 66, 1, 1, 0), false);
        var t = new KeyboardTransactionsTransport(s); var p = new MonsgeekProvider(t, t.Clock); using var c = new CancellationTokenSource(); int reads = 0; t.Clock.OnTimeRead = () => { if (++reads == 3) c.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); t.Clock.OnTimeRead = null; Assert.Empty(await p.PollAsync()); t.Complete();
    }

    [Fact]
    public async Task RoyuanCancelledPollRestoresTheSeenMouseSlot()
    {
        var a = KT.Info(0x3151, 0x4011, "a"); var b = KT.Info(0x3151, 0x5038, "b"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a, b) }; Thrice(s, a, Ry(0, 60, 1, 0, 2), true); Thrice(s, b, Ry(0, 50, 1, 0, 2), true);
        s.Add(KT.Enum(0x3151, a)); Thrice(s, a, Ry(0, 60, 1, 1, 0), true);
        var t = new KeyboardTransactionsTransport(s); var p = new RoyuanProvider(t, t.Clock); using var c = new CancellationTokenSource(); int reads = 0; t.Clock.OnTimeRead = () => { if (++reads == 2) c.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); t.Clock.OnTimeRead = null; Assert.Equal("royuan:4011", Assert.Single(await p.PollAsync()).Key); t.Complete();
    }

    // A kept second-slot level belongs to the receiver it was read from: a same-id receiver at
    // another path (one poll), or in the same port after a poll without it, never shows it.
    [Theory]
    [InlineData(false, "b")] [InlineData(true, "a")]
    public async Task RoyuanReplacementReceiverDoesNotShowTheOldReceiversKeptMouse(bool emptyPollBetween, string bPath)
    {
        var a = KT.Info(0x3151, 0x4011, "a"); var b = KT.Info(0x3151, 0x4011, bPath); var s = new List<HidReplayStep> { KT.Enum(0x3151, a) }; KT.F7Query(s, a, Ry(80, 76, 0, 0, 3), true);
        if (emptyPollBetween) s.Add(KT.Enum(0x3151)); s.Add(KT.Enum(0x3151, b)); KT.F7Query(s, b, Ry(40, 0, 0, 1, 1), true);
        var t = new KeyboardTransactionsTransport(s); var p = new RoyuanProvider(t, t.Clock); Assert.Equal(76, (await p.PollAsync())[1].Level);
        if (emptyPollBetween) Assert.Empty(await p.PollAsync());
        var row = Assert.Single(await p.PollAsync()); Assert.Equal(("royuan:4011", (int?)40, true), (row.Key, row.Level, row.Online)); t.Complete();
    }

    [Theory]
    [InlineData(false, "b")] [InlineData(true, "a")]
    public async Task MonsgeekReplacementReceiverDoesNotShowTheOldReceiversKeptMouse(bool emptyPollBetween, string bPath)
    {
        var a = KT.Info(0x3151, 0x5026, "a"); var b = KT.Info(0x3151, 0x5026, bPath); var s = new List<HidReplayStep> { KT.Enum(0x3151, a) }; KT.F7Query(s, a, Mg(54, 76, 0, 0, 3));
        if (emptyPollBetween) s.Add(KT.Enum(0x3151)); s.Add(KT.Enum(0x3151, b)); KT.F7Query(s, b, Mg(40, 0, 0, 1, 1));
        var t = new KeyboardTransactionsTransport(s); var p = new MonsgeekProvider(t, t.Clock); Assert.Equal(76, (await p.PollAsync())[1].Level);
        if (emptyPollBetween) { var kept = Assert.Single(await p.PollAsync()); Assert.Equal(("monsgeek:5026", (int?)54, false), (kept.Key, kept.Level, kept.Online)); }   // the keyboard's own hold is unchanged
        var row = Assert.Single(await p.PollAsync()); Assert.Equal(("monsgeek:5026", (int?)40, true), (row.Key, row.Level, row.Online)); t.Complete();
    }

    // Two receivers with one id: the mouse row reads one receiver's own reply. Receiver A (listed
    // first) stays silent and B answers with a mouse level: that level is not stored as A's, and
    // once B is gone A shows nothing of it.
    [Fact]
    public async Task MonsgeekSilentReceiverDoesNotTakeASameIdReceiversMouse()
    {
        var a = KT.Info(0x3151, 0x5026, "a"); var b = KT.Info(0x3151, 0x5026, "b"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a, b) }; Thrice(s, a, [], false); Thrice(s, b, Mg(0, 66, 1, 0, 2), false);
        s.Add(KT.Enum(0x3151, a)); Thrice(s, a, [], false);
        var t = new KeyboardTransactionsTransport(s); var p = new MonsgeekProvider(t, t.Clock);
        Assert.Empty(await p.PollAsync()); Assert.Empty(await p.PollAsync()); t.Complete();
    }

    [Fact]
    public async Task MonsgeekMouseRowReadsItsOwnReceiverBesideASameIdReceiver()
    {
        // A (mouse only) is read first; B then answers the keyboard read with no mouse. The mouse row
        // keeps A's level and A's name.
        var a = KT.Info(0x3151, 0x5026, "a", product: "Alpha Board"); var b = KT.Info(0x3151, 0x5026, "b", product: "Beta Board"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a, b) }; Thrice(s, a, Mg(0, 66, 1, 0, 2), false); KT.F7Query(s, b, Mg(40, 0, 0, 1, 1));
        var t = new KeyboardTransactionsTransport(s); var rows = await new MonsgeekProvider(t, t.Clock).PollAsync();
        Assert.Equal(new[] { ("monsgeek:5026", "Beta Board", (int?)40, true), ("monsgeek:5026:mouse", "Alpha Board (mouse)", (int?)66, true) }, rows.Select(r => (r.Key, r.Name, r.Level, r.Online))); t.Complete();
    }

    // A's mouse was read. Next poll B answers the keyboard read while A stays attached: listed
    // first, B answers and A is still asked for its mouse (one more receiver query); listed second, A is
    // asked first anyway (its keyboard is off, three attempts) and B then answers. Either way the
    // keyboard row is B's and the mouse row is A's live level, also past the five-minute hold.
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task MonsgeekMouseOwnerIsStillAskedWhenAnotherReceiverAnswersTheKeyboardFirst(bool bFirst)
    {
        var a = KT.Info(0x3151, 0x5026, "a", product: "Alpha Board"); var b = KT.Info(0x3151, 0x5026, "b", product: "Beta Board"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a, b) }; KT.F7Query(s, a, Mg(54, 76, 0, 0, 3));
        if (bFirst) { s.Add(KT.Enum(0x3151, b, a)); KT.F7Query(s, b, Mg(40, 0, 0, 1, 1)); KT.F7Query(s, a, Mg(54, 71, 0, 0, 3)); }
        else { s.Add(KT.Enum(0x3151, a, b)); Thrice(s, a, Mg(0, 71, 1, 0, 2), false); KT.F7Query(s, b, Mg(40, 0, 0, 1, 1)); }
        s.Add(KT.Enum(0x3151, b, a)); KT.F7Query(s, b, Mg(41, 0, 0, 1, 1)); KT.F7Query(s, a, Mg(54, 72, 0, 0, 3));
        var t = new KeyboardTransactionsTransport(s); t.Clock.AdvanceDelays = false; var p = new MonsgeekProvider(t, t.Clock); Assert.Equal(76, (await p.PollAsync())[1].Level);
        Assert.Equal(new[] { ("monsgeek:5026", "Beta Board", (int?)40, true), ("monsgeek:5026:mouse", "Alpha Board (mouse)", (int?)71, true) }, (await p.PollAsync()).Select(r => (r.Key, r.Name, r.Level, r.Online)));
        t.Clock.Milliseconds = 300000;
        Assert.Equal(new[] { ("monsgeek:5026", "Beta Board", (int?)41, true), ("monsgeek:5026:mouse", "Alpha Board (mouse)", (int?)72, true) }, (await p.PollAsync()).Select(r => (r.Key, r.Name, r.Level, r.Online))); t.Complete();
    }

    // No receiver holds a mouse row: once B answers the keyboard, A (listed, asked before, never a
    // mouse) gets no extra request.
    [Fact]
    public async Task MonsgeekWithoutAMouseOwnerSendsNoExtraRequest()
    {
        var a = KT.Info(0x3151, 0x5026, "a"); var b = KT.Info(0x3151, 0x5026, "b"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a, b) }; KT.F7Query(s, a, Mg(54, 0, 0, 1, 1));
        s.Add(KT.Enum(0x3151, b, a)); KT.F7Query(s, b, Mg(40, 0, 0, 1, 1));
        var t = new KeyboardTransactionsTransport(s); var p = new MonsgeekProvider(t, t.Clock); Assert.Equal("monsgeek:5026", Assert.Single(await p.PollAsync()).Key);
        var row = Assert.Single(await p.PollAsync()); Assert.Equal(("monsgeek:5026", (int?)40, true), (row.Key, row.Level, row.Online)); t.Complete();
    }

    [Fact]
    public async Task RoyuanSilentReceiverDoesNotTakeASameIdReceiversMouse()
    {
        var a = KT.Info(0x3151, 0x4011, "a"); var b = KT.Info(0x3151, 0x4011, "b"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a, b) }; Thrice(s, a, [], true); Thrice(s, b, Ry(0, 60, 1, 0, 2), true);
        s.Add(KT.Enum(0x3151, a)); Thrice(s, a, [], true);
        var t = new KeyboardTransactionsTransport(s); var p = new RoyuanProvider(t, t.Clock);
        for (int poll = 0; poll < 2; poll++) { var row = Assert.Single(await p.PollAsync()); Assert.Equal(("royuan:4011", (int?)null, false), (row.Key, row.Level, row.Online)); }
        t.Complete();
    }

    [Fact]
    public async Task RoyuanMouseRowReadsItsOwnReceiverBesideASameIdReceiver()
    {
        var a = KT.Info(0x3151, 0x4011, "a", product: "Alpha Board"); var b = KT.Info(0x3151, 0x4011, "b", product: "Beta Board"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a, b) }; Thrice(s, a, Ry(0, 60, 1, 0, 2), true); KT.F7Query(s, b, Ry(40, 0, 0, 1, 1), true);
        var t = new KeyboardTransactionsTransport(s); var rows = await new RoyuanProvider(t, t.Clock).PollAsync();
        Assert.Equal(new[] { ("royuan:4011", (int?)40, true), ("royuan:4011:mouse", (int?)60, true) }, rows.Select(r => (r.Key, r.Level, r.Online))); Assert.Equal("Alpha Board (mouse)", rows[1].Name); t.Complete();
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task RoyuanMouseOwnerIsStillAskedWhenAnotherReceiverAnswersTheKeyboardFirst(bool bFirst)
    {
        var a = KT.Info(0x3151, 0x4011, "a", product: "Alpha Board"); var b = KT.Info(0x3151, 0x4011, "b", product: "Beta Board"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a, b) }; KT.F7Query(s, a, Ry(80, 76, 0, 0, 3), true);
        if (bFirst) { s.Add(KT.Enum(0x3151, b, a)); KT.F7Query(s, b, Ry(40, 0, 0, 1, 1), true); KT.F7Query(s, a, Ry(80, 71, 0, 0, 3), true); }
        else { s.Add(KT.Enum(0x3151, a, b)); Thrice(s, a, Ry(0, 71, 1, 0, 2), true); KT.F7Query(s, b, Ry(40, 0, 0, 1, 1), true); }
        s.Add(KT.Enum(0x3151, b, a)); KT.F7Query(s, b, Ry(41, 0, 0, 1, 1), true); KT.F7Query(s, a, Ry(80, 72, 0, 0, 3), true);
        var t = new KeyboardTransactionsTransport(s); t.Clock.AdvanceDelays = false; var p = new RoyuanProvider(t, t.Clock); Assert.Equal(76, (await p.PollAsync())[1].Level);
        var rows = await p.PollAsync(); Assert.Equal(new[] { ("royuan:4011", (int?)40, true), ("royuan:4011:mouse", (int?)71, true) }, rows.Select(r => (r.Key, r.Level, r.Online))); Assert.Equal("Alpha Board (mouse)", rows[1].Name);
        t.Clock.Milliseconds = 300000;
        rows = await p.PollAsync(); Assert.Equal(new[] { ("royuan:4011", (int?)41, true), ("royuan:4011:mouse", (int?)72, true) }, rows.Select(r => (r.Key, r.Level, r.Online))); Assert.Equal("Alpha Board (mouse)", rows[1].Name); t.Complete();
    }

    [Fact]
    public async Task RoyuanWithoutAMouseOwnerSendsNoExtraRequest()
    {
        var a = KT.Info(0x3151, 0x4011, "a"); var b = KT.Info(0x3151, 0x4011, "b"); var s = new List<HidReplayStep> { KT.Enum(0x3151, a, b) }; KT.F7Query(s, a, Ry(80, 0, 0, 1, 1), true);
        s.Add(KT.Enum(0x3151, b, a)); KT.F7Query(s, b, Ry(40, 0, 0, 1, 1), true);
        var t = new KeyboardTransactionsTransport(s); var p = new RoyuanProvider(t, t.Clock); Assert.Equal("royuan:4011", Assert.Single(await p.PollAsync()).Key);
        var row = Assert.Single(await p.PollAsync()); Assert.Equal(("royuan:4011", (int?)40, true), (row.Key, row.Level, row.Online)); t.Complete();
    }

    // AJAZZ alternate path: report 05, [0] = 5.
    [Theory]
    [InlineData(new byte[] { 5, 0, 80, 70, 0, 0, 1, 3 }, 70)]     // new: [2] is the online keyboard beside the mouse
    [InlineData(new byte[] { 5, 0, 80, 70, 0, 0, 1, 1 }, null)]   // types say keyboard only: refused as before
    [InlineData(new byte[] { 5, 0, 80, 70, 1, 0, 1, 3 }, null)]   // keyboard link down: [2] unexplained, refused as before
    [InlineData(new byte[] { 5, 0, 101, 70, 0, 0, 1, 3 }, null)]  // [2] is no level
    [InlineData(new byte[] { 5, 0, 80, 70, 0, 0, 1 }, null)]      // too short to carry the types
    [InlineData(new byte[] { 5, 0, 0, 70, 1, 0, 1, 2 }, 70)]      // the confirmed AJ159 shape is unchanged
    public void AjazzMouseLevelIsReadBesideAnOnlineKeyboardOnly(byte[] frame, int? expected) => Assert.Equal(expected, AjazzProvider.ParseSeriesReply(frame));

    [Theory]
    [InlineData(new byte[] { 5, 0, 80, 0, 0, 1, 1, 1 }, 80)]
    [InlineData(new byte[] { 5, 0, 80, 70, 0, 0, 1, 3 }, 80)]
    [InlineData(new byte[] { 5, 1, 80, 0, 0, 1, 1, 1 }, 80)]
    [InlineData(new byte[] { 5, 1, 80, 70, 0, 0, 1, 3 }, 80)]
    [InlineData(new byte[] { 5, 1, 80, 0x2e, 0, 1, 1, 3 }, 80)]
    [InlineData(new byte[] { 5, 0, 80, 0, 1, 1, 1, 1 }, null)]
    [InlineData(new byte[] { 5, 1, 80, 0, 1, 1, 1, 1 }, null)]
    [InlineData(new byte[] { 5, 1, 80, 0, 0, 1, 1 }, null)]
    [InlineData(new byte[] { 5, 0, 80, 0, 0, 1, 1, 2 }, null)]
    [InlineData(new byte[] { 0, 0, 80, 0, 0, 1, 1, 1 }, null)]
    [InlineData(new byte[] { 5, 2, 80, 0, 0, 1, 1, 1 }, null)]
    [InlineData(new byte[] { 5, 0xad, 80, 0, 0, 1, 1, 1 }, null)]
    [InlineData(new byte[] { 5, 1, 80, 0xff, 0, 1, 1, 1 }, null)]
    [InlineData(new byte[] { 5, 1, 80, 70, 0, 1, 1, 1 }, null)]
    [InlineData(new byte[] { 5, 1, 80, 101, 0, 1, 1, 3 }, null)]
    [InlineData(new byte[] { 5, 1, 80, 0, 0, 2, 1, 1 }, null)]
    [InlineData(new byte[] { 5, 1, 80, 0, 0, 1, 2, 1 }, null)]
    [InlineData(new byte[] { 5, 0, 70, 70, 1, 0, 1, 2 }, null)]
    public void AjazzKeyboardSlotNeedsTheReportIdItsLinkAndItsTypeBit(byte[] frame, int? expected) => Assert.Equal(expected, AjazzProvider.ParseSeriesKeyboard(frame));

    private static void AllNine(List<HidReplayStep> s, HidDeviceInfo d, byte[] reply) { s.Add(RP.Open(d)); foreach (int length in new[] { 33, 65, 67 }) { s.Add(RP.Send(RP.SeriesRequest(length))); foreach (int read in new[] { length, 65, 33 }) s.Add(RP.Feature(5, read, reply)); } s.Add(RP.Close()); }
    private static List<HidReplayStep> AltRound(HidDeviceInfo a) => [RP.Enum(0x249a), RP.Enum(0x248a), RP.Enum(0x3151, a)];

    [Theory]
    [InlineData((byte)0)] [InlineData((byte)1)]
    public async Task AjazzReceiverListsAKeyboardBesideTheMouseFromTheSameReply(byte canRead)
    {
        var a = RP.Alt(); var s = AltRound(a); RP.SeriesAsk(s, a, [5, canRead, 80, 70, 0, 0, 1, 3]); var t = new ReceiverPushTransport(s);
        var rows = await new AjazzProvider(t, t.Clock, t.Caps).PollAsync(); Assert.Equal(2, rows.Count);
        Assert.Equal(("ajazz:402d", (int?)70, true), (rows[0].Key, rows[0].Level, rows[0].Online));
        Assert.Equal(("ajazz:402d:keyboard", "Rongyuan 2.4 GHz keyboard", (int?)80, true, false, "keyboard", "ajazz"), (rows[1].Key, rows[1].Name, rows[1].Level, rows[1].Online, rows[1].ChargingKnown, rows[1].Kind, rows[1].Source)); t.Complete();
    }

    [Theory]
    [InlineData((byte)0)] [InlineData((byte)1)]
    public async Task AjazzKeyboardOnlyReplyKeepsEveryMouseReadAndListsTheKeyboard(byte canRead)
    {
        var a = RP.Alt(pid: 0x5031) with { Product = "2.4G Wireless Mouse" }; var s = AltRound(a); AllNine(s, a, [5, canRead, 80, 0, 0, 1, 1, 1]); var t = new ReceiverPushTransport(s);
        var rows = await new AjazzProvider(t, t.Clock, t.Caps).PollAsync(); Assert.Equal(2, rows.Count);
        Assert.Equal(("ajazz:5031", (int?)null, false), (rows[0].Key, rows[0].Level, rows[0].Online));
        Assert.Equal(("ajazz:5031:keyboard", "Rongyuan 2.4 GHz keyboard", (int?)80, true), (rows[1].Key, rows[1].Name, rows[1].Level, rows[1].Online)); t.Complete();
    }

    [Fact]
    public async Task AjazzCancelledPollRestoresTheSeenKeyboardSlot()
    {
        var a = RP.Alt(); var b = RP.Alt("alt2", 0x5031); var s = new List<HidReplayStep> { RP.Enum(0x249a), RP.Enum(0x248a), RP.Enum(0x3151, a, b) }; AllNine(s, a, [5, 0, 80, 0, 0, 1, 1, 1]); AllNine(s, b, [5, 0, 70, 0, 0, 1, 1, 1]);
        s.AddRange(AltRound(a)); RP.SeriesAsk(s, a, RP.SeriesReply());
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps); using var c = new CancellationTokenSource(); int reads = 0; t.Clock.OnTimeRead = () => { if (++reads == 2) c.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); t.Clock.OnTimeRead = null; Assert.Equal("ajazz:402d", Assert.Single(await p.PollAsync()).Key); t.Complete();
    }

    [Theory]
    [InlineData(false, "alt2")] [InlineData(true, "alt")]
    public async Task AjazzReplacementReceiverDoesNotShowTheOldReceiversKeptKeyboard(bool emptyPollBetween, string bPath)
    {
        var a = RP.Alt(); var b = RP.Alt(bPath); var s = AltRound(a); RP.SeriesAsk(s, a, [5, 0, 76, 70, 0, 0, 1, 3]);
        if (emptyPollBetween) s.AddRange([RP.Enum(0x249a), RP.Enum(0x248a), RP.Enum(0x3151)]); s.AddRange(AltRound(b)); RP.SeriesAsk(s, b, RP.SeriesReply(60));
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps); Assert.Equal(76, (await p.PollAsync())[1].Level);
        if (emptyPollBetween) Assert.Empty(await p.PollAsync());
        var row = Assert.Single(await p.PollAsync()); Assert.Equal(("ajazz:402d", (int?)60, true), (row.Key, row.Level, row.Online)); t.Complete();
    }

    [Fact]
    public async Task AjazzKeyboardRowIsNamedAfterTheReceiverItWasReadFrom()
    {
        // B became the chosen receiver; next poll A (same id, another name) is listed first, but B is
        // the one asked, so the keyboard row carries B's name with B's level.
        var a = RP.Alt() with { Product = "Alpha Pad" }; var b = RP.Alt("alt2") with { Product = "Beta Pad" }; var s = AltRound(b); RP.SeriesAsk(s, b, [5, 0, 80, 70, 0, 0, 1, 3]);
        s.AddRange([RP.Enum(0x249a), RP.Enum(0x248a), RP.Enum(0x3151, a, b)]); RP.SeriesAsk(s, b, [5, 0, 81, 70, 0, 0, 1, 3]);
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps); Assert.Equal("Beta Pad (keyboard)", (await p.PollAsync())[1].Name);
        var rows = await p.PollAsync(); Assert.Equal(("ajazz:402d:keyboard", "Beta Pad (keyboard)", (int?)81, true), (rows[1].Key, rows[1].Name, rows[1].Level, rows[1].Online)); t.Complete();
    }

    [Fact]
    public async Task AjazzReceiverKeepsItsGreyedKeyboardAcrossAFailedEnumeration()
    {
        var a = RP.Alt(); var s = AltRound(a); RP.SeriesAsk(s, a, [5, 0, 76, 70, 0, 0, 1, 3]);
        s.AddRange([RP.Enum(0x249a), RP.Enum(0x248a), RP.Enum(0x3151) with { Failure = new IOException("enumerate failed") }]); s.AddRange(AltRound(a)); RP.SeriesAsk(s, a, RP.SeriesReply(60));
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps); Assert.Equal(76, (await p.PollAsync())[1].Level); Assert.Empty(await p.PollAsync());
        var rows = await p.PollAsync(); Assert.Equal(new[] { ("ajazz:402d", (int?)60, true), ("ajazz:402d:keyboard", (int?)76, false) }, rows.Select(x => (x.Key, x.Level, x.Online))); t.Complete();
    }

    [Theory]
    [InlineData((byte)0)] [InlineData((byte)1)]
    public async Task AjazzKeyboardNeverSeenGetsNoRowAndGoesGreyAfterBeingSeen(byte canRead)
    {
        byte[] mouseOnly = [5, canRead, 0, 70, 1, 0, 1, 2];
        var a = RP.Alt(); var s = AltRound(a); RP.SeriesAsk(s, a, mouseOnly); s.AddRange(AltRound(a)); RP.SeriesAsk(s, a, [5, canRead, 80, 70, 0, 0, 1, 3]);
        for (int i = 0; i < 2; i++) { s.AddRange(AltRound(a)); RP.SeriesAsk(s, a, mouseOnly); }
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        Assert.Equal("ajazz:402d", Assert.Single(await p.PollAsync()).Key); await p.PollAsync();
        t.Clock.Milliseconds = 299999; var rows = await p.PollAsync(); Assert.Equal(("ajazz:402d:keyboard", (int?)80, false), (rows[1].Key, rows[1].Level, rows[1].Online));
        t.Clock.Milliseconds = 300000; Assert.Equal("ajazz:402d", Assert.Single(await p.PollAsync()).Key);
        Assert.Equal(80, p.SnapshotState().AltKeyboards!["ajazz:402d:keyboard"].Level); t.Complete();
    }
}
