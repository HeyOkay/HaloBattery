using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.AuroraMouseWire;

namespace HaloBattery.Tests;

// #766: LAMZU Orbital 8K Dongle (37B0:0048, the LM20 receiver in LAMZU's own model table) and
// the LM20 cables, read with the Maya X / WLmouse Aurora feature exchange.
public sealed class LamzuDongleV2Tests
{
    // The reporter's whole receiver from the #766 diagnostics: the battery collection is the
    // ffff:0000 one on interface 2; interface 1 also carries ffa0:0001 and ffff:0001.
    private static HidDeviceInfo[] Orbital() =>
    [
        Info(0x37b0, 0x0048, "o-if0", 0x0001, 0x02, 0, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if1a", 0x000c, 0x01, 1, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if1b", 0x0001, 0x80, 1, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if1c", 0xffa0, 0x01, 1, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if1d", 0xffff, 0x01, 1, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if1e", 0x0001, 0x06, 1, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if2", 0xffff, 0x00, 2, "LAMZU Orbital 8K Dongle"),
    ];

    [Fact]
    public async Task OrbitalDongleIsReadOnItsInterfaceTwoCollectionUnderItsOwnIcon()
    {
        var o = Orbital(); var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(71, 1));
        var t = new AuroraMouseTransport(s); var r = Assert.Single(await new LamzuDongleV2Provider(t, t.Clock).PollAsync());
        Assert.Equal(("lamzu:37b00048", "LAMZU Orbital 8K Dongle", (int?)71, true, true, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Kind)); t.Complete();
    }

    [Fact]
    public async Task SilentReceiverKeepsTheLastReadingAsleepBelowThreeHundredSeconds()
    {
        var o = Orbital(); var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(55)); s.Add(Enum(0x37b0, o)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, o)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync();
        var kept = Assert.Single(await p.PollAsync()); Assert.Equal((55, false, true), (kept.Level ?? -1, kept.Online, kept.Asleep));
        t.Clock.Milliseconds += 300000; Assert.Empty(await p.PollAsync()); t.Complete();
    }

    [Fact]
    public async Task TachiAndOtherLamzuIdsAreNeverOpened()
    {
        // The Tachi (37B0:000C) stays with its own held reader, and its other receiver and cable
        // (000B / 0005) stay out with it. 0034 is in no table. (The 8K Dongle V2 002E, the Thorn V2's
        // 0032 / 0040 and the Maya M's 002C are read since the BatteryTray port: BatteryTrayLamzuPortTests.)
        var t = new AuroraMouseTransport([Enum(0x37b0, Tachi(), Info(0x37b0, 0x000b, "tachi-other-receiver"), Info(0x37b0, 0x0005, "tachi-cable"),
            Info(0x37b0, 0x0034, "unlisted", 0xffff, 0x00, 2, "LAMZU DM198"))]);
        Assert.Empty(await new LamzuDongleV2Provider(t, t.Clock).PollAsync()); t.Complete();
    }

    [Fact]
    public async Task AReplyFromAnotherExchangeIsLoggedOnce()
    {
        var o = Orbital(); var other = AuroraReply(); other[6] = 0x08; var s = new List<HidReplayStep> { Enum(0x37b0, o), Open(o[6]), Send(), Feature(other) };
        for (int i = 0; i < 9; i++) s.Add(Feature(other)); s.Add(Close());
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); Assert.Empty(await p.PollAsync());
        Assert.Single(p.Diagnostics, line => line.StartsWith("    other reply: ", StringComparison.Ordinal)); t.Complete();
    }

    // #766: with the cable in, the reporter's mouse also enumerates as 37B0:0044 "LAMZU Maya X V2"
    // (same ffff:0000 on interface 2) next to the Orbital dongle, which then gets no a1 reply.
    private static HidDeviceInfo[] MayaXCable() =>
    [
        Info(0x37b0, 0x0044, "c-if0", 0x0001, 0x02, 0, "LAMZU Maya X V2"),
        Info(0x37b0, 0x0044, "c-if1a", 0x0001, 0x06, 1, "LAMZU Maya X V2"),
        Info(0x37b0, 0x0044, "c-if1b", 0xffa0, 0x01, 1, "LAMZU Maya X V2"),
        Info(0x37b0, 0x0044, "c-if1c", 0xffff, 0x01, 1, "LAMZU Maya X V2"),
        Info(0x37b0, 0x0044, "c-if2", 0xffff, 0x00, 2, "LAMZU Maya X V2"),
    ];

    // Another LM20 cable with the same layout (only the id, the paths and the product differ).
    private static HidDeviceInfo[] Cable(int pid, string tag, string product) =>
    [
        Info(0x37b0, pid, tag + "-if0", 0x0001, 0x02, 0, product),
        Info(0x37b0, pid, tag + "-if1c", 0xffff, 0x01, 1, product),
        Info(0x37b0, pid, tag + "-if2", 0xffff, 0x00, 2, product),
    ];

    private static (string Key, string Name, int Level, bool Charging, bool Online, bool Asleep) Row(HaloBattery.Core.Abstractions.DeviceStatus r) =>
        (r.Key, r.Name, r.Level ?? -1, r.Charging, r.Online, r.Asleep);

    [Fact]
    public async Task ReportersHandoffKeepsOneOrbitalIconThroughout()
    {
        // #766 reporter's sequence: on the dongle, cable in (the dongle goes silent, charging),
        // cable out with the mouse not yet back on the dongle, then the dongle answers again.
        var o = Orbital(); var c = MayaXCable(); HidDeviceInfo[] both = [.. o, .. c];
        var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(80));
        s.Add(Enum(0x37b0, both)); MayaQuery(s, c[4], AuroraReply(81, 1)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, both)); MayaQuery(s, c[4], AuroraReply(83, 1)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, o)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, o)); MayaQuery(s, o[6], AuroraReply(84));
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock);
        Assert.Equal(("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 80, false, true, false), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("lamzu:37b00048", "LAMZU Maya X V2 (wired)", 81, true, true, false), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("lamzu:37b00048", "LAMZU Maya X V2 (wired)", 83, true, true, false), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("lamzu:37b00048", "LAMZU Maya X V2 (wired)", 83, true, false, true), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 84, false, true, false), Row(Assert.Single(await p.PollAsync()))); t.Complete();
    }

    [Fact]
    public async Task TwoDifferentCablesWithoutTheDongleAreBothReadUnderTheirOwnIcons()
    {
        // Review on #810: a wired Maya X must not hide a wired Maya next to it.
        var c = MayaXCable(); var m = Cable(0x0050, "maya", "LAMZU Maya"); HidDeviceInfo[] both = [.. c, .. m];
        var s = new List<HidReplayStep> { Enum(0x37b0, both) }; MayaQuery(s, c[4], AuroraReply(61, 1)); MayaQuery(s, m[2], AuroraReply(62));
        var t = new AuroraMouseTransport(s); var r = await new LamzuDongleV2Provider(t, t.Clock).PollAsync();
        Assert.Equal([("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 61, true, true, false), ("lamzu:37b00050", "LAMZU Maya (wired)", 62, false, true, false)],
            r.Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task LoneCableWithoutTheDongleKeepsItsOwnIcon()
    {
        var c = MayaXCable(); var s = new List<HidReplayStep> { Enum(0x37b0, c) }; MayaQuery(s, c[4], AuroraReply(96, 1));
        var t = new AuroraMouseTransport(s); var r = Assert.Single(await new LamzuDongleV2Provider(t, t.Clock).PollAsync());
        Assert.Equal(("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 96, true, true, false), Row(r)); t.Complete();
    }

    [Fact]
    public async Task CableNextToAnAnsweringDongleIsAnotherMouse()
    {
        // The dongle is asked even though the cable answered, and its reply keeps both icons.
        var o = Orbital(); var c = MayaXCable(); HidDeviceInfo[] both = [.. o, .. c];
        var s = new List<HidReplayStep> { Enum(0x37b0, both) }; MayaQuery(s, c[4], AuroraReply(96, 1)); MayaQuery(s, o[6], AuroraReply(40));
        var t = new AuroraMouseTransport(s); var r = await new LamzuDongleV2Provider(t, t.Clock).PollAsync();
        Assert.Equal([("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 96, true, true, false), ("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 40, false, true, false)],
            r.Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task TwoCablesAndASilentDongleAreNotFolded()
    {
        // The dongle answers, then two cables appear as it goes silent: which one left the dongle is
        // unknown, so each keeps its own icon and the dongle keeps its own greyed reading, also after
        // one of the two cables is unplugged.
        var o = Orbital(); var c = MayaXCable(); var m = Cable(0x0050, "maya", "LAMZU Maya"); HidDeviceInfo[] all = [.. o, .. c, .. m], two = [.. o, .. m];
        var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(40));
        s.Add(Enum(0x37b0, all)); MayaQuery(s, c[4], AuroraReply(61, 1)); MayaQuery(s, m[2], AuroraReply(62)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, two)); MayaQuery(s, m[2], AuroraReply(63)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync(); var r = await p.PollAsync();
        Assert.Equal([("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 61, true, true, false), ("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 40, false, false, true),
            ("lamzu:37b00050", "LAMZU Maya (wired)", 62, false, true, false)], r.Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal));
        Assert.Equal([("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 40, false, false, true), ("lamzu:37b00050", "LAMZU Maya (wired)", 63, false, true, false)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal)); t.Complete();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoNewCablesWithStaggeredFirstRepliesFoldNeither(bool mayaXSlow)
    {
        // Review on #810: two cables appear as the dongle goes silent, but only one answers on that poll.
        // Both were enumerated in the handoff window, so which one left the dongle is unknown: the faster
        // cable doesn't take the Orbital icon, and the slower one doesn't take it a poll later either.
        var o = Orbital(); var c = MayaXCable(); var m = Cable(0x0050, "maya", "LAMZU Maya"); HidDeviceInfo[] all = [.. o, .. c, .. m];
        var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(40));
        s.Add(Enum(0x37b0, all)); MayaQuery(s, c[4], mayaXSlow ? null : AuroraReply(61, 1)); MayaQuery(s, m[2], mayaXSlow ? AuroraReply(62) : null); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, all)); MayaQuery(s, c[4], AuroraReply(60, 1)); MayaQuery(s, m[2], AuroraReply(63)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync();
        (string, string, int, bool, bool, bool) orbital = ("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 40, false, false, true);
        (string, string, int, bool, bool, bool) first = mayaXSlow ? ("lamzu:37b00050", "LAMZU Maya (wired)", 62, false, true, false)
            : ("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 61, true, true, false);
        Assert.Equal([.. new[] { orbital, first }.OrderBy(x => x.Item1, StringComparer.Ordinal)], (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal));
        Assert.Equal([("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 60, true, true, false), orbital, ("lamzu:37b00050", "LAMZU Maya (wired)", 63, false, true, false)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal));
        Assert.Equal(("LAMZU Orbital 8K Dongle", 40, false), p.SnapshotState() is { } kept ? (kept.Name, kept.Level, kept.Charging) : default); t.Complete();
    }

    [Fact]
    public async Task WiredMayaStaysOnItsOwnIconWhenTheWirelessMayaXSleeps()
    {
        // Review on #810: a wired Maya and a different wireless Maya X on the Orbital dongle both answer;
        // the wireless mouse sleeps while the wired one stays connected, then wakes again. The cable was
        // there while the dongle answered, so it is another mouse: two icons throughout, and the dongle's
        // icon never holds the wired Maya's charge.
        var o = Orbital(); var m = Cable(0x0050, "maya", "LAMZU Maya"); HidDeviceInfo[] both = [.. o, .. m];
        var s = new List<HidReplayStep> { Enum(0x37b0, both) }; MayaQuery(s, m[2], AuroraReply(62, 1)); MayaQuery(s, o[6], AuroraReply(40));
        s.Add(Enum(0x37b0, both)); MayaQuery(s, m[2], AuroraReply(63, 1)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, both)); MayaQuery(s, m[2], AuroraReply(64, 1)); MayaQuery(s, o[6], AuroraReply(39));
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock);
        Assert.Equal([("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 40, false, true, false), ("lamzu:37b00050", "LAMZU Maya (wired)", 62, true, true, false)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal));
        Assert.Equal([("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 40, false, false, true), ("lamzu:37b00050", "LAMZU Maya (wired)", 63, true, true, false)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal));
        Assert.Equal(("LAMZU Orbital 8K Dongle", 40, false), p.SnapshotState() is { } kept ? (kept.Name, kept.Level, kept.Charging) : default);
        Assert.Equal([("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 39, false, true, false), ("lamzu:37b00050", "LAMZU Maya (wired)", 64, true, true, false)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task CablePresentWhileTheDongleAnsweredStaysApartEvenIfItFirstAnswersLater()
    {
        // Same as the review sequence, but the wired Maya misses its first reply: it was plugged in while
        // the dongle answered, so it is still another mouse when the dongle goes silent.
        var o = Orbital(); var m = Cable(0x0050, "maya", "LAMZU Maya"); HidDeviceInfo[] both = [.. o, .. m];
        var s = new List<HidReplayStep> { Enum(0x37b0, both) }; MayaQuery(s, m[2], null); MayaQuery(s, o[6], AuroraReply(40));
        s.Add(Enum(0x37b0, both)); MayaQuery(s, m[2], AuroraReply(63, 1)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock);
        Assert.Equal("lamzu:37b00048", Assert.Single(await p.PollAsync()).Key);
        Assert.Equal([("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 40, false, false, true), ("lamzu:37b00050", "LAMZU Maya (wired)", 63, true, true, false)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task SecondCableAfterTheHandoffKeepsItsOwnIcon()
    {
        // The Orbital icon already holds the handed-off cable; a cable plugged in one poll later doesn't
        // take it as well.
        var o = Orbital(); var c = MayaXCable(); var m = Cable(0x0050, "maya", "LAMZU Maya"); HidDeviceInfo[] two = [.. o, .. c], three = [.. o, .. c, .. m];
        var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(80));
        s.Add(Enum(0x37b0, two)); MayaQuery(s, c[4], AuroraReply(81, 1)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, three)); MayaQuery(s, c[4], AuroraReply(82, 1)); MayaQuery(s, m[2], AuroraReply(62)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync();
        Assert.Equal("lamzu:37b00048", Assert.Single(await p.PollAsync()).Key);
        Assert.Equal([("lamzu:37b00048", "LAMZU Maya X V2 (wired)", 82, true, true, false), ("lamzu:37b00050", "LAMZU Maya (wired)", 62, false, true, false)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task CableAppearingThePollAfterTheDongleWentSilentIsTheHandoff()
    {
        // The dongle can stop answering a moment before Windows lists the cable: a cable that appears in
        // the next poll still takes the dongle's icon.
        var o = Orbital(); var c = MayaXCable(); HidDeviceInfo[] both = [.. o, .. c];
        var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(80));
        s.Add(Enum(0x37b0, o)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, both)); MayaQuery(s, c[4], AuroraReply(81, 1)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync();
        Assert.Equal(("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 80, false, false, true), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("lamzu:37b00048", "LAMZU Maya X V2 (wired)", 81, true, true, false), Row(Assert.Single(await p.PollAsync()))); t.Complete();
    }

    [Fact]
    public async Task CablePluggedInLongAfterTheDongleWentSilentKeepsItsOwnIcon()
    {
        // The dongle's mouse went to sleep two polls before the cable appeared: no handoff seen.
        var o = Orbital(); var c = MayaXCable(); HidDeviceInfo[] both = [.. o, .. c];
        var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(80));
        s.Add(Enum(0x37b0, o)); MayaQuery(s, o[6], null); s.Add(Enum(0x37b0, o)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, both)); MayaQuery(s, c[4], AuroraReply(81, 1)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync(); await p.PollAsync(); await p.PollAsync();
        Assert.Equal([("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 81, true, true, false), ("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 80, false, false, true)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task OnlyTheNewCableTakesTheOrbitalIconNextToAnOlderCable()
    {
        // A wired Maya was plugged in while the dongle answered; then the Maya X V2's cable goes in and
        // the dongle goes silent. The new cable is the handoff, the older one keeps its own icon.
        var o = Orbital(); var c = MayaXCable(); var m = Cable(0x0050, "maya", "LAMZU Maya"); HidDeviceInfo[] two = [.. o, .. m], three = [.. o, .. c, .. m];
        var s = new List<HidReplayStep> { Enum(0x37b0, two) }; MayaQuery(s, m[2], AuroraReply(62)); MayaQuery(s, o[6], AuroraReply(40));
        s.Add(Enum(0x37b0, three)); MayaQuery(s, c[4], AuroraReply(81, 1)); MayaQuery(s, m[2], AuroraReply(63)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync();
        Assert.Equal([("lamzu:37b00048", "LAMZU Maya X V2 (wired)", 81, true, true, false), ("lamzu:37b00050", "LAMZU Maya (wired)", 63, false, true, false)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task DongleAnsweringNextToAHandedOffCableSendsTheCableBackToItsOwnIcon()
    {
        // After the handoff the dongle answers again with the cable still in: that cable is another mouse
        // from then on, also once the dongle goes silent again.
        var o = Orbital(); var c = MayaXCable(); HidDeviceInfo[] both = [.. o, .. c];
        var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(80));
        s.Add(Enum(0x37b0, both)); MayaQuery(s, c[4], AuroraReply(81, 1)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, both)); MayaQuery(s, c[4], AuroraReply(82, 1)); MayaQuery(s, o[6], AuroraReply(50));
        s.Add(Enum(0x37b0, both)); MayaQuery(s, c[4], AuroraReply(83, 1)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync();
        Assert.Equal("lamzu:37b00048", Assert.Single(await p.PollAsync()).Key);
        Assert.Equal([("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 82, true, true, false), ("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 50, false, true, false)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal));
        Assert.Equal([("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 83, true, true, false), ("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 50, false, false, true)],
            (await p.PollAsync()).Select(Row).OrderBy(x => x.Key, StringComparer.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task CablePresentBeforeASilentDongleIsPluggedInKeepsItsOwnIcon()
    {
        // The dongle never answered, so nothing hands the cable to it.
        var o = Orbital(); var c = MayaXCable(); HidDeviceInfo[] both = [.. o, .. c];
        var s = new List<HidReplayStep> { Enum(0x37b0, c) }; MayaQuery(s, c[4], AuroraReply(70, 1));
        s.Add(Enum(0x37b0, both)); MayaQuery(s, c[4], AuroraReply(71, 1)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock);
        Assert.Equal("lamzu:37b00044", Assert.Single(await p.PollAsync()).Key);
        Assert.Equal(("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 71, true, true, false), Row(Assert.Single(await p.PollAsync()))); t.Complete();
    }

    [Fact]
    public async Task CableLeavingTheOrbitalIconLeavesNoGreyedCopy()
    {
        // Handed-off cable, then the dongle is unplugged (the cable goes back to its own icon) and plugged
        // in again silent: the cable stays on its own icon, and its old reading is not held greyed on the
        // dongle's icon.
        var o = Orbital(); var c = MayaXCable(); HidDeviceInfo[] both = [.. o, .. c];
        var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(80));
        s.Add(Enum(0x37b0, both)); MayaQuery(s, c[4], AuroraReply(81, 1)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, c)); MayaQuery(s, c[4], AuroraReply(82, 1));
        s.Add(Enum(0x37b0, both)); MayaQuery(s, c[4], AuroraReply(83, 1)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync();
        Assert.Equal("lamzu:37b00048", Assert.Single(await p.PollAsync()).Key);
        Assert.Equal(("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 82, true, true, false), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("lamzu:37b00044", "LAMZU Maya X V2 (wired)", 83, true, true, false), Row(Assert.Single(await p.PollAsync()))); t.Complete();
    }

    [Theory]
    [InlineData(0x0044, "lamzu:37b00044")] [InlineData(0x0050, "lamzu:37b00050")] [InlineData(0x0052, "lamzu:37b00052")]
    [InlineData(0x0056, "lamzu:37b00056")] [InlineData(0x0058, "lamzu:37b00058")] [InlineData(0x005a, "lamzu:37b0005a")]
    public void Lm20CablesHaveTheirOwnKeys(int pid, string key)
    {
        Assert.Equal(key, LamzuDongleV2Provider.KeyFor((ushort)pid));
        Assert.Equal("lamzu:37b00048", LamzuDongleV2Provider.KeyFor(0x0048));
        Assert.True(LamzuDongleV2Provider.IsCable((ushort)pid));
        Assert.False(LamzuDongleV2Provider.IsCable(0x0048));
    }
}
