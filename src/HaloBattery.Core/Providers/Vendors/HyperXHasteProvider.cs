using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/hyperx_haste.py: HyperX Pulsefire Haste Wireless (original), 2.4 GHz receiver
// 03F0:028E and USB cable 03F0:048E. Not the Haste 2 protocol (hyperx_ngenuity): the original
// mouse answers NGENUITY2's unnumbered 64-byte vendor reports on ff00:0001, interface 2:
//   write  00 51 <zeroes>                 report id 0, GET_BATTERY
//   read   51 00 00 03 <percent> <state>  state 0 discharging, 1 charging, 2 charged on the cable
// Level 0 or 0xFF means "unavailable" (wired mode, gauge not ready) and is shown as an unknown
// level, not 0 %. Only the read-only GET_BATTERY opcode is sent.
// Source: BatteryHub 1.1.2 src/drivers/hyperx.cpp (HasteOriginal), from
// OpenMouse-Project/mouse-protocol and open-pulsefire-haste. Unverified in this app.
public sealed class HyperXHasteProvider : IDeviceProvider
{
    public const ushort VendorId = 0x03f0, ReceiverPid = 0x028e, CablePid = 0x048e, UsagePage = 0xff00, Usage = 0x0001;
    public const int Interface = 2, ReportLength = 65;   // report id byte + 64-byte payload
    public const double TimeoutSeconds = 0.8;
    /// <summary>How long a silent mouse keeps its last level, greyed out (Python's ASLEEP_KEEP, which
    /// it defines but never applies: it kept the reading forever).</summary>
    public const double AsleepKeepSeconds = 300;
    public const string Key = "hyperx:haste", ModelName = "HyperX Pulsefire Haste Wireless";
    private const int ReadTimeoutMs = 100;
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IHyperXSessionFactory sessions;
    private readonly Func<HidDeviceInfo, HidReportLengths?> declaredLengths;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? last;
    public string Name => "hyperx_haste";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <param name="declaredLengths">The enumeration's report lengths; hidapi 0.15 on Windows leaves them
    /// out, so by default they are unknown and not checked, as in Python.</param>
    /// <param name="monotonicSeconds">The reply deadline's clock (default: a stopwatch, or the injected test clock).</param>
    public HyperXHasteProvider(IHidTransport transport, IClock? clock = null, Func<HidDeviceInfo, HidReportLengths?>? declaredLengths = null,
        Func<double>? monotonicSeconds = null)
    { this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); sessions = AuroraHidBackend.Sessions(transport); this.declaredLengths = declaredLengths ?? (_ => null); }

    public static byte[] MakeRequest() { var request = new byte[ReportLength]; request[1] = 0x51; return request; }
    /// <summary>Level (null when unavailable) and charging state from a 0x51 reply.</summary>
    public static (int? Level, bool Charging)? ParseReply(ReadOnlySpan<byte> r)
    {
        if (r.Length < 6 || r[0] != 0x51) return null;
        bool charging = r[5] is 1 or 2;
        return r[4] is >= 1 and <= 100 ? (r[4], charging) : (null, charging);
    }
    /// <summary>Every matching collection, the cable first: a receiver left plugged in may stop
    /// answering once the mouse is on its cable (review on #686). A report length of 0 or a
    /// missing one is unknown, not short.</summary>
    public IReadOnlyList<HidDeviceInfo> Picks(IReadOnlyList<HidDeviceInfo> infos) =>
        infos.Where(d => d.ProductId is ReceiverPid or CablePid && d.InterfaceNumber == Interface && d.UsagePage == UsagePage && d.Usage == Usage
                && !(declaredLengths(d)?.Output is int length && length != 0 && length < ReportLength))
            .OrderBy(d => d.ProductId != CablePid).ToArray();
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or InvalidOperationException;
    private static string Hex(ReadOnlySpan<byte> data, int limit) => string.Join(" ", data[..Math.Min(limit, data.Length)].ToArray().Select(b => b.ToString("x2")));

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return Poll(cancellationToken); }
        finally { gate.Release(); }
    }

    private (int? Level, bool Charging)? Query(byte[] path, CancellationToken token)
    {
        IHyperXSession dev;
        try { dev = sessions.Open(path); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            try { dev.Write(MakeRequest()); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  write: " + e.Message); return null; }
            double deadline = monotonic() + TimeoutSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested();
                byte[] report;
                try { report = dev.Read(ReportLength, ReadTimeoutMs); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("  read: " + e.Message); return null; }
                if (report.Length == 0) continue;
                if (ParseReply(report) is { } got) { diagnostics.Add("  0x51 reply: " + Hex(report, 8)); return got; }
            }
            diagnostics.Add("  no 0x51 reply");
            return null;
        }
        finally { try { dev.Dispose(); } catch { } }
    }
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested();
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        var picks = Picks(infos);
        if (picks.Count == 0) return [];
        (int? Level, bool Charging)? got = null;
        foreach (var d in picks)   // one key for both: the first transport that answers
        {
            token.ThrowIfCancellationRequested();
            diagnostics.Add($"[HyperX Haste] pid={d.ProductId:x4} iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            got = Query(d.Path, token);
            if (got is not null) break;
        }
        if (got is not { } reading)
        {
            // A mouse that stopped answering is asleep or off, not on a charger: the kept reading
            // drops its charging flag (a pulled cable must not show charging), and only for
            // AsleepKeepSeconds (PR #1 review).
            if (last is { } cached && monotonic() - cached.When <= AsleepKeepSeconds)
                return [new(Key, ModelName, cached.Level, false, false, Name, Kind: "mouse", WakeOnInput: true, ChargingKnown: false, Asleep: true)];
            last = null;
            return [];
        }
        if (reading.Level is not int level)
        {
            diagnostics.Add("  the gauge reports no percentage (wired mode?)");
            return [new(Key, ModelName, null, reading.Charging, true, Name, Kind: "mouse", ChargingKnown: true)];
        }
        last = (level, monotonic());
        return [new(Key, ModelName, level, reading.Charging, true, Name, Kind: "mouse", ChargingKnown: true)];
    }
}
