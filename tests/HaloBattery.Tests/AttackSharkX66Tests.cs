using HaloBattery.Core.Transport;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.KeyboardReceiversTestWire;

namespace HaloBattery.Tests;

public sealed class AttackSharkX66Tests
{
    [Theory]
    [InlineData(0)] [InlineData(100)] [InlineData(101)]
    public void TruncatedTailWithoutChecksumIsAcceptedButPrefixLevelAndMinimumLengthAreChecked(byte level)
    {
        Assert.Equal(SonixRequest(), AttackSharkX66Provider.MakeRequest()); Assert.Equal(level <= 100 ? (int?)level : null, AttackSharkX66Provider.ParseReply(new byte[] { 0x20, 1, 0, level, 255 }));
        Assert.Equal(level <= 100 ? (int?)level : null, AttackSharkX66Provider.ParseReply(SonixReply(level))); Assert.Null(AttackSharkX66Provider.ParseReply([0x20, 1, 0, level]));
    }
    [Fact]
    public async Task SilenceUsesExactlyOneWriteEightReadsAndNoResendOrDelay()
    {
        var a = X66(); var s = new List<HidReplayStep> { Open(a), Write(SonixRequest()) }; for (int i = 0; i < 8; i++) s.Add(Read(33, 300)); s.Add(Close()); var t = new KeyboardTransactionsTransport(s);
        Assert.Null(await new AttackSharkX66Provider(t, t.Clock).AskAsync(a.Path)); Assert.Empty(t.Clock.Delays); Assert.Equal(2400, t.Clock.Milliseconds); t.Complete();
    }
    [Theory]
    [InlineData(-1, false)] [InlineData(0, true)] [InlineData(32, true)]
    public async Task NegativeRefusesButZeroAndShortNonnegativeWritesStillRead(int count, bool accepted)
    {
        var a = X66(); var s = new List<HidReplayStep> { Open(a), Write(SonixRequest(), result: count) }; if (accepted) s.Add(Read(33, 300, SonixReply(64))); s.Add(Close()); var t = new KeyboardTransactionsTransport(s);
        Assert.Equal(accepted ? 64 : (int?)null, await new AttackSharkX66Provider(t, t.Clock).AskAsync(a.Path)); t.Complete();
    }
    [Fact]
    public async Task ReadErrorsConsumeAttemptAndContinueWithoutRewriting()
    {
        var a = X66(); var t = new KeyboardTransactionsTransport([Open(a), Write(SonixRequest()), Read(33, 300) with { Failure = new IOException("busy") }, Read(33, 300, [0xff]), Read(33, 300, SonixReply(64)), Close()]);
        Assert.Equal(64, await new AttackSharkX66Provider(t, t.Clock).AskAsync(a.Path)); t.Complete();
    }
    [Fact]
    public async Task CaseInsensitiveSubstringDoesNotRequireInterfaceThreeAndFirstValidCollectionWins()
    {
        var a = X66() with { InterfaceNumber = 7, Product = "keyboard x66 alias" }; var b = X66("b"); var s = new List<HidReplayStep> { Enum(0x0c45, X66("bad") with { Product = "OTHER" }, a, b) }; X66Query(s, a, 62); var t = new KeyboardTransactionsTransport(s);
        var r = Assert.Single(await new AttackSharkX66Provider(t, t.Clock).PollAsync()); Assert.Equal(62, r.Level); Assert.Equal("attackshark", r.Source); Assert.False(r.ChargingKnown); Assert.True(r.WakeOnInput); t.Complete();
    }
    [Fact]
    public async Task AbsenceRetainsHistoryButOnlyPresentSilentReceiverShowsItStrictlyBelow300Seconds()
    {
        var a = X66(); var s = new List<HidReplayStep> { Enum(0x0c45, a) }; X66Query(s, a, 62); s.Add(Enum(0x0c45)); for (int i = 0; i < 2; i++) { s.Add(Enum(0x0c45, a)); s.Add(Open(a)); s.Add(Write(SonixRequest(), result: -1)); s.Add(Close()); }
        var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock); await p.PollAsync(); Assert.Empty(await p.PollAsync()); t.Clock.Milliseconds = 300299;
        var r = Assert.Single(await p.PollAsync()); Assert.Equal(62, r.Level); Assert.False(r.Online); Assert.True(r.WakeOnInput); t.Clock.Milliseconds = 300300; r = Assert.Single(await p.PollAsync()); Assert.Null(r.Level); Assert.False(r.WakeOnInput); t.Complete();
    }
    [Fact]
    public async Task CancellationAfterCloseDoesNotReplaceKeptHistory()
    {
        var a = X66(); var s = new List<HidReplayStep> { Enum(0x0c45, a) }; X66Query(s, a, 62); s.Add(Enum(0x0c45, a)); X66Query(s, a, 90); var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock); await p.PollAsync(); var old = p.SnapshotLast(); using var c = new CancellationTokenSource(); t.AfterClose = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); Assert.Equal(old, p.SnapshotLast()); t.Complete();
    }
    // ---------------------------------------------------------------- #723 AJAZZ AK980 PRO

    // The reporter's whole 0c45:fefe dongle, from the #723 diagnostics: five interfaces, the
    // Sonix battery collection on interface 3 and the unused ff59:0061 one on interface 4.
    private static HidDeviceInfo[] Ak980Dongle(string product = "AJAZZ AK980 PRO 2.4G") =>
    [
        Info(0x0c45, 0xfefe, "if0", 0x0001, 0x06, 0, product), Info(0x0c45, 0xfefe, "if1", 0x0001, 0x02, 1, product),
        Info(0x0c45, 0xfefe, "if2a", 0x000c, 0x01, 2, product), Info(0x0c45, 0xfefe, "if2b", 0x0001, 0x80, 2, product),
        Info(0x0c45, 0xfefe, "if2c", 0x0001, 0x0e, 2, product), Info(0x0c45, 0xfefe, "if2d", 0xffff, 0x01, 2, product),
        Info(0x0c45, 0xfefe, "if2e", 0x0001, 0x06, 2, product), Info(0x0c45, 0xfefe, "if3", 0xff60, 0x61, 3, product),
        Info(0x0c45, 0xfefe, "if4", 0xff59, 0x61, 4, product),
    ];

    [Fact]
    public async Task RemovingOneReceiverPreservesOnlyItsOwnHistoryWhenItReconnectsSilent()
    {
        var x = X66("x66");
        var a = Ak980Dongle()[7];
        Assert.Empty(AttackSharkX66Provider.Pick([a with { InterfaceNumber = 4 }]));
        var steps = new List<HidReplayStep> { Enum(0x0c45, x, a) };
        X66Query(steps, x, 40);
        X66Query(steps, a, 80);
        steps.Add(Enum(0x0c45, x));
        X66Query(steps, x, 39);
        steps.Add(Enum(0x0c45, a));
        steps.Add(Open(a));
        steps.Add(Write(SonixRequest(), result: -1));
        steps.Add(Close());
        var t = new KeyboardTransactionsTransport(steps);
        var p = new AttackSharkX66Provider(t, t.Clock);
        Assert.Equal(2, (await p.PollAsync()).Count);
        Assert.Equal(39, Assert.Single(await p.PollAsync()).Level);
        Assert.Equal(80, p.SnapshotLast("ajazz:ak980")?.Level);
        var replugged = Assert.Single(await p.PollAsync());
        Assert.Equal(80, replugged.Level);
        Assert.False(replugged.Online);
        Assert.Equal(39, p.SnapshotLast()!.Value.Level);
        t.Complete();
    }

    [Fact]
    public async Task Ak980ProDongleIsAskedOnlyOnItsSonixCollectionUnderItsOwnKey()
    {
        var dongle = Ak980Dongle(); var s = new List<HidReplayStep> { Enum(0x0c45, dongle) }; X66Query(s, dongle[7], 71); var t = new KeyboardTransactionsTransport(s);
        var r = Assert.Single(await new AttackSharkX66Provider(t, t.Clock).PollAsync());
        Assert.Equal(("ajazz:ak980", "AJAZZ AK980 PRO", (int?)71, "keyboard", false), (r.Key, r.Name, r.Level, r.Kind, r.ChargingKnown)); t.Complete();
    }

    [Fact]
    public async Task X66AndAk980DonglesTogetherGiveTwoIconsAndKeepSeparateHistory()
    {
        var x66 = X66("x66"); var dongle = Ak980Dongle(); var s = new List<HidReplayStep> { Enum(0x0c45, [x66, .. dongle]) }; X66Query(s, x66, 40); X66Query(s, dongle[7], 80);
        s.Add(Enum(0x0c45, [x66, .. dongle])); X66Query(s, x66, 39); s.Add(Open(dongle[7])); s.Add(Write(SonixRequest(), result: -1)); s.Add(Close());
        var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock);
        Assert.Equal(new (string, int?)[] { ("attackshark:x66", 40), ("ajazz:ak980", 80) }, (await p.PollAsync()).Select(d => (d.Key, d.Level)));
        var second = await p.PollAsync(); Assert.Equal(new (string, int?, bool)[] { ("attackshark:x66", 39, true), ("ajazz:ak980", 80, false) }, second.Select(d => (d.Key, d.Level, d.Online)));
        Assert.Equal(80, p.SnapshotLast("ajazz:ak980")!.Value.Level); Assert.Equal(39, p.SnapshotLast()!.Value.Level); t.Complete();
    }

    [Theory]
    [InlineData("AJAZZ AK980 PRO 2.4G", "ajazz:ak980", "AJAZZ AK980 PRO")]
    [InlineData("ak980 v2 2.4g", "ajazz:ak980", "ak980 v2")]
    [InlineData("X66 2.4G", "attackshark:x66", "ATTACKSHARK X66")]
    [InlineData("GS3075T 2.4G", null, "")]
    [InlineData(null, null, "")]
    public void OnlyX66AndAk980ReceiversAreClaimedAndTheAk980KeepsItsOwnName(string? product, string? key, string name)
    {
        Assert.Equal(key, AttackSharkX66Provider.KeyOf(product)); Assert.Equal(name, AttackSharkX66Provider.DisplayName(product));
        var gs = Info(0x0c45, 0xfefe, "gs", 0xff60, 0x61, 3, product); Assert.Equal(key is not null, AttackSharkX66Provider.Pick([gs]).Count == 1);
    }

    [Fact]
    public async Task AReplyInAnotherLayoutIsLoggedOnceAndNotShown()
    {
        var dongle = Ak980Dongle(); var s = new List<HidReplayStep> { Open(dongle[7]), Write(SonixRequest()), Read(33, 300, [0x55, 0x10, 0x18, 0, 0x40]), Read(33, 300, [0x55, 0x10, 0x18, 0, 0x40]) };
        for (int i = 0; i < 6; i++) s.Add(Read(33, 300)); s.Add(Close()); var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock);
        Assert.Null(await p.AskAsync(dongle[7].Path)); Assert.Single(p.Diagnostics, line => line == "    other reply: 55 10 18 00 40"); t.Complete();
    }

    // #781 review: the AK980 PRO and the AK980 V2 share the key ajazz:ak980. A silent receiver
    // whose answer is refused (write -1) must not show the level another receiver gave.
    private static void Silent(List<HidReplayStep> s, HidDeviceInfo a) { s.Add(Open(a)); s.Add(Write(SonixRequest(), result: -1)); s.Add(Close()); }

    [Fact]
    public async Task UnpluggingTheProAndPluggingInASilentV2DoesNotShowTheProLevelButTheProReplugStillDoes()
    {
        var pro = Ak980Dongle(); var v2 = Ak980Dongle("AJAZZ AK980 V2 2.4G"); var s = new List<HidReplayStep> { Enum(0x0c45, pro) }; X66Query(s, pro[7], 54);
        s.Add(Enum(0x0c45)); s.Add(Enum(0x0c45, v2)); Silent(s, v2[7]); s.Add(Enum(0x0c45, pro)); Silent(s, pro[7]);
        var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock);
        Assert.Equal(54, Assert.Single(await p.PollAsync()).Level); t.Clock.Milliseconds = 15000; Assert.Empty(await p.PollAsync()); t.Clock.Milliseconds = 30000;
        var v = Assert.Single(await p.PollAsync()); Assert.Equal(("ajazz:ak980", "AJAZZ AK980 V2", (int?)null, false, false), (v.Key, v.Name, v.Level, v.Online, v.WakeOnInput));
        t.Clock.Milliseconds = 45000; var back = Assert.Single(await p.PollAsync()); Assert.Equal(("AJAZZ AK980 PRO", (int?)54, false, true), (back.Name, back.Level, back.Online, back.WakeOnInput)); t.Complete();
    }

    [Fact]
    public async Task SwappingTheProForASilentV2BetweenTwoPollsDoesNotShowTheProLevel()
    {
        var pro = Ak980Dongle(); var v2 = Ak980Dongle("AJAZZ AK980 V2 2.4G"); var s = new List<HidReplayStep> { Enum(0x0c45, pro) }; X66Query(s, pro[7], 54); s.Add(Enum(0x0c45, v2)); Silent(s, v2[7]);
        var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock); await p.PollAsync(); t.Clock.Milliseconds = 15000;
        var v = Assert.Single(await p.PollAsync()); Assert.Equal(("AJAZZ AK980 V2", (int?)null), (v.Name, v.Level)); Assert.Equal(54, p.SnapshotLast("ajazz:ak980")!.Value.Level); t.Complete();
    }

    [Fact]
    public async Task AFailedEnumerationKeepsTheProReadingForTheSameReceiver()
    {
        var pro = Ak980Dongle(); var s = new List<HidReplayStep> { Enum(0x0c45, pro) }; X66Query(s, pro[7], 54); s.Add(Enum(0x0c45) with { Failure = new IOException("enumerate") }); s.Add(Enum(0x0c45, pro)); Silent(s, pro[7]);
        var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock); await p.PollAsync(); var old = p.SnapshotLast("ajazz:ak980");
        Assert.Empty(await p.PollAsync()); Assert.Equal(old, p.SnapshotLast("ajazz:ak980")); var r = Assert.Single(await p.PollAsync()); Assert.Equal(("AJAZZ AK980 PRO", (int?)54, false), (r.Name, r.Level, r.Online)); t.Complete();
    }

    [Fact]
    public async Task WithBothReceiversPluggedInTheIconIsNamedAfterTheReceiverWhoseLevelItShows()
    {
        var v2 = Ak980Dongle("AJAZZ AK980 V2 2.4G").Select(d => d with { Path = [.. d.Path, (byte)'2'] }).ToArray(); var pro = Ak980Dongle(); var s = new List<HidReplayStep> { Enum(0x0c45, [.. v2, .. pro]) }; Silent(s, v2[7]); X66Query(s, pro[7], 54);
        s.Add(Enum(0x0c45, [.. v2, .. pro])); Silent(s, v2[7]); Silent(s, pro[7]); var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock);
        var live = Assert.Single(await p.PollAsync()); Assert.Equal(("AJAZZ AK980 PRO", (int?)54, true), (live.Name, live.Level, live.Online));
        var held = Assert.Single(await p.PollAsync()); Assert.Equal(("AJAZZ AK980 PRO", (int?)54, false), (held.Name, held.Level, held.Online)); t.Complete();
    }

    // Second #781 review: two AK980 PRO receivers have the same product string. A silent
    // second receiver (other HID paths) must not show the level the first one gave.
    private static HidDeviceInfo[] SecondPro() => Ak980Dongle().Select(d => d with { Path = [.. d.Path, (byte)'b'] }).ToArray();

    [Fact]
    public async Task SwappingOneProReceiverForASilentSecondProBetweenTwoPollsShowsNoLevel()
    {
        var first = Ak980Dongle(); var second = SecondPro(); var s = new List<HidReplayStep> { Enum(0x0c45, first) }; X66Query(s, first[7], 54); s.Add(Enum(0x0c45, second)); Silent(s, second[7]);
        var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock); Assert.Equal(54, Assert.Single(await p.PollAsync()).Level); t.Clock.Milliseconds = 15000;
        var r = Assert.Single(await p.PollAsync()); Assert.Equal(("ajazz:ak980", "AJAZZ AK980 PRO", (int?)null, false, false, false), (r.Key, r.Name, r.Level, r.Online, r.WakeOnInput, r.ChargingKnown)); t.Complete();
    }

    [Fact]
    public async Task UnpluggingOneProAndPluggingInASilentSecondProShowsNoLevelButTheFirstProBackStillDoes()
    {
        var first = Ak980Dongle(); var second = SecondPro(); var s = new List<HidReplayStep> { Enum(0x0c45, first) }; X66Query(s, first[7], 54);
        s.Add(Enum(0x0c45)); s.Add(Enum(0x0c45, second)); Silent(s, second[7]); s.Add(Enum(0x0c45, first)); Silent(s, first[7]);
        var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock);
        Assert.Equal(54, Assert.Single(await p.PollAsync()).Level); t.Clock.Milliseconds = 15000; Assert.Empty(await p.PollAsync()); t.Clock.Milliseconds = 30000;
        var other = Assert.Single(await p.PollAsync()); Assert.Equal(("AJAZZ AK980 PRO", (int?)null, false, false), (other.Name, other.Level, other.Online, other.WakeOnInput));
        t.Clock.Milliseconds = 45000; var back = Assert.Single(await p.PollAsync()); Assert.Equal(("AJAZZ AK980 PRO", (int?)54, false, true), (back.Name, back.Level, back.Online, back.WakeOnInput)); t.Complete();
    }
}
