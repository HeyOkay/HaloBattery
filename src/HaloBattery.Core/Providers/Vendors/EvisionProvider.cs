using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/evision.py: Evision-family 2.4 GHz receivers (Redragon, AJAZZ and Akko). Two
// exchanges share the FF1C:0092 vendor collection:
// * the ATK/Evision "seq" frame (Redragon K1NG M999, AJAZZ AK992): report 04, little-endian
//   request id, command 1A, flag (02 on the M999, 00 on the AK992); the reply echoes the id,
//   04 <id lo> <id hi> 1A 02 00 00 00 <percent> <state>, state 0 on battery, 1/2 charging;
// * the "checksum" frame (Akko V9 Dash Pro / Dash V9 Ultra): the request id is replaced by a
//   16-bit sum of bytes 3..end and the status request carries 03 00 00 55.
// Only the read-only status request is sent. Sources: BatteryHub 1.1.2
// src/drivers/redragon_evision.cpp (M999, USB capture of the vendor software), ajazz_ak992.cpp
// and akko.cpp (checksum variant, verified by its author). Untried in this app.
// ENDORFY Celeris 1800 keyboard receiver 3738:00BB: the same seq frame (flag 00) on its 64-byte
// FF1C:0092 collection, per BatteryHub 1.1.4 src/drivers/endorfy.cpp at 1f964ae1 (GPL-3.0,
// clean-room port, protocol reference only); untested there and in Halo.
public sealed class EvisionProvider : IDeviceProvider
{
    public const ushort UsagePage = 0xff1c, Usage = 0x0092;
    public const byte ReportId = 0x04, CommandStatus = 0x1a;
    public const int ReadMs = 100;
    public const double TimeoutSeconds = 1.0, AsleepKeepSeconds = 300;
    public sealed record Model(string Name, string Kind, bool Checksum, byte Flag, int Length, int? Interface, string Key);
    /// <summary>(vid, pid) -> model, in Python's MODELS order.</summary>
    public static IReadOnlyList<KeyValuePair<(ushort Vid, ushort Pid), Model>> Models { get; } =
    [
        new((0x320f, 0x226f), new("Redragon wireless mouse", "mouse", false, 0x02, 32, null, "evision:320f:226f")),
        new((0x320f, 0x50c3), new("AJAZZ AK992", "keyboard", false, 0x00, 64, 1, "evision:320f:50c3")),
        new((0x38ee, 0x000c), new("Akko V9 Dash Pro", "mouse", true, 0x00, 64, null, "akko:38ee:000c")),
        new((0x38ee, 0x000f), new("Akko Dash V9 Ultra", "mouse", true, 0x00, 64, null, "akko:38ee:000f")),
        new((0x3738, 0x00bb), new("ENDORFY Celeris 1800", "keyboard", false, 0x00, 64, null, "evision:3738:00bb")),
    ];
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly IHyperXSessionFactory sessions;
    private readonly Func<HidDeviceInfo, HidReportLengths?> declaredLengths;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, bool Charging, double When)> last = new(StringComparer.Ordinal);
    private int sequence;
    public string Name => "evision";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <param name="declaredLengths">The enumeration's report lengths; hidapi 0.15 on Windows leaves them
    /// out, so by default they are unknown and not checked, as in Python.</param>
    /// <param name="monotonicSeconds">The reply deadline's clock (default: a stopwatch, or the injected test clock).</param>
    public EvisionProvider(IHidTransport transport, IClock? clock = null, Func<HidDeviceInfo, HidReportLengths?>? declaredLengths = null,
        Func<double>? monotonicSeconds = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); sessions = AuroraHidBackend.Sessions(transport); this.declaredLengths = declaredLengths ?? (_ => null); }

    public static byte[] SeqRequest(int sequence, byte flag = 0x00, int length = 64)
    {
        var frame = new byte[length];
        frame[0] = ReportId; frame[1] = (byte)(sequence & 0xff); frame[2] = (byte)((sequence >> 8) & 0xff); frame[3] = CommandStatus; frame[4] = flag;
        return frame;
    }
    /// <summary>Akko's status ask: type 1A, payload 03 00 00 55, checksum in bytes 1-2.</summary>
    public static byte[] SumRequest(int length = 64)
    {
        var frame = new byte[length];
        frame[0] = ReportId; frame[3] = CommandStatus; frame[4] = 0x03; frame[7] = 0x55;
        int total = 0; for (int i = 3; i < length; i++) total += frame[i]; total &= 0xffff;
        frame[1] = (byte)(total & 0xff); frame[2] = (byte)((total >> 8) & 0xff);
        return frame;
    }
    public static (int Level, bool Charging)? ParseSeq(ReadOnlySpan<byte> r, int sequence)
    {
        if (r.Length < 10 || r[0] != ReportId || r[1] != (sequence & 0xff) || r[2] != ((sequence >> 8) & 0xff) || r[3] != CommandStatus || r[5] != 0 || r[6] != 0) return null;
        if (r[8] > 100 || r[9] > 2) return null;
        return (r[8], r[9] is 1 or 2);
    }
    public static (int Level, bool Charging)? ParseSum(ReadOnlySpan<byte> r)
    {
        if (r.Length < 10 || r[0] != ReportId || r[3] != CommandStatus) return null;
        return r[8] > 100 ? null : (r[8], r[9] != 0);
    }
    private static bool AtLeast(int? value, int need) => (value is int n && n != 0 ? n : need) >= need;
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, ushort vid, ushort pid, Model model) =>
        infos.FirstOrDefault(d => d.VendorId == vid && d.ProductId == pid && d.UsagePage == UsagePage && d.Usage == Usage
            && (model.Interface is not int iface || d.InterfaceNumber == iface)
            && AtLeast(declaredLengths(d)?.Input, model.Length) && AtLeast(declaredLengths(d)?.Output, model.Length));
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or InvalidOperationException;
    private static string Hex(ReadOnlySpan<byte> data, int limit) => string.Join(" ", data[..Math.Min(limit, data.Length)].ToArray().Select(b => b.ToString("x2")));

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return Poll(cancellationToken); }
        finally { gate.Release(); }
    }

    private (int Level, bool Charging)? Read(byte[] path, Model model, CancellationToken token)
    {
        IHyperXSession dev;
        try { dev = sessions.Open(path); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            byte[] request; Func<byte[], (int Level, bool Charging)?> parse;
            if (!model.Checksum)
            {
                sequence = sequence % 0xffff + 1;
                int current = sequence;
                request = SeqRequest(current, model.Flag, model.Length);
                parse = report => ParseSeq(report, current);
            }
            else { request = SumRequest(model.Length); parse = report => ParseSum(report); }
            try { dev.Write(request); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  write: " + e.Message); return null; }
            double deadline = monotonic() + TimeoutSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested();
                byte[] report;
                try { report = dev.Read(model.Length, ReadMs); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("  read: " + e.Message); return null; }
                if (report.Length == 0) continue;
                if (parse(report) is { } got)
                {
                    diagnostics.Add($"  status: {Hex(report, 10)} -> {got.Level}%, charging={(got.Charging ? "True" : "False")}");
                    return got;
                }
                diagnostics.Add("  unrelated report: " + Hex(report, 10));
            }
            diagnostics.Add("  no status reply (asleep, off or busy)");
            return null;
        }
        finally { try { dev.Dispose(); } catch { } }
    }
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested();
        var infos = new List<HidDeviceInfo>();
        try { infos.AddRange(transport.Enumerate(0x320f)); infos.AddRange(transport.Enumerate(0x38ee)); infos.AddRange(transport.Enumerate(0x3738)); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        var output = new List<DeviceStatus>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (ids, model) in Models)
        {
            token.ThrowIfCancellationRequested();
            if (Pick(infos, ids.Vid, ids.Pid, model) is not { } d) continue;
            seen.Add(model.Key);
            diagnostics.Add($"[Evision] vid={ids.Vid:x4} pid={ids.Pid:x4} '{model.Name}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            if (Read(d.Path, model, token) is not { } got)
            {
                if (last.TryGetValue(model.Key, out var cached) && clock.UnixSeconds - cached.When < AsleepKeepSeconds)
                    output.Add(new(model.Key, model.Name, cached.Level, cached.Charging, false, Name, Kind: model.Kind));
                continue;
            }
            last[model.Key] = (got.Level, got.Charging, clock.UnixSeconds);
            output.Add(new(model.Key, model.Name, got.Level, got.Charging, true, Name, Kind: model.Kind));
        }
        foreach (string key in last.Keys.ToArray())
            if (!seen.Contains(key) && clock.UnixSeconds - last[key].When >= AsleepKeepSeconds) last.Remove(key);
        return output;
    }
}
