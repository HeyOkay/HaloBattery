using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/akko_s9.py; issue505 USBPcap captures, all16 distinct frames.
// This device is a HEADSET despite the migration group's mouse_activity label.
// Only captured link10 and battery12 reports; no startup03/configuration write.
public sealed class AkkoS9Provider : IDeviceProvider
{
    public const ushort VendorId = 0x36eb, ProductId = 0x1087, CableProductId = 0x0087;
    public const string ModelName = "Akko S9 Ultra", Key = "akko:1087";
    public const int LinkCommand = 0x10, BatteryCommand = 0x12;
    public static IReadOnlyList<(ushort Page, ushort Usage)> Usages { get; } = [(0x008c, 1), (0x000c, 1)];
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? last;
    public string Name => "akko_s9";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AkkoS9Provider(IHidTransport transport, IClock? clock = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); sessions = AuroraHidBackend.Sessions(transport); }
    public (int Level, double When)? SnapshotState() => last;
    public void RestoreState((int Level, double When)? snapshot) => last = snapshot;
    public static int FrameChecksum(ReadOnlySpan<byte> payload)
    {
        int crc = 0xffff;
        foreach (byte value in payload) { crc ^= value; for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x8005 : crc >> 1; }
        return crc & 0xffff;
    }
    public static byte[] MakeRequest(int command)
    { var frame = new byte[64]; frame[0] = 2; frame[1] = (byte)command; frame[2] = 1; int crc = FrameChecksum(frame.AsSpan(0, 62)); frame[62] = (byte)(crc >> 8); frame[63] = (byte)crc; return frame; }
    public static byte[]? ParseReply(ReadOnlySpan<byte> response, int command)
    {
        if (response.Length < 64 || response[0] != 2 || response[1] != command || response[2] != 1 || ((response[62] << 8) | response[63]) != FrameChecksum(response[..62])) return null;
        return response[..64].ToArray();
    }
    public static bool? ParseLink(ReadOnlySpan<byte> response) => ParseReply(response, LinkCommand) is { } r ? r[4] switch { 1 => true, 0 => false, _ => null } : null;
    public static int? ParseBattery(ReadOnlySpan<byte> response) => ParseReply(response, BatteryCommand) is { } r && r[4] is >= 1 and <= 100 ? r[4] : null;
    public static DeviceStatus Status(int? level, bool online, bool charging = false) => new(Key, ModelName, level, charging, online, "akko_s9", Kind: "headset", ChargingKnown: charging);
    public int? KeptLevel() => last is { } old && clock.UnixSeconds - old.When < 300 ? old.Level : null;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }
    public Task<byte[]?> AskAsync(IHyperXSession device, int command, CancellationToken cancellationToken = default) => Guarded(() => Ask(device, command, cancellationToken), cancellationToken);
    private async Task<byte[]?> Ask(IHyperXSession device, int command, CancellationToken token)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            token.ThrowIfCancellationRequested(); if (attempt != 0) await clock.DelayAsync(TimeSpan.FromMilliseconds(50), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            byte[] response;
            try
            {
                int sent = device.Write(MakeRequest(command)); token.ThrowIfCancellationRequested();
                if (sent < 0) { diagnostics.Add($"    {command:x2}: write refused ({sent})"); continue; }
                token.ThrowIfCancellationRequested(); response = device.Read(64, 400); token.ThrowIfCancellationRequested();
            }
            catch (Exception e) when (VendorHid.IsIo(e) || e is MissingMemberException) { diagnostics.Add($"    {command:x2}: {e.Message}"); continue; }
            if (response.Length != 0)
            {
                diagnostics.Add($"    {command:x2}: " + VendorHid.Hex(response, 12));
                if (ParseReply(response, command) is not null) return response;
            }
        }
        return null;
    }
    public Task<(string State, int? Level)?> ProbeAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Probe(path, cancellationToken), cancellationToken);
    private async Task<(string State, int? Level)?> Probe(byte[] path, CancellationToken token)
    {
        IHyperXSession device;
        token.ThrowIfCancellationRequested();
        try { device = sessions.Open(path); }
        catch (Exception e) when (e is IOException) { diagnostics.Add("    open: " + e.Message); return null; }
        try
        {
            token.ThrowIfCancellationRequested(); var link = await Ask(device, LinkCommand, token).ConfigureAwait(false); bool? linked = ParseLink(link ?? []);
            if (linked is null) return null; if (!linked.Value) return ("asleep", null);
            return ("online", ParseBattery(await Ask(device, BatteryCommand, token).ConfigureAwait(false) ?? []));
        }
        finally { try { device.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollDongleAsync(IReadOnlyList<HidDeviceInfo> infos, CancellationToken cancellationToken = default) => Guarded(() => PollDongle(infos, cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> PollDongle(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal); var candidates = new List<HidDeviceInfo>();
        foreach (var (page, usage) in Usages)
            foreach (var d in infos)
                if (d.UsagePage == page && d.Usage == usage && seen.Add(Convert.ToHexString(d.Path))) candidates.Add(d);
        if (candidates.Count == 0) { diagnostics.Add($"  no headset or consumer collection among {infos.Count}"); return [Status(KeptLevel(), false)]; }
        foreach (var d in candidates)
        {
            token.ThrowIfCancellationRequested(); diagnostics.Add($"  trying iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            if (await Probe(d.Path, token).ConfigureAwait(false) is not { } result) continue;
            token.ThrowIfCancellationRequested();
            if (result.State == "asleep") { diagnostics.Add("  link down: headset off or out of range"); return [Status(KeptLevel(), false)]; }
            if (result.Level is int level) last = (level, clock.UnixSeconds);
            diagnostics.Add($"  -> {result.Level?.ToString() ?? "?"}%"); return [Status(result.Level, true)];
        }
        diagnostics.Add("  no reply on any collection"); return [Status(KeptLevel(), false)];
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        if (infos.Any(d => d.ProductId == CableProductId))
        {
            int? kept = KeptLevel(); diagnostics.Add("[Akko] pid=0087 'Akko S9 Ultra_USB' on the USB cable: charging" + (kept is not null ? " with the last level" : ", no level yet")); return [Status(kept, true, true)];
        }
        var mine = infos.Where(d => d.ProductId == ProductId).ToArray(); if (mine.Length == 0) return [];
        diagnostics.Add("[Akko] pid=1087 'Akko S9 Ultra'");
        try { return await PollDongle(mine, token).ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("  poll error: " + e.Message); return [Status(KeptLevel(), false)]; }
    }
}
