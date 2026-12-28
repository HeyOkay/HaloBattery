using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>ROCCAT Kone XP Air on its 2.4 GHz dongle 1E7D:2CB6 and on its USB cable 1E7D:2CB2 (#856). Read-only.
/// <para>Everything goes through one 30-byte feature report, id 06, on the vendor collection
/// FF03:FF00 (interface 2), SET then GET:</para>
/// <code>
///     request  06 &lt;target&gt; &lt;cmd&gt; 07 00 ...        (07 = read, no data)
///     reply    06 &lt;target&gt; &lt;cmd&gt; &lt;status&gt; &lt;len&gt; &lt;data from byte 5&gt;
/// </code>
/// Target 1 is the mouse behind the dongle, target 0 the dongle itself; on the cable (2CB2, same
/// collection) target 0 is the mouse, and no link check is needed. Status 00 is busy (the
/// request is sent again, at most 20 times and within a monotonic deadline), 08 is an answer,
/// anything else an error. Byte 4 is the length of the data the reply carries: the frame is always
/// 30 bytes and the dongle leaves older bytes behind it, so a field is only read when it lies inside
/// that declared length and the declared length fits in the bytes that came back. Before the mouse
/// answers through the dongle, the dongle's link check is read: target 0, command 00, op 04 and then
/// op 05; an op-05 answer with status 08, at least 9 data bytes and byte 13 = 01 means the mouse is
/// linked (bytes 5-12 are the mouse's serial number). Diagnostics decide what to print from the reply
/// itself, never from the request: only a reply shaped as a battery answer (byte 2 = 44) shows its data,
/// and only inside its declared length; any other reply has bytes 5-12 hidden, whatever was asked.
/// The owner's op-04 answer carried no data (length 00), the op-05 one 9 bytes.
/// Without that check the dongle answered status 0C with no data to every request for the mouse.
/// The battery is command 44 to target 1, at least 3 data bytes: byte 6 is 0 on the cable / charging
/// and 1 over the 2.4 GHz link, byte 7 the level in percent, which the firmware rounds to 10 % steps.
/// A level of 0 is shown as 0 %: konexp's reading of the mouse firmware maps anything under 3100 mV
/// to 0 % before the rounding, so it is the near-empty step, not a missing value.
/// <para>Never sent: command 4E (Swarm's "software active" write after the link check), and no
/// other command at all. Halo sends only the op-04/op-05 link-check reads to the dongle and the 44
/// read to the mouse. The docking station 1E7D:2CB8 and the bootloader 2CB7 are never opened.</para>
/// <para>A dongle whose mouse is off, asleep or not linked gives no fresh level: the last one from
/// the same dongle stays greyed (asleep) for at most 300 s, then the icon goes away; unplugging the
/// dongle drops it at once. The dongle reading was confirmed on hardware in #856.</para>
/// <para>The cable has its own icon, "ROCCAT Kone XP Air (wired)": nothing on the wire says which
/// dongle the mouse belongs to, so it is never merged with a dongle's icon. It answers the same 44
/// read with byte 6 = 0, so it shows charging. A cable that gives no level shows nothing.</para>
/// <para>Protocol facts only (clean-room, no code or comments copied): cakebomb999/konexp
/// docs/PROTOCOL-XP-AIR.md @e95fbc4a08688f1eb54383448b9f2bef1d7272ab (GPL-3.0; from Swarm's
/// "Kone XP Air" plugin, reading confirmed on hardware over the cable and the dongle, dongle FW 1.07)
/// and krisgfx9/Wireless-Device-Battery-Monitor src/drivers/roccat.cpp + roccat_xp_air_protocol.h
/// @2c90c5c0b35dce82df7c3b0258453d1f63767e13 (GPL-3.0; not hardware-tested there).</para></summary>
public sealed class RoccatKoneXpAirProvider : IDeviceProvider
{
    public const ushort Vid = 0x1e7d, DonglePid = 0x2cb6, CablePid = 0x2cb2;
    public const int Interface = 2;
    public const ushort UsagePage = 0xff03, Usage = 0xff00;
    public const byte ReportId = 0x06;
    public const int ReportLength = 30;
    public const byte TargetDongle = 0x00, TargetMouse = 0x01;
    public const byte CmdLink = 0x00, OpLinkStart = 0x04, OpLinkState = 0x05;
    public const byte CmdBattery = 0x44, OpRead = 0x07;
    public const byte StatusBusy = 0x00, StatusOk = 0x08, StatusRefused = 0x0c;
    /// <summary>Swarm waits 90 ms before the SET and 90 ms before the GET; a busy answer is asked
    /// again after 50 ms, at most 20 times and for at most 3 s per request.</summary>
    public const double StepSeconds = 0.09, RetrySeconds = 0.05, AnswerDeadlineSeconds = 3;
    public const int MaxTries = 20;
    public const double AsleepKeepSeconds = 300;
    public const string Key = "roccat:kone-xp-air", DeviceName = "ROCCAT Kone XP Air", Via = "2.4 GHz receiver";
    public const string CableKey = "roccat:kone-xp-air:cable", CableName = "ROCCAT Kone XP Air (wired)", CableVia = "USB cable";
    private const string Tag = "[ROCCAT Kone XP Air]";

    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? caps;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    // The last level and the dongle collection (HID path) that gave it.
    private (string Path, int Level, double When)? held;

    /// <param name="caps">Report lengths from Windows; a length it can't tell is accepted.</param>
    /// <param name="monotonicSeconds">Reply deadlines and the asleep hold (default: a stopwatch, or the injected test clock).</param>
    public RoccatKoneXpAirProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.clock = clock ?? new SystemClock();
        this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock);
    }

    /// <summary>Shares the ROCCAT Settings toggle with the Syn Max Air and Kone Pro Air readers.</summary>
    public string Name => "roccat";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static byte[] MakeRequest(byte target, byte cmd, byte op)
    {
        var request = new byte[ReportLength];
        request[0] = ReportId; request[1] = target; request[2] = cmd; request[3] = op; request[4] = 0;
        return request;
    }

    /// <summary>Data bytes (from byte 5) the op-05 link-state answer needs: the serial (5-12) and the state (13).</summary>
    public const int LinkStateLength = 9;
    /// <summary>Data bytes (from byte 5) the 44 answer needs: ack (5), link (6) and level (7).</summary>
    public const int BatteryLength = 3;

    /// <summary>A reply that echoes the report id, target and command of the request (status at byte 3).</summary>
    public static bool IsReplyTo(ReadOnlySpan<byte> reply, byte target, byte cmd) =>
        reply.Length >= 5 && reply[0] == ReportId && reply[1] == target && reply[2] == cmd;

    /// <summary>The reply's declared data length (byte 4) is at least <paramref name="needed"/> and fits in
    /// the bytes that came back after the 5-byte header. Bytes past the declared length are leftovers.</summary>
    public static bool Declares(ReadOnlySpan<byte> reply, int needed) =>
        reply.Length >= 5 && reply[4] >= needed && 5 + reply[4] <= reply.Length;

    /// <summary>The op-05 link-check answer says the mouse is linked: status 08, at least 9 declared data
    /// bytes, and byte 13 = 01.</summary>
    public static bool IsLinked(ReadOnlySpan<byte> reply) =>
        IsReplyTo(reply, TargetDongle, CmdLink) && reply[3] == StatusOk && Declares(reply, LinkStateLength) && reply[13] == 0x01;

    /// <summary>A 44 answer from the mouse with at least 3 declared data bytes: byte 6 = 0 (cable / charging)
    /// or 1 (2.4 GHz), byte 7 = 0-100 %. Anything else is not a reading. Target 1 behind the dongle,
    /// target 0 on the cable.</summary>
    public static (int Level, bool Charging)? ParseBattery(ReadOnlySpan<byte> reply, byte target = TargetMouse)
    {
        if (!IsReplyTo(reply, target, CmdBattery) || reply[3] != StatusOk || !Declares(reply, BatteryLength)) return null;
        byte link = reply[6]; int level = reply[7];
        if (link > 1 || level > 100) return null;
        return (level, link == 0);
    }

    /// <summary>The reply bytes for Diagnostics, at most 16. What is printed follows the reply itself, never the
    /// request (#939 review): a reply shaped as a battery answer (report id 06, byte 2 = 44, no serial in it)
    /// shows its header and the data inside its declared length, and hides the bytes after it, which can be
    /// leftovers of an earlier op-05 answer. Every other reply (a link-check answer, where op 05 carries the
    /// mouse's serial number in bytes 5-12, or a stale or unexpected frame answering any request, including the
    /// battery read) has bytes 5-12 hidden.</summary>
    internal static string Shown(byte[] reply)
    {
        if (reply.Length == 0) return "(empty)";
        var head = reply.Take(16).Select(b => b.ToString("x2")).ToArray();
        if (head.Length <= 5) return string.Join(" ", head);
        if (reply[0] == ReportId && reply[2] == CmdBattery)
        {
            int shown = Math.Min(head.Length, 5 + reply[4]);
            return string.Join(" ", head.Take(shown)) + (shown < head.Length ? " (rest hidden)" : "");
        }
        return string.Join(" ", head.Take(5)) + " (serial hidden)" + (head.Length > 13 ? " " + string.Join(" ", head.Skip(13)) : "");
    }

    private int? FeatureLength(HidDeviceInfo d) =>
        caps is null ? null : HidReportLengthLookup.For(caps).ReportLength(d.Path, HidReportField.Feature);

    /// <summary>The vendor collection of the dongle (1E7D:2CB6) or the cable (2CB2): interface 2,
    /// FF03:FF00, a 30-byte feature report (or a length Windows could not tell). The first match is used.</summary>
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token = default) => Pick(infos, DonglePid, token);

    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, ushort pid, CancellationToken token = default)
    {
        foreach (var d in infos)
        {
            token.ThrowIfCancellationRequested();
            if (d.VendorId != Vid || d.ProductId != pid) continue;
            if (d.InterfaceNumber != Interface) continue;
            if (d.UsagePage != UsagePage || d.Usage != Usage) continue;
            if (FeatureLength(d) is { } length && length != ReportLength) continue;
            return d;
        }
        return null;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var before = held;
        try { return await Poll(cancellationToken).ConfigureAwait(false); }
        catch { held = before; throw; }
        finally { gate.Release(); }
    }

    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested();
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(Vid); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
        token.ThrowIfCancellationRequested();
        var result = new List<DeviceStatus>();
        if (await PollDongle(infos, token).ConfigureAwait(false) is { } fromDongle) result.Add(fromDongle);
        if (await PollCable(infos, token).ConfigureAwait(false) is { } fromCable) result.Add(fromCable);
        return result;
    }

    // #856: the mouse on its cable. Same collection and read, target 0, no link check; its own icon.
    private async Task<DeviceStatus?> PollCable(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var cable = Pick(infos, CablePid, token);
        if (cable is null) return null;
        diagnostics.Add($"{Tag} cable pid={CablePid:x4} iface={cable.InterfaceNumber} usage={cable.UsagePage:x4}:{cable.Usage:x4} feature={FeatureLength(cable)?.ToString() ?? "unknown"}");
        var reading = await Query(cable.Path, TargetDongle, false, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (reading is not { } fresh) return null;
        diagnostics.Add($"  -> {CableKey}: {fresh.Level} %{(fresh.Charging ? ", charging" : "")}");
        return new(CableKey, CableName, fresh.Level, fresh.Charging, true, Name, Kind: "mouse", Via: CableVia, ChargingKnown: true);
    }

    private async Task<DeviceStatus?> PollDongle(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var dongle = Pick(infos, DonglePid, token);
        if (dongle is null) { held = null; return null; }
        string path = Convert.ToHexString(dongle.Path);
        diagnostics.Add($"{Tag} pid={DonglePid:x4} iface={dongle.InterfaceNumber} usage={dongle.UsagePage:x4}:{dongle.Usage:x4} feature={FeatureLength(dongle)?.ToString() ?? "unknown"}");
        if (held is { } other && other.Path != path)
        {
            diagnostics.Add("  another dongle than the one that gave the last level: not showing it");
            held = null;
        }
        var reading = await Query(dongle.Path, TargetMouse, true, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (reading is { } fresh)
        {
            held = (path, fresh.Level, monotonic());
            diagnostics.Add($"  -> {Key}: {fresh.Level} %{(fresh.Charging ? ", charging" : "")}");
            return new(Key, DeviceName, fresh.Level, fresh.Charging, true, Name, Kind: "mouse", Via: Via, ChargingKnown: true);
        }
        if (held is { } last && monotonic() - last.When <= AsleepKeepSeconds)
        {
            diagnostics.Add($"  no fresh level: keeping {last.Level} % greyed (asleep)");
            return new(Key, DeviceName, last.Level, false, false, Name, Kind: "mouse", Via: Via, WakeOnInput: true, ChargingKnown: false, Asleep: true);
        }
        held = null;
        return null;
    }

    private async Task<(int Level, bool Charging)?> Query(byte[] path, byte target, bool linkCheck, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            if (linkCheck && !await LinkCheck(device, token).ConfigureAwait(false)) return null;
            var reply = await Ask(device, target, CmdBattery, OpRead, "battery", token).ConfigureAwait(false);
            if (reply is null) return null;
            if (!IsReplyTo(reply, target, CmdBattery)) { diagnostics.Add("  battery: not an answer to the battery read"); return null; }
            if (reply[3] == StatusRefused) { diagnostics.Add(linkCheck ? "  battery: status 0c: the dongle refused (not linked yet)" : "  battery: status 0c: refused"); return null; }
            if (ParseBattery(reply, target) is { } battery) return battery;
            diagnostics.Add(reply[3] != StatusOk ? $"  battery: status {reply[3]:x2}: error"
                : !Declares(reply, BatteryLength) ? $"  battery: declares {reply[4]} data bytes, {reply.Length - 5} came back (needs 3): not a reading"
                : $"  battery: rejected (link byte {reply[6]}, level {reply[7]})");
            return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    // The read-only half of Swarm's open sequence on the dongle: op 04, then op 05.
    private async Task<bool> LinkCheck(IHidDevice device, CancellationToken token)
    {
        var start = await Ask(device, TargetDongle, CmdLink, OpLinkStart, "link op 04", token).ConfigureAwait(false);
        if (start is null || !IsReplyTo(start, TargetDongle, CmdLink)) { diagnostics.Add("  link check: no answer from the dongle"); return false; }
        // Op 04 carries no data the reader uses (the owner's answer declared 00), but a declared length
        // longer than the bytes that came back is a malformed frame: stop before op 05 and the mouse.
        if (!Declares(start, 0)) { diagnostics.Add($"  link check: op 04 declares {start[4]} data bytes, {start.Length - 5} came back: malformed"); return false; }
        var state = await Ask(device, TargetDongle, CmdLink, OpLinkState, "link op 05", token).ConfigureAwait(false);
        if (state is null || !IsReplyTo(state, TargetDongle, CmdLink)) { diagnostics.Add("  link check: no answer from the dongle"); return false; }
        if (state[3] == StatusRefused) { diagnostics.Add("  link check: status 0c: the dongle refused (not linked yet)"); return false; }
        if (!IsLinked(state))
        {
            diagnostics.Add(state[3] == StatusOk && !Declares(state, LinkStateLength)
                ? $"  link check: op 05 declares {state[4]} data bytes, {state.Length - 5} came back (needs 9): malformed"
                : "  not linked: the mouse is off, asleep or out of range");
            return false;
        }
        return true;
    }

    // One read, sent again while the answer says busy (status 00): at most MaxTries times and until
    // the monotonic deadline. Returns the first reply that is not busy (null: none, or the SET was refused).
    private async Task<byte[]?> Ask(IHidDevice device, byte target, byte cmd, byte op, string label, CancellationToken token)
    {
        double deadline = monotonic() + AnswerDeadlineSeconds;
        var request = MakeRequest(target, cmd, op);
        for (int attempt = 1; attempt <= MaxTries; attempt++)
        {
            await clock.DelayAsync(TimeSpan.FromSeconds(attempt == 1 ? StepSeconds : RetrySeconds), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (device.SendFeatureReport(request) < 0) { diagnostics.Add($"  {label}: request refused"); return null; }
            await clock.DelayAsync(TimeSpan.FromSeconds(StepSeconds), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var reply = device.GetFeatureReport(ReportId, ReportLength);
            token.ThrowIfCancellationRequested();
            bool busy = IsReplyTo(reply, target, cmd) && reply[3] == StatusBusy;
            diagnostics.Add($"  {label} #{attempt}: {Shown(reply)}{(busy ? " (busy)" : "")}");
            if (!busy) return reply;
            if (monotonic() >= deadline) { diagnostics.Add($"  {label}: still busy after {AnswerDeadlineSeconds:0} s"); return null; }
        }
        diagnostics.Add($"  {label}: still busy after {MaxTries} tries");
        return null;
    }
}
