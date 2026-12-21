using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class PulsarProvider
{
    private void Drain(IHidDevice dev, CancellationToken token)
    { for (int i = 0; i < 4; i++) if (Read(dev, 17, 30, token).Length == 0) return; }
    /// <param name="extraWaits">#785: further 250 ms waits for the first frame when the first
    /// 250 ms bring none (PatientPowerPids); 0 keeps the usual single wait.</param>
    private async Task<byte[]?> Query(byte[] path, byte[]? request, PulsarQueryKind kind, CancellationToken token, int extraWaits = 0)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("  open: " + e.Message); return null; }
            Drain(dev, token);
            if (kind == PulsarQueryKind.LinkedPower && await Linked(dev, token).ConfigureAwait(false) == false)
            { Note("  the receiver says its mouse is not linked; the level is not asked"); return null; }
            Send(dev, request is { Length: > 0 } ? request : CompXProtocol.MakeRequest(), false, token);
            int waited = 0;
            for (int i = 0; i < 4; i++)
            {
                var r = Read(dev, 17, 250, token);
                if (r.Length == 0)
                {
                    if (i == 0 && waited < extraWaits) { waited++; i--; continue; }
                    if (i == 0 && extraWaits > 0) Note($"  nothing within {(waited + 1) * 250} ms");
                    break;
                }
                if (i == 0 && waited > 0) Note($"  first frame after {waited} extra wait(s) of 250 ms");
                Note($"  reply {i + 1}: " + Hex(r));
                if (kind switch { PulsarQueryKind.Power or PulsarQueryKind.LinkedPower => CompXProtocol.ParsePower(r) is not null, PulsarQueryKind.Me5Power => ParseMe5Power(r) is not null, _ => ParseModel(r) is not null }) return r.ToArray();
                await Delay(.02, token).ConfigureAwait(false);
            }
            Note($"  no {(kind == PulsarQueryKind.Model ? "model" : "power")} reply (events and short frames are ignored)"); return null;
        }
        catch (Exception e) when (IsIo(e)) { Note("  query error: " + e.Message); return null; }
        finally { Close(dev); }
    }
    /// <summary>BatteryTray oem_mouse.rs @0d0cb99: command 03 on the open handle, before the level.
    /// True/false from the receiver's answer; null when nothing answered it (the level is still asked).</summary>
    private async Task<bool?> Linked(IHidDevice dev, CancellationToken token)
    {
        Send(dev, MakeLinkRequest(), false, token);
        for (int i = 0; i < 4; i++)
        {
            var r = Read(dev, 17, 250, token); if (r.Length == 0) break;
            Note($"  link reply {i + 1}: " + Hex(r));
            if (ParseLink(r) is bool linked) return linked;
            await Delay(.02, token).ConfigureAwait(false);
        }
        Note("  no link reply; asking for the level anyway"); return null;
    }
    private async Task<string> Model(string key, byte[] path, string link, CancellationToken token)
    {
        if (!models.TryGetValue(key, out string? name))
        {
            var ids = ParseModel(await Query(path, MakeModelRequest(), PulsarQueryKind.Model, token).ConfigureAwait(false));
            string? model = ids is { } pair ? PulsarModelNames.ModelName(pair.Cid, pair.Mid) : null;
            Note($"  model: {(ids is { } found ? $"({found.Cid}, {found.Mid})" : "None")} -> {model ?? "None"}");
            token.ThrowIfCancellationRequested(); name = model is not null ? $"{model} ({link})" : ""; models[key] = name;
        }
        return name;
    }
    private async Task<int?> QuerySonix(byte[] path, CancellationToken token)
    {
        var response = await SonixExchange(path, SonixBatteryCommand.ToArray(), "", "feature", token).ConfigureAwait(false);
        return response is null ? null : ParseSonixPower(response);
    }
    /// <summary>providers/pulsar.py _query_sonix_charging (#575): the 08 83 01 cable/charging
    /// query on the same Sonix mailbox, on its own open.</summary>
    private async Task<bool?> QuerySonixCharging(byte[] path, CancellationToken token)
    {
        var response = await SonixExchange(path, SonixChargingCommand.ToArray(), "charging ", "charging", token).ConfigureAwait(false);
        return response is null ? null : ParseSonixCharging(response);
    }
    // providers/pulsar.py _query_sonix / _query_sonix_charging: one feature request, 50 ms,
    // one 65-byte feature read. openLabel/label keep each source diagnostic's wording.
    private async Task<byte[]?> SonixExchange(byte[] path, byte[] command, string openLabel, string label, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note($"  {openLabel}open: " + e.Message); return null; }
            int sent;
            try { sent = Send(dev, MakeSonixRequest(command), true, token); }
            catch (Exception e) when (IsIo(e)) { Note($"  {label} send: " + e.Message); return null; }
            if (sent < 0) { Note($"  {label} send: refused"); return null; }
            await Delay(.05, token).ConfigureAwait(false); byte[] response;
            try { token.ThrowIfCancellationRequested(); response = dev.GetFeatureReport(0, 65); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note($"  {label} read: " + e.Message); return null; }
            Note($"  {(label == "feature" ? "feature" : "charging")} reply: " + Hex(response, 16)); return response;
        }
        finally { Close(dev); }
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollSonix(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x3710); }
        catch (Exception e) when (e is not OperationCanceledException) { Note("enumerate(3710): " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>();
        foreach (var item in SonixPids)
        {
            token.ThrowIfCancellationRequested(); var mine = infos.Where(d => d.ProductId == item.Key).ToArray(); if (mine.Length == 0) continue;
            var controls = mine.Where(d => d.InterfaceNumber == 3).ToArray();
            if (controls.Length == 0) { Note($"[Pulsar Sonix] pid=3710:{item.Key:x4} '{item.Value.Name}': no interface 3"); continue; }
            var d = controls.FirstOrDefault(d => d.UsagePage >= 0xff00) ?? controls[0];
            Note($"[Pulsar Sonix] pid=3710:{item.Key:x4} '{item.Value.Name}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            int? level = await QuerySonix(d.Path, token).ConfigureAwait(false);
            if (level is null) continue;
            // #575: a wired id is on its cable; a receiver asks 08 83 01, and an unanswered
            // charging query leaves the charging state unknown rather than "not charging".
            bool charging = true, chargingKnown = true;
            if (!item.Value.Wired)
            {
                bool? answer = await QuerySonixCharging(d.Path, token).ConfigureAwait(false);
                charging = answer == true; chargingKnown = answer is not null;
            }
            output.Add(new($"pulsar:3710{item.Key:x4}", item.Value.Name, level, charging, true, Name, Kind: "mouse", ChargingKnown: chargingKnown));
        }
        token.ThrowIfCancellationRequested(); return output;
    }
    /// <summary>providers/pulsar.py _query_b4 (#575): flush, write b4 in a 65-byte report,
    /// then read for up to one second.</summary>
    private (int Level, bool Charging)? QueryB4(byte[] path, bool direct, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("  B4 open: " + e.Message); return null; }
            for (int i = 0; i < 4; i++) if (Read(dev, 65, 30, token).Length == 0) break;
            var request = new byte[65]; request[1] = 0xb4;
            Send(dev, request, false, token);
            double deadline = monotonic() + 1.0;
            while (monotonic() < deadline)
            {
                byte[] response;
                try { response = Read(dev, 65, 100, token); }
                catch (Exception e) when (IsIo(e)) { Note("  B4 read: " + e.Message); return null; }
                if (response.Length == 0) continue;
                Note("  B4 reply: " + Hex(response, 10));
                if (ParseB4(response, direct) is { } parsed) return parsed;
            }
            Note("  no B4 battery reply"); return null;
        }
        catch (Exception e) when (IsIo(e)) { Note("  B4 query: " + e.Message); return null; }
        finally { Close(dev); }
    }
    private IReadOnlyList<DeviceStatus> PollB4(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x3710); }
        catch (Exception e) when (e is not OperationCanceledException) { Note("enumerate(3710): " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>();
        foreach (var item in B4Pids)
        {
            token.ThrowIfCancellationRequested(); var mine = infos.Where(d => d.ProductId == item.Key).ToArray(); if (mine.Length == 0) continue;
            var candidates = mine.Where(d => d.UsagePage == 0x0001 && d.Usage == 0x0000 && compx.OutputLength(d.Path, token) is null or 65).ToArray();
            if (candidates.Length == 0) { Note($"[Pulsar B4] pid=3710:{item.Key:x4} '{item.Value.Name}': no 65-byte 0001:0000 collection"); continue; }
            foreach (var d in candidates)
            {
                Note($"[Pulsar B4] pid=3710:{item.Key:x4} '{item.Value.Name}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
                if (QueryB4(d.Path, item.Value.Direct, token) is not { } parsed) continue;
                output.Add(new($"pulsar:3710{item.Key:x4}", item.Value.Name, parsed.Level, parsed.Charging, true, Name, Kind: "mouse"));
                break;
            }
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
