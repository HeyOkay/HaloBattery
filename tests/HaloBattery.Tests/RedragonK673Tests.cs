using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using HaloBattery.Tray.Shell;
using static HaloBattery.Tests.MchoseTestWire;

namespace HaloBattery.Tests;

// #937: Redragon Ucal Pro (K673 Pro) on the shared Compx receiver 3554:FA09. The reporter's file lists the receiver
// as 'CX' / '2.4G Wireless Receiver' with the interface-1 FF02:0002 collection whose output report is 20 bytes.
// Frames are the owner's hardware captures from mmaatteusz/redragon-k673-pro-protocol @5875b97c
// (docs/protocol.md, captures/battery-session.csv, tests/test_protocol.py), also used by BatteryHub 3.0's
// src/drivers/aula.rs @3b206260 tests. Frames marked synthetic are built here for one rejection or another model.
public sealed class RedragonK673Tests
{
    private static readonly byte[] IdentityRequestWire = Convert.FromHexString("1305010000000000000000000000000000000019");
    private static readonly byte[] IdentityReply = Convert.FromHexString("130501000A0300000000BA00001000000000" + "00F0");
    private static readonly byte[] Battery100 = Convert.FromHexString("130A0100040564010000000000000000000000" + "8C");
    private static readonly byte[] Battery99 = Convert.FromHexString("130A0100040563010000000000000000000000" + "8B");
    private static readonly byte[] Battery98 = Convert.FromHexString("130A0100040562010000000000000000000000" + "8A");
    // test_historical_cable_fixtures: 100 % with flags 11 (cable).
    private static readonly byte[] Battery100Cable = Convert.FromHexString("130A0100040564110000000000000000000000" + "9C");
    // test_reject_invalid: the unrelated 0A subtype 07.
    private static readonly byte[] Subtype07 = Convert.FromHexString("130A0100040700000000000000000000000000" + "29");

    private static HidDeviceInfo Receiver(int pid = 0xfa09, string product = "2.4G Wireless Receiver") =>
        Info(0x3554, pid, 0xff02, 2, 1, "k673-1-ff02-02", product);
    private sealed class Lengths(int? output) : IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path) => output is int value ? new(20, value, 0) : null;
    }
    /// <summary>The default fake gate reports the keyboard as typed on, so a K673 query may go out (test build 2 asks
    /// only then); the tests about an idle keyboard pass their own gate.</summary>
    private static MchoseKbProvider Provider(MchoseTestTransport test, MchoseFakeActivity? activity = null) =>
        new(test, test.Clock, new Lengths(20), activity ?? new MchoseFakeActivity { IsActive = true });
    private static List<HidReplayStep> Enumerated(HidDeviceInfo info, params HidDeviceInfo[] mchose) => [Enumerate(0x3554, info), Enumerate(0x41e4, mchose)];
    /// <summary>The reporter's receiver also lists its keyboard collections: 0001:0006 on interface 0 and on interface 1.</summary>
    private static HidDeviceInfo Keyboard(int iface, int pid = 0xfa09, int usage = 6, string product = "2.4G Wireless Receiver") =>
        Info(0x3554, pid, 1, usage, iface, $"k673-{iface}-0001-{usage:x2}-{pid:x4}", product);
    /// <summary>One identified K673 Pro that sent 100 % on the first poll (the activity gate reported typing).</summary>
    private static List<HidReplayStep> IdentifiedAt100(HidDeviceInfo info)
    {
        var steps = Enumerated(info); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery100), Close()]); return steps;
    }
    /// <summary>The 13 4A query left unanswered (three tries), then the read-only identity query.</summary>
    private static List<HidReplayStep> SilentThenIdentity(HidDeviceInfo info) =>
        [Open(info), Mode(), .. KbSilent(), Close(), Open(info), Mode(), Send(IdentityRequestWire)];
    private static List<HidReplayStep> IdentityOnly(HidDeviceInfo info) => [Open(info), Mode(), Send(IdentityRequestWire)];
    private static List<HidReplayStep> SilentOnly(HidDeviceInfo info) => [Open(info), Mode(), .. KbSilent(), Close()];
    private static IEnumerable<HidReplayStep> Empty(int count) => Enumerable.Range(0, count).Select(_ => Read(20, 100));
    private static byte[] Frame(params byte[] head)
    {
        var frame = new byte[20]; head.CopyTo(frame, 0); frame[19] = (byte)(frame[..19].Sum(b => b) & 255); return frame;
    }

    [Fact]
    public void WireFramesMatchTheOwnersCaptures()
    {
        Assert.Equal(IdentityRequestWire, MchoseKbProvider.IdentityRequest());
        var model = MchoseKbProvider.ParseIdentity(IdentityReply); Assert.NotNull(model);
        Assert.Equal(new byte[] { 0x03, 0, 0, 0, 0, 0xba }, model); Assert.True(MchoseKbProvider.IsK673(model));
        Assert.Null(MchoseKbProvider.ParseK673Battery(IdentityReply)); Assert.Null(MchoseKbProvider.ParseIdentity(Battery100));
        Assert.Equal((100, 0x01), MchoseKbProvider.ParseK673Battery(Battery100));
        Assert.Equal((99, 0x01), MchoseKbProvider.ParseK673Battery(Battery99));
        Assert.Equal((98, 0x01), MchoseKbProvider.ParseK673Battery(Battery98));
        Assert.Equal((100, 0x11), MchoseKbProvider.ParseK673Battery(Battery100Cable));
        Assert.Null(MchoseKbProvider.ParseK673Battery(Subtype07));
        // The K673 ignores the BY 13 4A read: its notification is not a 13 4A reply, and that reply is not a notification.
        Assert.Null(MchoseKbProvider.ParseReply(Battery100)); Assert.Null(MchoseKbProvider.ParseK673Battery(KbReply(100)));
    }

    [Theory]
    [InlineData(0x01, false)] [InlineData(0x00, false)] [InlineData(0x11, true)] [InlineData(0x10, true)]
    public void CableIsBitSixteenOfTheFlags(int flags, bool cable) => Assert.Equal(cable, MchoseKbProvider.K673Cable(flags));

    [Fact]
    public void BrokenOrForeignFramesAreRejected()
    {
        for (int length = 0; length < 20; length++) { Assert.Null(MchoseKbProvider.ParseK673Battery(Battery98[..length])); Assert.Null(MchoseKbProvider.ParseIdentity(IdentityReply[..length])); }
        Assert.Null(MchoseKbProvider.ParseK673Battery([.. Battery98, 0])); Assert.Null(MchoseKbProvider.ParseIdentity([.. IdentityReply, 0]));
        foreach (int index in new[] { 0, 1, 2, 3, 4, 5, 19 }) { var bad = Battery98.ToArray(); bad[index] ^= 1; Assert.Null(MchoseKbProvider.ParseK673Battery(bad)); }
        foreach (int index in new[] { 0, 1, 2, 3, 19 }) { var bad = IdentityReply.ToArray(); bad[index] ^= 1; Assert.Null(MchoseKbProvider.ParseIdentity(bad)); }
        Assert.Null(MchoseKbProvider.ParseK673Battery(Frame(0x13, 0x0a, 1, 0, 4, 5, 101, 1)));   // synthetic: over 100
        Assert.Equal((100, 1), MchoseKbProvider.ParseK673Battery(Frame(0x13, 0x0a, 1, 0, 4, 5, 100, 1)));
        Assert.Null(MchoseKbProvider.ParseIdentity(Frame(0x13, 5, 1, 0, 0x0a)));   // synthetic: all-zero model
        Assert.False(MchoseKbProvider.IsK673(new byte[] { 0x03, 0, 0, 0, 0x03, 0x1a }));
    }

    [Fact]
    public async Task TheReportersLayoutIsIdentifiedAfterASilent4AAndThenAskedTheIdentityQueryOnly()
    {
        var info = Receiver();
        var steps = Enumerated(info); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery100), Close()]);
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);
        var test = new MchoseTestTransport(steps); var provider = Provider(test);
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_kb:3554fa09", "Redragon Ucal Pro (K673 Pro)", (int?)100, false, true, true, "keyboard"),
            (first.Key, first.Name, first.Level, first.Charging, first.ChargingKnown, first.Online, first.Kind));
        Assert.Contains(provider.Diagnostics, line => line.Contains("identity 0300000000BA: Redragon Ucal Pro (K673 Pro)", StringComparison.Ordinal));
        test.Clock.Milliseconds += 300_001;   // test build 2: asked again only after 5 minutes (1 ms past: float clock)
        var second = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)98, true), (second.Level, second.Online));
        Assert.Contains(provider.Diagnostics, line => line.Contains("identity query only", StringComparison.Ordinal)); test.Complete();
    }

    [Fact]
    public async Task BatteryBeforeIdentityIsAcceptedAndTheCableShowsCharging()
    {
        var info = Receiver(); var steps = Enumerated(info); steps.AddRange(SilentThenIdentity(info));
        steps.AddRange([Read(20, 100, Battery100Cable), Read(20, 100, IdentityReply), Close()]);
        var test = new MchoseTestTransport(steps); var status = Assert.Single(await Provider(test).PollAsync());
        Assert.Equal(((int?)100, true, true), (status.Level, status.Charging, status.ChargingKnown)); test.Complete();
    }

    [Fact]
    public async Task ANotificationWithoutAnIdentityNeverIdentifiesTheSharedReceiverAndTheQueryWaitsFiveMinutes()
    {
        var info = Receiver();
        var steps = Enumerated(info); steps.AddRange(SilentThenIdentity(info)); steps.Add(Read(20, 100, Battery100)); steps.AddRange(Empty(6)); steps.Add(Close());
        steps.AddRange(Enumerated(info)); steps.AddRange(SilentOnly(info));   // 299.6 s later: 13 4A only
        // Test build 3: 300.6 s later the identity query goes out alone; the 13 4A sent 1 s earlier is not repeated
        // within 30 s (build 2 sent 13 4A first again here).
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange(Empty(6)); steps.Add(Close());
        var test = new MchoseTestTransport(steps); var provider = Provider(test);
        Assert.Empty(await provider.PollAsync()); long asked = test.Clock.Milliseconds;
        test.Clock.Milliseconds = asked + 299_000; Assert.Empty(await provider.PollAsync());
        test.Clock.Milliseconds = asked + 300_000; Assert.Empty(await provider.PollAsync());
        Assert.Contains(provider.Diagnostics, line => line.StartsWith("[MCHOSE-KB] 3554:fa09 13 4A not repeated: no identity reply; 13 4A again 30 s after the last one at the earliest", StringComparison.Ordinal));
        test.Complete();
    }

    [Fact]
    public async Task AnotherModelsIdentityIsAskedOnceAndThenOnly13_4A()
    {
        // Synthetic frame: the model bytes BatteryHub 3.0 lists for a Cyberlynx RX75 Pro on this id (#891 there).
        var other = Frame(0x13, 5, 1, 0, 0x0a, 3, 0, 0, 0, 3, 0x1a); var info = Receiver();
        var steps = Enumerated(info); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, other), Close()]);
        steps.AddRange(Enumerated(info)); steps.AddRange(SilentOnly(info));
        var test = new MchoseTestTransport(steps); var provider = Provider(test);
        Assert.Empty(await provider.PollAsync()); test.Clock.Milliseconds += 3_600_000; Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Fact]
    public async Task ARecentLevelStaysLiveWithoutAQueryAndAnUnansweredQueryGreysIt()
    {
        // Test build 2 replaces build 1's "identity answered, no notification: keep the level live" rule: a level younger
        // than 5 minutes is shown live with no query at all; after that a query that brings no level greys it.
        var info = Receiver();
        var steps = Enumerated(info); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery99), Close()]);
        steps.AddRange(Enumerated(info));   // 60 s later: nothing sent
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.Add(Read(20, 100, IdentityReply)); steps.AddRange(Empty(13)); steps.Add(Close());
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange(Empty(13)); steps.Add(Close());
        var test = new MchoseTestTransport(steps); var provider = Provider(test);
        var first = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)99, true), (first.Level, first.Online)); long read = test.Clock.Milliseconds;
        test.Clock.Milliseconds = read + 60_000;
        var kept = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)99, true, true), (kept.Level, kept.Online, kept.ChargingKnown));
        test.Clock.Milliseconds = read + 300_001;
        var asleep = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)99, false), (asleep.Level, asleep.Online));
        Assert.Contains(provider.Diagnostics, line => line.Contains("identity answered without a battery notification", StringComparison.Ordinal));
        test.Clock.Milliseconds = read + 330_002;
        var stale = Assert.Single(await provider.PollAsync()); Assert.Equal(("Redragon Ucal Pro (K673 Pro)", (int?)99, false), (stale.Name, stale.Level, stale.Online)); test.Complete();
    }

    [Fact]
    public async Task AnIdleIdentifiedK673GetsNoQueryAndKeepsItsLevelGreyedAfterFiveMinutes()
    {
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = IdentifiedAt100(info);
        steps.AddRange(Enumerated(info)); steps.AddRange(Enumerated(info)); steps.AddRange(Enumerated(info));   // idle: nothing sent at all
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level); long read = test.Clock.Milliseconds; activity.IsActive = false;
        test.Clock.Milliseconds = read + 60_000;
        var live = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)100, true), (live.Level, live.Online));
        test.Clock.Milliseconds = read + 301_000;
        var greyed = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_kb:3554fa09", "Redragon Ucal Pro (K673 Pro)", (int?)100, false), (greyed.Key, greyed.Name, greyed.Level, greyed.Online));
        Assert.Contains("    K673 queries paused: waiting for keyboard activity", provider.Diagnostics);
        Assert.Contains(provider.Diagnostics, line => line.Contains("identity query only (13 05)", StringComparison.Ordinal));
        test.Clock.Milliseconds = read + 3_600_000;
        var later = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)100, false), (later.Level, later.Online));
        Assert.Equal(4, activity.Starts); Assert.Equal(0, activity.Closes); test.Complete();
    }

    [Fact]
    public async Task ATypingK673IsAskedAtMostOnceEveryFiveMinutesAfterALevel()
    {
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = IdentifiedAt100(info);
        steps.AddRange(Enumerated(info)); steps.AddRange(Enumerated(info));   // 15 s and 299 s later, typing: nothing sent
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery99), Close()]);
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level); long read = test.Clock.Milliseconds;
        Assert.Equal(new double[] { 300 }, activity.Held);
        test.Clock.Milliseconds = read + 15_000;
        var cached = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)100, true), (cached.Level, cached.Online));
        Assert.Contains(provider.Diagnostics, line => line.StartsWith("    cached: next K673 query after the 5-minute interval", StringComparison.Ordinal));
        test.Clock.Milliseconds = read + 299_000; Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level);
        test.Clock.Milliseconds = read + 300_001;
        var next = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)99, true), (next.Level, next.Online));
        Assert.Equal(new double[] { 300, 300 }, activity.Held); test.Complete();
    }

    [Fact]
    public async Task ASilentIdentityQueryIsRetriedAfterThirtySecondsOnlyWhileTyping()
    {
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = IdentifiedAt100(info);
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange(Empty(13)); steps.Add(Close());   // 300 s: no answer
        steps.AddRange(Enumerated(info));   // 15 s after that query, typing: nothing sent
        steps.AddRange(Enumerated(info));   // 30 s after it, idle: nothing sent
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level); long asked = test.Clock.Milliseconds + 300_001;
        test.Clock.Milliseconds = asked;
        var missed = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)100, false), (missed.Level, missed.Online));
        test.Clock.Milliseconds = asked + 15_000;
        Assert.False(Assert.Single(await provider.PollAsync()).Online);
        Assert.Contains(provider.Diagnostics, line => line.Contains("asking again 30 s after it at the earliest", StringComparison.Ordinal));
        test.Clock.Milliseconds = asked + 30_001; activity.IsActive = false;
        Assert.False(Assert.Single(await provider.PollAsync()).Online); Assert.Contains("    K673 queries paused: waiting for keyboard activity", provider.Diagnostics);
        activity.IsActive = true;
        var back = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)98, true), (back.Level, back.Online)); test.Complete();
    }

    [Fact]
    public async Task TheFirstIdentityQueryAfterASilent4AWaitsForKeyboardActivity()
    {
        // The receiver's mouse collection and another receiver's keyboard come first: only FA09 0001:0006 collections count.
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = false };
        HidDeviceInfo[] listed = [Keyboard(1, usage: 2), Keyboard(0, pid: 0xf5d5), Keyboard(0, product: "USB Receiver"), Keyboard(0), info, Keyboard(1)];
        var steps = new List<HidReplayStep>();
        // Test build 3: the first poll's 13 4A is not repeated at the second idle poll (build 2 repeated it there, and the
        // reporter's K673 Pro disconnected at every one), and typing brings the identity query alone.
        steps.AddRange([Enumerate(0x3554, listed), Enumerate(0x41e4)]); steps.AddRange(SilentOnly(info));
        steps.AddRange([Enumerate(0x3554, listed), Enumerate(0x41e4)]);
        steps.AddRange([Enumerate(0x3554, listed), Enumerate(0x41e4)]); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery100), Close()]);
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("    K673 queries paused: waiting for keyboard activity", provider.Diagnostics);
        Assert.Equal(new[] { "k673-0-0001-06-fa09", "k673-1-0001-06-fa09" }, activity.Configured.Select(path => System.Text.Encoding.ASCII.GetString(path)));
        test.Clock.Milliseconds += 15_000; Assert.Empty(await provider.PollAsync());
        test.Clock.Milliseconds += 15_000; activity.IsActive = true;
        var status = Assert.Single(await provider.PollAsync()); Assert.Equal(("Redragon Ucal Pro (K673 Pro)", (int?)100, true), (status.Name, status.Level, status.Online));
        test.Complete();
    }

    [Fact]
    public async Task OneKeyBetweenPollsIsAskedOnceAndThenUsedUp()
    {
        // Active() sees only the 10 s before a poll; the gate's Wake (a key since its last floor) counts once.
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = IdentifiedAt100(info);
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange(Empty(13)); steps.Add(Close());   // woken: asked
        steps.AddRange(Enumerated(info));   // 31 s later, no key since: nothing sent
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level); long read = test.Clock.Milliseconds; activity.IsActive = false;
        test.Clock.Milliseconds = read + 301_000; activity.Signal();
        Assert.False(Assert.Single(await provider.PollAsync()).Online);
        test.Clock.Milliseconds = read + 332_000;
        Assert.False(Assert.Single(await provider.PollAsync()).Online); Assert.Contains("    K673 queries paused: waiting for keyboard activity", provider.Diagnostics);
        provider.Dispose(); Assert.Equal(0, activity.Subscribers); test.Complete();
    }

    [Fact]
    public async Task AWakeDuringTheThirtySecondWaitIsKeptForTheNextQuery()
    {
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = IdentifiedAt100(info);
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange(Empty(13)); steps.Add(Close());   // 300 s: no answer
        steps.AddRange(Enumerated(info));   // a key 15 s later: still inside the 30 s wait
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level); long asked = test.Clock.Milliseconds + 300_001;
        test.Clock.Milliseconds = asked; Assert.False(Assert.Single(await provider.PollAsync()).Online);
        activity.IsActive = false; activity.Signal(); test.Clock.Milliseconds = asked + 15_000;
        Assert.False(Assert.Single(await provider.PollAsync()).Online);
        test.Clock.Milliseconds = asked + 31_000;
        var back = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)98, true), (back.Level, back.Online)); test.Complete();
    }

    [Fact]
    public async Task AFailedListenerKeepsTheK673QueriesPaused()
    {
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true, StartResult = false };
        var test = new MchoseTestTransport([.. Enumerated(info), .. SilentOnly(info)]);
        Assert.Empty(await Provider(test, activity).PollAsync()); Assert.Equal(1, activity.Starts); test.Complete();
    }

    [Theory]
    [InlineData(0xfa09, "USB Receiver")]
    [InlineData(0xfb40, "2.4G Wireless Receiver")]
    public async Task OnlyAnFa09NamedAsTheSourcesSayIsAskedTheIdentityQuery(int pid, string product)
    {
        var info = Receiver(pid, product); var test = new MchoseTestTransport([.. Enumerated(info), .. SilentOnly(info)]);
        Assert.Empty(await Provider(test).PollAsync()); test.Complete();
    }

    [Fact]
    public async Task AG75OnTheSameReceiverKeepsItsSingle13_4AExchange()
    {
        var info = Receiver(); var steps = Enumerated(info); steps.AddRange([Open(info), Mode(), Send(KbRequest()), Read(20, 100, KbReply(0x2f)), Close()]);
        var test = new MchoseTestTransport(steps); var status = Assert.Single(await Provider(test).PollAsync());
        Assert.Equal(("Compx 2.4 GHz keyboard", (int?)47), (status.Name, status.Level)); test.Complete();
    }

    [Fact]
    public async Task AG75AnswersWithoutTheKeyboardActivityListener()
    {
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = false };
        var steps = Enumerated(info); steps.AddRange([Open(info), Mode(), Send(KbRequest()), Read(20, 100, KbReply(0x2f)), Close()]);
        var test = new MchoseTestTransport(steps); Assert.Equal(47, Assert.Single(await Provider(test, activity).PollAsync()).Level);
        Assert.Equal((0, 0, 0), (activity.Starts, activity.Closes, activity.Configured.Length)); Assert.Equal(0, activity.Subscribers); test.Complete();
    }

    [Fact]
    public async Task TheProviderDisposesOnlyAGateItCreated()
    {
        var passed = new MchoseFakeActivity(); var test = new MchoseTestTransport([]);
        new MchoseKbProvider(test, test.Clock, new Lengths(20), passed).Dispose(); Assert.Equal(0, passed.Disposals);
        using var own = new MchoseKbProvider(test, test.Clock, new Lengths(20)); own.Dispose(); own.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
        {
            var info = Receiver(); var replay = new MchoseTestTransport([.. Enumerated(info), .. SilentOnly(info)]);
            using var disposed = new MchoseKbProvider(replay, replay.Clock, new Lengths(20)); disposed.Dispose(); await disposed.PollAsync();
        });
    }

    [Fact]
    public async Task AnUnpluggedReceiverStartsOverWith13_4A()
    {
        var info = Receiver();
        var steps = Enumerated(info); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery100), Close()]);
        steps.AddRange([Enumerate(0x3554), Enumerate(0x41e4)]);
        steps.AddRange(Enumerated(info)); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);
        var activity = new MchoseFakeActivity { IsActive = true }; var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level); Assert.Empty(await provider.PollAsync());
        // Unplugged: the activity listener stops and forgets its paths until a receiver needs it again.
        Assert.Equal(1, activity.Closes); Assert.Empty(activity.Configured);
        Assert.Equal(98, Assert.Single(await provider.PollAsync()).Level); Assert.Equal(2, activity.Starts); test.Complete();
    }

    [Fact]
    public async Task ACancelledPollKeepsTheVerifiedK673IdentityAndRollsOnlyTheLevelBack()
    {
        // #967 review: this test used to expect the poll after the cancelled one to send 13 4A again (the whole
        // identification rolled back), which is the disconnect the K673 Pro has on every 13 4A. The identity reply was
        // received and the 13 4A can't be unsent, so the identity stays verified; only the published 100 % is rolled back.
        // The next poll sends nothing to the K673 (its identity query went out under 30 s ago), and 30 s after it the
        // identity query alone brings the level.
        var info = Receiver(); var k87 = Info(0x41e4, 0x2001, 0xff02, 2);
        var steps = Enumerated(info, k87); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery100), Close()]);
        steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);
        steps.AddRange(Enumerated(info, k87)); steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);
        steps.AddRange(Enumerated(info, k87)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);
        steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);
        var test = new MchoseTestTransport(steps); var provider = Provider(test); int reads = 0;
        using var cancel = new CancellationTokenSource(); test.AfterRead = () => { if (++reads == 9) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        var next = await provider.PollAsync();
        Assert.Equal(new[] { ("mchose_kb:2001", (int?)90) }, next.Select(s => (s.Key, s.Level)));
        Assert.Contains(provider.Diagnostics, line => line.Contains("Redragon Ucal Pro (K673 Pro): identity query only (13 05)", StringComparison.Ordinal));
        test.Clock.Milliseconds += 30_001;
        var statuses = await provider.PollAsync(); Assert.Equal(new int?[] { 98, 90 }, statuses.Select(s => s.Level)); test.Complete();
    }

    [Fact]
    public async Task ACancelledPollAfterAnUnanswered13_4AKeepsThePathHeldSoTheNextIdlePollSendsNo13_4A()
    {
        // #967 review: an idle receiver not yet identified gets its one 13 4A, unanswered; a later device's read is then
        // cancelled. Rolling the hold back made the next idle poll send 13 4A again (a disconnect on a K673 Pro).
        var info = Receiver(); var k87 = Info(0x41e4, 0x2001, 0xff02, 2); var activity = new MchoseFakeActivity { IsActive = false };
        var steps = Enumerated(info, k87); steps.AddRange(SilentOnly(info)); steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);
        for (int poll = 0; poll < 3; poll++) { steps.AddRange(Enumerated(info, k87)); steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]); }
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity); int reads = 0;
        using var cancel = new CancellationTokenSource(); test.AfterRead = () => { if (++reads == 7) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        for (int poll = 0; poll < 3; poll++)
        {
            test.Clock.Milliseconds += 15_000;
            Assert.Equal(new[] { ("mchose_kb:2001", (int?)90) }, (await provider.PollAsync()).Select(s => (s.Key, s.Level)));
            Assert.Contains("[MCHOSE-KB] 3554:fa09 13 4A not repeated: no reply last time; waiting for keyboard activity to identify the keyboard", provider.Diagnostics);
        }
        test.Complete();
    }

    [Fact]
    public async Task APollCancelledDuringTheUnanswered13_4AItselfStillHoldsThePath()
    {
        // #967 review: cancelled (the poll deadline) while waiting for the 13 4A reply, after the query went out.
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = false };
        var steps = Enumerated(info);
        steps.AddRange([Open(info), Mode(), Send(KbRequest()), Read(20, 100), Read(20, 100), Send(KbRequest()), Read(20, 100), Close()]);
        steps.AddRange(Enumerated(info)); steps.AddRange(Enumerated(info));   // idle: nothing sent
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity); int reads = 0;
        using var cancel = new CancellationTokenSource(); test.AfterRead = () => { if (++reads == 3) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        test.Clock.Milliseconds += 15_000; Assert.Empty(await provider.PollAsync());
        Assert.Contains("[MCHOSE-KB] 3554:fa09 13 4A not repeated: no reply last time; waiting for keyboard activity to identify the keyboard", provider.Diagnostics);
        test.Clock.Milliseconds += 15_000; Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Fact]
    public async Task ACancelledPollThatSentTheIdentityQueryHasUsedUpItsWake()
    {
        // #967 review: the identity query went out on a key's wake, then a later device's read was cancelled. The query
        // can't be unsent: without a new key nothing is asked after the 30 s floor either.
        var info = Receiver(); var k87 = Info(0x41e4, 0x2001, 0xff02, 2); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = Enumerated(info, k87); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery100), Close()]);
        steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);
        steps.AddRange(Enumerated(info, k87)); steps.AddRange(IdentityOnly(info)); steps.AddRange(Empty(13)); steps.Add(Close());   // woken: asked, no answer
        steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);   // cancelled here
        steps.AddRange(Enumerated(info, k87)); steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);   // 31 s later: no query
        steps.AddRange(Enumerated(info, k87)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);   // a new key
        steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Equal(new int?[] { 100, 90 }, (await provider.PollAsync()).Select(s => s.Level)); long read = test.Clock.Milliseconds; activity.IsActive = false;
        test.Clock.Milliseconds = read + 301_000; activity.Signal(); int reads = 0;
        using var cancel = new CancellationTokenSource(); test.AfterRead = () => { if (++reads == 14) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        test.Clock.Milliseconds = read + 332_500;
        Assert.Equal(new int?[] { 90 }, (await provider.PollAsync()).Select(s => s.Level));
        Assert.Contains("    K673 queries paused: waiting for keyboard activity", provider.Diagnostics);
        test.Clock.Milliseconds += 15_000; activity.Signal();
        Assert.Equal(new int?[] { 98, 90 }, (await provider.PollAsync()).Select(s => s.Level)); test.Complete();
    }

    [Theory]
    [InlineData(false, 7)]   // cancelled on the identity reply's own read
    [InlineData(false, 8)]   // cancelled while waiting for the battery notification after it
    [InlineData(true, 8)]    // the same, when the identity query came from a path held after an idle 13 4A
    public async Task AK673IdentityReplyIsKeptWhenThePollIsCancelledBeforeItsBatteryNotification(bool heldFirst, int cancelAtRead)
    {
        // #967 review, second round (HeyOkay's scenario): the identity reply names the K673 Pro and the poll is cancelled
        // before the battery notification. No level is published; a poll within 30 s sends no identity query; after
        // the floor a silent identity query is followed by no 13 4A (an unknown model would get one here).
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = !heldFirst };
        var steps = Enumerated(info);
        if (heldFirst) { steps.AddRange(SilentOnly(info)); steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); }
        else steps.AddRange(SilentThenIdentity(info));
        steps.Add(Read(20, 100, IdentityReply)); if (cancelAtRead == 8) steps.Add(Read(20, 100)); steps.Add(Close());
        steps.AddRange(Enumerated(info));   // 15 s later, typing: nothing sent
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange(Empty(13)); steps.Add(Close());   // 30 s: silent, no 13 4A
        steps.AddRange(Enumerated(info));   // 15 s after that: nothing sent
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity); int reads = 0;
        if (heldFirst) { Assert.Empty(await provider.PollAsync()); test.Clock.Milliseconds += 15_000; activity.IsActive = true; reads = 6; }
        long asked = test.Clock.Milliseconds + (heldFirst ? 0 : 600);   // the identity query goes out after the 13 4A's six empty reads
        using var cancel = new CancellationTokenSource(); test.AfterRead = () => { if (++reads == cancelAtRead) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        test.Clock.Milliseconds = asked + 15_000;
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[MCHOSE-KB] 3554:fa09 Redragon Ucal Pro (K673 Pro): identity query only (13 05)", provider.Diagnostics);
        Assert.Contains("    last K673 query brought no level; asking again 30 s after it at the earliest", provider.Diagnostics);
        test.Clock.Milliseconds = asked + 30_001;
        Assert.Empty(await provider.PollAsync()); Assert.Contains("    no answer (asleep, or out of range)", provider.Diagnostics);
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("13 4A", StringComparison.Ordinal) && !line.Contains("(13 05)", StringComparison.Ordinal));
        long silent = test.Clock.Milliseconds - 1_300; test.Clock.Milliseconds = silent + 15_000; Assert.Empty(await provider.PollAsync());
        test.Clock.Milliseconds = silent + 30_001;
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("Redragon Ucal Pro (K673 Pro)", (int?)98, true, false), (status.Name, status.Level, status.Online, status.PollingPaused)); test.Complete();
    }

    [Fact]
    public async Task AnIdentityQueryCancelledBeforeItsAnswerIsNotRepeatedWithinThirtySecondsNorReplacedBy13_4A()
    {
        // #967 review, second round: the poll is cancelled before any identity reply came, so the model is still unknown.
        // The next typing poll inside the 30 s floor sends neither the identity query nor 13 4A; after it the identity
        // query alone goes out and identifies the K673 Pro.
        var info = Receiver();
        var steps = Enumerated(info); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100), Close()]);
        steps.AddRange(Enumerated(info));   // 15 s later, typing: nothing sent
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery100), Close()]);
        var test = new MchoseTestTransport(steps); var provider = Provider(test); int reads = 0;
        using var cancel = new CancellationTokenSource(); test.AfterRead = () => { if (++reads == 7) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        test.Clock.Milliseconds = 600 + 15_000; Assert.Empty(await provider.PollAsync());
        Assert.Contains("[MCHOSE-KB] 3554:fa09 13 4A not repeated: the identity query 15 s ago got no complete answer; asking it again 30 s after it at the earliest", provider.Diagnostics);
        test.Clock.Milliseconds = 600 + 30_001;
        var status = Assert.Single(await provider.PollAsync()); Assert.Equal(("Redragon Ucal Pro (K673 Pro)", (int?)100, true), (status.Name, status.Level, status.Online)); test.Complete();
    }

    [Fact]
    public async Task AnotherModelsIdentityIsKeptWhenThePollIsCancelledRightAfterIt()
    {
        // #967 review, second round: the reply naming another model is kept even though the poll is cancelled on that read,
        // so the next idle poll puts the path back on the ungated 13 4A instead of holding it and asking 13 05 again.
        var other = Frame(0x13, 5, 1, 0, 0x0a, 3, 0, 0, 0, 3, 0x1a); var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = Enumerated(info); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, other), Close()]);
        steps.AddRange(Enumerated(info)); steps.AddRange(Answering(info, 0x50));
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity); int reads = 0;
        using var cancel = new CancellationTokenSource(); test.AfterRead = () => { if (++reads == 7) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        activity.IsActive = false; test.Clock.Milliseconds += 15_000;
        var status = Assert.Single(await provider.PollAsync()); Assert.Equal(("Compx 2.4 GHz keyboard", (int?)80, true), (status.Name, status.Level, status.Online));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("not repeated", StringComparison.Ordinal)); test.Complete();
    }

    [Fact]
    public async Task APendingWakeDoesNotSurviveAFailedListenerStart()
    {
        // #967 review: a key wakes the provider, then the listener fails to start; once it runs again with no new key,
        // nothing is sent. One genuine key after that lets the identity query out.
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = IdentifiedAt100(info);
        steps.AddRange(Enumerated(info));   // the listener fails: nothing sent
        steps.AddRange(Enumerated(info));   // recovered, no key since: nothing sent
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);   // a new key
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level); long read = test.Clock.Milliseconds; activity.IsActive = false;
        activity.Signal(); activity.StartResult = false; test.Clock.Milliseconds = read + 301_000;
        var failed = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)100, false), (failed.Level, failed.Online));
        activity.StartResult = true; test.Clock.Milliseconds = read + 316_000;
        Assert.False(Assert.Single(await provider.PollAsync()).Online); Assert.Contains("    K673 queries paused: waiting for keyboard activity", provider.Diagnostics);
        activity.Signal(); test.Clock.Milliseconds = read + 331_000;
        var back = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)98, true, false), (back.Level, back.Online, back.PollingPaused)); test.Complete();
    }

    [Fact]
    public async Task AWakeEndedWithItsListenerSessionIsNotGivenBackByACancelledPoll()
    {
        // #967 review: the listener fails in a poll that is then cancelled (a later device); the rollback must not
        // re-arm the wake from the ended session.
        var info = Receiver(); var k87 = Info(0x41e4, 0x2001, 0xff02, 2); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = Enumerated(info, k87); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery100), Close()]);
        steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);
        steps.AddRange(Enumerated(info, k87)); steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);   // listener fails; cancelled
        steps.AddRange(Enumerated(info, k87)); steps.AddRange([Open(k87), Mode(), Send(KbRequest()), Read(20, 100, KbReply(90)), Close()]);   // recovered: no query
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Equal(new int?[] { 100, 90 }, (await provider.PollAsync()).Select(s => s.Level)); long read = test.Clock.Milliseconds; activity.IsActive = false;
        activity.Signal(); activity.StartResult = false; test.Clock.Milliseconds = read + 301_000; int reads = 0;
        using var cancel = new CancellationTokenSource(); test.AfterRead = () => { if (++reads == 1) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        activity.StartResult = true; test.Clock.Milliseconds = read + 316_000;
        Assert.Equal(new int?[] { 90 }, (await provider.PollAsync()).Select(s => s.Level)); test.Complete();
    }

    [Fact]
    public async Task AWakeFromBeforeTheReceiverMovedToOtherPathsAuthorizesNothing()
    {
        // #967 review: a key wakes the provider while the receiver is held on its old paths; the receiver then shows up on
        // other paths (control and keyboard collections). The new control gets its one 13 4A, but the old wake does not
        // send the identity query after it; one new key does.
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = false };
        var moved = Info(0x3554, 0xfa09, 0xff02, 2, 1, "k673-moved-ff02-02", "2.4G Wireless Receiver");
        HidDeviceInfo MovedKeyboard(int iface) => Info(0x3554, 0xfa09, 1, 6, iface, $"k673-moved-{iface}-0001-06", "2.4G Wireless Receiver");
        List<HidReplayStep> MovedLayout() => [Enumerate(0x3554, MovedKeyboard(0), moved, MovedKeyboard(1)), Enumerate(0x41e4)];
        var steps = Layout(info); steps.AddRange(SilentOnly(info));   // held on the old paths
        steps.AddRange(MovedLayout()); steps.AddRange(SilentOnly(moved));   // other paths: one 13 4A, then no identity query
        steps.AddRange(MovedLayout());   // held there, no key: nothing
        steps.AddRange(MovedLayout()); steps.AddRange(IdentityOnly(moved)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery100), Close()]);   // a new key
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Empty(await provider.PollAsync()); activity.Signal();
        test.Clock.Milliseconds += 15_000; Assert.Empty(await provider.PollAsync());
        Assert.Contains("[MCHOSE-KB] 3554:fa09 no reply to 13 4A; the identity query (13 05) waits for keyboard activity", provider.Diagnostics);
        Assert.Equal(new[] { "k673-moved-0-0001-06", "k673-moved-1-0001-06" }, activity.Configured.Select(path => System.Text.Encoding.ASCII.GetString(path)));
        test.Clock.Milliseconds += 15_000; Assert.Empty(await provider.PollAsync());
        activity.Signal(); test.Clock.Milliseconds += 15_000;
        var status = Assert.Single(await provider.PollAsync()); Assert.Equal(("Redragon Ucal Pro (K673 Pro)", (int?)100, true), (status.Name, status.Level, status.Online)); test.Complete();
    }

    [Fact]
    public async Task AHeldK673LevelIsDrawnLiveButOnlyRealNotificationsAreFreshSamples()
    {
        // #967 review, through the real PollingCoordinator: a 99 % notification, the same 99 % held 60 s later (no query),
        // then a real 98 % notification after 5 minutes. Only the first and last are FreshKeys and pass the tray's
        // history/notification gate; the held one is drawn like the live reading (Online) but marked PollingPaused.
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = Enumerated(info); steps.AddRange(SilentThenIdentity(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery99), Close()]);
        steps.AddRange(Enumerated(info));   // 60 s later: nothing sent
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);
        var test = new MchoseTestTransport(steps); using var provider = Provider(test, activity);
        using var coordinator = new PollingCoordinator([new(provider)]);
        const string key = "mchose_kb:3554fa09";
        var first = await coordinator.PollOnceAsync(force: true); var fresh = Assert.Single(first.Statuses);
        Assert.Equal((key, (int?)99, true, false, true, false), (fresh.Key, fresh.Level, fresh.Online, fresh.PollingPaused, fresh.ChargingKnown, fresh.Charging));
        Assert.Contains(key, first.FreshKeys); Assert.True(TrayApplication.IsNewSample(first, fresh));
        long read = test.Clock.Milliseconds; test.Clock.Milliseconds = read + 60_000;
        var second = await coordinator.PollOnceAsync(force: true); var held = Assert.Single(second.Statuses);
        Assert.Equal((key, (int?)99, true, true, true, false), (held.Key, held.Level, held.Online, held.PollingPaused, held.ChargingKnown, held.Charging));
        Assert.DoesNotContain(key, second.FreshKeys); Assert.False(TrayApplication.IsNewSample(second, held));
        test.Clock.Milliseconds = read + 300_001;
        var third = await coordinator.PollOnceAsync(force: true); var again = Assert.Single(third.Statuses);
        Assert.Equal((key, (int?)98, true, false), (again.Key, again.Level, again.Online, again.PollingPaused));
        Assert.Contains(key, third.FreshKeys); Assert.True(TrayApplication.IsNewSample(third, again)); test.Complete();
    }

    [Fact]
    public async Task TurningTheTypeOffClosesTheListenerAndDropsTheWakeAndHeldLevelButKeepsTheK673Identity()
    {
        // #967 review: SetProviderEnabled(false) closes the Raw Input listener at once and forgets its paths; a key seen
        // before goes with it. Turned on again 60 s after the 100 % reading: no 13 4A (the identity stays verified), no
        // held live level, no query until a new key.
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = IdentifiedAt100(info);
        steps.AddRange(Enumerated(info));   // on again, idle, the old key forgotten: nothing sent
        steps.AddRange(Enumerated(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);   // a new key
        var test = new MchoseTestTransport(steps); using var provider = Provider(test, activity);
        using var coordinator = new PollingCoordinator([new(provider)]);
        Assert.Equal(100, Assert.Single((await coordinator.PollOnceAsync(force: true)).Statuses).Level); long read = test.Clock.Milliseconds;
        activity.IsActive = false; activity.Signal();
        Assert.Equal(1, coordinator.SetProviderEnabled("mchose_kb", false));
        Assert.Equal(1, activity.Closes); Assert.Empty(activity.Configured);   // closed between polls, not at the next poll
        coordinator.SetProviderEnabled("mchose_kb", true); test.Clock.Milliseconds = read + 60_000;
        var back = Assert.Single((await coordinator.PollOnceAsync(force: true)).Statuses);
        Assert.Equal(("Redragon Ucal Pro (K673 Pro)", (int?)100, false), (back.Name, back.Level, back.Online));
        Assert.Contains(provider.Diagnostics, line => line.Contains("Redragon Ucal Pro (K673 Pro): identity query only (13 05)", StringComparison.Ordinal));
        Assert.Contains("    K673 queries paused: waiting for keyboard activity", provider.Diagnostics);
        activity.Signal(); test.Clock.Milliseconds = read + 75_000;
        var next = Assert.Single((await coordinator.PollOnceAsync(force: true)).Statuses); Assert.Equal(((int?)98, true), (next.Level, next.Online)); test.Complete();
    }

    /// <summary>#937 test build 3: the reporter's receiver as his file lists it, keyboard collections on interfaces 0 and 1
    /// around the 20-byte FF02:0002 control.</summary>
    private static List<HidReplayStep> Layout(HidDeviceInfo control) => [Enumerate(0x3554, Keyboard(0), control, Keyboard(1)), Enumerate(0x41e4)];
    private static List<HidReplayStep> Answering(HidDeviceInfo info, byte level) => [Open(info), Mode(), Send(KbRequest()), Read(20, 100, KbReply(level)), Close()];

    [Fact]
    public async Task AnIdleUnidentifiedReceiverGetsOne13_4AInTotalAndNothingElse()
    {
        // Test build 2 sent 13 4A to the unidentified receiver at every 15 s poll and the reporter's K673 Pro dropped its
        // link at every one until he typed. Now one 13 4A at startup, then nothing at all while the keyboard is idle.
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = false };
        var steps = Layout(info); steps.AddRange(SilentOnly(info));
        for (int poll = 1; poll < 40; poll++) steps.AddRange(Layout(info));   // ten minutes of idle polls: nothing sent
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[MCHOSE-KB] 3554:fa09 no reply to 13 4A; 13 4A not repeated until the keyboard is identified or in use", provider.Diagnostics);
        for (int poll = 1; poll < 40; poll++) { test.Clock.Milliseconds += 15_000; Assert.Empty(await provider.PollAsync()); }
        Assert.Contains("[MCHOSE-KB] 3554:fa09 13 4A not repeated: no reply last time; waiting for keyboard activity to identify the keyboard", provider.Diagnostics);
        Assert.Contains("    K673 queries paused: waiting for keyboard activity", provider.Diagnostics);
        // The listener stays on (consulted at every poll) while the held path waits for typing.
        Assert.Equal((40, 0), (activity.Starts, activity.Closes)); Assert.Empty(activity.Held); test.Complete();
    }

    [Fact]
    public async Task TypingAfterTheHoldIdentifiesTheK673AndTheBuild2RulesFollow()
    {
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = false };
        var steps = Layout(info); steps.AddRange(SilentOnly(info));
        steps.AddRange(Layout(info));   // 15 s, idle: nothing
        steps.AddRange(Layout(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery100), Close()]);   // typing: 13 05 only
        steps.AddRange(Layout(info));   // 15 s later, typing: the level is fresh, nothing sent
        steps.AddRange(Layout(info));   // 301 s later, idle: nothing sent
        steps.AddRange(Layout(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, IdentityReply), Read(20, 100, Battery98), Close()]);   // typing again
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Empty(await provider.PollAsync()); test.Clock.Milliseconds += 15_000; Assert.Empty(await provider.PollAsync());
        test.Clock.Milliseconds += 15_000; activity.IsActive = true;
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_kb:3554fa09", "Redragon Ucal Pro (K673 Pro)", (int?)100, true), (first.Key, first.Name, first.Level, first.Online));
        Assert.Contains("[MCHOSE-KB] 3554:fa09 13 4A not repeated: no reply last time; asking the read-only identity query (13 05)", provider.Diagnostics);
        long read = test.Clock.Milliseconds; Assert.Equal(new double[] { 300 }, activity.Held);
        test.Clock.Milliseconds = read + 15_000;
        var cached = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)100, true), (cached.Level, cached.Online));
        Assert.Contains(provider.Diagnostics, line => line.StartsWith("    cached: next K673 query after the 5-minute interval", StringComparison.Ordinal));
        test.Clock.Milliseconds = read + 301_000; activity.IsActive = false;
        var greyed = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)100, false), (greyed.Level, greyed.Online));
        Assert.Contains("    K673 queries paused: waiting for keyboard activity", provider.Diagnostics);
        test.Clock.Milliseconds = read + 316_000; activity.IsActive = true;
        var next = Assert.Single(await provider.PollAsync()); Assert.Equal(("Redragon Ucal Pro (K673 Pro)", (int?)98, true), (next.Name, next.Level, next.Online));
        Assert.Equal(new double[] { 300, 300 }, activity.Held); test.Complete();
    }

    [Fact]
    public async Task AG75ThatAnswered13_4AIsReadAtEveryPollEvenAfterAMiss()
    {
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = false };
        var steps = Layout(info); steps.AddRange(Answering(info, 0x2f));
        steps.AddRange(Layout(info)); steps.AddRange(Answering(info, 0x2e));
        steps.AddRange(Layout(info)); steps.AddRange(SilentOnly(info));   // asleep for one poll
        steps.AddRange(Layout(info)); steps.AddRange(Answering(info, 0x2d));   // still asked at the next poll, no identity query
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Equal(47, Assert.Single(await provider.PollAsync()).Level);
        test.Clock.Milliseconds += 15_000; Assert.Equal(46, Assert.Single(await provider.PollAsync()).Level);
        test.Clock.Milliseconds += 15_000; var asleep = Assert.Single(await provider.PollAsync());
        Assert.Equal(("Compx 2.4 GHz keyboard", (int?)46, false), (asleep.Name, asleep.Level, asleep.Online));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("not repeated", StringComparison.Ordinal));
        test.Clock.Milliseconds += 15_000; var back = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_kb:3554fa09", "Compx 2.4 GHz keyboard", (int?)45, true), (back.Key, back.Name, back.Level, back.Online));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("not repeated", StringComparison.Ordinal));
        Assert.Equal((1, 1), (activity.Starts, activity.Closes)); test.Complete();
    }

    [Fact]
    public async Task AKeyboardWithoutTheIdentityQueryIsReadOnceTypedOnAndSent13_4AAtMostEvery30Seconds()
    {
        // An AULA-style keyboard: asleep at startup (no 13 4A reply), no answer to 13 05, answers 13 4A once in use.
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = false };
        var steps = Layout(info); steps.AddRange(SilentOnly(info));   // startup: the one 13 4A, unanswered
        steps.AddRange(Layout(info));   // 15 s, idle: nothing
        steps.AddRange(Layout(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange(Empty(6)); steps.Add(Close());   // typing 20 s after the 13 4A: 13 05 only
        steps.AddRange(Layout(info));   // typing, 29.9 s after the 13 4A: nothing
        steps.AddRange(Layout(info)); steps.AddRange(Answering(info, 0x40));   // typing, 30 s after it: 13 4A answers
        steps.AddRange(Layout(info)); steps.AddRange(Answering(info, 0x3f));   // idle 15 s later: the ungated 13 4A of an answering keyboard
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Empty(await provider.PollAsync()); long fourA = test.Clock.Milliseconds;
        test.Clock.Milliseconds = fourA + 15_000; Assert.Empty(await provider.PollAsync());
        test.Clock.Milliseconds = fourA + 20_000; activity.IsActive = true; Assert.Empty(await provider.PollAsync());
        Assert.Contains("    no identity reply; asked again in 300 s at the earliest", provider.Diagnostics);
        Assert.Contains("[MCHOSE-KB] 3554:fa09 13 4A not repeated: no identity reply; 13 4A again 30 s after the last one at the earliest (21 s ago)", provider.Diagnostics);
        test.Clock.Milliseconds = fourA + 29_900; Assert.Empty(await provider.PollAsync());
        test.Clock.Milliseconds = fourA + 30_001; var read = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_kb:3554fa09", "Compx 2.4 GHz keyboard", (int?)64, true), (read.Key, read.Name, read.Level, read.Online));
        Assert.Contains("[MCHOSE-KB] 3554:fa09 no identity reply while the keyboard is in use; trying 13 4A (at most every 30 s)", provider.Diagnostics);
        test.Clock.Milliseconds += 15_000; activity.IsActive = false;
        var idle = Assert.Single(await provider.PollAsync()); Assert.Equal(((int?)63, true), (idle.Level, idle.Online)); test.Complete();
    }

    [Fact]
    public async Task WhileTypedOnWithNoIdentityReplyAnUnanswered13_4AIsRepeatedAtMostEvery30Seconds()
    {
        var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = true };
        var steps = Layout(info); steps.AddRange(SilentThenIdentity(info)); steps.AddRange(Empty(6)); steps.Add(Close());   // startup, typing: 13 4A, then 13 05, both unanswered
        steps.AddRange(Layout(info));   // 15 s: nothing
        steps.AddRange(Layout(info)); steps.AddRange(SilentOnly(info));   // 30 s after the 13 4A: 13 4A again (no 13 05 for 300 s)
        steps.AddRange(Layout(info));   // 15 s after that: nothing
        steps.AddRange(Layout(info)); steps.AddRange(SilentOnly(info));   // 30 s after it
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Empty(await provider.PollAsync()); long fourA = test.Clock.Milliseconds - 600;   // the 13 4A went out before the 0.6 s identity listen
        test.Clock.Milliseconds = fourA + 15_000; Assert.Empty(await provider.PollAsync());
        test.Clock.Milliseconds = fourA + 30_001; Assert.Empty(await provider.PollAsync()); long second = fourA + 30_001;
        Assert.Contains("    no reply to 13 4A either; not repeated before the keyboard is in use again", provider.Diagnostics);
        test.Clock.Milliseconds = second + 15_000; Assert.Empty(await provider.PollAsync());
        test.Clock.Milliseconds = second + 30_001; Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Fact]
    public async Task AnIdentityNamingAnotherModelPutsThePathBackOnTheUngated13_4A()
    {
        // Synthetic frame: the model bytes BatteryHub 3.0 lists for a Cyberlynx RX75 Pro on this id (#891 there).
        var other = Frame(0x13, 5, 1, 0, 0x0a, 3, 0, 0, 0, 3, 0x1a); var info = Receiver(); var activity = new MchoseFakeActivity { IsActive = false };
        var steps = Layout(info); steps.AddRange(SilentOnly(info));
        steps.AddRange(Layout(info));   // idle: held
        steps.AddRange(Layout(info)); steps.AddRange(IdentityOnly(info)); steps.AddRange([Read(20, 100, other), Close()]);   // typing: another model
        steps.AddRange(Layout(info)); steps.AddRange(SilentOnly(info));   // idle again: 13 4A at every poll, as before build 3
        steps.AddRange(Layout(info)); steps.AddRange(SilentOnly(info));
        steps.AddRange(Layout(info)); steps.AddRange(Answering(info, 0x50));
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        Assert.Empty(await provider.PollAsync()); test.Clock.Milliseconds += 15_000; Assert.Empty(await provider.PollAsync());
        test.Clock.Milliseconds += 15_000; activity.IsActive = true; Assert.Empty(await provider.PollAsync());
        Assert.Contains("    identity 03000000031A: not a K673 Pro; only 13 4A from now on", provider.Diagnostics);
        activity.IsActive = false;
        for (int poll = 0; poll < 2; poll++)
        {
            test.Clock.Milliseconds += 15_000; Assert.Empty(await provider.PollAsync());
            Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("not repeated", StringComparison.Ordinal));
        }
        test.Clock.Milliseconds += 15_000; var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("Compx 2.4 GHz keyboard", (int?)80, true), (status.Name, status.Level, status.Online)); test.Complete();
    }

    [Fact]
    public async Task AReplugOrAnotherPathStartsWithOne13_4AAgain()
    {
        var info = Receiver(); var moved = Info(0x3554, 0xfa09, 0xff02, 2, 1, "k673-moved-ff02-02", "2.4G Wireless Receiver");
        var activity = new MchoseFakeActivity { IsActive = false };
        var steps = Layout(info); steps.AddRange(SilentOnly(info));
        steps.AddRange(Layout(info));   // held
        steps.AddRange([Enumerate(0x3554), Enumerate(0x41e4)]);   // unplugged
        steps.AddRange(Layout(info)); steps.AddRange(SilentOnly(info));   // plugged back in: one 13 4A
        steps.AddRange(Layout(info));   // held again
        steps.AddRange(Layout(moved)); steps.AddRange(SilentOnly(moved));   // another USB path: one 13 4A there
        steps.AddRange(Layout(moved));   // held there
        var test = new MchoseTestTransport(steps); var provider = Provider(test, activity);
        for (int poll = 0; poll < 7; poll++)
        {
            Assert.Empty(await provider.PollAsync()); test.Clock.Milliseconds += 15_000;
            if (poll == 2) { Assert.Equal(1, activity.Closes); Assert.Empty(activity.Configured); }
        }
        Assert.Equal(new[] { "k673-0-0001-06-fa09", "k673-1-0001-06-fa09" }, activity.Configured.Select(path => System.Text.Encoding.ASCII.GetString(path)));
        test.Complete();
    }
}
