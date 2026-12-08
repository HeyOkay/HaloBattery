using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/blackshark_v3x.py: everyoneexe/blackshark-linux PROTOCOL.md and
// blackshark-rs/src/protocol.rs; openrazer PR #2899/openrazer-win charging.
// Issue #280 proved only interface 0 ff82:0001 for both 057c and 057d.
// This feature-07 protocol is distinct from V3/V3 Pro's report-02 channel.
public sealed class BlackSharkV3XProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private int? last;
    public string Name => "blackshark_v3x";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public static byte Checksum(ReadOnlySpan<byte> frame)
    {
        byte checksum = 0;
        for (var index = 3; index <= 60 && index < frame.Length; index++) checksum ^= frame[index];
        return checksum;
    }
    public static byte[] MakeQuery(int transaction = 3, int command = 0x80)
    {
        var frame = new byte[64]; frame[0] = 7; frame[2] = checked((byte)transaction);
        frame[6] = 2; frame[7] = 7; frame[8] = checked((byte)command); frame[62] = Checksum(frame);
        return frame;
    }
    public static int? ParseReply(ReadOnlySpan<byte> frame, int command = 0x80)
    {
        if (frame.Length < 64 || frame[0] != 7 || frame[2] != 3 || frame[6] < (command == 0x80 ? 2 : 1) || frame[6] > 52 || frame[7] != 7 || frame[8] != command || frame[62] != Checksum(frame) || frame[1] != 2) return null;
        return command == 0x84 ? frame[10] is 0 or 1 ? frame[10] : null : frame[10] <= 100 ? frame[10] : null;
    }
    public static bool IsCommandCollection(HidDeviceInfo info) => info.InterfaceNumber == 0 && info.UsagePage == 0xff82 && info.Usage == 1;
    public static IReadOnlyList<HidDeviceInfo> Candidates(IEnumerable<HidDeviceInfo> infos) => infos.Where(info => (info.ProductId is 0x057c or 0x057d) && IsCommandCollection(info)).OrderBy(info => info.ProductId == 0x057c ? 0 : 1).ToArray();
    private async Task<int?> QueryAsync(IHidDevice device, int command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var sent = device.SendFeatureReport(MakeQuery(command: command));
        if (sent < 0) { diagnostics.Add($"    feature write refused ({sent})"); return null; }
        for (var attempt = 0; attempt < 4; attempt++)
        {
            await clock.DelayAsync(TimeSpan.FromMilliseconds(50), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var data = device.GetFeatureReport(7, 64);
            if (data.Length != 0) diagnostics.Add($"    reply {attempt + 1}: len={data.Length} {VendorHid.Hex(data, 16)}");
            if (ParseReply(data, command) is { } value) return value;
        }
        return null;
    }
    private async Task<(int Level, bool Charging, bool Known)?> AskAsync(byte[] path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    open: " + error.Message); return null; }
        try
        {
            var level = await QueryAsync(device, 0x80, token).ConfigureAwait(false);
            if (level is null) return null;
            var charging = await QueryAsync(device, 0x84, token).ConfigureAwait(false);
            return (level.Value, charging == 1, charging is not null);
        }
        catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    error: " + error.Message); return null; }
        finally { VendorHid.Close(device, diagnostics); }
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(0x1532); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            var present = infos.Where(info => info.ProductId is 0x057c or 0x057d).ToArray();
            if (present.Length == 0) return [];
            foreach (var pid in new ushort[] { 0x057c, 0x057d })
                if (present.Any(info => info.ProductId == pid)) diagnostics.Add($"[BlackShark V3 X] pid={pid:x4} '{Title(pid)}'");
            var candidates = Candidates(infos);
            if (candidates.Count == 0) diagnostics.Add("  no iface=0 ff82:0001 collection; nothing sent");
            foreach (var info in candidates)
            {
                diagnostics.Add($"  trying iface={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4}");
                if (await AskAsync(info.Path, cancellationToken).ConfigureAwait(false) is { } result)
                {
                    last = result.Level;
                    diagnostics.Add($"  -> {result.Level}%{(result.Charging ? " charging" : result.Known ? " on battery" : " charging unknown")}");
                    return [Status(Title(info.ProductId), result.Level, result.Charging, true, result.Known)];
                }
            }
            diagnostics.Add("  no battery reply (wrong channel, headset off or asleep)");
            return [Status(Title(0x057d), last, false, false, false)];
        }
        finally { pollGate.Release(); }
    }
    private static string Title(ushort pid) => "Razer BlackShark V3 X HyperSpeed" + (pid == 0x057c ? " (USB cable)" : "");
    private DeviceStatus Status(string title, int? level, bool charging, bool online, bool known) => new("blackshark_v3x:057d", title, level, charging, online, Name, Kind: "headset", ChargingKnown: known);
}
