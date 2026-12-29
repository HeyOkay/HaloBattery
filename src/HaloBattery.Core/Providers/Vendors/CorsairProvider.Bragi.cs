using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class CorsairProvider
{
    private enum BragiParser { Level, CableLevel, XtCableLevel, Charge, CableChargeState, XtCableCharge }
    private static int? ParseBragiValue(byte[] frame, BragiParser parser) => parser switch
    {
        BragiParser.CableLevel => ParseBragiCable(frame), BragiParser.XtCableLevel => ParseBragiXtCable(frame),
        BragiParser.Charge => ParseBragiChargeState(frame) is int s ? s == 2 ? 0 : s : null,
        BragiParser.CableChargeState => ParseBragiChargeCableState(frame),
        BragiParser.XtCableCharge => ParseBragiXtCableCharge(frame) is bool c ? c ? 1 : 0 : null,
        _ => ParseBragi(frame)
    };
    /// <summary>The number a Bragi answer carries before it is read as a level or a charge state. The answer names
    /// no property, so a level answer and a charge answer with the same number are the same frame.</summary>
    private static long? BragiRawValue(byte[] frame, BragiParser parser) => parser switch
    {
        BragiParser.CableLevel or BragiParser.CableChargeState => ParseBragiCableRaw(frame),
        BragiParser.XtCableLevel or BragiParser.XtCableCharge => XtCableRaw(frame),
        _ => ParseBragiRaw(frame)
    };
    private int? AskBragi(IHidDevice dev, double window, BragiParser parser, out long? raw, CancellationToken token)
    {
        raw = null; double deadline = Now() + window;
        for (int i = 0; i < 96; i++)
        {
            token.ThrowIfCancellationRequested(); if (Now() >= deadline) return null;
            var r = Read(dev, 65, 500, token); if (r.Length == 0) continue;
            Note("  reply: " + Hex(r)); if (ParseBragiValue(r, parser) is int value) { raw = BragiRawValue(r, parser); return value; }
        }
        return null;
    }
    private bool WriteBragi(IHidDevice dev, int prop, int route, int pid, CancellationToken token)
    {
        byte[] request = BragiRequest(prop, route); byte[][] forms = IsBare(pid) ? [BragiSeRequest(prop, route)] : [request, request[1..]];
        foreach (var form in forms)
        {
            try { if (Write(dev, form, token) > 0) return true; }
            catch (Exception e) when (IsIo(e)) { Note("  write: " + e.Message); }
        }
        Note($"  prop {prop:x2}: the write was refused"); return false;
    }
    private void ReadWindow(IHidDevice dev, double window, string label, CancellationToken token)
    {
        double deadline = Now() + window;
        for (int i = 0; i < 96; i++)
        {
            token.ThrowIfCancellationRequested(); if (Now() >= deadline) return;
            try { var r = Read(dev, 65, 500, token); if (r.Length != 0) Note($"  {label}: {Hex(r)}"); }
            catch (Exception e) when (IsIo(e)) { return; }
        }
    }
    private void BragiSession(IHidDevice dev, double deadline, int pid, CancellationToken token)
    {
        (int Prop, int Route, string Label)[] sequence = [(0x13, 8, "firmware query"), (0x12, 8, "receiver heartbeat"), (0x12, 9, "headset heartbeat")];
        foreach (var entry in sequence)
        {
            token.ThrowIfCancellationRequested(); if (Now() >= deadline) return;
            if (!WriteBragi(dev, entry.Prop, entry.Route, pid, token)) return;
            ReadWindow(dev, Math.Min(.8, Math.Max(0, deadline - Now())), entry.Label, token);
        }
    }
    /// <remarks>A charge answer carrying the same number as one of this read's level answers (1-3 tenths of a percent)
    /// can be a late level answer: the frame does not say which property it answers. Charging is then left unknown
    /// (<paramref name="ambiguous"/>: the row shows it as not known) and the level is kept; a real state at exactly
    /// that level reads as unknown too (docs/protocols.md).</remarks>
    private bool? BragiCharge(IHidDevice dev, double deadline, int pid, int route, long? firstLevelRaw, long? secondLevelRaw, out bool ambiguous, CancellationToken token)
    {
        ambiguous = false;
        if (!HasCharge(pid) || Now() >= deadline) return null;
        if (!WriteBragi(dev, 0x10, route, pid, token)) return null;
        var parser = pid == 0x1bb5 ? BragiParser.CableChargeState : AnswersForItself(pid) && route == 8 ? BragiParser.XtCableCharge : BragiParser.Charge;
        var state = AskBragi(dev, Math.Min(3, deadline - Now()), parser, out long? raw, token);
        if (state is not null && raw is long value && (value == firstLevelRaw || value == secondLevelRaw))
        { Note($"  the charge answer ({value}) is the same frame as a level answer - charging left unknown"); ambiguous = true; return null; }
        return state is null ? null : pid == 0x1bb5 ? state == 1 : state == 3 && !ChargedIsCharging(pid) ? null : state != 0;
    }
    /// <param name="after">Runs on the same handle once slot 1 has been asked (true when it gave a reading),
    /// also when it stayed silent or disagreed; not after a refused write or an I/O error.</param>
    private (int Level, bool? Charging, bool ChargeAmbiguous)? QueryBragi(byte[] path, double deadline, int pid, bool diagnostic, CancellationToken token, Action<IHidDevice, bool>? after = null)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); Drain(dev, diagnostic, token);
            if (pid == 0x0a40) BragiSession(dev, deadline, pid, token);
            var routes = Routes(pid); int? first = null; long? firstRaw = null; int route = routes[0]; BragiParser parser = BragiParser.Level;
            foreach (int candidate in routes)
            {
                route = candidate; if (!WriteBragi(dev, 15, route, pid, token)) return null;
                parser = AnswersForItself(pid) && route == 8 ? BragiParser.XtCableLevel : pid == 0x1bb5 ? BragiParser.CableLevel : BragiParser.Level;
                first = AskBragi(dev, Math.Min(6, deadline - Now()), parser, out firstRaw, token); if (first is not null) break;
            }
            (int Level, bool? Charging, bool ChargeAmbiguous)? got = null;
            if (first is null) Note("  no battery answer");
            else
            {
                if (!WriteBragi(dev, 15, route, pid, token)) return null;
                int? second = AskBragi(dev, Math.Min(3, deadline - Now()), parser, out long? secondRaw, token);
                if (second is not null && second != first) Note($"  the two answers disagree ({first} % / {second} %) - refused");
                else
                {
                    if (second is null) Note("  (the confirming ask stayed silent; taking the single reading)");
                    bool? charging = BragiCharge(dev, deadline, pid, route, firstRaw, secondRaw, out bool ambiguous, token);
                    got = (first.Value, charging, ambiguous);
                }
            }
            if (after is not null)
            {
                // The other slots must not cost slot 1 the reading it already gave.
                try { after(dev, got is not null); }
                catch (Exception e) when (IsIo(e)) { Note("  slot query error: " + e.Message); }
            }
            return got;
        }
        catch (Exception e) when (IsIo(e)) { Note("  query error: " + e.Message); return null; }
        finally { Close(dev); }
    }

    // Multi-slot SLIPSTREAM receivers and devices on their cable: facts from qu1ncky/BatteryTray
    // src/providers/devices/corsair.rs @0d0cb99 (MIT). Target 08 is the receiver (or a device on its cable),
    // 08 + n the device in slot n (1-7); property 0x36 asked of the receiver is the bitmap of linked slots (bit n
    // = slot n), 0x0F the level in tenths, 0x10 the charge state (1 charging, 2 on battery, 3 charged), 0x12 the
    // device's product id (its cable id). The reply names no property and iCUE shares the channel, so a value
    // counts once two reads in a row agree; a device that is off doesn't answer its slot at all.
    public const double SlotReadSeconds = .5;
    public const double HubSlotBudgetSeconds = 4;
    private readonly Dictionary<string, Dictionary<int, ushort>> hubSlots = new(StringComparer.Ordinal);
    private enum SlotRead { Absent, Unsettled, Settled }

    /// <summary>One read of <paramref name="prop"/> from <paramref name="target"/>: absent when nothing from that
    /// slot came within <see cref="SlotReadSeconds"/> or it refused.</summary>
    private uint? BragiGet(IHidDevice dev, int target, int prop, int pid, CancellationToken token)
    {
        Drain(dev, false, token);
        if (!WriteBragi(dev, prop, target, pid, token)) return null;
        double deadline = Now() + SlotReadSeconds;
        for (int i = 0; i < 16 && Now() < deadline; i++)
        {
            var r = Read(dev, 65, 500, token); if (r.Length == 0) continue;
            if (!TryParseBragiSlot(r, target & 7, out var value)) { Note($"  {target:x2}/{prop:x2} other frame: {Hex(r, 12)}"); continue; }
            Note($"  {target:x2}/{prop:x2} reply: {Hex(r, 12)}"); return value;
        }
        return null;
    }
    /// <summary>Up to three reads until two in a row are valid and agree.</summary>
    /// <param name="known">The value settled at the last poll; a first read that matches it settles at once.</param>
    /// <param name="seen">Collects every value read, valid or not (the level reads, for the charge clash check).</param>
    private (SlotRead State, uint Value) BragiSettled(IHidDevice dev, int target, int prop, int pid, Func<uint, bool> valid, Func<uint, uint, bool> same, CancellationToken token, uint? known = null, List<uint>? seen = null)
    {
        uint? before = known;
        for (int i = 0; i < 3; i++)
        {
            if (BragiGet(dev, target, prop, pid, token) is not uint now) return (SlotRead.Absent, 0);
            seen?.Add(now);
            if (valid(now) && before is uint b && same(b, now)) return (SlotRead.Settled, now);
            before = valid(now) ? now : null;
        }
        return (SlotRead.Unsettled, 0);
    }
    /// <summary>The product id of the device answering for <paramref name="target"/>, asked at every poll: iCUE can put
    /// another device in a slot between two polls, and the new one answers its level like the old one did.</summary>
    /// <param name="known">The id this slot settled on at the last poll: one matching read confirms it (one exchange for a
    /// device that answers); any other value needs two agreeing reads again, and without them the slot has no id.</param>
    private ushort? BragiProduct(IHidDevice dev, int target, int pid, ushort? known, CancellationToken token)
    {
        ushort? got = BragiSettled(dev, target, 0x12, pid, v => v is >= 1 and < 0xffff, (a, b) => a == b, token, known) is (SlotRead.Settled, var v) ? (ushort)v : null;
        if (known is ushort k && got != k) Note($"  slot {target - 8}: product {k:x4} at the last poll, {(got is ushort g ? $"{g:x4}" : "not settled")} now");
        return got;
    }
    /// <summary>Level (whole percent, at least 1) and charge state of the device answering for <paramref name="target"/>;
    /// null when nobody answered; Level null when it answered without two agreeing levels.</summary>
    /// <remarks>The slot frame names the slot but not the property, so a late level answer of 1-3 tenths can settle as a
    /// charge state. As on slot 1 (<see cref="BragiCharge"/>), a state equal to any level value read in this exchange is
    /// left unknown (#840's clash check, carried to the other slots and the cables).</remarks>
    private (int? Level, int Raw, int? State)? BragiBattery(IHidDevice dev, int target, int pid, CancellationToken token)
    {
        var levels = new List<uint>();
        var level = BragiSettled(dev, target, 0x0f, pid, v => v is >= 1 and <= 1000, (a, b) => Math.Abs((long)a - b) <= 10, token, seen: levels);
        if (level.State == SlotRead.Absent) return null;
        if (level.State == SlotRead.Unsettled) return (null, 0, null);
        var state = BragiSettled(dev, target, 0x10, pid, v => v is >= 1 and <= 3, (a, b) => a == b, token);
        int? charge = state.State == SlotRead.Settled ? (int)state.Value : null;
        if (charge is int c && levels.Contains((uint)c))
        { Note($"  {target:x2}: the charge answer ({c}) is the same frame as a level answer - charging left unknown"); charge = null; }
        return (Math.Max(1, (int)level.Value / 10), (int)level.Value, charge);
    }
    private static DeviceStatus SlotStatus(string key, string name, string kind, int? level, int? state, string source) =>
        new(key, name, level, state is 1 or 3, true, source, Kind: kind, ChargingKnown: state is not null, Full: state == 3);

    /// <summary>The device on its own cable (target 08). A flat 100 % is shown as a level only with charge state 3:
    /// the Ironclaw RGB Wireless reads 100 % on its cable whatever its charge (OpenLinkHub issue 569, as cited by
    /// the source).</summary>
    private DeviceStatus? QueryBragiCable(byte[] path, int pid, CancellationToken token)
    {
        var (name, kind) = BragiCables[(ushort)pid]; IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            if (BragiBattery(dev, 8, pid, token) is not { } got) { Note("  no battery answer"); return null; }
            if (got.Level is null) { Note("  the level answers didn't agree - refused"); return null; }
            int? level = got.Level;
            if (got.Raw >= 1000 && got.State != 3) { Note("  a flat 100 % on the cable without charge state 3: level not shown"); level = null; }
            var status = SlotStatus($"corsair:{pid:x4}", name, kind, level, got.State, Name);
            return level is null && status.Charging
                ? status with { Approx = "charging (level not reported while charging)", UiMessage = "state.charging_level_unknown" }
                : status;
        }
        catch (Exception e) when (IsIo(e)) { Note("  query error: " + e.Message); return null; }
        finally { Close(dev); }
    }

    /// <summary>Names slot 1 and reads slots 2-7 of a SLIPSTREAM receiver on the handle slot 1 was asked on.</summary>
    /// <returns>The product id slot 1's device answered, when it gave a reading.</returns>
    /// <remarks>Slots 2-7 are asked when the receiver's bitmap lists them or when they answered at the last poll
    /// (a bitmap can be the answer to another program's request). With no bitmap and nothing remembered, only slot 1
    /// is asked, as before. A slot is shown only with two agreeing levels and a product id; it gets its own key
    /// per receiver and slot. Slot 1 keeps the receiver's key, so its history stays. Every answering slot's product
    /// id is re-read at every poll (<see cref="BragiProduct"/>), so a device swapped in between two polls is named
    /// after its own id at once instead of the one it replaced.</remarks>
    private ushort? ReadHubSlots(IHidDevice dev, int receiverPid, byte[] path, bool slot1Answered, List<DeviceStatus> output, CancellationToken token)
    {
        string receiver = Convert.ToHexString(path);
        var before = hubSlots.GetValueOrDefault(receiver) ?? []; var now = new Dictionary<int, ushort>();
        double end = Now() + HubSlotBudgetSeconds; ushort? child = null;
        if (slot1Answered)
        {
            child = BragiProduct(dev, 9, receiverPid, before.TryGetValue(1, out var known) ? known : null, token);
            if (child is ushort c) { now[1] = c; Note($"  slot 1: product {c:x4} ({BragiModel(c)?.Name ?? "unknown model"})"); }
        }
        uint? linked = BragiGet(dev, 8, 0x36, receiverPid, token);
        Note(linked is uint bits ? $"  linked slots: {bits:x2}" : "  linked slots: no answer");
        for (int slot = 2; slot <= 7; slot++)
        {
            if ((linked is not uint map || (map >> slot & 1) == 0) && !before.ContainsKey(slot)) continue;
            if (Now() >= end) { Note("  (the slot budget is spent; the remaining slots are skipped)"); break; }
            int target = 8 + slot; var got = BragiBattery(dev, target, receiverPid, token);
            if (got is null) { Note($"  slot {slot}: no answer"); continue; }
            if (got.Value.Level is not int level) { Note($"  slot {slot}: the level answers didn't agree"); continue; }
            ushort? pid = BragiProduct(dev, target, receiverPid, before.TryGetValue(slot, out var seen) ? seen : null, token);
            if (pid is not ushort p) { Note($"  slot {slot}: no product id, not shown"); continue; }
            now[slot] = p; var model = BragiModel(p);
            Note($"  slot {slot}: product {p:x4} ({model?.Name ?? "unknown model"}) {level} %");
            output.Add(SlotStatus($"corsair:{receiverPid:x4}:slot{slot}", model?.Name ?? BragiUnknownDevice, model?.Kind ?? "", level, got.Value.State, Name));
        }
        hubSlots[receiver] = now; return child;
    }

    private byte[] SabreRead(IHidDevice dev, int timeout, CancellationToken token)
    {
        try { return Read(dev, 513, Math.Max(1, timeout), token); }
        catch (Exception e) when (IsIo(e)) { Note("  SABRE v3 read: " + e.Message); return []; }
    }
    private (int Status, byte[] Data)? SabreAsk(IHidDevice dev, byte[] frame, int endpoint, int cmd, string label, CancellationToken token) =>
        SabreAsk(dev, frame, endpoint, cmd, label, token, 8, out _);
    /// <param name="shown">How many bytes of the reply the Diagnostics line shows.</param>
    /// <param name="raw">The whole reply the answer was taken from.</param>
    private (int Status, byte[] Data)? SabreAsk(IHidDevice dev, byte[] frame, int endpoint, int cmd, string label, CancellationToken token, int shown, out byte[]? raw)
    {
        raw = null;
        for (int i = 0; i < 8; i++) { var stale = SabreRead(dev, 30, token); if (stale.Length == 0) break; }
        int sent = Write(dev, frame, token); if (sent < 0) { Note($"  {label}: write refused ({sent})"); return null; }
        double t0 = Now(); double deadline = t0 + .6;
        while (true)
        {
            token.ThrowIfCancellationRequested(); int leftMs = (int)((deadline - Now()) * 1000); if (leftMs <= 0) break;
            var r = SabreRead(dev, leftMs, token); if (r.Length == 0) break;
            var got = SabreV3Reply(r, endpoint, cmd); if (got is null) continue;
            int ms = (int)((Now() - t0) * 1000); Note($"  {label} reply ({ms} ms): {Hex(r, shown)}"); raw = r; return got;
        }
        Note($"  {label}: no reply"); return null;
    }
    // #729: the device on endpoint 1 of a Slipstream v2 receiver; level first, then charge and product id.
    // #729 follow-up: replies are logged with 12 bytes. A battery answer with status 0 but no level comes back in
    // notALevel (value, and byte 1 of the reply). The reporter's receiver gave `01 0f 01 02 00 00 00 00` after a long
    // idle while the keyboard still typed: byte 1 is 0f there and 00 in every level answer seen. For that answer
    // (byte 1 not 0) the same read-only charge and product id gets are asked once more, only so the Diagnostics show
    // whether the receiver still reaches the keyboard; their answers decide nothing.
    private (int Level, bool? Charging, ushort? Pid)? QuerySlipstreamV2(byte[] path, CancellationToken token, out (int Value, byte Byte1)? notALevel)
    {
        IHidDevice? dev = null; notALevel = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            var battery = SabreAsk(dev, SabreV3Frame(15, 1, 65), 1, 2, "battery", token, 12, out byte[]? raw);
            if (battery is { Status: 0 } answer && raw is not null && ParseSabreV3Level(answer.Data) is null)
            {
                var data = answer.Data; int value = data.Length >= 2 ? data[0] | data[1] << 8 : data.Length == 1 ? data[0] : 0;
                // SabreV3Reply took the answer from byte 0 (endpoint 01) or, behind a 00 report id, from byte 1.
                byte byte1 = raw[0] == 1 ? raw[1] : raw[2]; notALevel = (value, byte1);
                if (byte1 != 0)
                {
                    SabreAsk(dev, SabreV3Frame(16, 1, 65), 1, 2, "charge", token, 12, out _);
                    SabreAsk(dev, SabreV3Frame(0x12, 1, 65), 1, 2, "product id", token, 12, out _);
                }
                return null;
            }
            if (battery is null || battery.Value.Status != 0 || ParseSabreV3Level(battery.Value.Data) is not int level) return null;
            var charging = SabreAsk(dev, SabreV3Frame(16, 1, 65), 1, 2, "charge", token, 12, out _);
            bool? charge = charging is { } got && got.Status == 0 ? ParseSabreV3Charge(got.Data) : null;
            var id = SabreAsk(dev, SabreV3Frame(0x12, 1, 65), 1, 2, "product id", token, 12, out _);
            ushort? pid = id is { } p && p.Status == 0 ? ParseSlipstreamPid(p.Data) : null;
            return (level, charge, pid);
        }
        catch (Exception e) when (IsIo(e)) { Note("  Slipstream v2 error: " + e.Message); return null; }
        finally { Close(dev); }
    }
    // #729: a Slipstream v2 device on its own USB cable (VANGUARD 96 WIRELESS 2B0F). The receiver stops
    // answering while the keyboard is plugged in (the reporter's charging Diagnostics), so the keyboard is
    // asked itself on its ff42:0001 collection, endpoint 0, the way OpenLinkHub's vanguard96WU driver does
    // (GPL-3.0, protocol reference only): one output report the collection's size (1024 + report id there),
    // header 00 00 01 00, then 02 0F (battery, tenths of a percent) and 02 10 (charge state).
    public static byte[] SlipstreamCableFrame(int prop, int size)
    { var r = new byte[size]; r[2] = 1; r[4] = 2; r[5] = checked((byte)prop); return r; }
    private (int Level, bool? Charging)? QuerySlipstreamCable(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            int size = 1025;
            try { if (reportCaps?.Get(path) is { Output: >= 7 } caps) size = caps.Output; } catch (Exception e) when (IsIo(e)) { }
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            var battery = SabreAsk(dev, SlipstreamCableFrame(15, size), 0, 2, "battery", token);
            if (battery is null || battery.Value.Status != 0 || ParseSabreV3Level(battery.Value.Data) is not int level) return null;
            var charging = SabreAsk(dev, SlipstreamCableFrame(16, size), 0, 2, "charge", token);
            bool? charge = charging is { } got && got.Status == 0 ? ParseSabreV3Charge(got.Data) : null;
            return (level, charge);
        }
        catch (Exception e) when (IsIo(e)) { Note("  Slipstream v2 cable error: " + e.Message); return null; }
        finally { Close(dev); }
    }
    private (int Level, bool? Charging)? QuerySabreV3(byte[] path, int pid, CancellationToken token)
    {
        int endpoint = pid == 0x2b43 ? 0 : 1, size = pid == 0x2b43 ? 65 : 513; IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            var battery = SabreAsk(dev, SabreV3Frame(15, endpoint, size), endpoint, 2, "battery", token);
            if (battery is null || battery.Value.Status != 0 || ParseSabreV3Level(battery.Value.Data) is not int level) return null;
            var charging = SabreAsk(dev, SabreV3Frame(16, endpoint, size), endpoint, 2, "charge", token);
            bool? charge = charging is { } got && got.Status == 0 ? ParseSabreV3Charge(got.Data) : null;
            return (level, charge);
        }
        catch (Exception e) when (IsIo(e)) { Note("  SABRE v3 error: " + e.Message); return null; }
        finally { Close(dev); }
    }
}
