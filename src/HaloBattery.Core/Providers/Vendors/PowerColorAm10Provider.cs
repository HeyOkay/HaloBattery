using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// The PowerColor ALPHYN AM10 mouse on its 2DBF:5036 2.4 GHz receiver ("PowerColor MD10 Wireless
// Receiver", #792). Protocol facts from two USB captures the #792 reporter made of PowerColor's own
// Keystone app reading the battery; no third-party code. Read-only: the one status request below
// (c0 0a, zero-filled) is the only report ever sent, as an output report on the vendor collection
// FF00:0001 of interface 2 (64-byte reports, no report ids); Keystone's other commands (c0 83, c0 82,
// c0 81, c0 06, c0 02, c0 04, c0 15) are never sent, and no other collection is opened.
public sealed class PowerColorAm10Provider : IDeviceProvider
{
    public const ushort VendorId = 0x2dbf, ProductId = 0x5036;
    public const ushort UsagePage = 0xff00, Usage = 0x0001;
    public const int InterfaceNumber = 2;
    /// <summary>The 64-byte output report plus hidapi's leading report-id byte (0: no report ids).</summary>
    public const int OutputLength = 65, InputLength = 64;
    public const byte Marker = 0xc0, BatteryCommand = 0x0a, BatteryPayload = 0x09;
    /// <summary>The reply carries the voltage at bytes 8-9, so a battery frame is at least 10 bytes.</summary>
    public const int MinReplyLength = 10;
    /// <summary>Stale input is drained with at most this many short reads before the request.</summary>
    public const int DrainReads = 4, DrainTimeoutMilliseconds = 10;
    /// <summary>After the request: short reads until the battery frame arrives or about a second passes.</summary>
    public const int ReplyReads = 10, ReplyTimeoutMilliseconds = 100, ReplyWaitMilliseconds = 1000;
    public const double AsleepKeepSeconds = 300;
    public const string Key = "powercolor_am10:5036", DeviceName = "PowerColor ALPHYN AM10", Via = "2.4 GHz receiver";

    /// <summary>The decoded battery frame: [5] level, [6] charging (0 no, 1 yes), [8..9] little-endian,
    /// probably battery millivolts (4146 at 100 % on battery, 4061 at 100 % charging).</summary>
    public readonly record struct Status(byte Level, byte Charging, int Voltage);

    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    // The last level, when it was read, and the receiver collection it came from (#861 review).
    private (int Level, double When, byte[] Path)? last;
    public string Name => "powercolor_am10";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <param name="monotonicSeconds">The reply wait and the asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public PowerColorAm10Provider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock);
        this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    /// <summary>Keystone's battery request: report id 0 (hidapi's prefix), then c0 0a and 62 zero bytes.</summary>
    public static byte[] MakeRequest()
    {
        var request = new byte[OutputLength];
        request[1] = Marker; request[2] = BatteryCommand;
        return request;
    }

    /// <summary>True for the battery frame: c0 0a 09, long enough for the voltage bytes.</summary>
    public static bool IsBatteryFrame(ReadOnlySpan<byte> reply) =>
        reply.Length >= MinReplyLength && reply[0] == Marker && reply[1] == BatteryCommand && reply[2] == BatteryPayload;

    public static Status? Decode(ReadOnlySpan<byte> reply) =>
        IsBatteryFrame(reply) ? new(reply[5], reply[6], reply[8] | reply[9] << 8) : null;

    private int? OutputReportLength(HidDeviceInfo d) =>
        caps is null ? null : HidReportLengthLookup.For(caps).ReportLength(d.Path, HidReportField.Output);

    /// <summary>The battery collection: FF00:0001 on interface 2 with a 65-byte output report (a length
    /// Windows could not tell is tried).</summary>
    public IReadOnlyList<HidDeviceInfo> Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token = default) =>
        infos.Where(d => d.VendorId == VendorId && d.ProductId == ProductId && d.UsagePage == UsagePage && d.Usage == Usage
            && d.InterfaceNumber == InterfaceNumber && OutputFits(d, token)).ToArray();

    private bool OutputFits(HidDeviceInfo d, CancellationToken token)
    {
        if (caps is null) return true;
        token.ThrowIfCancellationRequested();
        return HidReportLengthLookup.For(caps).LengthIs(d.Path, HidReportField.Output, OutputLength);
    }

    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }

    private Status? Query(HidDeviceInfo d, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(d.Path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            // the receiver also sends c0 0a frames on its own: drop whatever is queued, so the
            // reply read below answers this request
            int drained = 0;
            for (int i = 0; i < DrainReads; i++)
            {
                token.ThrowIfCancellationRequested();
                if (device.Read(InputLength, DrainTimeoutMilliseconds).Length == 0) break;
                drained++;
            }
            diagnostics.Add($"  drained {drained} stale report(s)");
            token.ThrowIfCancellationRequested();
            if (BatteryHubHid.Write(device, MakeRequest(), nativeWriteErrorsAsNegative) < 0) { diagnostics.Add("  write c0 0a: refused"); return null; }
            diagnostics.Add("  sent c0 0a");
            double start = monotonic();
            for (int i = 0; i < ReplyReads && (monotonic() - start) * 1000 < ReplyWaitMilliseconds; i++)
            {
                token.ThrowIfCancellationRequested();
                var reply = device.Read(InputLength, ReplyTimeoutMilliseconds);
                if (reply.Length == 0) continue;
                diagnostics.Add("  reply: " + VendorHid.Hex(reply, 12));
                if (Decode(reply) is { } status) return status;
            }
            diagnostics.Add($"  no c0 0a reply within {ReplyWaitMilliseconds} ms");
            return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    // The status for a battery frame, or null when it carries no level (0 or above 100: never seen,
    // most likely the mouse asleep or off).
    private DeviceStatus? Show(Status s, byte[] path)
    {
        if (s.Level is 0 or > 100) { diagnostics.Add($"  level byte {s.Level} is not a level (mouse asleep or off?)"); return null; }
        last = (s.Level, monotonic(), path.ToArray());
        // 0 and 1 are the two values Keystone was seen with; any other charging value stays unknown
        bool known = s.Charging is 0 or 1;
        return new(Key, DeviceName, s.Level, s.Charging == 1, true, Name, Kind: "mouse", Via: Via, ChargingKnown: known);
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(Poll(cancellationToken)), cancellationToken);

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var picked = Pick(infos, token);
        if (picked.Count == 0) { last = null; return []; }
        // #861 review: a held level belongs to the receiver that gave it. Another receiver in its place
        // (no empty poll in between) must not show it.
        if (last is { } held && !picked.Any(d => d.Path.AsSpan().SequenceEqual(held.Path)))
        { last = null; diagnostics.Add("  the receiver that gave the held level is gone: held level dropped"); }
        foreach (var d in picked)
        {
            diagnostics.Add($"[PowerColor AM10] pid={ProductId:x4} iface={d.InterfaceNumber} product='{d.Product}' output={OutputReportLength(d)?.ToString() ?? "unknown"}");
            if (Query(d, token) is not { } status) continue;
            token.ThrowIfCancellationRequested();
            diagnostics.Add($"  level={status.Level} charging={status.Charging} voltage={status.Voltage} (probably mV)");
            if (Show(status, d.Path) is { } shown) { diagnostics.Add($"  -> {Key}: {DeviceName}, {shown.Level}{(shown.Charging ? ", charging" : "")}"); return [shown]; }
            break;   // the receiver answered: the mouse sent no level
        }
        if (last is { } old && monotonic() - old.When <= AsleepKeepSeconds)
            return [new(Key, DeviceName, old.Level, false, false, Name, Kind: "mouse", Via: Via, WakeOnInput: true, ChargingKnown: false, Asleep: true)];
        last = null;
        return [];
    }
}
