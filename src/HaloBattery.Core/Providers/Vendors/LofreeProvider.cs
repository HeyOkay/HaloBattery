using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/lofree.py; test_lofree.py/test_device_pr169_lofree.py/
// test_device_pr327_aula.py. Named wire sources: hyzen.lofree.tech transaction;
// lofree.tech/home index-BTVblIUr.js FlowLite84 online/power; AULA HUB CDP and
// measured V9Max+327. Flow requires its own VID/PID/product/FF02:0002, never
// Bluetooth Flow100, Apple/AULA sibling or an unsourced alternate collection.
public sealed record LofreeSnapshot(bool LinkDown, IReadOnlyDictionary<string, int?> Caps);
public sealed class LofreeProvider : ITurnOffAwareProvider, IRefreshIntervalProvider, IDisposable
{
    public static IReadOnlyDictionary<ushort, string> Dongles { get; } = new Dictionary<ushort, string> { [0x0025] = "Lofree Hyzen" };
    public static IReadOnlyDictionary<ushort, ushort> WiredOf { get; } = new Dictionary<ushort, ushort> { [0x0025] = 0x0024 };
    public static IReadOnlyDictionary<ushort, string> AulaPids { get; } = new Dictionary<ushort, string> { [0x22a0] = "AULA V9 Max+ (2.4 GHz receiver)", [0x22b7] = "AULA V9 Max+ (USB cable)" };
    public static IReadOnlyList<(ushort Vid, ushort Pid)> FlowReceivers { get; } = new (ushort, ushort)[] { (0x05ac, 0x024f), (0x3554, 0xfa0a) };
    public const string FlowName = "Lofree Flow Lite84", FlowProduct = "2.4G Wireless Receiver";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, int?> outputCaps = new(StringComparer.Ordinal);
    private bool linkDown;
    // #884: every Hyzen query (start, command, end, twice) counts as activity for the keyboard, so a
    // 15 s poll kept it from ever reaching its own sleep timer. With an activity gate (the registry
    // passes one; tests and golden replays don't) the Hyzen is asked only within ten seconds of typing
    // on it, at most once per HyzenFreshSeconds after a reading, and while it sits idle only the online question of
    // the idle sleep check (SleepCheck, #943), never the level. One exception: with nothing to show yet, the level question
    // goes out once per session without typing (StartQuestion, #943 test build 7).
    private readonly IKeyboardActivityGate? hyzenActivity;
    private readonly bool ownsActivity;
    private readonly Func<double> monotonic;
    private readonly Dictionary<string, (int Level, double When)> hyzenLast = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> hyzenTried = new(StringComparer.Ordinal);
    // #943: the idle sleep check (see SleepCheck). Due = when the next online question may go out, Step = how many checks
    // since the last key press got an online answer or no answer (the backoff step), Asleep = the last check found it
    // asleep, NotSent = the last check could not send anything (it gets one short retry). Any key press removes the entry;
    // unplugging the receiver or turning the Lofree type off clears it with the held level.
    private readonly record struct HyzenIdleState(double Due, int Step, bool Asleep, bool NotSent);
    private readonly Dictionary<string, HyzenIdleState> hyzenIdle = new(StringComparer.Ordinal);
    // #943 (test build 5): the level question a key press triggers can go unanswered while the keyboard is still
    // reconnecting to its receiver right after the wake key, and the next question then needed 30 s AND more typing, so
    // one key press never brought the number back. A pending wake retry: Attempt = which retry is next (1..n), Due = when
    // it may go out. See GatedHyzen.
    private readonly Dictionary<string, (int Attempt, double Due)> hyzenWakeRetry = new(StringComparer.Ordinal);
    // #966 review: keys whose wake question a key press started got no answer and whose retries ended without one (all
    // retries unanswered, a retry dropped as too late, or the listener session ended while one was pending). Nothing has
    // confirmed that the keyboard reconnected, so its rows are not drawn live (PollingPaused off: greyed, the last level
    // kept) until a real answer comes: a level, or the idle check's online or asleep answer. A key press does not clear
    // it (only an answer does), and a failed or lost idle check neither clears it nor counts as asleep.
    private readonly HashSet<string> hyzenUnconfirmed = new(StringComparer.Ordinal);
    // #943 (test build 7): keys whose start-up question (StartQuestion) went out, or whose level a key press asked, in this
    // session. A session starts with the provider and again after ClearHyzen (receiver unplugged, type turned off and on).
    // Not part of HyzenState/RestoreHyzen: a cancelled poll keeps it, so the question is never repeated.
    private readonly HashSet<string> hyzenStartAsked = new(StringComparer.Ordinal);
    // #952 review: a listener session = the activity listener running without a break on one path set. hyzenPaths = the
    // path set last configured (normalized); hyzenWatchSince = when the listener was first seen running on it, null while
    // it is not running. Idle time counts only within the session. A failed Start or a changed path set (which makes the
    // gate forget its last key press) ends it: both reset hyzenWatchSince and drop a pending wake (hyzenWoke).
    private string? hyzenPaths;
    private double? hyzenWatchSince;
    // Writes the device accepted; the idle sleep check compares it to tell "nothing sent" from "sent, no reply".
    private int writesAccepted;
    // Set by the gate's Wake (the first keystroke after a reading's hold or a quiet spell), cleared when the
    // dongle is asked: one key pressed between two polls is enough, it needn't fall in the ten-second window
    // around the poll itself (#884: a single key to wake the keyboard otherwise left no level for ~30 s).
    // It belongs to the listener session it was set in (#952 review): ending the session clears it, so a key seen
    // before the listener stopped, or on paths the receiver no longer has, never asks after the listener recovers.
    private int hyzenWoke;
    // Set by TurnedOff (any thread); the held level and retry state are dropped under the poll gate.
    private int hyzenForget;
    public const double HyzenFreshSeconds = 300, HyzenRetrySeconds = 30, HyzenSleepCheckSeconds = 240;
    // Wake retries: the gaps after each unanswered question (3, 5, 7 s, so about 3, 8 and 15 s after the first one), and how
    // late a retry may still go out (a poll that comes later than that, e.g. in a full-screen game where the early re-poll
    // is off, drops the retries instead of asking long after the key press).
    public static IReadOnlyList<double> HyzenWakeRetryGaps { get; } = [3, 5, 7];
    public const double HyzenWakeRetryLateSeconds = 15;
    // IRefreshIntervalProvider: the early re-poll that reaches the next wake retry; null otherwise (reset at each poll).
    public double? RefreshInterval { get; private set; }
    // Gaps between idle sleep checks that found the keyboard online: 8, 16, then every 30 minutes.
    public static IReadOnlyList<double> HyzenSleepCheckGaps { get; } = [480, 960, 1800];
    public string Name => "lofree";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public LofreeProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        IKeyboardActivityGate? hyzenActivity = null, Func<double>? monotonicSeconds = null, bool hyzenWaitsForTyping = false)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        monotonic = Shared.ProviderMonotonic.Resolve(monotonicSeconds, this.clock);
        // The app passes hyzenWaitsForTyping; a gate built here is ours to dispose, an injected one is the caller's.
        ownsActivity = hyzenActivity is null && hyzenWaitsForTyping;
        this.hyzenActivity = hyzenActivity ?? (hyzenWaitsForTyping ? new KeyboardActivityGate(monotonic) : null);
        if (this.hyzenActivity is not null) this.hyzenActivity.Wake += OnHyzenWake;
    }
    // Must not do I/O: the gate raises Wake from its Raw Input listener.
    private void OnHyzenWake() => Volatile.Write(ref hyzenWoke, 1);
    // #952 review: turning the Lofree type off stops ordinary polls, but the Raw Input listener this reader keeps
    // open between polls (so one key between two polls counts) would stay open while the type is off, and an
    // unplug while it is off could never close it. Close it now and forget the keyboard's activity and paths; the
    // held level and retry state go under the poll gate (ForgetHyzen), when a poll in flight ends or at the first
    // poll after the type is turned on again. Flag first, then close: a cancelled poll that restarts the listener
    // after this close still sees the flag when it ends.
    public void TurnedOff()
    {
        if (hyzenActivity is null) return;
        Interlocked.Exchange(ref hyzenForget, 1); Volatile.Write(ref hyzenWoke, 0);
        StopListening(hyzenActivity);
    }
    // Configure([]) drops the configured paths and with them the last activity and the next-wake floor (Close alone
    // keeps both), so a receiver plugged in again, even on the same path, starts with no recent typing.
    private static void StopListening(IKeyboardActivityGate activity) { activity.Configure(Array.Empty<byte[]>()); activity.Close(); }
    private void ForgetHyzen()
    {
        if (hyzenActivity is null || Interlocked.Exchange(ref hyzenForget, 0) == 0) return;
        ClearHyzen(); StopListening(hyzenActivity);
    }
    private void ClearHyzen() { hyzenLast.Clear(); hyzenTried.Clear(); hyzenIdle.Clear(); hyzenWakeRetry.Clear(); hyzenUnconfirmed.Clear(); hyzenStartAsked.Clear(); hyzenPaths = null; hyzenWatchSince = null; Volatile.Write(ref hyzenWoke, 0); }
    public void Dispose()
    {
        if (hyzenActivity is null) return;
        hyzenActivity.Wake -= OnHyzenWake;
        if (ownsActivity) hyzenActivity.Dispose();
    }
    private (Dictionary<string, (int, double)> Last, Dictionary<string, double> Tried, Dictionary<string, HyzenIdleState> Idle, Dictionary<string, (int, double)> WakeRetry, HashSet<string> Unconfirmed) HyzenState() =>
        (new(hyzenLast, StringComparer.Ordinal), new(hyzenTried, StringComparer.Ordinal), new(hyzenIdle, StringComparer.Ordinal), new(hyzenWakeRetry, StringComparer.Ordinal), new(hyzenUnconfirmed, StringComparer.Ordinal));
    private void RestoreHyzen((Dictionary<string, (int, double)> Last, Dictionary<string, double> Tried, Dictionary<string, HyzenIdleState> Idle, Dictionary<string, (int, double)> WakeRetry, HashSet<string> Unconfirmed) state)
    {
        hyzenLast.Clear(); foreach (var item in state.Last) hyzenLast[item.Key] = item.Value;
        hyzenTried.Clear(); foreach (var item in state.Tried) hyzenTried[item.Key] = item.Value;
        hyzenIdle.Clear(); foreach (var item in state.Idle) hyzenIdle[item.Key] = item.Value;
        hyzenWakeRetry.Clear(); foreach (var item in state.WakeRetry) hyzenWakeRetry[item.Key] = item.Value;
        hyzenUnconfirmed.Clear(); hyzenUnconfirmed.UnionWith(state.Unconfirmed);
    }
    public LofreeSnapshot SnapshotState() => new(linkDown, new Dictionary<string, int?>(outputCaps, StringComparer.Ordinal));
    private void Restore(LofreeSnapshot before) { linkDown = before.LinkDown; outputCaps.Clear(); foreach (var item in before.Caps) outputCaps[item.Key] = item.Value; }
    public static byte[] Frame(int b2) { var r = new byte[32]; r[0] = 4; r[3] = checked((byte)b2); return r; }
    public static byte[]? Payload(ReadOnlySpan<byte> r) => r.Length < 2 || r[0] != 4 ? null : r[1..].ToArray();
    public static int FlowChecksum(ReadOnlySpan<byte> frame) { int sum = 0; foreach (byte value in frame) sum += value; return (0x55 - sum) & 255; }
    public static byte[] FlowRequest(int cmd) { var r = new byte[17]; r[0] = 8; r[1] = checked((byte)cmd); r[5] = 128; r[16] = (byte)FlowChecksum(r.AsSpan(0, 16)); return r; }
    public static byte[]? FlowParse(ReadOnlySpan<byte> r, int cmd) => r.Length < 17 || r[0] != 8 || r[1] != cmd || r[2] != 0 || r[16] != FlowChecksum(r[..16]) ? null : r[..17].ToArray();
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Strip(string s) { int first = 0, end = s.Length; static bool Space(char c) => char.IsWhiteSpace(c) || c is >= '\u001c' and <= '\u001f'; while (first < end && Space(s[first])) first++; while (end > first && Space(s[end - 1])) end--; return s[first..end]; }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ForgetHyzen(); var before = SnapshotState(); var hyzen = HyzenState();
            try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
            catch { Restore(before); RestoreHyzen(hyzen); throw; }
        }
        finally { try { ForgetHyzen(); } finally { gate.Release(); } }
    }
    private T GuardedSync<T>(Func<T> operation, CancellationToken token)
    {
        gate.Wait(token); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    public int? FlowOutputLength(byte[] path, CancellationToken cancellationToken = default) => GuardedSync(() => OutputLength(path, cancellationToken), cancellationToken);
    private int? OutputLength(byte[] path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); string key = Convert.ToHexString(path);
        if (!outputCaps.TryGetValue(key, out int? length))
        {
            try { length = caps.Get(path)?.Output; } catch (Exception e) when (e is not OperationCanceledException) { length = null; }
            token.ThrowIfCancellationRequested(); outputCaps[key] = length;
        }
        token.ThrowIfCancellationRequested(); return length;
    }
    public HidDeviceInfo? FlowPick(IReadOnlyList<HidDeviceInfo> infos, ushort vendorId, ushort productId, CancellationToken cancellationToken = default) => GuardedSync(() => PickFlow(infos, vendorId, productId, cancellationToken), cancellationToken);
    private HidDeviceInfo? PickFlow(IReadOnlyList<HidDeviceInfo> infos, ushort vid, ushort pid, CancellationToken token)
    {
        var control = infos.Where(d => d.VendorId == vid && d.ProductId == pid && d.Product is not null && HidProductIdentity.CaseFoldEqualsAscii(Strip(d.Product), FlowProduct) && d.UsagePage == 0xff02 && d.Usage == 2).ToArray();
        if (control.Length == 0) { diagnostics.Add("  no FF02:0002 control collection for a verified Flow receiver; nothing is written"); return null; }
        foreach (var d in control)
        {
            var length = OutputLength(d.Path, token); if (length is null or 17) return d;
            diagnostics.Add($"  {d.UsagePage:x4}:{d.Usage:x4} output={length} cannot take a 17-byte frame; skipped");
        }
        return null;
    }
    private int Write(IHidDevice dev, byte[] packet, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int n;
        try { n = dev.Write(packet); } catch (IOException) when (nativeWriteErrorsAsNegative) { n = -1; }
        if (n >= 0) writesAccepted++;
        token.ThrowIfCancellationRequested(); return n;
    }
    private byte[] Read(IHidDevice dev, int length, int timeout, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var r = dev.Read(length, timeout); token.ThrowIfCancellationRequested(); return r; }
    private IHidDevice? Open(byte[] path, CancellationToken token)
    {
        IHidDevice? acquired = null;
        try { token.ThrowIfCancellationRequested(); acquired = transport.OpenPath(path); token.ThrowIfCancellationRequested(); var result = acquired; acquired = null; return result; }
        catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("    open: " + e.Message); return null; }
        finally { if (acquired is not null) Close(acquired); }
    }
    private static void Close(IHidDevice dev) { try { dev.Dispose(); } catch { } }
    // How a wait ended (#966 review): Matched = the wanted report came; Empty = the deadline passed and every read returned
    // no data; Other = the deadline passed and some read returned data, but not the wanted report; ReadFailed = a read
    // threw (the wait stops at once, so the deadline did not pass). Only the idle sleep check and the start-up question's
    // AA tell them apart.
    private enum WaitEnd { Matched, Empty, Other, ReadFailed }
    private byte[]? Wait(IHidDevice dev, Func<byte[], bool> want, double deadline, bool watchLink, CancellationToken token) => Wait(dev, want, deadline, watchLink, token, out _);
    private byte[]? Wait(IHidDevice dev, Func<byte[], bool> want, double deadline, bool watchLink, CancellationToken token, out WaitEnd end)
    {
        bool data = false;
        while (clock.UnixSeconds < deadline)
        {
            byte[] r;
            try { r = Read(dev, 64, 100, token); } catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read: " + e.Message); end = WaitEnd.ReadFailed; return null; }
            if (r.Length != 0) data = true;
            var p = Payload(r); if (p is null) continue;
            if (watchLink && p.Length > 7 && p[0] == 0xaa && p[2] == 0xaa)
            { if (p[7] != 255) linkDown = true; continue; }
            if (want(p)) { end = WaitEnd.Matched; return p; }
        }
        token.ThrowIfCancellationRequested(); end = data ? WaitEnd.Other : WaitEnd.Empty; return null;
    }
    public Task<byte[]?> WaitAsync(IHidDevice dev, Func<byte[], bool> want, double deadline, bool watchLink = false, CancellationToken cancellationToken = default) => Guarded(() => Wait(dev, want, deadline, watchLink, cancellationToken), cancellationToken);
    private byte[]? Command(IHidDevice dev, int cmd, bool watchLink, CancellationToken token) => Command(dev, cmd, watchLink, false, token, out _);
    // start = how the wait for the START acknowledgement ended; Matched means the command itself was written. Only the idle
    // sleep check and the start-up question's AA read it (#943, #966 review). It stays ReadFailed (the conservative reading)
    // until that wait has ended.
    // windowAfterStart (the idle sleep check and the start-up question's AA only, #966 review): the 3 s budget starts when
    // the START write returned, not before it, so an empty wait (which both read as asleep) always covers the full 3 s
    // after the receiver took START. With the budget started before the write, a slow but successful write could use up
    // most or all of it and leave a short wait, or no read at all, that still ended Empty. Every other command (the level
    // question after typing, 1A) keeps its budget as it was.
    private byte[]? Command(IHidDevice dev, int cmd, bool watchLink, bool windowAfterStart, CancellationToken token, out WaitEnd start)
    {
        start = WaitEnd.ReadFailed;
        token.ThrowIfCancellationRequested(); double deadline = clock.UnixSeconds + 3;
        Write(dev, Frame(1), token);
        if (windowAfterStart) deadline = clock.UnixSeconds + 3;
        if (Wait(dev, p => p.Length >= 3 && p[2] == 1, deadline, watchLink, token, out start) is null)
        { diagnostics.Add($"    cmd {cmd:x2}: no start acknowledgement" + (start == WaitEnd.ReadFailed ? " (the read failed)" : "")); return null; }
        // Both START/command/END have32-byte frame, report id included.
        Write(dev, Frame(cmd), token);
        var answer = Wait(dev, p => p.Length > 7 && (p[2] == cmd || p[2] == 0) && p[4] == 0 && p[5] == 0, deadline, watchLink, token);
        Write(dev, Frame(2), token);
        Wait(dev, p => p.Length >= 3 && p[2] == 2, Math.Min(deadline, clock.UnixSeconds + .5), false, token);
        if (answer is null) diagnostics.Add($"    cmd {cmd:x2}: no answer");
        else diagnostics.Add($"    cmd {cmd:x2}: " + Convert.ToHexString(answer.AsSpan(0, Math.Min(10, answer.Length))));
        return answer;
    }
    public Task<byte[]?> CommandAsync(IHidDevice dev, int cmd, bool watchLink = false, CancellationToken cancellationToken = default) => Guarded(() => Command(dev, cmd, watchLink, cancellationToken), cancellationToken);
    private int? Query(byte[] path, CancellationToken token) => Query(path, false, token, out _);
    // outcome (#943 test build 7, read only by the start-up question): how a question that returned no level ended, with the
    // idle check's meanings (IdleAnswer, Unanswered). Asleep = AA said offline; Online = AA said online but no level came.
    // windowAfterStart: AA's acknowledgement window starts after the START write, as in the idle check, so an empty wait the
    // start-up question reads as asleep always covers the full 3 s. The same frames either way; 1A keeps its old budget.
    private int? Query(byte[] path, bool windowAfterStart, CancellationToken token, out IdleAnswer outcome)
    {
        int before = writesAccepted; outcome = IdleAnswer.NotSent;
        var dev = Open(path, token); if (dev is null) return null;
        try
        {
            byte[]? answer, online = null; WaitEnd start = WaitEnd.ReadFailed;
            try
            {
                online = Command(dev, 0xaa, false, windowAfterStart, token, out start); if (online is null) { outcome = Unanswered(before, start); return null; }
                if (online[7] == 0) { diagnostics.Add("    keyboard offline (off or asleep)"); outcome = IdleAnswer.Asleep; return null; }
                outcome = IdleAnswer.Online;
                answer = Command(dev, 0x1a, false, token);
            }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    write: " + e.Message); if (online is null) outcome = Unanswered(before, start); return null; }
            if (answer is null) return null; int level = answer[7];
            if (level > 100) { diagnostics.Add($"    level {level} out of range, not shown"); return null; }
            return level;
        }
        finally { Close(dev); }
    }
    // #943: the idle sleep check sends only the online question (start, AA, end), never 1A. Asleep = the receiver says the
    // keyboard is asleep (or off). StartUnanswered = the receiver took START and the whole 3 s acknowledgement wait, counted
    // from when the START write returned (#966 review), ran out with every read empty, so AA was never written: the #943 reporter's receiver does exactly that while the HYZEN67
    // sleeps (Lofree's web driver showed "Device Offline" at the same time), so it counts as asleep. Silent = START
    // acknowledged and AA written but no answer (the question may have reached the keyboard), or the acknowledgement wait
    // ran out while the receiver sent other reports. ReadFailed = a write was accepted but a read then threw (#966 review):
    // a transport error, not an answer, so it never means asleep; it takes Silent's growing gaps, which is what such an
    // error got before #966. NotSent = no write was accepted (the receiver could not be opened or took nothing).
    private enum IdleAnswer { Online, Asleep, StartUnanswered, Silent, ReadFailed, NotSent }
    private IdleAnswer OnlineCheck(byte[] path, CancellationToken token)
    {
        int before = writesAccepted;
        var dev = Open(path, token); if (dev is null) return IdleAnswer.NotSent;
        try
        {
            byte[]? online; WaitEnd start = WaitEnd.ReadFailed;
            try { online = Command(dev, 0xaa, false, true, token, out start); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    write: " + e.Message); online = null; }
            if (online is not null) return online[7] != 0 ? IdleAnswer.Online : IdleAnswer.Asleep;
            return Unanswered(before, start);
        }
        finally { Close(dev); }
    }
    // An online question (AA) that got no answer: nothing accepted = NotSent, else by how the START acknowledgement wait ended.
    private IdleAnswer Unanswered(int writesBefore, WaitEnd start) => writesAccepted == writesBefore ? IdleAnswer.NotSent
        : start switch { WaitEnd.Empty => IdleAnswer.StartUnanswered, WaitEnd.ReadFailed => IdleAnswer.ReadFailed, _ => IdleAnswer.Silent };
    private byte[]? FlowCommand(IHidDevice dev, int cmd, CancellationToken token)
    {
        Write(dev, FlowRequest(cmd), token);
        for (int i = 0; i < 4; i++)
        {
            var r = Read(dev, 17, 250, token); if (r.Length == 0) break;
            if (FlowParse(r, cmd) is { } result) { diagnostics.Add($"    cmd {cmd:x2}: " + Convert.ToHexString(result)); return result; }
        }
        diagnostics.Add($"    cmd {cmd:x2}: no reply"); return null;
    }
    private (int Level, bool Charging)? FlowQuery(byte[] path, CancellationToken token)
    {
        var dev = Open(path, token); if (dev is null) return null;
        try
        {
            byte[]? answer;
            try
            {
                for (int i = 0; i < 4; i++) if (Read(dev, 17, 30, token).Length == 0) break;
                var online = FlowCommand(dev, 3, token);
                if (online is null || online[6] != 1) { if (online is not null) diagnostics.Add("    keyboard offline (off or asleep)"); return null; }
                answer = FlowCommand(dev, 4, token);
            }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    write: " + e.Message); return null; }
            if (answer is null) return null; int level = answer[6];
            if (level > 100) { diagnostics.Add($"    level {level} out of range, not shown"); return null; }
            int mv = (answer[8] << 8) | answer[9]; if (mv != 0) diagnostics.Add($"    {mv} mV");
            return (level, answer[7] == 1);
        }
        finally { Close(dev); }
    }
    private (int Level, bool Charging)? QueryMouse(byte[] path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); linkDown = false; var dev = Open(path, token); if (dev is null) return null;
        try
        {
            byte[]? answer;
            try { answer = Command(dev, 0x1a, true, token); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    write: " + e.Message); return null; }
            if (answer is null) return null; int level = answer[7];
            if (level is < 1 or > 100) { diagnostics.Add($"    level {level} out of range, not shown"); return null; }
            int charge = answer.Length > 8 ? answer[8] : 0;
            return (level, charge is 1 or 2);
        }
        finally { Close(dev); }
    }
    public Task<int?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> FlowQueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => FlowQuery(path, cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> QueryMouseAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => QueryMouse(path, cancellationToken), cancellationToken);
    private IReadOnlyList<HidDeviceInfo> Enumerate(ushort vid, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> result;
        try { result = transport.Enumerate(vid); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add($"enumerate({vid:x4}): {e.Message}"); result = []; }
        token.ThrowIfCancellationRequested(); return result;
    }
    private void PollFlow(List<DeviceStatus> output, CancellationToken token)
    {
        foreach (var id in FlowReceivers)
        {
            var infos = Enumerate(id.Vid, token).Where(d => d.ProductId == id.Pid).ToArray(); if (infos.Length == 0) continue;
            var d = PickFlow(infos, id.Vid, id.Pid, token); if (d is null) continue;
            diagnostics.Add($"[Lofree] {FlowName} pid={id.Pid:x4} iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            var got = FlowQuery(d.Path, token); token.ThrowIfCancellationRequested(); if (got is not { } reading) continue;
            diagnostics.Add($"  -> {reading.Level}%");
            output.Add(new($"lofree:{id.Pid:x4}", FlowName, reading.Level, reading.Charging, true, Name, Kind: "keyboard"));
        }
    }
    private void PollMice(List<DeviceStatus> output, CancellationToken token)
    {
        var infos = Enumerate(0x320f, token).Where(d => AulaPids.ContainsKey(d.ProductId) && d.UsagePage == 0xff1c && d.Usage == 0x92).OrderBy(d => d.ProductId != 0x22b7).ToArray();
        string name = ""; (int Level, bool Charging)? got = null;
        foreach (var d in infos)
        {
            string product = Strip(d.Product ?? ""); if (product.Length != 0) name = product;
            diagnostics.Add($"[AULA] {(name.Length != 0 ? name : AulaPids[d.ProductId])} pid={d.ProductId:x4}");
            got = QueryMouse(d.Path, token); token.ThrowIfCancellationRequested(); if (got is not null) break;
        }
        if (got is not { } reading) return;
        diagnostics.Add($"  -> {reading.Level}%" + (reading.Charging ? ", charging" : "") + (linkDown ? ", link reported down" : ""));
        output.Add(new("aula:mouse", name.Length != 0 ? name : AulaPids[0x22a0], reading.Level, reading.Charging, !linkDown, Name, Kind: "mouse"));
    }
    private DeviceStatus GatedHyzen(IKeyboardActivityGate activity, HidDeviceInfo d, IReadOnlyList<HidDeviceInfo> infos, string name, CancellationToken token)
    {
        string key = $"lofree:{d.ProductId:x4}"; bool held = hyzenLast.TryGetValue(key, out var last);
        // An unconfirmed wake (hyzenUnconfirmed) is never drawn live: the row stays greyed with the last level.
        DeviceStatus Idle(bool paused) => new(key, name, held ? last.Level : null, false, false, Name, Kind: "keyboard", WakeOnInput: true, ChargingKnown: false, PollingPaused: paused && !hyzenUnconfirmed.Contains(key));
        // A pending wake retry that ends without an answer leaves the wake unconfirmed.
        void DropWakeRetry() { if (hyzenWakeRetry.Remove(key)) hyzenUnconfirmed.Add(key); }
        // Typing on any of the receiver's keyboard collections counts (Raw Input names them by the same path).
        var paths = infos.Where(info => info.ProductId == d.ProductId).Select(info => info.Path).ToArray();
        string watched = string.Join("\n", paths.Select(KeyboardActivityGate.Normalize).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        // #952 review: a changed path set ends the session (Configure forgets the old paths' last key press). The pending
        // wake goes before Configure: a wake raised after it comes from a key on the new paths and is kept. The first
        // configuration ends no session (no path was configured before it, so no key could have raised a wake).
        if (watched != hyzenPaths)
        {
            if (hyzenPaths is not null) { Volatile.Write(ref hyzenWoke, 0); DropWakeRetry(); }
            hyzenPaths = watched; hyzenWatchSince = null;
        }
        activity.Configure(paths); token.ThrowIfCancellationRequested();
        if (!activity.Start(token))
        {
            // #952 review: without a running listener neither typing nor its absence is seen, so nothing is sent (no level
            // question, no idle check) and the last level stays held as before the idle check existed. An asleep result is
            // dropped (a key press could not be seen to end it); the backoff step is kept. The session ends: idle time
            // starts again only once the listener runs, and a wake from a key before this poll is dropped, so the
            // recovered listener asks only after a new key press (or at a due idle check).
            hyzenWatchSince = null; Volatile.Write(ref hyzenWoke, 0); DropWakeRetry();
            if (hyzenIdle.TryGetValue(key, out var idleState) && idleState.Asleep) hyzenIdle[key] = idleState with { Asleep = false };
            diagnostics.Add("  not asked: the keyboard activity listener did not start, so typing can't be seen");
            return Idle(true);
        }
        double watchedSince = hyzenWatchSince ??= monotonic();
        // A wake retry (see below) still counts as the key press that started it, but only until shortly after it was due.
        bool retry = hyzenWakeRetry.TryGetValue(key, out var wake);
        if (retry && monotonic() - wake.Due > HyzenWakeRetryLateSeconds)
        {
            hyzenWakeRetry.Remove(key); hyzenUnconfirmed.Add(key); retry = false;
            diagnostics.Add("  woken by a key press: the retry came too late, back to waiting for typing");
        }
        if (!(retry || activity.Active() || Volatile.Read(ref hyzenWoke) == 1))
        {
            if (!held && hyzenStartAsked.Add(key)) return StartQuestion(activity, d, key, name, Idle, token);
            return SleepCheck(activity, d, key, name, held, last, watchedSince, Idle, token);
        }
        // Any key press ends the asleep state and the backoff; the question below then runs as before.
        hyzenIdle.Remove(key);
        double now = monotonic();
        // #952 review: a reading held through the five-minute wait is shown as available (the keyboard is in use),
        // but it is not a new measurement. PollingPaused says exactly that: the tray and the widget draw it like a
        // live row, while PollingCoordinator leaves it out of FreshKeys, so history, the day graph and notifications
        // record only real answers. PollingStale would mean a failed poll; Online stays true because someone is
        // typing on the keyboard right now, so it stays a connected device for everything that reads Online.
        if (held && now - last.When is >= 0 and < HyzenFreshSeconds)
        {
            Volatile.Write(ref hyzenWoke, 0); diagnostics.Add($"  asked {now - last.When:F0} s ago: next question after {HyzenFreshSeconds:F0} s");
            return new(key, name, last.Level, false, true, Name, Kind: "keyboard", WakeOnInput: true, ChargingKnown: false, PollingPaused: true);
        }
        int retries = HyzenWakeRetryGaps.Count;
        if (retry)
        {
            // A wake retry goes out only once it is due: a poll that comes sooner (typing, a forced refresh) asks nothing
            // and asks the coordinator for the early re-poll again.
            if (now < wake.Due)
            {
                RefreshInterval = Math.Max(2.5, wake.Due - now);
                diagnostics.Add($"  woken by a key press: no answer yet, asking again in {wake.Due - now:F0} s (attempt {wake.Attempt} of {retries})"); return Idle(false);
            }
        }
        else if (hyzenTried.TryGetValue(key, out double tried) && now - tried is >= 0 and < HyzenRetrySeconds) { diagnostics.Add("  the last question got no answer: retrying later"); return Idle(false); }
        hyzenTried[key] = now; hyzenStartAsked.Add(key); Volatile.Write(ref hyzenWoke, 0);
        var level = Query(d.Path, token); token.ThrowIfCancellationRequested();
        if (level is not int value)
        {
            // #943 (test build 5): right after the wake key the keyboard is still reconnecting to its receiver, so this
            // question can go unanswered, and the next one used to need 30 s AND more typing: one key press never brought
            // the number back. An unanswered question a key press started is asked again by itself, HyzenWakeRetryGaps
            // after each unanswered one, with the same frames (start, AA, end, then 1A) and nothing else; the early re-poll
            // (IRefreshIntervalProvider) makes the tray poll reach it. After the last retry the rule above applies again
            // (30 s since the last question, and typing), and the row stays greyed with the last level until the keyboard
            // answers (hyzenUnconfirmed, #966 review): the next key press asks as before, and the idle check asks at its
            // usual time (240 s after the last key); a transport failure there keeps it greyed and never means asleep.
            int next = retry ? wake.Attempt + 1 : 1;
            if (next <= retries)
            {
                double gap = HyzenWakeRetryGaps[next - 1];
                hyzenWakeRetry[key] = (next, monotonic() + gap); RefreshInterval = gap;
                diagnostics.Add($"  woken by a key press: no answer yet, asking again in {gap:F0} s (attempt {next} of {retries})");
            }
            else
            {
                hyzenWakeRetry.Remove(key); hyzenUnconfirmed.Add(key);
                diagnostics.Add($"  woken by a key press: no answer after {retries} more tries, back to waiting for typing");
            }
            return Idle(false);
        }
        diagnostics.Add($"  -> {value}%");
        return Answered(activity, key, name, value);
    }
    // A level the keyboard answered (a key press, a wake retry or the start-up question): held for HyzenFreshSeconds, live.
    private DeviceStatus Answered(IKeyboardActivityGate activity, string key, string name, int value)
    {
        hyzenLast[key] = (value, monotonic()); hyzenTried.Remove(key); hyzenWakeRetry.Remove(key); hyzenUnconfirmed.Remove(key); activity.Hold(HyzenFreshSeconds);
        // Command 1A carries the level only: whether the keyboard charges is unknown, never "not charging".
        return new(key, name, value, false, true, Name, Kind: "keyboard", WakeOnInput: true, ChargingKnown: false);
    }
    // #943 (test build 7): after Halo started there was no held level, and nothing was asked until the first key press, so
    // the row stayed active without a number until the user typed ("it took a good minute before the widget displayed the
    // battery percentage"). Now, once per session (hyzenStartAsked), when the listener runs, nothing is held and no key
    // press is pending, the usual level question goes out without waiting for typing: start, AA, end, and only if AA says
    // online, start, 1A, end (a sleeping keyboard never gets 1A). A level is kept exactly like one a key press got. AA
    // offline, or START taken but never acknowledged within the full 3 s after the write (the #943 reporter's receiver with
    // a sleeping HYZEN67): the asleep row (greyed, no level) and the idle asleep state, so the next key press asks as today.
    // No answer, a read error or nothing sent: today's row (no number), no retry. It sets no hyzenTried (a key press right
    // after still asks at once) and starts no wake retries.
    private DeviceStatus StartQuestion(IKeyboardActivityGate activity, HidDeviceInfo d, string key, string name, Func<bool, DeviceStatus> idle, CancellationToken token)
    {
        var level = Query(d.Path, true, token, out var outcome); token.ThrowIfCancellationRequested();
        const string asked = "  asked once at start (no level yet) -> ";
        if (level is int value) { diagnostics.Add(asked + $"{value}%"); return Answered(activity, key, name, value); }
        if (outcome is IdleAnswer.Asleep or IdleAnswer.StartUnanswered)
        {
            hyzenIdle[key] = new(monotonic(), 0, true, false);
            diagnostics.Add(asked + (outcome == IdleAnswer.Asleep ? "asleep" : "no start acknowledgement (asleep)") + ", waiting for typing");
            return new(key, name, null, false, false, Name, Kind: "keyboard", WakeOnInput: true, ChargingKnown: false, Asleep: true);
        }
        diagnostics.Add(asked + outcome switch
        {
            IdleAnswer.ReadFailed => "the reply could not be read, waiting for typing",
            IdleAnswer.NotSent => "the question could not be sent, waiting for typing",
            _ => "no answer, waiting for typing",
        });
        return idle(true);
    }
    // #943 (test build 3): with no questions while idle the keyboard sleeps again, but a held level was still drawn as live
    // (PollingPaused) after it had fallen asleep. Lofree's web driver shows "Device Offline" for a sleeping keyboard
    // without waking it, so asking the receiver the online question (AA) alone tells asleep from awake. The first check
    // goes out once there was no key press for HyzenSleepCheckSeconds AND the five-minute hold after the reading is over
    // (whichever ends later), so it never comes sooner than 240 s after the last key and never inside the hold. Asleep:
    // the row becomes the asleep row every other reader uses (Online=false, Asleep=true, the last level): a greyed icon
    // with "last known value, device asleep", not live in the widget, no alert, no new history sample, and nothing more is
    // sent until a key is pressed. Online: the display stays as it is and the next check waits 8, 16, then 30 minutes,
    // since a question to an awake keyboard most likely restarts its own sleep timer (#884): the growing gaps let a
    // keyboard with a long sleep timer still reach it, at the cost of keeping it awake a little longer. No answer although
    // the receiver took the question (#952 review): the reply may be lost while the question still reached the keyboard and
    // restarted its timer, so silence takes the same growing gaps as an online answer, measured from the silent check; it
    // never turns the row asleep and the last level stays. START taken but never acknowledged (AA never written, every read
    // until the deadline empty): the #943 reporter's receiver does this for a sleeping HYZEN67, so it is the asleep path
    // above. A read that throws after an accepted write is a transport error (#966 review): like silence, growing gaps,
    // never asleep. Nothing could be sent (the receiver didn't open or took no
    // write): one retry after HyzenRetrySeconds, then the same growing gaps, so no idle question repeats every 30 s.
    // After a wake that was never answered (hyzenUnconfirmed) the rows here stay greyed until an online or asleep answer.
    // Idle time is counted only while the activity listener runs on the receiver's current paths (hyzenWatchSince): a
    // key press it could not see must not look like 240 s of quiet.
    private DeviceStatus SleepCheck(IKeyboardActivityGate activity, HidDeviceInfo d, string key, string name, bool held, (int Level, double When) last,
        double watchedSince, Func<bool, DeviceStatus> idle, CancellationToken token)
    {
        bool known = hyzenIdle.TryGetValue(key, out var state);
        DeviceStatus Asleep() => new(key, name, held ? last.Level : null, false, false, Name, Kind: "keyboard", WakeOnInput: true, ChargingKnown: false, Asleep: true);
        if (known && state.Asleep) { diagnostics.Add("  asleep: waiting for typing"); return Asleep(); }
        if (hyzenUnconfirmed.Contains(key)) diagnostics.Add("  woken by a key press but never answered: greyed until the keyboard answers");
        const string waiting = "  not asked: waiting for typing on the keyboard, so it can sleep in between";
        if (!held) { diagnostics.Add(waiting); return idle(true); }
        double now = monotonic(), lastKey = Math.Max(activity.LastActivity ?? last.When, watchedSince);
        double due = Math.Max(lastKey + HyzenSleepCheckSeconds, known ? state.Due : last.When + HyzenFreshSeconds);
        if (now < due) { diagnostics.Add(waiting); diagnostics.Add($"  idle {now - lastKey:F0} s: online check in {due - now:F0} s"); return idle(true); }
        var answer = OnlineCheck(d.Path, token); token.ThrowIfCancellationRequested();
        string idleFor = $"  idle {now - lastKey:F0} s: ", asked = idleFor + "asked whether the keyboard is online -> ";
        // A real answer (asleep, or online below) ends an unconfirmed wake; silence, a read error or nothing sent do not.
        if (answer is IdleAnswer.Asleep or IdleAnswer.StartUnanswered or IdleAnswer.Online) hyzenUnconfirmed.Remove(key);
        if (answer is IdleAnswer.Asleep or IdleAnswer.StartUnanswered)
        {
            hyzenIdle[key] = new(now, state.Step, true, false);
            diagnostics.Add(asked + (answer == IdleAnswer.Asleep ? "asleep" : "no start acknowledgement (asleep)") + ", showing the last level"); return Asleep();
        }
        if (answer == IdleAnswer.NotSent && !state.NotSent)
        {
            hyzenIdle[key] = state with { Due = now + HyzenRetrySeconds, NotSent = true };
            diagnostics.Add(idleFor + $"the online question could not be sent, next try in {HyzenRetrySeconds:F0} s"); return idle(true);
        }
        double gap = HyzenSleepCheckGaps[Math.Min(state.Step, HyzenSleepCheckGaps.Count - 1)];
        hyzenIdle[key] = new(now + gap, state.Step + 1, false, answer == IdleAnswer.NotSent);
        diagnostics.Add(answer switch
        {
            IdleAnswer.Online => asked + $"online, next check in {gap:F0} s",
            IdleAnswer.Silent => asked + $"no answer, next check in {gap:F0} s",
            IdleAnswer.ReadFailed => asked + $"the reply could not be read, next check in {gap:F0} s",
            _ => idleFor + $"the online question could not be sent again, next check in {gap:F0} s",
        });
        return idle(true);
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); RefreshInterval = null; var infos = Enumerate(0x388d, token); var present = infos.Select(d => d.ProductId).ToHashSet(); var output = new List<DeviceStatus>();
        if (hyzenActivity is not null && !infos.Any(d => Dongles.ContainsKey(d.ProductId))) { StopListening(hyzenActivity); ClearHyzen(); }
        foreach (var d in infos)
        {
            if (!Dongles.TryGetValue(d.ProductId, out string? fallback) || d.UsagePage != 0xff1c || d.Usage != 0x92) continue;
            string product = Strip((d.Product ?? "").Split('@')[0]), name = product.Length != 0 ? "Lofree " + product : fallback;
            diagnostics.Add($"[Lofree] {name} pid={d.ProductId:x4}");
            if (WiredOf.TryGetValue(d.ProductId, out ushort wired) && present.Contains(wired)) { hyzenWakeRetry.Remove($"lofree:{d.ProductId:x4}"); diagnostics.Add("  the keyboard is on its cable: the dongle is not read"); continue; }
            if (hyzenActivity is { } activity) { output.Add(GatedHyzen(activity, d, infos, name, token)); continue; }
            var level = Query(d.Path, token); token.ThrowIfCancellationRequested(); if (level is null) continue;
            diagnostics.Add($"  -> {level}%");
            output.Add(new($"lofree:{d.ProductId:x4}", name, level, false, true, Name, Kind: "keyboard"));
        }
        PollFlow(output, token); PollMice(output, token); token.ThrowIfCancellationRequested(); return output;
    }
}
