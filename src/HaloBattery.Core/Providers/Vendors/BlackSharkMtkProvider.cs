using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/blackshark_mtk.py: justik13/razer-blackshark-v2-hyperspeed-webhid,
// arkady-emelyanov/blackshark-battery and openrazer PR #2974. Only the two
// documented GETs (21 battery / 2a charging) are sent to the ff14:0001 channel.
public sealed class BlackSharkMtkProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private readonly RazerMtkChannel channel = new(transport, clock ?? new SystemClock(), false);
    public string Name => "blackshark_mtk";
    public IReadOnlyList<string> Diagnostics => channel.Diagnostics;
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => channel.PollAsync(cancellationToken);
    public static byte[] MakeFrame(int sequence, int domain, int command) => RazerMtkChannel.MakeFrame(sequence, domain, command);
    public static bool ReplyChecksumOk(ReadOnlySpan<byte> payload) => RazerMtkChannel.ReplyChecksumOk(payload);
    public static int? ParseReply(ReadOnlySpan<byte> frame, int sequence, int domain, int command) => RazerMtkChannel.ParseReply(frame, sequence, domain, command);
    public static HidDeviceInfo? Pick(IEnumerable<HidDeviceInfo> infos) => RazerMtkChannel.Pick(infos);
}

// Shared frame layout, not shared admission or charge semantics. Kraken's
// command gap and strict 0/1 charge mapping are intentionally separate below.
internal sealed class RazerMtkChannel(IHidTransport transport, IClock clock, bool kraken)
{
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private int sequence;
    private (int Level, double When)? last;
    private readonly Dictionary<string, (int Level, double When)> extraLast = new(StringComparer.Ordinal);
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <summary>Kraken models read with the Kraken V4's 21 / 2A GETs besides its own 056B / 056C pair, from qu1ncky/BatteryTray
    /// src/providers/devices/razer_audio.rs @0d0cb99 (MIT; after OpenRazer pull request #2794, razer-kraken-v4-pro-linux
    /// docs/PROTOCOL.md and HeadsetControl pull request #587): the Kraken V4 Pro (hub 0568, its headphones on their cable
    /// 0567) and the Kraken Kitty V3 Pro (dongle 0588, cable 0587). Their channel is FF14:0001, or FF00:0001 (the Kraken
    /// V4 Pro hub). Cable and hub are both asked and keep their own icons. The V4 Pro on its cable gives no charging
    /// answer; its charging then stays unknown. Untested there and here.</summary>
    public static IReadOnlyList<(ushort Cable, ushort Hub, string Name)> KrakenExtraModels { get; } =
        [(0x0567, 0x0568, "Razer Kraken V4 Pro"), (0x0587, 0x0588, "Razer Kraken Kitty V3 Pro")];
    public static HidDeviceInfo? PickExtra(IEnumerable<HidDeviceInfo> infos)
    {
        var all = infos.ToArray();
        return all.FirstOrDefault(info => info.UsagePage == 0xff14 && info.Usage == 1) ?? all.FirstOrDefault(info => info.UsagePage == 0xff00 && info.Usage == 1);
    }
    public static byte[] MakeFrame(int sequence, int domain, int command)
    {
        var frame = new byte[64]; frame[0] = 2; frame[2] = (byte)(0x60 | (sequence & 31));
        frame[6] = 4; frame[9] = checked((byte)domain); frame[10] = checked((byte)command);
        for (var index = 0; index < 62; index++) frame[62] ^= frame[index];
        return frame;
    }
    public static bool ReplyChecksumOk(ReadOnlySpan<byte> payload)
    {
        byte checksum = 0;
        foreach (var value in payload[..Math.Min(61, payload.Length)]) checksum ^= value;
        // TODO(v2-behavior): Python indexes payload[61] without a length guard.
        // Preserve its IndexError boundary for a matching truncated header;
        // changing it to a rejected reply needs a separate approved behavior fix.
        return payload[61] == checksum || payload[61] == (checksum ^ 2);
    }
    public static int? ParseReply(ReadOnlySpan<byte> frame, int sequence, int domain, int command)
    {
        if (frame.Length > 0 && frame[0] == 2) frame = frame[1..];
        if (frame.Length < 13 || (frame[1] & 31) != (sequence & 31) || frame[7] != 0x80) return null;
        if (frame[8] != domain && !(domain == 0 && frame[8] == 0x80)) return null;
        if (frame[9] != command || frame[10] != 1 || frame[11] is < 1 or > 48 || !ReplyChecksumOk(frame)) return null;
        return frame[12];
    }
    public static HidDeviceInfo? Pick(IEnumerable<HidDeviceInfo> infos) => infos.FirstOrDefault(info => info.UsagePage == 0xff14 && info.Usage == 1);
    private int? Query(IHidDevice device, int domain, int command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var seq = sequence; sequence = (sequence + 1) & 31;
        try
        {
            if (device.Write(MakeFrame(seq, domain, command)) < 0) { diagnostics.Add($"    write 0x{command:x2} refused"); return null; }
        }
        catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add($"    write 0x{command:x2}: {error.Message}"); return null; }
        for (var attempt = 0; attempt < 6; attempt++)
        {
            token.ThrowIfCancellationRequested();
            byte[] data;
            try { data = device.Read(64, 200); }
            catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add($"    read 0x{command:x2}: {error.Message}"); return null; }
            if (data.Length == 0) continue;
            diagnostics.Add($"    0x{command:x2} reply: {VendorHid.Hex(data, 16)}");
            if (ParseReply(data, seq, domain, command) is { } value) return value;
        }
        return null;
    }
    private async Task<(int Level, bool Charging, bool Known)?> ReadAsync(byte[] path, int domain, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    open: " + error.Message); return null; }
        try
        {
            var level = Query(device, domain, 0x21, token);
            if (level is null) return null;
            if (level > 100) { diagnostics.Add($"    refused battery value {level}"); return null; }
            if (kraken) await clock.DelayAsync(TimeSpan.FromMilliseconds(20), token).ConfigureAwait(false);
            var charging = Query(device, domain, 0x2a, token);
            if (charging is null || kraken && charging is not (0 or 1))
            {
                if (kraken) diagnostics.Add(charging is null ? "    no charging reply; keeping the level" : $"    refused charging value {charging}");
                return (level.Value, false, false);
            }
            return (level.Value, charging > 0, true);
        }
        finally { VendorHid.Close(device, diagnostics); }
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken token)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); token.ThrowIfCancellationRequested();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(0x1532); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            List<DeviceStatus> output = [];
            if (await PollPairAsync(infos, token).ConfigureAwait(false) is { } pair) output.Add(pair);
            if (kraken) output.AddRange(await PollExtraAsync(infos, token).ConfigureAwait(false));
            return output;
        }
        finally { pollGate.Release(); }
    }
    private async Task<List<DeviceStatus>> PollExtraAsync(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        List<DeviceStatus> output = [];
        foreach (var (cablePid, hubPid, name) in KrakenExtraModels)
        {
            foreach (var pid in new[] { cablePid, hubPid })
            {
                string key = $"kraken_v4:{pid:x4}", via = pid == cablePid ? "USB cable" : "2.4 GHz receiver";
                var group = infos.Where(info => info.ProductId == pid).ToArray();
                if (group.Length == 0) { extraLast.Remove(key); continue; }
                var info = PickExtra(group);
                if (info is null) { diagnostics.Add($"  pid={pid:x4}: no ff14:0001 or ff00:0001 collection"); continue; }
                var domain = pid == cablePid ? 0 : 0x80;
                diagnostics.Add($"[Kraken] pid={pid:x4} '{name}' domain={domain:x2} iface={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4}");
                if (await ReadAsync(info.Path, domain, token).ConfigureAwait(false) is { } result)
                {
                    extraLast[key] = (result.Level, clock.UnixSeconds);
                    output.Add(new(key, name, result.Level, result.Charging, true, "kraken_v4", Kind: "headset", Via: via, ChargingKnown: result.Known));
                    continue;
                }
                diagnostics.Add("  no answer (headset off, on its cable, or the link is not up)");
                if (extraLast.TryGetValue(key, out var cached) && clock.UnixSeconds - cached.When < 180)
                    output.Add(new(key, name, cached.Level, false, false, "kraken_v4", Kind: "headset", Via: via, ChargingKnown: false));
                else extraLast.Remove(key);
            }
        }
        return output;
    }
    private async Task<DeviceStatus?> PollPairAsync(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        ushort cable = kraken ? (ushort)0x056b : (ushort)0x056e, receiver = kraken ? (ushort)0x056c : (ushort)0x0565;
        var mine = infos.Where(info => info.ProductId == cable || info.ProductId == receiver).ToArray();
        if (mine.Length == 0) return null;
        diagnostics.Add((kraken ? "[Kraken V4] " : "[BlackShark] ") + string.Join(", ", mine.Take(4).Select(info => $"{info.ProductId:x4} if={info.InterfaceNumber}")));
        foreach (var pid in new[] { cable, receiver })
        {
            var group = mine.Where(info => info.ProductId == pid).ToArray();
            if (group.Length == 0) continue;
            var info = Pick(group);
            if (info is null) { diagnostics.Add($"  pid={pid:x4}: no ff14:0001 collection"); continue; }
            var domain = pid == cable ? 0 : 0x80;
            diagnostics.Add($"  pid={pid:x4} domain={domain:x2} iface={info.InterfaceNumber}");
            if (await ReadAsync(info.Path, domain, token).ConfigureAwait(false) is { } result)
            {
                last = (result.Level, clock.UnixSeconds);
                return Status(result.Level, result.Charging, true, result.Known);
            }
            diagnostics.Add("  no answer (headset off, or the link is not up)");
        }
        return last is { } cached && clock.UnixSeconds - cached.When < 180 ? Status(cached.Level, false, false, false) : null;
    }
    private DeviceStatus Status(int level, bool charging, bool online, bool known) => new(kraken ? "kraken_v4" : "blackshark_hs", kraken ? "Razer Kraken V4" : "Razer BlackShark V2 HyperSpeed", level, charging, online, kraken ? "kraken_v4" : "blackshark_mtk", Kind: "headset", ChargingKnown: known);
}
