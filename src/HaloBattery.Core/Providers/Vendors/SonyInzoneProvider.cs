using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/sony_inzone.py. H9 serial: janit88/InZoneH9Tray4780303 inzone_tray.py.
// H5 HID: Cinnabarz/InzoneBattery0a48f8b InzoneHid.cs, RobotRoss/linzone-hub
// d12fe237 hid_inzone_battery.c. H9II serial0FA8 HELD; dedicated H9II HID is separate.
public sealed class SonyInzoneProvider : IDeviceProvider
{
    public const ushort VendorId = 0x054c;
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [0x0e53] = "Sony INZONE H9", [0x0fa8] = "Sony INZONE H9 II" };
    public static IReadOnlyDictionary<ushort, string> Keys { get; } = new Dictionary<ushort, string> { [0x0e53] = "sony_inzone_h9", [0x0fa8] = "sony_inzone_h9ii" };
    public static IReadOnlySet<ushort> EnabledPids { get; } = new HashSet<ushort> { 0x0e53 };
    public static IReadOnlyDictionary<ushort, string> HidPids { get; } = new Dictionary<ushort, string> { [0x0ebf] = "Sony INZONE H5" };
    public static IReadOnlyDictionary<ushort, string> HidKeys { get; } = new Dictionary<ushort, string> { [0x0ebf] = "sony_inzone_h5" };
    // INZONE Buds USB-C dongle (054C:0EC2): the same Sony HCI battery GET (event 04 to the headset, 41) as report 02
    // on the FF04 collection, but the reply payload holds three [status][percent] pairs - left bud, right bud,
    // case - and a percent of FF means that bud is in the case. Clean-room port of BatteryHub
    // (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) src/drivers/sony_inzone.cpp + sony_inzone_protocol.h at
    // 1f964ae1 (after HeadsetControl sony_inzone_buds.hpp and the kinako19 / takamachi66 inzone-buds-battery-tray
    // notes); listed in BatteryHub's README without a hardware-tested mark. Halo has not tested it. The level is the
    // lower of the two buds that are out; with both buds in the case the dongle does not answer, and no status is shown.
    public const ushort BudsPid = 0x0ec2;
    public const string BudsKey = "sony_inzone_buds";
    public static (int Level, int? Left, int? Right, int? Case)? ParseBudsReply(ReadOnlySpan<byte> report, int tid)
    {
        if (report.Length < 20 || report[0] != 2 || report[1] < 18 || report.Length < report[1] + 2) return null;
        var f = report.Slice(2, report[1]);
        if (f[0] != 4 || f[1] != 0xff || f[3] != 0 || f[4] != 0x96 || f[5] != 0xc3 || f[6] >> 4 != 1 || f[7] != 4 || f[8] is not (0x10 or 0xa0)) return null;
        if ((f[9] | f[10] << 8) != tid) return null;
        int sum = 0; foreach (byte value in f[3..^1]) sum += value; if ((sum & 255) != f[^1]) return null;
        var payload = f[11..^1]; if (payload.Length < 6) return null;
        static int? Level(byte raw) => raw <= 100 ? raw : null;
        int? left = Level(payload[1]), right = Level(payload[3]), box = Level(payload[5]);
        int? level = left is { } l && right is { } r ? Math.Min(l, r) : left ?? right;
        return level is { } lowest ? (lowest, left, right, box) : null;
    }
    public static byte[] Init1 => Convert.FromHexString("0100FC0896C321010101007D");
    public static byte[] Init2 => Convert.FromHexString("0100FC0896C341020101009E");
    public static byte[] Query => Convert.FromHexString("0100FC0896C34104010100A0");
    private static readonly byte[] signature = Convert.FromHexString("04FF0B0096C31404");
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly ISonyInzoneSerialTransport serial;
    private readonly Func<double> monotonic;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "sony_inzone";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public SonyInzoneProvider(IHidTransport transport, IClock? clock = null, ISonyInzoneSerialTransport? serial = null, Func<double>? monotonicSeconds = null, bool? nativeWriteErrorsAsNegative = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); this.serial = serial ?? SonyInzoneSerialTransport.FromTransport(transport); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        monotonic = monotonicSeconds ?? (clock is null or SystemClock ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency : () => clock.UnixSeconds);
    }
    public static byte[]? FindFrame(ReadOnlySpan<byte> data)
    { for (int i = 0; i + 14 <= data.Length; i++) { var frame = data.Slice(i, 14); if (frame.StartsWith(signature) && frame[11] is 0 or 1 && frame[12] <= 100) return frame.ToArray(); } return null; }
    public static byte[] MakeQuery(int tid)
    { var body = new byte[] { 0x96, 0xc3, 0x41, 4, 1, (byte)(tid & 255), (byte)((tid >> 8) & 255) }; return new byte[] { 1, 0, 0xfc, 8 }.Concat(body).Append((byte)(body.Sum(b => b) & 255)).ToArray(); }
    public static byte[] MakeHidReport(int tid)
    { var frame = MakeQuery(tid); var report = new byte[64]; report[0] = 2; report[1] = (byte)frame.Length; frame.CopyTo(report, 2); return report; }
    public static (int? Level, bool? Charging)? ParseHidReply(ReadOnlySpan<byte> report, int tid)
    {
        if (report.Length < 16 || report[0] != 2 || report[1] < 14) return null; var frame = report.Slice(2, 14);
        if (!frame.StartsWith(signature) || frame[8] != 0x10 || (frame[9] | frame[10] << 8) != tid) return null;
        int sum = 0; foreach (byte value in frame[4..13]) sum += value; if ((sum & 255) != frame[13]) return null;
        if (frame[12] == 255) return (null, null); if (frame[12] > 100) return null;
        return (frame[12], frame[11] == 0 ? false : frame[11] == 1 ? true : null);
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    { await gate.WaitAsync(token).ConfigureAwait(false); try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; } finally { gate.Release(); } }
    public Task<(int? Level, bool? Charging)?> QueryHidAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Task.FromResult(QueryHid(path, cancellationToken)), cancellationToken);
    private (int? Level, bool? Charging)? QueryHid(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); } catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("  open: " + e.Message); return null; }
            token.ThrowIfCancellationRequested(); try { dev.Write(MakeHidReport(0x0102)); } catch (IOException) when (nativeWriteErrorsAsNegative) { } token.ThrowIfCancellationRequested();
            for (int i = 0; i < 8; i++)
            { token.ThrowIfCancellationRequested(); var report = dev.Read(64, 250); token.ThrowIfCancellationRequested(); if (report.Length == 0) continue; diagnostics.Add("  frame: " + string.Join(" ", report.Take(16).Select(b => b.ToString("x2")))); if (ParseHidReply(report, 0x0102) is { } result) return result; }
            diagnostics.Add("  no battery reply matching the query"); return null;
        }
        catch (Exception e) when (dev is not null && IsIo(e)) { diagnostics.Add("  error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    private (int Level, int? Left, int? Right, int? Case)? QueryBuds(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); } catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("  open: " + e.Message); return null; }
            if (dev.GetReportLengths() is { Output: < 64 } caps) { diagnostics.Add($"  output report {caps.Output} bytes, not 64; not writing"); return null; }
            try { dev.Write(MakeHidReport(0x0102)); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
            double end = monotonic() + 1.5;
            while (true)
            {
                token.ThrowIfCancellationRequested(); int left = (int)Math.Ceiling((end - monotonic()) * 1000); if (left <= 0) break;
                var report = dev.Read(64, left); token.ThrowIfCancellationRequested(); if (report.Length < 15) break;
                if (ParseBudsReply(report, 0x0102) is { } result) return result;
                diagnostics.Add("  frame: " + string.Join(" ", report.Take(22).Select(b => b.ToString("x2"))));
            }
            diagnostics.Add("  no battery reply (both buds in the case, or the dongle is unpaired)"); return null;
        }
        catch (Exception e) when (dev is not null && IsIo(e)) { diagnostics.Add("  error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    private IReadOnlyList<DeviceStatus> PollHid(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>();
        foreach (var d in infos)
        {
            if (!HidPids.TryGetValue(d.ProductId, out string? name) || d.UsagePage != 0xff04 || result.Any(s => s.Key == HidKeys[d.ProductId])) continue;
            diagnostics.Add($"[Sony] pid={d.ProductId:x4} '{name}' iface={d.InterfaceNumber} ff04:{d.Usage:x4}"); var got = QueryHid(d.Path, token); token.ThrowIfCancellationRequested(); if (got is not { } reading) continue;
            result.Add(reading.Level is null ? new(HidKeys[d.ProductId], name, Online: false, Source: Name, Kind: "headset", ChargingKnown: false) : new(HidKeys[d.ProductId], name, reading.Level, reading.Charging ?? false, true, Name, Kind: "headset", ChargingKnown: reading.Charging is not null));
        }
        foreach (var d in infos.Where(d => d.ProductId == BudsPid && d.UsagePage == 0xff04))
        {
            token.ThrowIfCancellationRequested();
            diagnostics.Add($"[Sony] pid={BudsPid:x4} 'Sony INZONE Buds' iface={d.InterfaceNumber} ff04:{d.Usage:x4}");
            if (QueryBuds(d.Path, token) is not { } buds) continue;
            diagnostics.Add($"  left {buds.Left?.ToString() ?? "in case"}, right {buds.Right?.ToString() ?? "in case"}, case {buds.Case?.ToString() ?? "-"}");
            result.Add(new(BudsKey, "Sony INZONE Buds", buds.Level, false, true, Name, Kind: "headset", ChargingKnown: false));
            break;
        }
        return result;
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollSerial(bool allowHeldDiagnostic, CancellationToken token)
    {
        if (!serial.Available) { diagnostics.Add("[Sony] serial transport is unavailable - the INZONE H9 provider is off"); return []; }
        token.ThrowIfCancellationRequested(); var ports = serial.Ports(); token.ThrowIfCancellationRequested();
        foreach (var info in ports)
        {
            if (info.Vid != VendorId || info.Pid is not ushort pid || !Pids.ContainsKey(pid)) continue;
            if (!EnabledPids.Contains(pid) && !allowHeldDiagnostic) { diagnostics.Add($"[Sony] pid={pid:x4}: release hold; not opening"); continue; }
            byte[]? frame = null; ISonyInzoneSerialConnection? port = null;
            try
            {
                try
                {
                    token.ThrowIfCancellationRequested(); port = serial.Open(info.Device, 115200, 200, 1000); token.ThrowIfCancellationRequested();
                    port.Dtr = true; token.ThrowIfCancellationRequested(); port.Rts = true; token.ThrowIfCancellationRequested();
                    await clock.DelayAsync(TimeSpan.FromMilliseconds(500), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                    port.ResetInputBuffer(); token.ThrowIfCancellationRequested(); port.ResetOutputBuffer(); token.ThrowIfCancellationRequested();
                    foreach (var command in new[] { Init1, Init2, Query })
                    { token.ThrowIfCancellationRequested(); port.Write(command); token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(250), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
                    var response = new List<byte>(); double end = monotonic() + .8;
                    while (monotonic() < end)
                    {
                        token.ThrowIfCancellationRequested(); int waiting = port.InWaiting; token.ThrowIfCancellationRequested(); var chunk = port.Read(waiting != 0 ? waiting : 1); token.ThrowIfCancellationRequested();
                        if (chunk.Length != 0) { response.AddRange(chunk); frame = FindFrame(response.ToArray()); if (frame is not null) break; }
                    }
                }
                finally { if (port is not null) port.Dispose(); }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception) { diagnostics.Add($"{info.Device}: {error.Message}"); continue; }
            token.ThrowIfCancellationRequested(); if (frame is not null) return [new(Keys[pid], Pids[pid], frame[12], frame[11] == 1, true, Name, Kind: "headset")];
        }
        return [];
    }
    public Task<IReadOnlyList<DeviceStatus>> PollHidAsync(CancellationToken cancellationToken = default) => Guarded(() => Task.FromResult(PollHid(cancellationToken)), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollSerialAsync(CancellationToken cancellationToken = default) => Guarded(() => PollSerial(false, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(false, cancellationToken), cancellationToken);
    // Explicit independent source-fixture seam for the test which temporarily
    // patches ENABLED_PIDS. No production poll calls it; real COM adapter rejects
    // this entry and ALSO enforces0E53-only activation independently of provider.
    public Task<IReadOnlyList<DeviceStatus>> PollDiagnosticAsync(CancellationToken cancellationToken = default)
    {
        if (serial is SonyInzoneSerialTransport) throw new InvalidOperationException("Held serial diagnostic requires an injected source-fixture backend.");
        return Guarded(() => Poll(true, cancellationToken), cancellationToken);
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(bool diagnostic, CancellationToken token)
    { diagnostics.Clear(); var serialResult = await PollSerial(diagnostic, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); var hidResult = PollHid(token); token.ThrowIfCancellationRequested(); return serialResult.Concat(hidResult).ToArray(); }
}
