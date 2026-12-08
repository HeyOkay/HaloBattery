using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class PulsarProvider
{
    private void Drain(IHidDevice dev, CancellationToken token)
    { for (int i = 0; i < 4; i++) if (Read(dev, 17, 30, token).Length == 0) return; }
    private async Task<byte[]?> Query(byte[] path, byte[]? request, PulsarQueryKind kind, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("  open: " + e.Message); return null; }
            Drain(dev, token); Send(dev, request is { Length: > 0 } ? request : CompXProtocol.MakeRequest(), false, token);
            for (int i = 0; i < 4; i++)
            {
                var r = Read(dev, 17, 250, token); if (r.Length == 0) break;
                Note($"  reply {i + 1}: " + Hex(r));
                if (kind == PulsarQueryKind.Power ? CompXProtocol.ParsePower(r) is not null : ParseModel(r) is not null) return r.ToArray();
                await Delay(.02, token).ConfigureAwait(false);
            }
            Note($"  no {(kind == PulsarQueryKind.Power ? "power" : "model")} reply (events and short frames are ignored)"); return null;
        }
        catch (Exception e) when (IsIo(e)) { Note("  query error: " + e.Message); return null; }
        finally { Close(dev); }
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
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("  open: " + e.Message); return null; }
            int sent;
            try { sent = Send(dev, MakeSonixRequest(), true, token); }
            catch (Exception e) when (IsIo(e)) { Note("  feature send: " + e.Message); return null; }
            if (sent < 0) { Note("  feature send: refused"); return null; }
            await Delay(.05, token).ConfigureAwait(false); byte[] response;
            try { token.ThrowIfCancellationRequested(); response = dev.GetFeatureReport(0, 65); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("  feature read: " + e.Message); return null; }
            Note("  feature reply: " + Hex(response, 16)); return ParseSonixPower(response);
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
            if (level is not null) output.Add(new($"pulsar:3710{item.Key:x4}", item.Value.Name, level, item.Value.Wired, true, Name, Kind: "mouse"));
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
