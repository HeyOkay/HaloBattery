using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/barracuda_x.py and its named source: mehdibouchami/
// razer-barracuda-x-battery src/Protocol.cs (MIT), Macronix framing credited
// to KhromotozzDevOut/razer-barracuda-battery-tray. Only 1532:0552, never 0550;
// the YS-Tech receivers 054E / 0550 are BarracudaXYsTechProvider's (#760).
public sealed record BarracudaXCandidate(HidDeviceInfo Info, int? InputLength = null, int? OutputLength = null);

// Python's process-global rolling sequence, injectable for independent fixtures.
public sealed class BarracudaXSequence
{
    private readonly object gate = new();
    private int sequence;
    internal static readonly BarracudaXSequence Shared = new();
    public int Next() { lock (gate) { sequence = sequence % 127 + 1; return sequence; } }
}

public sealed class BarracudaXProvider(IHidTransport transport, IClock? clock = null, BarracudaXSequence? sequence = null) : IDeviceProvider
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly BarracudaXSequence sequence = sequence ?? BarracudaXSequence.Shared;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? last;
    public const ushort VendorId = 0x1532, ProductId = 0x0552, VendorPage = 0xff00;
    public string Name => "barracuda_x";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    private static readonly int[] Curve = [3300, 3680, 3750, 3790, 3830, 3870, 3910, 3960, 4020, 4080, 4150];

    public static byte[] RaceRequest(byte group, byte sequence, ReadOnlySpan<byte> body) => [0x50, 0x41, group, sequence, ..body];
    public static byte[] Wrap(byte reportId, ReadOnlySpan<byte> race)
    {
        // Sourced calls are seven bytes. Refuse unrepresentable length at the
        // typed byte boundary instead of wrapping a native byte silently.
        if (race.Length > 255) throw new ArgumentOutOfRangeException(nameof(race));
        return [reportId, 0x80, (byte)race.Length, ..race];
    }
    public static byte[]? FindFrame(ReadOnlySpan<byte> report, int offset, int length, byte group, byte sequence)
    {
        if (offset < 0 || length < 0) return null;
        var end = (int)Math.Min((long)offset + length, report.Length);
        var position = offset;
        while (position <= end - 10)
        {
            if (report[position] != 0x50 || report[position + 1] != 0x49) return null;
            var payloadLength = report[position + 8] | report[position + 9] << 8;
            var frameEnd = position + 10 + payloadLength;
            if (frameEnd > end) return null;
            var payload = report.Slice(position + 10, payloadLength);
            if (payload.Length >= 2 && payload[0] == group && payload[1] == (0x80 | sequence)) return payload.ToArray();
            position = frameEnd;
        }
        return null;
    }
    public static int? BatteryMillivolts(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 5 || payload[0] != 6 || payload[2] != 0) return null;
        var mv = payload[3] | payload[4] << 8;
        return mv is >= 2500 and <= 4500 ? mv : null;
    }
    public static int ToPercent(int millivolts)
    {
        if (millivolts <= Curve[0]) return 0;
        for (var index = 1; index < Curve.Length; index++)
            if (millivolts < Curve[index]) return (index - 1) * 10 + (millivolts - Curve[index - 1]) * 10 / (Curve[index] - Curve[index - 1]);
        return 100;
    }
    public static bool IsCharging(IReadOnlyList<int> samples) => samples.Count != 0 && (samples.Max() - samples.Min() >= 12 || samples.Min() >= 4180);
    public static BarracudaXCandidate? Pick(IEnumerable<BarracudaXCandidate> infos)
    {
        var vendor = infos.Where(info => info.Info.UsagePage == VendorPage).ToArray();
        return vendor.Where(info => info.InputLength > 0 && info.OutputLength > 0)
            .OrderBy(info => info.InputLength == 64 && info.OutputLength == 64 ? 0 : 1).FirstOrDefault() ?? vendor.FirstOrDefault();
    }
    public static HidDeviceInfo? Pick(IEnumerable<HidDeviceInfo> infos) => Pick(infos.Select(info => new BarracudaXCandidate(info)))?.Info;

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            var candidate = Pick(infos.Where(info => info.ProductId == ProductId));
            if (candidate is null) return [];
            var parsed = await AskAsync(candidate, cancellationToken).ConfigureAwait(false);
            if (parsed is { } result)
            {
                last = (result.Level, clock.UnixSeconds);
                return [Status(result.Level, result.Charging, true)];
            }
            diagnostics.Add("  no answer (headset off, out of range, or the dongle refused)");
            return [Status(last is { } cache && clock.UnixSeconds - cache.When < 300 ? cache.Level : null, false, false)];
        }
        finally { pollGate.Release(); }
    }
    private DeviceStatus Status(int? level, bool charging, bool online) => new("barracuda-x:0552", "Razer Barracuda X (2022)", level, charging, online, Name, Kind: "headset");

    public async Task<(int Level, bool Charging)?> AskAsync(HidDeviceInfo info, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IHidDevice device;
        try { device = transport.OpenPath(info.Path); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  open: " + error.Message); return null; }
        try
        {
            if (!EnterAppMode(device, cancellationToken)) { diagnostics.Add("  app mode handshake failed"); return null; }
            var samples = new List<int>(7);
            try
            {
                // Arm before the remote command, because a lost ACK does not
                // prove that the bridge stayed local (Python restoration fix).
                var remote = Race(device, 0x0e, [2, 0xe1, 1], cancellationToken);
                if (remote is null || remote.Length < 3 || remote[2] != 0) { diagnostics.Add("  remote mode refused"); return null; }
                for (var index = 0; index < 7; index++)
                {
                    if (index != 0) await clock.DelayAsync(TimeSpan.FromSeconds(.35), cancellationToken).ConfigureAwait(false);
                    var reply = Race(device, 6, [1, 0, 0x31], cancellationToken);
                    if (BatteryMillivolts(reply ?? []) is { } millivolts) samples.Add(millivolts);
                }
            }
            finally { RestoreLocal(device); }
            if (samples.Count == 0) { diagnostics.Add("  no voltage in any sample"); return null; }
            return (ToPercent(samples.Min()), IsCharging(samples));
        }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  error: " + error.Message); return null; }
        finally { try { device.Dispose(); } catch (Exception error) { diagnostics.Add("  close: " + error.Message); } }
    }
    private void RestoreLocal(IHidDevice device)
    {
        try
        {
            var reply = Race(device, 0x0e, [2, 0xe1, 0], CancellationToken.None);
            if (reply is null || reply.Length < 3 || reply[2] != 0) diagnostics.Add("  local mode restoration unconfirmed");
        }
        catch (Exception error) { diagnostics.Add("  local mode restoration failed: " + error.Message); }
    }
    private bool EnterAppMode(IHidDevice device, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try { var sent = device.Write([1, 0x40]); if (sent < 0) { diagnostics.Add($"  app mode write refused ({sent})"); return false; } }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  app mode write: " + error.Message); return false; }
        var deadline = clock.UnixSeconds + .8;
        while (clock.UnixSeconds < deadline)
        {
            token.ThrowIfCancellationRequested();
            var reply = Read(device);
            if (reply.Length >= 2 && reply[0] == 1 && reply[1] == 0x40) return reply.Length >= 4 && reply[2] == 1 && reply[3] == 1;
            if (reply.Length == 1 && reply[0] == 1) return false;
        }
        return false;
    }
    private byte[]? Race(IHidDevice device, byte group, byte[] body, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var seq = (byte)sequence.Next();
        var sent = device.Write(Wrap(1, RaceRequest(group, seq, body)));
        if (sent < 0) { diagnostics.Add($"  write refused ({sent})"); return null; }
        var deadline = clock.UnixSeconds + .8;
        while (clock.UnixSeconds < deadline)
        {
            token.ThrowIfCancellationRequested();
            var reply = Read(device);
            if (reply.Length == 0) continue;
            byte[]? payload;
            if (reply[0] == 1)
            {
                if (reply.Length < 3 || reply[1] != 0x80) continue;
                payload = FindFrame(reply, 3, reply[2], group, seq);
            }
            else payload = FindFrame(reply, 0, reply.Length, group, seq);
            if (payload is not null) return payload;
        }
        return null;
    }
    private static byte[] Read(IHidDevice device)
    {
        var reply = device.Read(64, 200);
        if (reply.Length > 64) throw new IOException("HID reply exceeds requested 64-byte buffer");
        return reply;
    }
}
