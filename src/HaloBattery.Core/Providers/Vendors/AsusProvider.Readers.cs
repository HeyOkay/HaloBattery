using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class AsusProvider
{
    private static bool Wanted(byte[] response, AsusReplyKind kind) => kind switch
    {
        AsusReplyKind.Mouse => HasEcho(response), AsusReplyKind.Pairs => ParsePairs(response).Length != 0,
        AsusReplyKind.OmniMouse => IsOmniMouseReply(response), AsusReplyKind.OmniKeyboard => IsOmniKeyboardReply(response),
        AsusReplyKind.DirectKeyboard => IsDirectKeyboardReply(response),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
    /// <summary>asus.py _pelta_exchange: write CC 12 &lt;command&gt; as a 64-byte output report and
    /// read past up to three event frames until its echo (or a NAK) comes back.</summary>
    private byte[]? PeltaExchange(IHidDevice dev, int command, CancellationToken token)
    {
        var packet = PeltaRequest(command); int sent;
        try { sent = Send(dev, packet, false, token); }
        catch (Exception e) when (IsIo(e)) { Note($"    write {command:x2}: {e.Message}"); return null; }
        if (sent != packet.Length) { Note($"    write {command:x2} returned {sent} of {packet.Length} bytes"); return null; }
        for (int i = 0; i < 4; i++)
        {
            byte[] r;
            try { r = Receive(dev, PeltaPacketLength, 300, token); }
            catch (Exception e) when (IsIo(e)) { Note($"    read {command:x2}: {e.Message}"); return null; }
            if (r.Length == 0) continue;
            if (r.Length >= 3 && r[1] == 0x12 && r[2] == command || r.Length >= 2 && r[0] == 0x12 && r[1] == command ||
                r.Length >= 3 && r[1] == 0xff && r[2] == 0xaa) return r;
            Note("    event frame skipped: " + Hex(r, 16));
        }
        Note($"    no reply to {command:x2}");
        return null;
    }
    /// <summary>asus.py _read_pelta: (level, charging); level null when no battery reply came,
    /// charging null when its query got no state. Null only when the device cannot be opened.
    /// levelFallback (ROG Delta II, #800): when 07 gives no level, ask field 09 (level in byte 5).</summary>
    private (int? Level, bool? Charging)? ReadPelta(byte[] path, bool levelFallback, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("    open: " + e.Message); return null; }
            // stale reports (button or volume events) are left behind first
            for (int i = 0; i < PeltaPacketLength; i++)
            {
                try { if (Receive(dev, PeltaPacketLength, 1, token).Length == 0) break; }
                catch (Exception e) when (IsIo(e)) { break; }
            }
            int? level = null; bool? charging = null;
            if (PeltaExchange(dev, PeltaCommandBattery, token) is { } r)
            {
                Note("    battery reply: " + Hex(r, 16));
                level = ParsePeltaReply(r, PeltaCommandBattery);
                if (level is null) Note("    not a battery reading (NAK, or out of range)");
            }
            if (level is null && levelFallback && PeltaExchange(dev, DeltaCommandLevel, token) is { } f)
            {
                Note("    level field 09 reply: " + Hex(f, 16));
                level = ParsePeltaReply(f, DeltaCommandLevel);
                if (level is null) Note("    not a level reading (NAK, or out of range)");
            }
            if (level is not null)
            {
                if (PeltaExchange(dev, PeltaCommandCharging, token) is { } c)
                {
                    Note("    charging reply: " + Hex(c, 16));
                    int? state = ParsePeltaReply(c, PeltaCommandCharging);
                    charging = state is null ? null : state == 1;
                }
                if (charging is null) Note("    charging state unknown");
            }
            return (level, charging);
        }
        finally { Close(dev); }
    }
    private byte[]? Ask(byte[] path, byte[] request, AsusReplyKind wanted, int length, CancellationToken token)
    {
        int rid = request[0]; IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("    open: " + e.Message); return null; }
            // Source catches the entire drain/mode block: a drain failure does
            // not invent a separate blocking-mode restore or skip the request.
            try
            {
                token.ThrowIfCancellationRequested(); dev.SetNonBlocking(true); token.ThrowIfCancellationRequested();
                for (int i = 0; i < 16; i++) if (Receive(dev, length, 0, token).Length == 0) break;
                dev.SetNonBlocking(false); token.ThrowIfCancellationRequested();
            }
            catch (Exception e) when (IsIo(e)) { }
            // Mouse requests only: on the first FF AA of this call, wait 40 ms and send the same request once more
            // (the resend does not count as one of the three attempts). A mouse coming out of idle can NAK the
            // command that woke it; if the resend is NAKed too, the mouse really is asleep or refusing, as before.
            // OpenMouse-Project/mouse-protocol src/drivers/asus/hid.ts:124-128,243-255,272-275 @fbb6b751 (AGPL-3.0,
            // facts only); its docs/asus-harpe-ace-mini.md "Sleep and refusals" marks the behaviour as captured.
            bool wakeRetry = wanted is AsusReplyKind.Mouse or AsusReplyKind.OmniMouse;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { Send(dev, Pad(request, length), false, token); }
                catch (Exception e) when (IsIo(e)) { Note("    write: " + e.Message); return null; }
                bool again = false;
                for (int read = 0; read < 8; read++)
                {
                    var response = Receive(dev, length, 300, token); if (response.Length == 0) break;
                    if (IsError(Body(response, rid)))
                    {
                        if (wakeRetry) { wakeRetry = false; again = true; Note("    reply: error " + Hex(response, 12) + " (waking?); asking once more"); break; }
                        Note("    reply: error " + Hex(response, 12) + " (not known, or asleep)"); return null;
                    }
                    if (!Body(response, rid).Any(value => value != 0)) { Note("    reply: all zeros (off or asleep)"); return null; }
                    if (!Wanted(response, wanted)) continue;
                    Note("    reply: " + Hex(response, 12));
                    return response;
                }
                if (again) { WakeDelay(token); attempt--; }
            }
            Note($"    no reply with the {request[1]:x2} {request[2]:x2} echo");
            return null;
        }
        catch (Exception e) when (IsIo(e)) { Note("    read: " + e.Message); return null; }
        finally { Close(dev); }
    }
    private (int Level, bool Charging, string Approx)? ReadMouse(byte[] path, int scale, CancellationToken token, int levelAt = 4, bool cells = false)
    {
        var response = Ask(path, [0, 0x12, 7], AsusReplyKind.Mouse, 65, token);
        return Parsed(response, r => ParseReply(r, scale, levelAt, cells));
    }
    private async Task<(int Level, bool? Charging)?> ReadHeadset(byte[] path, bool tufH3, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("    open: " + e.Message); return null; }
            var request = HeadsetRequest(tufH3);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { Send(dev, request, true, token); }
                catch (Exception e) when (IsIo(e)) { Note("    send: " + e.Message); return null; }
                await Delay(35, token).ConfigureAwait(false); byte[] response;
                try
                {
                    token.ThrowIfCancellationRequested(); response = dev.GetFeatureReport(0xff, 64); token.ThrowIfCancellationRequested();
                }
                catch (Exception e) when (IsIo(e)) { Note($"    read (attempt {attempt + 1}): {e.Message}"); continue; }
                if (response.Length == 0) { Note($"    read (attempt {attempt + 1}): empty"); continue; }
                Note("    reply: " + Hex(response, 16));
                // The first nonempty frame completes the source exchange even
                // when parsing rejects it; only empty/error reads are retried.
                (int Level, bool? Charging)? result;
                if (tufH3) result = ParseTufH3Reply(response);
                else
                {
                    var parsed = ParseHeadsetReply(response);
                    result = parsed is { } got ? (got.Level, got.Charging) : null;
                }
                if (result is null) Note("    not a battery reply (error, off/asleep or not a live headset frame)");
                return result;
            }
            Note("    no feature-report reply");
            return null;
        }
        catch (Exception e) when (IsIo(e)) { Note("    open: " + e.Message); return null; }
        finally { Close(dev); }
    }
    private async Task<(int Level, bool? Charging)?> SettleCharging(byte[] path, bool tufH3, (int Level, bool? Charging)? result, CancellationToken token)
    {
        if (result is null) return null;
        string key = Convert.ToHexString(path);
        if (result.Value.Charging == false && settled.TryGetValue(key, out bool previous) && !previous) return result;
        var seen = new List<(int Level, bool? Charging)> { result.Value };
        for (int i = 0; i < 2; i++)
        {
            if (seen.Any(r => r.Charging == true) || seen.Count(r => r.Charging == false) >= 2) break;
            await Delay(3000, token).ConfigureAwait(false);
            var more = await ReadHeadset(path, tufH3, token).ConfigureAwait(false); if (more is { } reading) seen.Add(reading);
        }
        bool? charging = seen.Any(r => r.Charging == true) ? true : seen.Count(r => r.Charging == false) >= 2 ? false : null;
        token.ThrowIfCancellationRequested(); if (charging is bool value) settled[key] = value;
        return (seen[^1].Level, charging);
    }
}
