using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/endorfy.py: ENDORFY Viro Wireless headset on its 2.4 GHz dongle 3738:0072.
// The dongle exposes the stock Airoha layout: one vendor collection ff13:0001 with 62-byte
// input and output reports (report 06 out, report 07 in). A read-only RACE request asks for
// the battery:
//   write  06 07 80 05 5A 03 00 D6 0C 00 ...
//   read   07 <valid> 80 ... 05 5D 05 00 D6 0C 00 00 <percent> ...
// Byte 1 is how many bytes from byte 3 are valid, so only that window is searched; the newest
// matching battery frame wins. No charging flag in the reply.
// Source: BatteryHub 1.1.2 src/drivers/endorfy.cpp (the same Airoha RACE query as the AKG N9,
// Audeze Maxwell and Skullcandy dongles). Untried on hardware here.
public sealed class EndorfyProvider : IDeviceProvider
{
    public const ushort VendorId = 0x3738, ProductId = 0x0072, UsagePage = 0xff13, Usage = 0x0001;
    public const int ReportLength = 62;
    public const byte ReportId = 0x07;
    public const double TimeoutSeconds = 0.6, ReadGapSeconds = 0.015;
    public const string Key = "endorfy:viro", ModelName = "ENDORFY Viro Wireless";
    private static readonly byte[] BatteryMark = [0x05, 0x5D, 0x05, 0x00, 0xD6, 0x0C, 0x00];
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly IHyperXSessionFactory sessions;
    private readonly Func<HidDeviceInfo, HidReportLengths?> declaredLengths;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "endorfy";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <param name="declaredLengths">The enumeration's report lengths; hidapi 0.15 on Windows leaves them
    /// out, so by default they are unknown and not checked, as in Python.</param>
    /// <param name="monotonicSeconds">The reply deadline's clock (default: a stopwatch, or the injected test clock).</param>
    public EndorfyProvider(IHidTransport transport, IClock? clock = null, Func<HidDeviceInfo, HidReportLengths?>? declaredLengths = null,
        Func<double>? monotonicSeconds = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); sessions = AuroraHidBackend.Sessions(transport); this.declaredLengths = declaredLengths ?? (_ => null); }

    public static byte[] MakeRequest()
    { var request = new byte[ReportLength]; new byte[] { 0x06, 0x07, 0x80, 0x05, 0x5A, 0x03, 0x00, 0xD6, 0x0C, 0x00 }.CopyTo(request, 0); return request; }
    /// <summary>The newest valid battery level in a report 07 buffer, or null.</summary>
    public static int? FindLevel(ReadOnlySpan<byte> b)
    {
        if (b.Length < 4 || b[0] != ReportId) return null;
        int end = Math.Min(b.Length, 3 + b[1]);
        int? level = null;
        for (int i = 3; i < Math.Max(3, end - 8); i++)
        {
            if (!b.Slice(i, Math.Min(7, b.Length - i)).SequenceEqual(BatteryMark)) continue;
            if (b[i + 8] <= 100) level = b[i + 8];
        }
        return level;
    }
    private static bool Is(int? value) => (value is int n && n != 0 ? n : ReportLength) == ReportLength;
    /// <summary>The interface number is not pinned: BatteryHub matches by page, usage and 62-byte
    /// reports, which is what the stock Airoha dongle exposes; lengths are checked only when known.</summary>
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos) =>
        infos.FirstOrDefault(d => d.ProductId == ProductId && d.UsagePage == UsagePage && d.Usage == Usage && Is(declaredLengths(d)?.Input) && Is(declaredLengths(d)?.Output));
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or InvalidOperationException;
    private static string Hex(ReadOnlySpan<byte> data, int limit) => string.Join(" ", data[..Math.Min(limit, data.Length)].ToArray().Select(b => b.ToString("x2")));

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await Poll(cancellationToken).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private async Task<int?> Query(byte[] path, CancellationToken token)
    {
        IHyperXSession dev;
        try { dev = sessions.Open(path); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            try { dev.Write(MakeRequest()); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  write: " + e.Message); return null; }
            double deadline = monotonic() + TimeoutSeconds;
            bool readError = false; byte[]? logged = null;
            while (monotonic() < deadline)
            {
                await clock.DelayAsync(TimeSpan.FromSeconds(ReadGapSeconds), token).ConfigureAwait(false);
                byte[] report;
                try { report = dev.GetInputReport(ReportId, ReportLength); }
                catch (Exception e) when (IsIo(e))
                {
                    // the reply may not be ready yet; keep asking until the deadline
                    if (!readError) diagnostics.Add("  read: " + e.Message);
                    readError = true; continue;
                }
                if (report.Length == 0) continue;
                if (logged is null || !report.AsSpan().SequenceEqual(logged))
                { logged = report; diagnostics.Add("  report: " + Hex(report, 12)); }   // one line per distinct report
                if (FindLevel(report) is int level) return level;
            }
            diagnostics.Add("  no battery frame");
            return null;
        }
        finally { try { dev.Dispose(); } catch { } }
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested();
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        if (Pick(infos) is not { } d) return [];
        diagnostics.Add($"[ENDORFY] pid={ProductId:x4} iface={d.InterfaceNumber}");
        if (await Query(d.Path, token).ConfigureAwait(false) is not int level) return [];
        return [new(Key, ModelName, level, false, true, Name, Kind: "headset", ChargingKnown: false)];
    }
}
