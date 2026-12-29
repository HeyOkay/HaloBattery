using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.History;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Shell;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// #544: the ATK 8K NANO dongle 373B:11FE ("Compx" / "Wireless mouse 8k NANO dongle-L") and the same mouse on its
// USB cable, 373B:12FF ("Compx" / "ATK X1 ULTRA MAX 2.0"). Collection layouts and the four dongle replies are
// from the owner's five Diagnostics files on test build 2 (an ATK V1 X2): level 55 % as in ATK HUB, the cable
// switching the mouse to 12FF while the dongle answers a few seconds more and then goes quiet, and a wall charger
// with byte 7 staying 00.
// Review on #933: 12FF names a model, not a mouse (a standalone X1 Ultra Max 2.0 on its cable has the same key),
// so the cable shows on the dongle's icon only on the observed handoff, display only, and never as an alias that
// would move the 12FF row's settings and history to the dongle.
// Second review on #933: the handoff is evidence, not proof, so the cable's reading on the dongle's icon is a held
// row (Online and PollingPaused): drawn like live, never fresh, so no history sample or alert under the dongle's key.
public sealed class Device544AtkNanoDongleTests
{
    private const string Dongle = "pulsar:373b11fe";
    private const string CableKey = "pulsar:373b12ff";
    private const string DongleName = "ATK mouse (8K NANO dongle)";
    private const string CableName = "ATK X1 Ultra Max 2.0";

    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));

    // The owner's dongle replies (Diagnostics "reply 1:" lines).
    private static readonly byte[] ChargingOnCable = Hex("08 04 00 00 00 02 37 01 0f 5b 00 00 00 00 00 00 a5"); // 55 %, flag 1, 3931 mV
    private static readonly byte[] CableInFlagZero = Hex("08 04 00 00 00 02 3c 00 0f 6d 00 00 00 00 00 00 8f"); // 60 %, flag 0, 3949 mV
    private static readonly byte[] Unplugged = Hex("08 04 00 00 00 02 3c 00 0f 72 00 00 00 00 00 00 8a");       // 60 %, flag 0, 3954 mV
    private static readonly byte[] WallCharger = Hex("08 04 00 00 00 02 41 00 0f ad 00 00 00 00 00 00 4a");     // 65 %, flag 0, 4013 mV
    // No 12FF reply has been captured yet: a well-formed power frame stands in for the cable's answer.
    private static readonly byte[] CableReply = Power(62, 1, 4060);

    // The owner's 11FE and 12FF collection lists, one path per collection.
    private static HidDeviceInfo[] Layout(int pid, string tag) =>
    [
        Info(0x373b, pid, tag + "-if0-mouse", page: 0x0001, usage: 0x0002, iface: 0),
        Info(0x373b, pid, tag + "-consumer", page: 0x000c, usage: 0x0001),
        Info(0x373b, pid, tag + "-system", page: 0x0001, usage: 0x0080),
        Info(0x373b, pid, tag + "-ff02", page: 0xff02, usage: 0x0002),
        Info(0x373b, pid, tag + "-ff04", page: 0xff04, usage: 0x0002),
        Info(0x373b, pid, tag + "-ff06", page: 0xff06, usage: 0x0002),
        Info(0x373b, pid, tag + "-if1-mouse", page: 0x0001, usage: 0x0002),
        Info(0x373b, pid, tag + "-ff05", page: 0xff05, usage: 0x0000),
        Info(0x373b, pid, tag + "-ff03", page: 0xff03, usage: 0x0000),
        Info(0x373b, pid, tag + "-keyboard", page: 0x0001, usage: 0x0006, iface: 2),
    ];
    private static readonly HidDeviceInfo[] DongleInfos = Layout(0x11fe, "nano");
    private static readonly HidDeviceInfo[] CableInfos = Layout(0x12ff, "cable");
    private static HidDeviceInfo DongleControl => DongleInfos[3];
    private static HidDeviceInfo CableControl => CableInfos[3];

    private static void Poll373b(List<HidReplayStep> steps, HidDeviceInfo[] infos, Action queries) =>
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x373b && !sonix) queries(); });

    /// <summary>One poll. The dongle is asked before its cable (review on #933); a null layout is unplugged.</summary>
    private static void Round(List<HidReplayStep> steps, byte[]? dongle, byte[]? cable, bool dongleIn = true, bool cableIn = true)
    {
        HidDeviceInfo[] infos = [.. dongleIn ? DongleInfos : [], .. cableIn ? CableInfos : []];
        Poll373b(steps, infos, () =>
        {
            if (dongleIn) Query(steps, DongleControl, dongle, id: "dongle");
            if (cableIn) Query(steps, CableControl, cable, id: "cable");
        });
    }

    private static PulsarTestTransport Transport(List<HidReplayStep> steps)
    {
        var t = new PulsarTestTransport(steps);
        // Windows caps: both FF02:0002 collections take the 17-byte report 8 (test build 2 logged output=17 on 11FE).
        t.Caps.Answers[Convert.ToHexString(DongleControl.Path)] = 17;
        t.Caps.Answers[Convert.ToHexString(CableControl.Path)] = 17;
        return t;
    }

    /// <summary>Polls at an absolute monotonic time (seconds), so the overlap window is exact.</summary>
    private static async Task<IReadOnlyList<DeviceStatus>> At(PulsarTestTransport t, PulsarProvider p, double seconds)
    {
        t.Clock.MonotonicMilliseconds = (long)(seconds * 1000);
        var result = await p.PollAsync();
        Assert.Empty(p.LegacyKeyAliases);   // review on #933: never an alias for the NANO cable
        return result;
    }

    private static DeviceStatus Row(IReadOnlyList<DeviceStatus> result, string key) => Assert.Single(result, s => s.Key == key);

    [Fact]
    public void DongleHasANeutralNameUnderItsOldKeyAndTheCableNamesItsDongle()
    {
        Assert.Equal(DongleName, PulsarProvider.Pids[0x373b][0x11fe]);
        Assert.Equal(Dongle, PulsarProvider.ReceiverOf[CableKey]);
        Assert.Equal(CableName, PulsarProvider.AtkHubPids[0x12ff]);
        Assert.False(PulsarProvider.SetReportFallbackPids.Contains((0x373b, 0x12ff)));
    }

    [Theory]
    [InlineData("charging on the PC cable", 55, true, 3931)]
    [InlineData("cable in, flag 0", 60, false, 3949)]
    [InlineData("unplugged", 60, false, 3954)]
    [InlineData("wall charger", 65, false, 4013)]
    public async Task OwnersDongleRepliesDecodeUnderTheDongleKey(string capture, int level, bool charging, int mv)
    {
        byte[] reply = capture switch { "charging on the PC cable" => ChargingOnCable, "cable in, flag 0" => CableInFlagZero, "unplugged" => Unplugged, _ => WallCharger };
        Assert.Equal(Power((byte)level, (byte)(charging ? 1 : 0), (ushort)mv), reply);
        var steps = new List<HidReplayStep>();
        Poll373b(steps, DongleInfos, () => Query(steps, DongleControl, reply));
        var t = Transport(steps); var p = t.Provider();
        var s = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal((Dongle, DongleName, (int?)level, charging, true, true, "mouse"),
            (s.Key, s.Name, s.Level, s.Charging, s.Online, s.ChargingKnown, s.Kind));
        Assert.Contains($"  {mv} mV", p.Diagnostics);
    }

    // Review on #933. This test used to expect ONE icon here, with the cable's reading and the alias
    // pulsar:373b12ff -> pulsar:373b11fe: the fold on co-enumeration that the review rejected. Cable and dongle
    // both plugged in and both answering from the first poll is no handoff (nothing says the cable's mouse was ever
    // on that dongle), so each keeps its own row and reading, also once the dongle's mouse goes quiet.
    [Fact]
    public async Task CableAndDongleAnsweringFromTheStartKeepTwoRowsAndNoAlias()
    {
        var steps = new List<HidReplayStep>();
        Round(steps, CableInFlagZero, CableReply);
        Round(steps, null, CableReply);
        var t = Transport(steps); var p = t.Provider();

        var both = await At(t, p, 0);
        Assert.Equal(2, both.Count);
        Assert.Equal((DongleName, (int?)60, false, true), (Row(both, Dongle).Name, Row(both, Dongle).Level, Row(both, Dongle).Charging, Row(both, Dongle).Online));
        Assert.Equal((CableName, (int?)62, true, true), (Row(both, CableKey).Name, Row(both, CableKey).Level, Row(both, CableKey).Charging, Row(both, CableKey).Online));
        Assert.Contains("    answered without a handoff from the NANO dongle: it keeps its own icon", p.Diagnostics);

        var quiet = await At(t, p, 30); t.Complete();
        Assert.Equal(2, quiet.Count);
        Assert.Equal(((int?)60, false, true), (Row(quiet, Dongle).Level, Row(quiet, Dongle).Online, Row(quiet, Dongle).Asleep));
        Assert.Equal(((int?)62, true, true), (Row(quiet, CableKey).Level, Row(quiet, CableKey).Charging, Row(quiet, CableKey).Online));
    }

    // Review on #933, the reviewer's scenario through the real coordinator and the tray's migration calls
    // (TrayApplication.Apply: DeviceKeyMigration.Apply and both history migrations on snapshot.Aliases). A
    // standalone X1 Ultra Max 2.0 on its cable has its own row with a saved name, custom icon and history; a NANO
    // dongle whose mouse answers is then plugged in, and later that mouse goes quiet. Both rows stay, with their
    // own readings, and nothing of the cable's is moved to the dongle.
    [Fact]
    public async Task PreviouslyIndependentCableKeepsItsSettingsAndHistoryWhenANanoDongleAnswers()
    {
        var steps = new List<HidReplayStep>();
        Round(steps, null, CableReply, dongleIn: false);
        Round(steps, Unplugged, CableReply);
        Round(steps, Unplugged, CableReply);
        Round(steps, null, CableReply);
        var t = Transport(steps); var provider = t.Provider();
        var config = JsonNode.Parse("""
            {"names": {"pulsar:373b12ff": "Desk mouse"}, "icons": {"pulsar:373b12ff": "mouse"},
             "custom_icons": {"pulsar:373b12ff": "desk.png"}, "lows": {"pulsar:373b12ff": 15},
             "widget_order": ["pulsar:373b12ff"]}
            """)!.AsObject();
        string saved = config.ToJsonString();
        var history = new BatteryHistory(); history.Record(CableKey, 70, false, true, 1); history.Record(CableKey, 66, false, true, 3601);
        var day = new DayHistory(); day.Record(CableKey, 70, false, true, 1);
        using var scheduler = new PollingCoordinator([new(provider)]);

        for (int poll = 1; poll <= 4; poll++)
        {
            t.Clock.MonotonicMilliseconds = poll * 15_000L;
            var snapshot = await scheduler.PollOnceAsync(force: true);
            Assert.Empty(snapshot.Aliases);
            Assert.False(DeviceKeyMigration.Apply(config, snapshot.Aliases));
            Assert.False(history.MigrateDeviceKeys(snapshot.Aliases));
            Assert.False(day.MigrateDeviceKeys(snapshot.Aliases));
            var cable = Row(snapshot.Statuses, CableKey);
            Assert.Equal((CableName, (int?)62, true, true), (cable.Name, cable.Level, cable.Charging, cable.Online));
            if (poll == 1) { Assert.Single(snapshot.Statuses); continue; }
            var dongle = Row(snapshot.Statuses, Dongle);
            Assert.Equal((DongleName, (int?)60, false, poll < 4), (dongle.Name, dongle.Level, dongle.Charging, dongle.Online));
            Assert.Equal(2, snapshot.Statuses.Count);
        }
        t.Complete();
        Assert.Equal(saved, config.ToJsonString());
        var devices = history.SnapshotJson()["devices"]!.AsObject();
        Assert.Equal(2, devices[CableKey]!["samples"]!.AsArray().Count);
        Assert.False(devices.ContainsKey(Dongle));
        Assert.Contains(CableKey, day.SnapshotJson(), StringComparison.Ordinal);
        Assert.DoesNotContain(Dongle, day.SnapshotJson(), StringComparison.Ordinal);
    }

    // The owner's sequence (test build 2 files and their description): the mouse on the dongle, the PC cable plugged
    // in (the dongle still answers in the first poll, 2 s later), then the dongle quiet; cable unplugged; the mouse
    // back on the dongle. While the dongle still answers it shows its own reading and the cable is not shown; once
    // it goes quiet the cable's reading is on the dongle's icon, under the dongle's name, display only.
    [Fact]
    public async Task OwnersHandoffWithTheShortOverlapFoldsOnceTheDongleGoesQuiet()
    {
        var steps = new List<HidReplayStep>();
        Round(steps, Unplugged, null, cableIn: false);
        Round(steps, ChargingOnCable, CableReply);
        Round(steps, null, CableReply);
        Round(steps, null, CableReply);
        Round(steps, null, null, cableIn: false);
        Round(steps, Unplugged, null, cableIn: false);
        var t = Transport(steps); var p = t.Provider();

        var before = Assert.Single(await At(t, p, 0));
        Assert.Equal((Dongle, (int?)60, false, true), (before.Key, before.Level, before.Charging, before.Online));
        var overlap = Assert.Single(await At(t, p, 2));
        Assert.Equal((Dongle, DongleName, (int?)55, true, true), (overlap.Key, overlap.Name, overlap.Level, overlap.Charging, overlap.Online));
        Assert.Contains("    appeared while pulsar:373b11fe still answers: not shown until the dongle goes quiet (up to 20 s after the cable appeared), or on its own icon after that", p.Diagnostics);
        foreach (double second in new[] { 17.0, 32.0 })
        {
            var cable = Assert.Single(await At(t, p, second));
            Assert.Equal((Dongle, DongleName, (int?)62, true, true, false, true),
                (cable.Key, cable.Name, cable.Level, cable.Charging, cable.Online, cable.Asleep, cable.PollingPaused));
            Assert.DoesNotContain(p.Diagnostics, line => line.Contains("did not answer", StringComparison.Ordinal));
            // Second review: still the level under the dongle's icon, drawn live and charging, as test build 3 showed it.
            var icon = new TrayPreferences(new JsonObject()).RenderOptions(cable.WithPowerState(), 32, false, 0);
            Assert.Equal(((int?)62, true, true), (icon.Level, icon.Charging, icon.Online));
        }
        Assert.DoesNotContain(CableKey, p.SnapshotState().Last.Keys);
        // Unplugged while the mouse is still quiet on the dongle: the cable's level, greyed, not charging.
        var grey = Assert.Single(await At(t, p, 47));
        Assert.Equal((Dongle, DongleName, (int?)62, false, false, true),
            (grey.Key, grey.Name, grey.Level, grey.Charging, grey.Online, grey.Asleep));
        var back = Assert.Single(await At(t, p, 62));
        Assert.Equal((Dongle, (int?)60, false, true), (back.Key, back.Level, back.Charging, back.Online));
        t.Complete();
    }

    // The plain handoff: the dongle answered, and it is already quiet in the cable's first poll.
    [Fact]
    public async Task CableAppearingAsTheDongleGoesQuietFoldsAtItsFirstAnswer()
    {
        var steps = new List<HidReplayStep>();
        Round(steps, Unplugged, null, cableIn: false);
        Round(steps, null, CableReply);
        var t = Transport(steps); var p = t.Provider();
        await At(t, p, 0);
        var cable = Assert.Single(await At(t, p, 15)); t.Complete();
        Assert.Equal((Dongle, DongleName, (int?)62, true, true, true), (cable.Key, cable.Name, cable.Level, cable.Charging, cable.Online, cable.PollingPaused));
        Assert.Contains("    appeared as pulsar:373b11fe went quiet: shown on the dongle's icon as a held reading (display only: no settings moved, no history or alerts)", p.Diagnostics);
    }

    // Another mouse's cable plugged in next to a dongle whose own mouse keeps answering: not shown while the
    // overlap allows a handoff (20 s from its first poll), then its own icon for good, also after the dongle's mouse
    // later goes quiet.
    [Fact]
    public async Task CableNextToADongleThatKeepsAnsweringGetsItsOwnIconAfterTheOverlap()
    {
        var steps = new List<HidReplayStep>();
        Round(steps, Unplugged, null, cableIn: false);
        Round(steps, Unplugged, CableReply);
        Round(steps, Unplugged, CableReply);
        Round(steps, Unplugged, CableReply);
        Round(steps, null, CableReply);
        var t = Transport(steps); var p = t.Provider();
        await At(t, p, 0);
        foreach (double second in new[] { 2.0, 21.0 })
        {
            var pending = Assert.Single(await At(t, p, second));
            Assert.Equal((Dongle, (int?)60, true), (pending.Key, pending.Level, pending.Online));
        }
        var own = await At(t, p, 23);
        Assert.Equal(2, own.Count);
        Assert.Equal((CableName, (int?)62, true, true), (Row(own, CableKey).Name, Row(own, CableKey).Level, Row(own, CableKey).Charging, Row(own, CableKey).Online));
        Assert.Equal(((int?)60, true), (Row(own, Dongle).Level, Row(own, Dongle).Online));
        Assert.Contains("    pulsar:373b11fe still answers 20 s after this cable appeared: another mouse; the cable keeps its own icon", p.Diagnostics);
        var later = await At(t, p, 40); t.Complete();
        Assert.Equal(((int?)62, true), (Row(later, CableKey).Level, Row(later, CableKey).Online));
        Assert.Equal(((int?)60, false, true), (Row(later, Dongle).Level, Row(later, Dongle).Online, Row(later, Dongle).Asleep));
    }

    // A cable shown on the dongle's icon loses it for good when the dongle answers again (it has a mouse of its
    // own), when the dongle comes back at another path, or when a second 12FF cable appears. The reading the
    // dongle's icon kept came from the cable, so it is not carried over to the dongle.
    [Theory]
    [InlineData("dongle answers again")]
    [InlineData("dongle replugged")]
    [InlineData("second cable")]
    public async Task FoldEndsForGood(string variant)
    {
        var moved = Info(0x373b, 0x11fe, "nano-moved-ff02");
        var secondCable = Info(0x373b, 0x12ff, "cable2-ff02", product: "ATK X1 ULTRA MAX 2.0");
        var steps = new List<HidReplayStep>();
        Round(steps, Unplugged, null, cableIn: false);
        Round(steps, null, CableReply);
        for (int poll = 0; poll < 2; poll++)
        {
            HidDeviceInfo[] dongles = variant == "dongle replugged" ? [moved] : DongleInfos;
            HidDeviceInfo[] cables = variant == "second cable" ? [.. CableInfos, secondCable] : CableInfos;
            Poll373b(steps, [.. dongles, .. cables], () =>
            {
                Query(steps, variant == "dongle replugged" ? moved : DongleControl,
                    variant == "dongle answers again" && poll == 0 ? CableInFlagZero : null, id: "dongle");
                Query(steps, CableControl, CableReply, id: "cable");
            });
        }
        var t = Transport(steps); var p = t.Provider();
        await At(t, p, 0);
        Assert.Equal(Dongle, Assert.Single(await At(t, p, 15)).Key);
        var split = await At(t, p, 30);
        Assert.Equal((CableName, (int?)62, true), (Row(split, CableKey).Name, Row(split, CableKey).Level, Row(split, CableKey).Online));
        if (variant == "dongle answers again")
            Assert.Equal(((int?)60, false, true), (Row(split, Dongle).Level, Row(split, Dongle).Charging, Row(split, Dongle).Online));
        else Assert.DoesNotContain(split, s => s.Key == Dongle);
        Assert.Contains(p.Diagnostics, line => line.Contains("no cable shows on pulsar:373b11fe's icon from now on", StringComparison.Ordinal)
            || line == "    pulsar:373b11fe answered, left or changed: the cable keeps its own icon from now on");
        // The dongle's mouse quiet again: the decision stands while the cable stays plugged in.
        var after = await At(t, p, 45); t.Complete();
        Assert.Equal(((int?)62, true, CableName), (Row(after, CableKey).Level, Row(after, CableKey).Online, Row(after, CableKey).Name));
        Assert.DoesNotContain(after, s => s.Key == Dongle && s.Level == 62);
    }

    // Second review on #933 (the measurement key), the reviewer's false positive end to end through the real
    // PollingCoordinator and the tray's history, day history and notification calls (TrayApplication.Apply's gates,
    // written out below). The dongle's own mouse answers (60 %), then goes idle just as another mouse's 12FF cable
    // (12 %, not charging) is plugged in. That matches the handoff, so the cable shows on the dongle's icon, but as a
    // held row that is never fresh. When the dongle's mouse answers again the rows split: from then on the cable's
    // samples and its low alert go under its own key, and nothing of the cable's was ever recorded under the dongle's.
    [Fact]
    public async Task FalsePositiveHandoffRecordsNoSampleOrAlertUnderTheDongle()
    {
        byte[] otherMouse = Power(12, 0, 3600);
        var steps = new List<HidReplayStep>();
        Round(steps, Unplugged, null, cableIn: false);   // 0 s: the dongle's mouse, 60 %
        Round(steps, null, otherMouse);                   // 15 s: idle as the other mouse's cable appears
        Round(steps, null, otherMouse);                   // 30 s
        Round(steps, Unplugged, otherMouse);              // 45 s: the dongle's mouse answers again
        Round(steps, null, otherMouse);                   // 60 s
        var t = Transport(steps); var provider = t.Provider();
        using var scheduler = new PollingCoordinator([new(provider)]);
        var history = new BatteryHistory(); var day = new DayHistory();
        List<BatteryNotification> delivered = [];
        var alerts = new BatteryNotificationManager(Substitute.For<IUserNotificationState>(), delivered.Add);
        var fresh = new List<string>(); var folded = new List<DeviceStatus>();
        for (int poll = 0; poll < 5; poll++)
        {
            t.Clock.MonotonicMilliseconds = poll * 15_000L;
            var snapshot = await scheduler.PollOnceAsync(force: true);
            Assert.Empty(snapshot.Aliases);
            double now = 1_000_000 + poll * 15;
            foreach (var status in snapshot.Statuses.Select(s => s.WithPowerState()))
            {
                if (!status.IsLevelPending && snapshot.FreshKeys.Contains(status.Key)) day.Observe(status, now);
                alerts.Observe(status);
                if (snapshot.FreshKeys.Contains(status.Key) && !status.PollingStale && !status.PollingPaused)
                {
                    history.Record(status.Key, status.Level, status.Charging, status.Online, now, status.IsCoarseReading);
                    alerts.Process(status, new NotificationOptions(Low: 20));
                }
            }
            fresh.Add(string.Join(",", snapshot.FreshKeys.Order(StringComparer.Ordinal)));
            if (poll is 1 or 2) folded.Add(Assert.Single(snapshot.Statuses));
        }
        t.Complete();
        var devices = history.SnapshotJson()["devices"]!.AsObject();
        int[] Levels(string key) => devices[key]!["samples"]!.AsArray().Select(s => s![1]!.GetValue<int>()).ToArray();
        Assert.All(Levels(Dongle), level => Assert.Equal(60, level));
        Assert.Contains(12, Levels(CableKey));
        var dayRows = JsonNode.Parse(day.SnapshotJson())!["devices"]!.AsObject();
        int[] DayLevels(string key) => dayRows[key]!.AsArray().Where((_, i) => i % 4 == 2).Select(v => v!.GetValue<int>()).ToArray();
        Assert.All(DayLevels(Dongle), level => Assert.Equal(60, level));
        Assert.Contains(12, DayLevels(CableKey));
        var low = Assert.Single(delivered);
        Assert.Equal((CableKey, "low"), (low.DeviceKey, low.Kind));
        // Shown on the dongle's icon meanwhile, as a held row; a greyed (asleep) row is fresh too, but the tray
        // records it as offline: no sample.
        Assert.All(folded, row => Assert.Equal((Dongle, DongleName, (int?)12, true, true, false),
            (row.Key, row.Name, row.Level, row.Online, row.PollingPaused, row.Asleep)));
        Assert.Equal([Dongle, "", "", Dongle + "," + CableKey, Dongle + "," + CableKey], fresh);
    }

    // Second review on #933 (the folded cache): a second 12FF cable with a valid 17-byte control appears while the
    // first one is on the dongle's icon. PickAtkHubControl then reads neither cable, but the fold still ends and the
    // reading the silent dongle's icon kept from the first cable is dropped, not kept greyed. The decision stands
    // once the second cable is gone again: the first cable keeps its own icon.
    [Fact]
    public async Task SecondValidCableEndsTheFoldAndDropsTheKeptReadingThoughNoCableIsRead()
    {
        var secondCable = Info(0x373b, 0x12ff, "cable2-ff02", product: "ATK X1 ULTRA MAX 2.0");
        var steps = new List<HidReplayStep>();
        Round(steps, Unplugged, null, cableIn: false);
        Round(steps, null, CableReply);
        Poll373b(steps, [.. DongleInfos, .. CableInfos, secondCable], () => Query(steps, DongleControl, null, id: "dongle"));
        Round(steps, null, CableReply);
        var t = Transport(steps);
        t.Caps.Answers[Convert.ToHexString(secondCable.Path)] = 17;   // both controls valid: none is picked
        var p = t.Provider();
        await At(t, p, 0);
        var fold = Assert.Single(await At(t, p, 15));
        Assert.Equal((Dongle, (int?)62), (fold.Key, fold.Level));
        var split = await At(t, p, 30);
        Assert.Empty(split);
        Assert.DoesNotContain(Dongle, p.SnapshotState().Last.Keys);
        Assert.Contains("    2 12FF cables and 1 NANO dongles are plugged in: no cable shows on pulsar:373b11fe's icon from now on", p.Diagnostics);
        Assert.Contains("    pulsar:373b11fe's kept reading came from a 12FF cable that is not on its icon: dropped", p.Diagnostics);
        Assert.Contains("[Pulsar] pid=373b:12ff: no collection to read among 11", p.Diagnostics);
        var own = await At(t, p, 45); t.Complete();
        var cable = Assert.Single(own);
        Assert.Equal((CableKey, CableName, (int?)62, false), (cable.Key, cable.Name, cable.Level, cable.PollingPaused));
    }

    // The dongle answered, then stayed quiet for one or two polls before the cable's first one. The mouse counts as
    // on the dongle when the cable appeared only if the dongle answered in one of the two polls before it.
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task CableAppearingLongAfterTheDongleWentQuietKeepsItsOwnIcon(int quietPolls, bool folds)
    {
        var steps = new List<HidReplayStep>();
        Round(steps, Unplugged, null, cableIn: false);
        for (int i = 0; i < quietPolls; i++) Round(steps, null, null, cableIn: false);
        Round(steps, null, CableReply);
        var t = Transport(steps); var p = t.Provider();
        for (int i = 0; i <= quietPolls; i++) await At(t, p, i * 15);
        var result = await At(t, p, (quietPolls + 1) * 15); t.Complete();
        if (folds) Assert.Equal((Dongle, (int?)62, true), (Assert.Single(result).Key, result[0].Level, result[0].Online));
        else
        {
            Assert.Equal(((int?)62, true), (Row(result, CableKey).Level, Row(result, CableKey).Online));
            Assert.Equal(((int?)60, false), (Row(result, Dongle).Level, Row(result, Dongle).Online));
        }
    }

    // Halo started with the mouse already on its cable and the dongle quiet: no handoff was seen, so two rows
    // (the dongle has no reading yet, so only the cable shows).
    [Fact]
    public async Task CableAlreadyPluggedInAtStartKeepsItsOwnIcon()
    {
        var steps = new List<HidReplayStep>();
        Round(steps, null, CableReply);
        var t = Transport(steps); var p = t.Provider();
        var result = await At(t, p, 0); t.Complete();
        var cable = Assert.Single(result);
        Assert.Equal((CableKey, CableName, (int?)62, true), (cable.Key, cable.Name, cable.Level, cable.Online));
    }

    // A second 12FF cable (its report lengths unknown, so only the first is read) or a second 11FE dongle: which
    // cable left which dongle can't be told, so no cable takes the icon. The dongle path must also be the one that
    // answered before the cable appeared.
    [Theory]
    [InlineData("second cable")]
    [InlineData("second dongle")]
    [InlineData("dongle replugged")]
    public async Task AmbiguousOrChangedPathsNeverFold(string variant)
    {
        var secondCable = Info(0x373b, 0x12ff, "cable2-ff02", product: "ATK X1 ULTRA MAX 2.0");
        var secondDongle = Info(0x373b, 0x11fe, "nano2-ff02");
        var moved = Info(0x373b, 0x11fe, "nano-moved-ff02");
        var steps = new List<HidReplayStep>();
        Round(steps, Unplugged, null, cableIn: false);
        HidDeviceInfo[] dongles = variant switch { "second dongle" => [.. DongleInfos, secondDongle], "dongle replugged" => [moved], _ => DongleInfos };
        HidDeviceInfo[] cables = variant == "second cable" ? [.. CableInfos, secondCable] : CableInfos;
        Poll373b(steps, [.. dongles, .. cables], () =>
        {
            Query(steps, variant == "dongle replugged" ? moved : DongleControl, null, id: "dongle");
            Query(steps, CableControl, CableReply, id: "cable");
        });
        var t = Transport(steps); var p = t.Provider();
        await At(t, p, 0);
        var result = await At(t, p, 15); t.Complete();
        var cable = Row(result, CableKey);
        Assert.Equal((CableName, (int?)62, true), (cable.Name, cable.Level, cable.Online));
        var dongle = Row(result, Dongle);
        Assert.Equal((DongleName, (int?)60, false), (dongle.Name, dongle.Level, dongle.Online));
    }

    // A cable that answers nothing changes nothing: the dongle reads as before, then greys its last level when
    // it goes quiet, and no 12FF row appears.
    [Fact]
    public async Task SilentCableLeavesTheDonglesBehaviourUnchanged()
    {
        var steps = new List<HidReplayStep>();
        Round(steps, CableInFlagZero, null);
        Round(steps, null, null);
        var t = Transport(steps); var p = t.Provider();
        var live = Assert.Single(await At(t, p, 0));
        Assert.Equal((Dongle, DongleName, (int?)60, false, true), (live.Key, live.Name, live.Level, live.Charging, live.Online));
        var grey = Assert.Single(await At(t, p, 15)); t.Complete();
        Assert.Equal((Dongle, DongleName, (int?)60, false, false, true),
            (grey.Key, grey.Name, grey.Level, grey.Charging, grey.Online, grey.Asleep));
        Assert.Contains("[Pulsar] ATK mouse (8K NANO dongle) did not answer; keeping 60% greyed (its receiver is still plugged in; asleep, not charging)", p.Diagnostics);
        Assert.DoesNotContain(CableKey, p.SnapshotState().Last.Keys);
    }

    // Without an 11FE dongle plugged in, a 12FF cable keeps its own ATK HUB icon, alone or next to another ATK
    // receiver that answers too.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CableWithoutTheNanoDongleKeepsItsOwnIcon(bool madDongleToo)
    {
        var mad = Info(0x373b, 0x1040, "mad-8k", product: "MAD 8K DONGLE");
        HidDeviceInfo[] infos = madDongleToo ? [mad, .. CableInfos] : CableInfos;
        var steps = new List<HidReplayStep>();
        Poll373b(steps, infos, () =>
        {
            if (madDongleToo) Query(steps, mad, Unplugged, id: "mad");
            Query(steps, CableControl, CableReply, id: "cable");
        });
        var t = Transport(steps); var p = t.Provider();
        var result = await At(t, p, 0); t.Complete();
        var cable = Assert.Single(result, s => s.Key == CableKey);
        Assert.Equal((CableName, (int?)62, true, true), (cable.Name, cable.Level, cable.Charging, cable.Online));
        Assert.Equal(madDongleToo ? 2 : 1, result.Count);
        Assert.DoesNotContain(result, s => s.Key == Dongle);
    }
}
