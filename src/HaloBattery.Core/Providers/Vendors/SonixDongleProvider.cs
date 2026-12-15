using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// SONiX-style keyboard 2.4 GHz dongles with their own USB ids. Clean-room port (protocol
// reference only, no code copied) of BatteryHub 1.1.4 src/drivers/sonix.cpp (kDongles, QueryLevel,
// QueryDeviceInfo) at commit 1f964ae1, GPL-3.0. BatteryHub marks every id in this table hardware
// untested; most came from device requests whose HID layout matched. Halo has not tested any.
//   collection  FF60:0061, 33-byte input and output reports (report id 0 + 32 bytes)
//   request     00 | 20 01 00 .. 00 <sum>     sum = byte sum of the 31 payload bytes before it (0x21)
//   reply            20 01 00 <level> ...     level in percent; 0 = keyboard off, away or in another mode
// The reply is matched by its echoed first three bytes; the checksum is not checked. The first
// request after idle can be lost while the link wakes, so it is asked once more. No charging state.
// AJAZZ AK820 Pro (0C45:FDFD) only: when 20 01 gives no level, AJAZZ's web driver GET_DEVICE_INFO
// is asked on the same collection, two 24-byte reads (addr 0, then addr 24 marked last):
//   request     00 | AA 10 18 <addr lo> <addr hi> 00 <last> 00 ..
//   reply            55 10 18 <addr lo> <addr hi> .. .. .. <24 data bytes>
// In the 48 joined data bytes: [16] work mode (0..3), [17] level 1..100, [18] charging flag.
// Shared receivers that other Halo readers own (05AC:024F, 0C45:FEFE, 342D:E411) are not listed.
// A silent dongle keeps its last level greyed as asleep. That level belongs to the collection it was
// read from: it is dropped when a successful enumeration lists the dongle at another HID path (another
// receiver in its place) or not at all. A failed enumeration drops nothing.
public sealed class SonixDongleProvider : IDeviceProvider
{
    public sealed record Dongle(ushort VendorId, ushort ProductId, int Interface, string Name);

    public const int ReportLength = 33, ReplyTimeoutMs = 500;
    public const double AsleepKeepSeconds = 1800;
    public const ushort AjazzVendorId = 0x0c45, Ak820ProPid = 0xfdfd;

    /// <summary>BatteryHub's kDongles rows that no other Halo reader claims. Interface -1 = any.</summary>
    public static IReadOnlyList<Dongle> Dongles { get; } =
    [
        new(0x0c45, 0xfdfd, 3, "AJAZZ AK820 Pro"),
        new(0x342d, 0xe479, -1, "EPOMAKER P75"),
        new(0x342d, 0xe489, 2, "EPOMAKER Galaxy100"),
        new(0x342d, 0xe485, -1, "Royal Kludge R75"),
        new(0x342d, 0xe4bc, -1, "Redragon Arlokks K742B"),
        new(0x342d, 0xe4c2, -1, "M1 V5 VIA"),
        new(0x342d, 0xe407, -1, "WEIKAV Lucky65 V2"),
        new(0x388d, 0x0003, -1, "Lofree Flow2"),
        new(0x0db0, 0x0ca0, -1, "MSI FORGE TKL W FRIEREN EDITION"),
        new(0x36b0, 0x30bd, -1, "Essential75"),
        new(0x342d, 0xe51a, -1, "NUT65"),
        new(0x342d, 0xe487, -1, "Royal Kludge keyboard"),
        new(0x342d, 0xe537, -1, "WEIKAV MAX102"),
        new(0x19f5, 0x3245, -1, "NuPhy Air75 V2"),
        new(0x362d, 0xd028, -1, "SKN Qinglong"),
        new(0x362d, 0xd030, -1, "Lemokey keyboard"),
        new(0x362d, 0xd101, -1, "Wireless keyboard"),
        new(0x342d, 0xe49f, -1, "Spade65"),
        new(0x0db0, 0x8a8f, -1, "MSI FORGE GK600 TKL WIRELESS"),
        new(0x373b, 0x111f, -1, "ATK A87 Pro"),
        new(0x55d4, 0x0664, -1, "W-SOFLE"),
        new(0xfffe, 0x003d, -1, "CM81 Zeno"),
        new(0xfffe, 0x0047, -1, "Vortex NS75"),
        new(0x373b, 0x1053, -1, "MAD60"),
        new(0x6d66, 0x8888, -1, "Meletrix Zoom75"),
        new(0x373b, 0x1151, -1, "ATK A98 Pro"),
        new(0x373b, 0x1193, -1, "REKT Hiro 60"),
        new(0x373b, 0x11ff, -1, "ATK YOGO 75 PRO"),
        new(0x6d66, 0x8572, -1, "Meletrix Zoom64"),
        new(0x36b0, 0x3122, -1, "CIDOO QK104 PRO"),
        new(0x342d, 0xe4c5, -1, "M1 V5 VIA"),
        new(0x342d, 0xe471, -1, "EPOMAKER TIDE 75"),
        new(0x19f5, 0x32f5, -1, "NuPhy Halo75 V2"),
        new(0x36b0, 0x3035, -1, "CIDOO QK61"),
        new(0x36b0, 0x3005, -1, "Linky87"),
        new(0x342d, 0xea80, -1, "IO Custom 68"),
        new(0x36b0, 0x2003, -1, "Wireless keyboard"),
        new(0x362d, 0xd107, -1, "JZM5"),
    ];

    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, double When, byte[] Path)> last = new(StringComparer.Ordinal);
    public string Name => "sonix_kb";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public SonixDongleProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static string KeyOf(Dongle d) => $"sonix_kb:{d.VendorId:x4}:{d.ProductId:x4}";

    public static byte[] LevelRequest() { var r = new byte[ReportLength]; r[1] = 0x20; r[2] = 0x01; r[32] = 0x21; return r; }

    public static byte[] InfoRequest(int address, bool lastPacket)
    {
        var r = new byte[ReportLength]; r[1] = 0xaa; r[2] = 0x10; r[3] = 24; r[4] = (byte)(address & 0xff); r[5] = (byte)(address >> 8); r[7] = lastPacket ? (byte)1 : (byte)0;
        return r;
    }

    private static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> report) => report.Length == ReportLength && report[0] == 0 ? report[1..] : report;

    /// <summary>The level byte of a 20 01 reply (0..255 as sent), or null for another report.</summary>
    public static int? ParseLevel(ReadOnlySpan<byte> report)
    {
        var r = Payload(report);
        return r.Length >= 4 && r[0] == 0x20 && r[1] == 0x01 && r[2] == 0x00 ? r[3] : null;
    }

    /// <summary>The 24 data bytes of a GET_DEVICE_INFO reply for that address, or null.</summary>
    public static byte[]? ParseInfo(ReadOnlySpan<byte> report, int address)
    {
        var r = Payload(report);
        return r.Length >= 32 && r[0] == 0x55 && r[1] == 0x10 && r[2] == 24 && r[3] == (byte)(address & 0xff) && r[4] == (byte)(address >> 8) ? r[8..32].ToArray() : null;
    }

    /// <summary>Level and charging from the 48 joined data bytes, or null when implausible.</summary>
    public static (int Level, bool Charging)? DecodeInfo(ReadOnlySpan<byte> info) =>
        info.Length >= 19 && info[16] <= 3 && info[17] is >= 1 and <= 100 ? (info[17], info[18] != 0) : null;

    public bool Matches(Dongle dongle, HidDeviceInfo d, CancellationToken token = default) =>
        d.VendorId == dongle.VendorId && d.ProductId == dongle.ProductId && (dongle.Interface < 0 || d.InterfaceNumber == dongle.Interface)
        && d.UsagePage == 0xff60 && d.Usage == 0x61
        && BatteryHubHid.Fits(caps, d, HidReportField.Output, ReportLength, token)
        && BatteryHubHid.Fits(caps, d, HidReportField.Input, ReportLength, token);

    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = new Dictionary<string, (int, double, byte[])>(last, StringComparer.Ordinal);
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { last.Clear(); foreach (var pair in before) last[pair.Key] = pair.Value; throw; }
        finally { gate.Release(); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => Poll(cancellationToken), cancellationToken);

    // Writes one request and reads until a matching reply or the deadline. Null = silent.
    private byte[]? Ask(IHidDevice device, byte[] request, Func<byte[], bool> accept, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (BatteryHubHid.Write(device, request, nativeWriteErrorsAsNegative) < 0) { diagnostics.Add("  write refused"); return null; }
        double deadline = monotonic() + ReplyTimeoutMs / 1000.0;
        for (int reads = 0; reads < 32; reads++)
        {
            int left = (int)Math.Ceiling((deadline - monotonic()) * 1000);
            if (left <= 0) break;
            token.ThrowIfCancellationRequested(); var reply = device.Read(ReportLength, Math.Min(left, ReplyTimeoutMs)); token.ThrowIfCancellationRequested();
            if (reply.Length == 0) continue;
            if (accept(reply)) return reply;
            diagnostics.Add("  other report: " + VendorHid.Hex(reply, 8));
        }
        return null;
    }

    private (int Level, bool? Charging)? Query(Dongle dongle, byte[] path, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            int? level = null;
            for (int attempt = 0; attempt < 2 && level is null; attempt++)
                if (Ask(device, LevelRequest(), r => ParseLevel(r) is not null, token) is { } reply) level = ParseLevel(reply);
            diagnostics.Add(level is null ? "  no 20 01 reply" : $"  20 01 -> {level}");
            if (level is >= 1 and <= 100) return (level.Value, null);
            if (dongle.VendorId == AjazzVendorId && dongle.ProductId == Ak820ProPid)
            {
                var first = Ask(device, InfoRequest(0, false), r => ParseInfo(r, 0) is not null, token);
                var second = first is null ? null : Ask(device, InfoRequest(24, true), r => ParseInfo(r, 24) is not null, token);
                if (first is not null && second is not null && DecodeInfo([.. ParseInfo(first, 0)!, .. ParseInfo(second, 24)!]) is { } info)
                {
                    diagnostics.Add($"  device info -> {info.Level}% charging={info.Charging}");
                    return (info.Level, info.Charging);
                }
            }
            return null;   // silent, or level 0: keyboard off, out of range or not in 2.4 GHz mode
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested();
        var output = new List<DeviceStatus>(); var byVendor = new Dictionary<ushort, IReadOnlyList<HidDeviceInfo>?>();
        foreach (var dongle in Dongles)
        {
            if (!byVendor.TryGetValue(dongle.VendorId, out var infos))
            {
                try { infos = transport.Enumerate(dongle.VendorId); }
                catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add($"enumerate {dongle.VendorId:x4}: " + e.Message); infos = null; }
                token.ThrowIfCancellationRequested(); byVendor[dongle.VendorId] = infos;
            }
            if (infos is null) continue;   // enumeration failed: nothing is known, so nothing is forgotten
            string key = KeyOf(dongle);
            var mine = infos.Where(d => Matches(dongle, d, token)).GroupBy(d => Convert.ToHexString(d.Path)).Select(g => g.First()).ToArray();
            if (mine.Length == 0) { last.Remove(key); continue; }
            if (last.TryGetValue(key, out var held) && !mine.Any(d => held.Path.AsSpan().SequenceEqual(d.Path)))
            {
                last.Remove(key); diagnostics.Add($"[SONiX] {dongle.VendorId:x4}:{dongle.ProductId:x4} at another path: held level dropped");
            }
            (int Level, bool? Charging)? got = null; byte[]? answered = null;
            foreach (var d in mine)
            {
                diagnostics.Add($"[SONiX] {dongle.VendorId:x4}:{dongle.ProductId:x4} iface={d.InterfaceNumber}");
                got = Query(dongle, d.Path, token); token.ThrowIfCancellationRequested();
                if (got is not null) { answered = d.Path; break; }
            }
            if (got is { } reading)
            {
                last[key] = (reading.Level, monotonic(), answered!.ToArray());
                output.Add(new(key, dongle.Name, reading.Level, reading.Charging ?? false, true, Name, Kind: "keyboard", Via: "2.4 GHz receiver",
                    ChargingKnown: reading.Charging is not null));
            }
            else if (last.TryGetValue(key, out var old) && monotonic() - old.When <= AsleepKeepSeconds)
                output.Add(new(key, dongle.Name, old.Level, false, false, Name, Kind: "keyboard", Via: "2.4 GHz receiver", WakeOnInput: true, ChargingKnown: false, Asleep: true));
            else last.Remove(key);
        }
        return output;
    }
}
