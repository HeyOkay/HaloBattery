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
    // Per headset (Group), as Python's _last dict (d1d25187): a silent Xbox receiver must not
    // show the PC headset's cached level.
    private readonly Dictionary<ushort, int> last = [];
    public const ushort PidCable = 0x057c, PidReceiver = 0x057d;
    // 22e18f40: the Xbox edition, the id the reference protocol was captured on.
    public const ushort PidXbox = 0x0a5b;
    public static IReadOnlyList<ushort> Pids { get; } = [PidCable, PidReceiver, PidXbox];
    public const string Title = "Razer BlackShark V3 X HyperSpeed", TitleXbox = "Razer BlackShark V3 X Xbox";
    /// <summary>057C and 057D are one headset (cable and receiver); the Xbox edition is another (d1d25187).</summary>
    public static ushort Group(int? pid) => pid == PidXbox ? PidXbox : PidReceiver;
    public static string KeyFor(int? pid) => $"blackshark_v3x:{Group(pid):x4}";
    public static string DisplayName(int? pid) => pid == PidCable ? Title + " (USB cable)" : pid == PidXbox ? TitleXbox : Title;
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
    // Cable first, then the receivers (057D and the Xbox 0A5B) in enumeration order.
    public static IReadOnlyList<HidDeviceInfo> Candidates(IEnumerable<HidDeviceInfo> infos) => infos.Where(info => Pids.Contains(info.ProductId) && IsCommandCollection(info)).OrderBy(info => info.ProductId == PidCable ? 0 : 1).ToArray();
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
            var present = infos.Where(info => Pids.Contains(info.ProductId)).ToArray();
            if (present.Length == 0) return [];
            foreach (var pid in Pids)
                if (present.Any(info => info.ProductId == pid)) diagnostics.Add($"[BlackShark V3 X] pid={pid:x4} '{DisplayName(pid)}'");
            var candidates = Candidates(infos);
            if (candidates.Count == 0) diagnostics.Add("  no iface=0 ff82:0001 collection; nothing sent");
            // One status per headset present (d1d25187): the PC edition, then the Xbox edition.
            var output = new List<DeviceStatus>();
            foreach (var group in new[] { PidReceiver, PidXbox })
                if (present.Any(info => Group(info.ProductId) == group))
                    output.Add(await PollHeadsetAsync(group, candidates.Where(info => Group(info.ProductId) == group).ToArray(), cancellationToken).ConfigureAwait(false));
            return output;
        }
        finally { pollGate.Release(); }
    }
    private async Task<DeviceStatus> PollHeadsetAsync(ushort group, IReadOnlyList<HidDeviceInfo> found, CancellationToken token)
    {
        foreach (var info in found)
        {
            diagnostics.Add($"  trying iface={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4}");
            if (await AskAsync(info.Path, token).ConfigureAwait(false) is { } result)
            {
                last[group] = result.Level;
                diagnostics.Add($"  -> {result.Level}%{(result.Charging ? " charging" : result.Known ? " on battery" : " charging unknown")}");
                return Status(group, DisplayName(info.ProductId), result.Level, result.Charging, true, result.Known);
            }
        }
        diagnostics.Add("  no battery reply (wrong channel, headset off or asleep)");
        // df370a60: named after what is plugged in, as a reply would; a silent cable-only
        // 057C keeps its "(USB cable)" suffix instead of flipping names between polls.
        int pid = found.Count > 0 ? found[0].ProductId : group;
        return Status(group, DisplayName(pid), last.TryGetValue(group, out int level) ? level : null, false, false, false);
    }
    private DeviceStatus Status(ushort group, string title, int? level, bool charging, bool online, bool known) => new(KeyFor(group), title, level, charging, online, Name, Kind: "headset", ChargingKnown: known);
}
