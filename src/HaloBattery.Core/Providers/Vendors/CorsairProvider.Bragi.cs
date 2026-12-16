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
        var parser = pid == 0x1bb5 ? BragiParser.CableChargeState : pid == 0x0a62 && route == 8 ? BragiParser.XtCableCharge : BragiParser.Charge;
        var state = AskBragi(dev, Math.Min(3, deadline - Now()), parser, out long? raw, token);
        if (state is not null && raw is long value && (value == firstLevelRaw || value == secondLevelRaw))
        { Note($"  the charge answer ({value}) is the same frame as a level answer - charging left unknown"); ambiguous = true; return null; }
        return state is null ? null : pid == 0x1bb5 ? state == 1 : state == 3 && !ChargedIsCharging(pid) ? null : state != 0;
    }
    private (int Level, bool? Charging, bool ChargeAmbiguous)? QueryBragi(byte[] path, double deadline, int pid, bool diagnostic, CancellationToken token)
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
                parser = pid == 0x0a62 && route == 8 ? BragiParser.XtCableLevel : pid == 0x1bb5 ? BragiParser.CableLevel : BragiParser.Level;
                first = AskBragi(dev, Math.Min(6, deadline - Now()), parser, out firstRaw, token); if (first is not null) break;
            }
            if (first is null) { Note("  no battery answer"); return null; }
            if (!WriteBragi(dev, 15, route, pid, token)) return null;
            int? second = AskBragi(dev, Math.Min(3, deadline - Now()), parser, out long? secondRaw, token);
            if (second is not null && second != first) { Note($"  the two answers disagree ({first} % / {second} %) - refused"); return null; }
            if (second is null) Note("  (the confirming ask stayed silent; taking the single reading)");
            bool? charging = BragiCharge(dev, deadline, pid, route, firstRaw, secondRaw, out bool ambiguous, token);
            return (first.Value, charging, ambiguous);
        }
        catch (Exception e) when (IsIo(e)) { Note("  query error: " + e.Message); return null; }
        finally { Close(dev); }
    }

    private byte[] SabreRead(IHidDevice dev, int timeout, CancellationToken token)
    {
        try { return Read(dev, 513, Math.Max(1, timeout), token); }
        catch (Exception e) when (IsIo(e)) { Note("  SABRE v3 read: " + e.Message); return []; }
    }
    private (int Status, byte[] Data)? SabreAsk(IHidDevice dev, byte[] frame, int endpoint, int cmd, string label, CancellationToken token)
    {
        for (int i = 0; i < 8; i++) { var stale = SabreRead(dev, 30, token); if (stale.Length == 0) break; }
        int sent = Write(dev, frame, token); if (sent < 0) { Note($"  {label}: write refused ({sent})"); return null; }
        double t0 = Now(); double deadline = t0 + .6;
        while (true)
        {
            token.ThrowIfCancellationRequested(); int leftMs = (int)((deadline - Now()) * 1000); if (leftMs <= 0) break;
            var r = SabreRead(dev, leftMs, token); if (r.Length == 0) break;
            var got = SabreV3Reply(r, endpoint, cmd); if (got is null) continue;
            int ms = (int)((Now() - t0) * 1000); Note($"  {label} reply ({ms} ms): {Hex(r, 8)}"); return got;
        }
        Note($"  {label}: no reply"); return null;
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
