using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Port of providers/logitech_g321.py (#654, PR #717): Logitech G321 LIGHTSPEED
// headset over its 2.4 GHz receiver (046D:0B39). The battery lives on the vendor
// collection FF00:0212 on interface 3 (MI_03 & COL02): feature report 24 2B 00
// (zero-padded to the report length) in, input report 27 2B 00 0B A1..A6 V1..V4 PP
// out, PP = percent at index 14. Protocol from G321 Studio (LightspeedConnection.cs,
// MIT) and the BatteryHub-family Rust reader (logitech_g321.rs), hardware-tested
// there and confirmed by #654's owner. Nothing is sent to FF0B:0101 and no setting
// is changed: one feature report and one read. The reply has no charging flag.
// Report lengths come from Windows' read-only caps (hidlist.report_length); this
// enumeration has no hidapi length fields, so unknown is never treated as zero.
public sealed class LogitechG321Provider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null) : IDeviceProvider
{
    public const ushort VendorId = 0x046D, ProductId = 0x0B39, Page = 0xFF00, UsageId = 0x0212;
    public const int Interface = 3, FeatureLength = 67, PercentAt = 14, ReadTimeoutMs = 800;
    public const double AsleepKeepSeconds = 300; // as in the other receiver providers
    public const string DeviceName = "Logitech G321 LIGHTSPEED";
    public const string Key = "logitech_g321:0b39";
    public static readonly byte[] Request = [0x24, 0x2B, 0x00];
    public static readonly byte[] ReplyHeader = [0x27, 0x2B, 0x00, 0x0B];
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly IGenericHidReportCaps reportCaps = caps ?? new GenericWindowsReportCaps();
    private readonly Dictionary<string, HidReportLengths> capsCache = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? last;

    public string Name => "logitech_g321";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <summary>Battery percent from an input report, or null when it is not one.</summary>
    public static int? ParseReply(ReadOnlySpan<byte> report)
    {
        if (report.Length <= PercentAt || !report[..ReplyHeader.Length].SequenceEqual(ReplyHeader)) return null;
        return report[PercentAt] <= 100 ? report[PercentAt] : null;
    }

    /// <summary>The reply's first 16 bytes for diagnostics, with the headset's peer
    /// address (bytes 4..9) masked (PR #717 review).</summary>
    public static string Masked(ReadOnlySpan<byte> report)
    {
        var shown = report[..Math.Min(16, report.Length)].ToArray().Select(value => value.ToString("x2")).ToArray();
        for (int index = 4; index < Math.Min(10, shown.Length); index++) shown[index] = "xx";
        return string.Join(" ", shown);
    }

    // hidlist.report_length: a known answer is kept for good, an unknown one is asked again.
    private HidReportLengths? Lengths(byte[] path)
    {
        string key = Convert.ToHexString(path);
        if (capsCache.TryGetValue(key, out var cached)) return cached;
        HidReportLengths? lengths;
        try { lengths = reportCaps.Get(path); }
        catch (Exception error) when (error is not OperationCanceledException) { lengths = null; }
        if (lengths is not null) capsCache[key] = lengths;
        return lengths;
    }
    private static int? Known(int? length) => length is > 0 ? length : null;
    private int? InputLength(byte[] path) => Known(Lengths(path)?.Input);

    // True only when Windows reported an input length too small for a reply (#654
    // test 1: an unreported length is unknown, not zero).
    private bool TooShort(HidDeviceInfo info) => InputLength(info.Path) is { } length && length <= PercentAt;

    /// <summary>The FF00:0212 collection on interface 3, with room for the reply.</summary>
    public IReadOnlyList<HidDeviceInfo> Candidates(IEnumerable<HidDeviceInfo> infos) =>
        infos.Where(info => info.ProductId == ProductId && info.InterfaceNumber == Interface &&
            info.UsagePage == Page && info.Usage == UsageId && !TooShort(info)).ToArray();

    private int FeatureLengthFor(HidDeviceInfo info) =>
        Known(Lengths(info.Path)?.Feature) is { } declared && declared >= Request.Length ? declared : FeatureLength;

    private int? Read(HidDeviceInfo info, CancellationToken token)
    {
        var device = transport.OpenPath(info.Path);
        try
        {
            try { device.SetNonBlocking(true); } catch (Exception error) when (error is not OperationCanceledException) { }
            var request = new byte[FeatureLengthFor(info)];
            Request.CopyTo(request, 0);
            if (device.SendFeatureReport(request) < request.Length)
            {
                diagnostics.Add("  the receiver refused the feature report");
                return null;
            }
            // a read buffer, not a gate: unknown means the 64-byte default
            int readLength = Math.Max(64, InputLength(info.Path) ?? 64);
            double end = clock.UnixSeconds + ReadTimeoutMs / 1000.0;
            while (clock.UnixSeconds < end)
            {
                token.ThrowIfCancellationRequested();
                var report = device.Read(readLength, 50);
                if (report.Length == 0) continue;
                if (ParseReply(report) is { } level)
                {
                    diagnostics.Add("  " + Masked(report));
                    return level;
                }
            }
            return null;
        }
        finally
        {
            try { device.Dispose(); } catch (Exception error) when (error is not OperationCanceledException) { }
        }
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return Poll(cancellationToken); }
        finally { pollGate.Release(); }
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear();
        token.ThrowIfCancellationRequested();
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception error) when (error is not OperationCanceledException) { return []; }
        var found = Candidates(infos);
        if (found.Count == 0)
        {
            var seen = infos.Where(info => info.ProductId == ProductId).ToArray();
            if (seen.Length > 0) // say why, instead of a silent empty poll
                diagnostics.Add($"[G321] pid={ProductId:x4} present but no ff00:0212 collection on interface {Interface}: " +
                    string.Join(", ", seen.Select(info => $"if={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4} in={(InputLength(info.Path) is { } input ? input.ToString() : "None")}")));
            return [];
        }
        diagnostics.Add($"[G321] pid={ProductId:x4} ff00:0212 iface={Interface}");
        foreach (var info in found)
        {
            int? level;
            try { level = Read(info, token); }
            catch (Exception error) when (error is IOException or ArgumentException)
            {
                diagnostics.Add("  read error: " + error.Message);
                continue;
            }
            if (level is not { } value)
            {
                diagnostics.Add("  no reply (headset off or out of range)");
                continue;
            }
            last = (value, clock.UnixSeconds);
            diagnostics.Add($"  -> {value}%");
            return [new(Key, DeviceName, value, false, true, Name, Kind: "headset", ChargingKnown: false)];
        }
        int? kept = last is { } previous && clock.UnixSeconds - previous.When < AsleepKeepSeconds ? previous.Level : null;
        return [new(Key, DeviceName, kept, false, false, Name, Kind: "headset", ChargingKnown: false)];
    }
}
