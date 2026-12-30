using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Host.Surfaces;
using HaloBattery.Tests.Golden;
using HaloBattery.Tray.Shell;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

// #943 (test build 7, @NereusHixon, HYZEN67 on receiver 388D:0025): "on first boot of Halo, it took a good minute before the
// widget displayed the battery percentage. The icon was not greyed out." With the typing gate nothing was asked before the
// first key press, so a fresh provider showed an active row without a number until the user typed. Now the usual level
// question (start/AA/end, then start/1A/end only if AA says online) goes out once per session without typing, when the
// listener runs, nothing is held and no key press is pending. Real KeyboardActivityGate + PollingCoordinator on one injected
// monotonic clock; the replay script fails on any HID step it doesn't list, so a poll with only Idle proves nothing was sent.
public sealed class LofreeHyzenStartQuestionTests
{
    private const string Key = "lofree:0025";
    private const string Asked = "  asked once at start (no level yet) -> ";
    private static readonly HidDeviceInfo Keys = Info(0x388d, 0x25, "k", page: 1, usage: 6, iface: 0, product: "HYZEN67@Lofree");
    private static readonly HidDeviceInfo Vendor = Info(0x388d, 0x25, "a", page: 0xff1c, usage: 0x92, iface: 1, product: "HYZEN67@Lofree");
    // The HYZEN67 on its USB cable (product id 0x0024 next to the receiver).
    private static readonly HidDeviceInfo Cable = Info(0x388d, 0x24, "w", page: 1, usage: 6, iface: 0, product: "HYZEN67@Lofree");
    private static void Idle(List<HidReplayStep> s) { s.Add(Enum(0x388d, Keys, Vendor)); LofreeRemainingEnums(s); }
    private static void Ask(List<HidReplayStep> s, byte level) { s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor)); Transaction(s, 0xaa, 7); Transaction(s, 0x1a, level); s.Add(Close()); LofreeRemainingEnums(s); }
    // AA answered "keyboard offline" (payload[7] = 0): 1A is never written. 0.3 s.
    private static void Offline(List<HidReplayStep> s) { s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor)); Transaction(s, 0xaa, 0); s.Add(Close()); LofreeRemainingEnums(s); }
    private static void Check(List<HidReplayStep> s, byte online) { s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor)); Transaction(s, 0xaa, online); s.Add(Close()); LofreeRemainingEnums(s); }
    // The #943 reporter's receiver with a sleeping HYZEN67: START taken, every read until the 3 s deadline empty, AA never written.
    private static void NoStartAck(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        s.Add(Write(LofreeFrame(1))); for (int i = 0; i < 30; i++) s.Add(Read(64, 100));
        s.Add(Close()); LofreeRemainingEnums(s);
    }
    // START acknowledged and AA written, but the AA reply never comes (3 s), END still written.
    private static void Silent(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        s.Add(Write(LofreeFrame(1))); s.Add(Read(64, 100, LofreeReply(1)));
        s.Add(Write(LofreeFrame(0xaa))); for (int i = 0; i < 29; i++) s.Add(Read(64, 100));
        s.Add(Write(LofreeFrame(2)));
        s.Add(Close()); LofreeRemainingEnums(s);
    }
    // The receiver does not open: nothing is written.
    private static void NotOpened(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor) with { Failure = new IOException("injected: the receiver could not be opened") });
        LofreeRemainingEnums(s);
    }
    // START accepted, then the first read throws: a transport error, not an answer.
    private static void StartReadFails(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        s.Add(Write(LofreeFrame(1))); s.Add(Read(64, 100) with { Failure = new IOException("injected: hid_read returned -1") });
        s.Add(Close()); LofreeRemainingEnums(s);
    }
    // Real hidapi: START refused (-1) and the acknowledgement still awaited for 3 s; no write accepted.
    private static void StartRefused(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        s.Add(Write(LofreeFrame(1)) with { Failure = new IOException("injected: write returned -1") });
        for (int i = 0; i < 30; i++) s.Add(Read(64, 100));
        s.Add(Close()); LofreeRemainingEnums(s);
    }
    private static void Unplugged(List<HidReplayStep> s) { s.Add(Enum(0x388d)); LofreeRemainingEnums(s); }

    private sealed class Listener : IKeyboardActivityListener
    {
        public bool Starts = true;
        public bool Start(Action<int, string> observe, CancellationToken token = default) => Starts;
        public void Close() { }
        public void Dispose() { }
    }

    private sealed class ClockTime(KeyboardTransactionsClock clock) : TimeProvider
    {
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => clock.Milliseconds;
    }

    private sealed class Rig : IDisposable
    {
        public readonly KeyboardTransactionsTransport T;
        public readonly KeyboardActivityGate Gate;
        public readonly Listener L = new();
        public readonly LofreeProvider P;
        public readonly PollingCoordinator C;
        public PollSnapshot? Last;
        public Rig(List<HidReplayStep> s, bool nativeWriteErrorsAsNegative = false)
        {
            T = new KeyboardTransactionsTransport(s);
            double Now() => T.Clock.Milliseconds / 1000d;
            Gate = new KeyboardActivityGate(Now, L);
            P = new LofreeProvider(T, T.Clock, T.Caps, nativeWriteErrorsAsNegative, hyzenActivity: Gate, monotonicSeconds: Now);
            C = new PollingCoordinator([new(P, TimeSpan.FromSeconds(15))], new ClockTime(T.Clock));
        }
        public void At(double seconds) { long ms = (long)(seconds * 1000); Assert.True(ms >= T.Clock.Milliseconds); T.Clock.Milliseconds = ms; }
        public void Type() => Gate.Observe(1, "k");
        public async Task<DeviceStatus?> RowAt(double seconds) { At(seconds); Last = await C.PollOnceAsync(force: true); return Last.Statuses.SingleOrDefault(status => status.Key == Key); }
        public async Task<DeviceStatus> PollAt(double seconds) => (await RowAt(seconds))!;
        public bool Sent() => P.Diagnostics.Any(line => line.Contains("cmd", StringComparison.Ordinal) || line.Contains("open:", StringComparison.Ordinal));
        // A poll cancelled from inside the provider (the coordinator cancels the slot token it passes to PollAsync on a
        // timeout, Suspend or Dispose): arm(cancel) wires the cancel to a transport hook. The poll goes straight to the
        // provider, so the coordinator's own failure backoff stays out of the later polls.
        public async Task CancelledAt(double seconds, Action<Action> arm)
        {
            At(seconds);
            using var cancellation = new CancellationTokenSource();
            arm(cancellation.Cancel);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => P.PollAsync(cancellation.Token));
            T.AfterOpen = null; T.AfterWrite = null;
        }
        public void Dispose() { C.Dispose(); P.Dispose(); Gate.Dispose(); }
    }

    private static (int?, bool, bool, bool) Shape(DeviceStatus row) => (row.Level, row.Online, row.PollingPaused, row.Asleep);
    // (icon level, icon un-greyed, live in the widget, picked by One Ring next to a 90 % mouse).
    private static (int?, bool, bool, bool) Drawn(DeviceStatus row)
    {
        var icon = new TrayPreferences(new JsonObject()).RenderOptions(row, 32, false, 0);
        var mouse = new DeviceStatus("mouse", "Mouse", 90, Kind: "mouse");
        bool ring = WidgetLayout.Order([mouse, row], null).Select(d => d.Key).FirstOrDefault() == Key;
        return (icon.Level, icon.Online || icon.ForceActive, DeviceLiveRow.ShownAsLive(row), ring);
    }

    [Fact]
    public async Task AFreshProviderAsksOnceAtStartWithoutTypingAndShowsTheLevelLive()
    {
        var s = new List<HidReplayStep>();
        Ask(s, 90);                 // 0 s: no typing: start/AA/end, start/1A/end (ends 0.6 s)
        Idle(s); Idle(s);           // 15 s, 300 s: held inside the 300 s hold, nothing sent
        Check(s, 7);                // 301 s: the usual idle check (AA only) once the hold after the reading is over
        using var rig = new Rig(s);
        var first = await rig.PollAt(0);
        Assert.Equal(((int?)90, true, false, false), Shape(first));
        Assert.Equal(((int?)90, true, true, true), Drawn(first));
        Assert.Equal((false, false, true, "keyboard"), (first.Charging, first.ChargingKnown, first.WakeOnInput, first.Kind));
        Assert.Contains(Key, rig.Last!.FreshKeys);
        Assert.True(TrayApplication.IsNewSample(rig.Last!, first));
        Assert.Contains(Asked + "90%", rig.P.Diagnostics);
        Assert.Contains(rig.P.Diagnostics, line => line.StartsWith("    cmd aa: ", StringComparison.Ordinal));
        Assert.Contains(rig.P.Diagnostics, line => line.StartsWith("    cmd 1a: ", StringComparison.Ordinal));
        Assert.Equal(300.6, rig.Gate.NextWake!.Value, 6);      // held like a typed answer: Hold(300) from the reading
        Assert.Null(rig.P.RefreshInterval);

        var held = await rig.PollAt(15);
        Assert.Equal(((int?)90, false, true, false), Shape(held));
        Assert.Equal(((int?)90, true, true, true), Drawn(held));
        Assert.DoesNotContain(Key, rig.Last!.FreshKeys);
        Assert.False(rig.Sent());
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.StartsWith(Asked, StringComparison.Ordinal));
        Assert.Equal(((int?)90, false, true, false), Shape(await rig.PollAt(300)));
        Assert.Equal(((int?)90, false, true, false), Shape(await rig.PollAt(301)));
        Assert.Contains("  idle 300 s: asked whether the keyboard is online -> online, next check in 480 s", rig.P.Diagnostics);
        rig.T.Complete();
    }

    [Fact]
    public async Task AKeyboardThatSaysOfflineAtStartShowsTheAsleepRowAndSendsNothingUntilAKeyPress()
    {
        var s = new List<HidReplayStep>();
        Offline(s);                 // 0 s: AA says offline: no 1A
        Idle(s); Idle(s); Idle(s);  // 15 s, 400 s, 4000 s: asleep, nothing sent
        Ask(s, 82);                 // 4001 s: a key press asks as before
        Idle(s);                    // 4020 s: held and paused
        using var rig = new Rig(s);
        var asleep = await rig.PollAt(0);
        Assert.Equal(((int?)null, false, false, true), Shape(asleep));
        Assert.Equal(((int?)null, false, false, false), Drawn(asleep));
        Assert.Contains("    keyboard offline (off or asleep)", rig.P.Diagnostics);
        Assert.Contains(Asked + "asleep, waiting for typing", rig.P.Diagnostics);
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("cmd 1a", StringComparison.Ordinal));
        Assert.Null(rig.P.RefreshInterval);         // no wake retries
        foreach (double at in new double[] { 15, 400, 4000 })
        {
            Assert.Equal(((int?)null, false, false, true), Shape(await rig.PollAt(at)));
            Assert.Contains("  asleep: waiting for typing", rig.P.Diagnostics);
            Assert.False(rig.Sent());
            Assert.Null(rig.P.RefreshInterval);
        }
        rig.At(4001); rig.Type();
        var woke = await rig.PollAt(4001);
        Assert.Equal(((int?)82, true, false, false), Shape(woke));
        Assert.Contains(Key, rig.Last!.FreshKeys);
        Assert.Contains("  -> 82%", rig.P.Diagnostics);
        Assert.Equal(((int?)82, false, true, false), Shape(await rig.PollAt(4020)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AStartFrameNeverAcknowledgedAtStartShowsTheAsleepRowAndSendsNothingUntilAKeyPress()
    {
        var s = new List<HidReplayStep>();
        NoStartAck(s);              // 0 s: START taken, 3 s of empty reads (ends 3 s), AA never written
        Idle(s); Idle(s);           // 15 s, 400 s: asleep, nothing sent
        Ask(s, 82);                 // 401 s: a key press asks as before
        using var rig = new Rig(s);
        var asleep = await rig.PollAt(0);
        Assert.Equal(((int?)null, false, false, true), Shape(asleep));
        Assert.Equal(((int?)null, false, false, false), Drawn(asleep));
        Assert.Equal(3000, rig.T.Clock.Milliseconds);
        Assert.Contains("    cmd aa: no start acknowledgement", rig.P.Diagnostics);
        Assert.Contains(Asked + "no start acknowledgement (asleep), waiting for typing", rig.P.Diagnostics);
        Assert.Null(rig.P.RefreshInterval);
        foreach (double at in new double[] { 15, 400 })
        {
            Assert.Equal(((int?)null, false, false, true), Shape(await rig.PollAt(at)));
            Assert.Contains("  asleep: waiting for typing", rig.P.Diagnostics);
            Assert.False(rig.Sent());
        }
        rig.At(401); rig.Type();
        Assert.Equal(((int?)82, true, false, false), Shape(await rig.PollAt(401)));
        rig.T.Complete();
    }

    [Fact]
    public async Task ASlowStartWriteAtStartStillGetsTheFullAcknowledgementWindowAfterIt()
    {
        // The start-up question reads an empty acknowledgement wait as asleep, so (as in the idle check) its 3 s window starts
        // after the START write returned: a write that takes 3 s is still followed by reads, and the awake keyboard answers.
        var s = new List<HidReplayStep>();
        Ask(s, 90);                 // 0 s: START write takes 3 s, then acknowledged, AA online, 1A 90 %
        using var rig = new Rig(s);
        bool slow = true;
        rig.T.AfterWrite = packet => { if (packet[3] == 1 && slow) { slow = false; rig.T.Clock.Milliseconds += 3000; } };
        var row = await rig.PollAt(0);
        Assert.Equal(((int?)90, true, false, false), Shape(row));
        Assert.Contains(Asked + "90%", rig.P.Diagnostics);
        Assert.Equal(3600, rig.T.Clock.Milliseconds);   // 3 s write + six 100 ms reads
        rig.T.Complete();
    }

    public static TheoryData<string> NoAnswers => new() { "silent", "not opened", "read fails", "start refused" };

    [Theory]
    [MemberData(nameof(NoAnswers))]
    public async Task NoAnswerAtStartKeepsTodaysRowSendsNothingMoreWithoutTypingAndAKeyPressStillAsksAtOnce(string kind)
    {
        var s = new List<HidReplayStep>();
        switch (kind)
        {
            case "silent": Silent(s); break;
            case "not opened": NotOpened(s); break;
            case "read fails": StartReadFails(s); break;
            default: StartRefused(s); break;
        }
        Idle(s); Idle(s);           // 15 s, 16 s: no typing: nothing sent, no retry
        Ask(s, 81);                 // 17 s: a key press 17 s after the start-up question asks at once (no 30 s block)
        using var rig = new Rig(s, nativeWriteErrorsAsNegative: kind == "start refused");
        var row = await rig.PollAt(0);
        Assert.Equal(((int?)null, false, true, false), Shape(row));     // today's row: active, no number, not asleep
        Assert.DoesNotContain(Key, rig.Last!.FreshKeys);
        Assert.Contains(Asked + kind switch
        {
            "silent" => "no answer, waiting for typing",
            "read fails" => "the reply could not be read, waiting for typing",
            _ => "the question could not be sent, waiting for typing",
        }, rig.P.Diagnostics);
        Assert.Null(rig.P.RefreshInterval);         // no wake retries
        foreach (double at in new double[] { 15, 16 })
        {
            Assert.Equal(((int?)null, false, true, false), Shape(await rig.PollAt(at)));
            Assert.Contains("  not asked: waiting for typing on the keyboard, so it can sleep in between", rig.P.Diagnostics);
            Assert.False(rig.Sent());
            Assert.Null(rig.P.RefreshInterval);
        }
        rig.At(17); rig.Type();
        var read = await rig.PollAt(17);
        Assert.Equal(((int?)81, true, false, false), Shape(read));
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("retrying later", StringComparison.Ordinal));
        rig.T.Complete();
    }

    [Fact]
    public async Task TheStartQuestionGoesOutOncePerSessionAndAgainAfterTheReceiverReturnsOrTheTypeIsTurnedOnAgain()
    {
        var s = new List<HidReplayStep>();
        Silent(s);                  // 0 s: the start-up question, no answer (ends 3 s)
        Idle(s); Idle(s); Idle(s);  // 15 s, 30 s, 600 s: no typing: nothing sent
        Unplugged(s);               // 610 s: the receiver is gone
        Ask(s, 77);                 // 620 s: plugged back in: a new session, asked once at start
        Idle(s);                    // 640 s: held, nothing sent
        Ask(s, 76);                 // 650 s: the type turned off and on: a new session, asked once at start
        Idle(s);                    // 660 s: held, nothing sent
        using var rig = new Rig(s);
        Assert.Equal(((int?)null, false, true, false), Shape(await rig.PollAt(0)));
        Assert.Contains(Asked + "no answer, waiting for typing", rig.P.Diagnostics);
        foreach (double at in new double[] { 15, 30, 600 })
        {
            Assert.Equal(((int?)null, false, true, false), Shape(await rig.PollAt(at)));
            Assert.False(rig.Sent());
        }
        Assert.Null(await rig.RowAt(610));
        Assert.Equal(((int?)77, true, false, false), Shape(await rig.PollAt(620)));
        Assert.Contains(Asked + "77%", rig.P.Diagnostics);
        Assert.Equal(((int?)77, false, true, false), Shape(await rig.PollAt(640)));
        Assert.False(rig.Sent());
        rig.C.SetProviderEnabled("lofree", false);
        rig.C.SetProviderEnabled("lofree", true);
        Assert.Equal(((int?)76, true, false, false), Shape(await rig.PollAt(650)));
        Assert.Contains(Asked + "76%", rig.P.Diagnostics);
        Assert.Equal(((int?)76, false, true, false), Shape(await rig.PollAt(660)));
        Assert.False(rig.Sent());
        rig.T.Complete();
    }

    [Fact]
    public async Task AListenerThatDoesNotStartAsksNothingAtStartUntilItRuns()
    {
        var s = new List<HidReplayStep>();
        Idle(s); Idle(s);           // 0 s, 15 s: the listener does not start: nothing sent
        Ask(s, 90);                 // 30 s: it runs: the session's start-up question
        Idle(s);                    // 45 s: held, nothing sent
        using var rig = new Rig(s);
        rig.L.Starts = false;
        foreach (double at in new double[] { 0, 15 })
        {
            Assert.Equal(((int?)null, false, true, false), Shape(await rig.PollAt(at)));
            Assert.Contains("  not asked: the keyboard activity listener did not start, so typing can't be seen", rig.P.Diagnostics);
            Assert.DoesNotContain(rig.P.Diagnostics, line => line.StartsWith(Asked, StringComparison.Ordinal));
        }
        rig.L.Starts = true;
        Assert.Equal(((int?)90, true, false, false), Shape(await rig.PollAt(30)));
        Assert.Contains(Asked + "90%", rig.P.Diagnostics);
        Assert.Equal(((int?)90, false, true, false), Shape(await rig.PollAt(45)));
        rig.T.Complete();
    }

    [Fact]
    public async Task TheKeyboardOnItsCableIsNotAskedAtStartAndTheStartQuestionWaitsUntilTheCableIsGone()
    {
        var s = new List<HidReplayStep>();
        s.Add(Enum(0x388d, Keys, Vendor, Cable)); LofreeRemainingEnums(s);     // 0 s: on its cable: nothing sent
        s.Add(Enum(0x388d, Keys, Vendor, Cable)); LofreeRemainingEnums(s);     // 15 s: still on its cable
        Ask(s, 88);                 // 30 s: the cable is gone: the session's start-up question
        using var rig = new Rig(s);
        foreach (double at in new double[] { 0, 15 })
        {
            Assert.Null(await rig.RowAt(at));
            Assert.Contains("  the keyboard is on its cable: the dongle is not read", rig.P.Diagnostics);
            Assert.DoesNotContain(rig.P.Diagnostics, line => line.StartsWith(Asked, StringComparison.Ordinal));
        }
        Assert.Equal(((int?)88, true, false, false), Shape(await rig.PollAt(30)));
        Assert.Contains(Asked + "88%", rig.P.Diagnostics);
        rig.T.Complete();
    }

    [Fact]
    public async Task AKeyPressQuestionInTheSessionTakesTheStartQuestionsPlace()
    {
        // A key press before the first poll: that poll asks for the key (no start-up question on top), every answer is
        // "offline" through the three wake retries, and the idle poll afterwards sends no start-up question either.
        var s = new List<HidReplayStep>();
        Offline(s);                 // 0 s: the key press's question (ends 0.3 s)
        Offline(s); Offline(s); Offline(s);     // 3.3 s, 8.6 s, 15.9 s: the wake retries
        Idle(s);                    // 40 s: no typing: nothing sent
        using var rig = new Rig(s);
        rig.Gate.Configure(new[] { "k", "a" }); rig.Type();
        foreach (double at in new double[] { 0, 3.3, 8.6, 15.9 })
        {
            Assert.Equal(((int?)null, false, false, false), Shape(await rig.PollAt(at)));
            Assert.DoesNotContain(rig.P.Diagnostics, line => line.StartsWith(Asked, StringComparison.Ordinal));
        }
        Assert.Contains("  woken by a key press: no answer after 3 more tries, back to waiting for typing", rig.P.Diagnostics);
        Assert.Equal(((int?)null, false, false, false), Shape(await rig.PollAt(40)));
        Assert.False(rig.Sent());
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.StartsWith(Asked, StringComparison.Ordinal));
        rig.T.Complete();
    }

    // #966 review (review 6553939948): pin the deliberately conservative one-attempt policy when the poll carrying the
    // start-up question is cancelled. The session's mark (hyzenStartAsked) is set before the question runs and is not rolled
    // back with the rest of the Hyzen state, so a cancelled question, before any write, after START or after AA, is the
    // session's one attempt: later polls without typing send nothing (no periodic retry, no second start-up question), the
    // cancelled attempt sets no 30 s block (a key press 25 s after it asks at once) and starts no wake retry.
    public static TheoryData<string> CancelPoints => new() { "before any write", "after START", "after AA" };

    // The replay steps of the cancelled start-up question; each ends with the receiver handle closed.
    private static void CancelledStart(List<HidReplayStep> s, string when)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        if (when != "before any write") s.Add(Write(LofreeFrame(1)));
        if (when == "after AA") { s.Add(Read(64, 100, LofreeReply(1))); s.Add(Write(LofreeFrame(0xaa))); }
        s.Add(Close());
    }

    private static void ArmCancel(Rig rig, string when, Action cancel)
    {
        if (when == "before any write") rig.T.AfterOpen = cancel;      // the handle is acquired, nothing written yet
        else
        {
            byte command = when == "after START" ? (byte)1 : (byte)0xaa;
            rig.T.AfterWrite = packet => { if (packet[3] == command) cancel(); };
        }
    }

    [Theory]
    [MemberData(nameof(CancelPoints))]
    public async Task ACancelledStartQuestionIsTheSessionsOneAttemptAndAKeyPressStillAsksAtOnce(string when)
    {
        var s = new List<HidReplayStep>();
        CancelledStart(s, when);    // 0 s: the start-up question, its poll cancelled
        Idle(s); Idle(s);           // 15 s, 20 s: no typing: nothing sent, no second start-up question
        Ask(s, 81);                 // 25 s: a key press 25 s after the cancelled attempt asks at once (no 30 s block)
        Idle(s);                    // 40 s: held, nothing sent
        using var rig = new Rig(s);
        await rig.CancelledAt(0, cancel => ArmCancel(rig, when, cancel));
        Assert.Null(rig.P.RefreshInterval);         // no wake retry asked for
        foreach (double at in new double[] { 15, 20 })
        {
            var row = await rig.PollAt(at);
            Assert.Equal(((int?)null, false, true, false), Shape(row));     // today's row: active, no number, not asleep
            Assert.DoesNotContain(Key, rig.Last!.FreshKeys);
            Assert.Contains("  not asked: waiting for typing on the keyboard, so it can sleep in between", rig.P.Diagnostics);
            Assert.DoesNotContain(rig.P.Diagnostics, line => line.StartsWith(Asked, StringComparison.Ordinal));
            Assert.False(rig.Sent());
            Assert.Null(rig.P.RefreshInterval);
        }
        rig.At(25); rig.Type();
        var read = await rig.PollAt(25);
        Assert.Equal(((int?)81, true, false, false), Shape(read));
        Assert.Contains(Key, rig.Last!.FreshKeys);
        Assert.Contains("  -> 81%", rig.P.Diagnostics);
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("retrying later", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.StartsWith(Asked, StringComparison.Ordinal));
        Assert.Equal(((int?)81, false, true, false), Shape(await rig.PollAt(40)));
        Assert.False(rig.Sent());
        rig.T.Complete();
    }

    [Fact]
    public async Task AfterACancelledStartQuestionTheReceiverPluggedBackInGetsOneQuestionAgain()
    {
        var s = new List<HidReplayStep>();
        CancelledStart(s, "after START");   // 0 s: the start-up question, its poll cancelled after START
        Idle(s); Idle(s);           // 15 s, 600 s: no typing: nothing sent, also ten minutes later
        Unplugged(s);               // 610 s: the receiver is gone (ClearHyzen)
        Ask(s, 77);                 // 620 s: plugged back in: a new session, asked once at start
        Idle(s); Idle(s);           // 640 s, 655 s: held, nothing sent
        using var rig = new Rig(s);
        await rig.CancelledAt(0, cancel => ArmCancel(rig, "after START", cancel));
        foreach (double at in new double[] { 15, 600 })
        {
            Assert.Equal(((int?)null, false, true, false), Shape(await rig.PollAt(at)));
            Assert.False(rig.Sent());
            Assert.DoesNotContain(rig.P.Diagnostics, line => line.StartsWith(Asked, StringComparison.Ordinal));
        }
        Assert.Null(await rig.RowAt(610));
        Assert.Equal(((int?)77, true, false, false), Shape(await rig.PollAt(620)));
        Assert.Contains(Asked + "77%", rig.P.Diagnostics);
        foreach (double at in new double[] { 640, 655 })
        {
            Assert.Equal(((int?)77, false, true, false), Shape(await rig.PollAt(at)));
            Assert.False(rig.Sent());
        }
        rig.T.Complete();
    }
}
