using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>ROCCAT Syn Max Air on its 2.4 GHz receiver 1E7D:3A3F (interface 0, usage FF00:0001,
/// 64-byte unnumbered input/output reports). The read-only status request is
///     write  8A 07 06 01 ...
///     read   8A 83 06 02 &lt;coarse 0..5&gt; 00 &lt;mv lo&gt; &lt;mv hi&gt; &lt;mv2 lo&gt; &lt;mv2 hi&gt; &lt;charging&gt;
/// The reply tag is 8A; pushed E0..E6 events are skipped. No reply within 1.5 s means the
/// headset is off or asleep. Discharging percentage comes from BatteryHub's measured voltage
/// curve; while charging the voltage is not a state of charge, so a charging message is shown
/// instead, and 4180 mV or more on the charger is fully charged (100 %). A tagged reply below
/// 3000 mV is not a measurement and is never shown as 0 %.
/// Source: providers/roccat.py and tests/test_bh_batch6.py (Python #583, 49c418cd), from
/// BatteryHub 1.1.1 src/drivers/roccat.cpp (GPL-3.0-or-later; protocol reference only),
/// itself from Swarm captures and ferloom's Rust port.</summary>
public sealed class RoccatProvider : IDeviceProvider
{
    public const ushort Vid = 0x1e7d, Pid = 0x3a3f;
    public const byte Tag = 0x8a;
    public const int ReportLength = 64;
    public const double TimeoutSeconds = 1.5;
    public const int FullMillivolts = 4180;   // on the charger at or above this: BatteryHub's "Full"
    public const int MinMillivolts = 3000;    // below the cell's cut-off: not a reading
    public const string Key = "roccat:3a3f", DeviceName = "ROCCAT Syn Max Air";
    public const string ChargingApprox = "charging (level not reported while charging)";
    public const string ChargingMessage = "state.charging_level_unknown";

    /// <summary>Discharging under load: (millivolts, percent), measured on one unit.</summary>
    public static IReadOnlyList<(int Millivolts, int Percent)> Curve { get; } = Array.AsReadOnly(new[]
    {
        (4080, 100), (4040, 97), (4000, 92), (3960, 86), (3920, 78), (3900, 74),
        (3880, 70), (3840, 66), (3820, 63), (3800, 60), (3780, 53), (3760, 45),
        (3740, 34), (3720, 26), (3700, 20), (3680, 15), (3660, 11), (3640, 7),
        (3600, 3), (3500, 0),
    });

    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? caps;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];

    /// <param name="caps">Optional read-only report lengths; unknown is accepted as in Python.</param>
    public RoccatProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.clock = clock ?? new SystemClock();
        this.caps = caps;
        monotonic = monotonicSeconds ?? (clock is null or SystemClock
            ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency
            : () => this.clock.UnixSeconds);
    }

    public string Name => "roccat";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static int PercentFromMillivolts(int mv)
    {
        if (mv >= Curve[0].Millivolts) return Curve[0].Percent;
        if (mv <= Curve[^1].Millivolts) return Curve[^1].Percent;
        for (int i = 0; i + 1 < Curve.Count; i++)
        {
            var (mvA, pctA) = Curve[i]; var (mvB, pctB) = Curve[i + 1];
            if (mvB <= mv && mv <= mvA) return pctB + (mv - mvB) * (pctA - pctB) / (mvA - mvB);
        }
        return 0;
    }

    public static byte[] MakeRequest()
    {
        var request = new byte[ReportLength];
        request[0] = 0x00; request[1] = Tag; request[2] = 0x07; request[3] = 0x06; request[4] = 0x01;
        return request;
    }

    public static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> report) =>
        report.Length > 1 && report[0] == 0x00 && report[1] == Tag ? report[1..] : report;

    public static (int Level, int Millivolts, bool Charging)? ParseReply(ReadOnlySpan<byte> report)
    {
        var b = Payload(report);
        if (b.Length < 10 || b[0] != Tag || b[1] != 0x83 || b[2] != 0x06) return null;
        int level = b[4];
        int mv = b[6] | (b[7] << 8);
        if (mv < MinMillivolts) return null;
        bool charging = b.Length > 10 && b[10] == 0x01;
        return (level, mv, charging);
    }

    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    private static int? Known(int? length) => length is > 0 ? length : null;

    private HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        foreach (var d in infos)
        {
            if (d.VendorId != Vid || d.ProductId != Pid || d.InterfaceNumber != 0 || d.UsagePage != 0xff00 || d.Usage != 0x0001) continue;
            var lengths = caps?.Get(d.Path);
            if ((Known(lengths?.Input) ?? ReportLength) < ReportLength || (Known(lengths?.Output) ?? ReportLength) < ReportLength) continue;
            return d;
        }
        return null;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(Vid); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            var d = Pick(infos);
            if (d is null) return [];
            diagnostics.Add($"[ROCCAT Syn Max Air] pid={Pid:x4} iface={d.InterfaceNumber}");
            var got = Query(d.Path, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (got is null) return [new(Key, DeviceName, null, false, false, "roccat", Kind: "headset", ChargingKnown: true)];
            var (_, mv, charging) = got.Value;
            if (charging)
            {
                // Python also sets DeviceStatus.full here; the C# status gains that flag with #569.
                if (mv >= FullMillivolts) return [new(Key, DeviceName, 100, true, true, "roccat", Kind: "headset")];
                return [new(Key, DeviceName, null, true, true, "roccat", Approx: ChargingApprox, Kind: "headset", UiMessage: ChargingMessage)];
            }
            return [new(Key, DeviceName, PercentFromMillivolts(mv), false, true, "roccat", Kind: "headset")];
        }
        finally { gate.Release(); }
    }

    private (int Level, int Millivolts, bool Charging)? Query(byte[] path, CancellationToken token)
    {
        IHidDevice dev;
        try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("  open: " + error.Message); return null; }
        try
        {
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (dev.Read(ReportLength, 20).Length == 0) break;
                }
            }
            catch (Exception error) when (IsIo(error)) { }
            int written;
            try { token.ThrowIfCancellationRequested(); written = dev.Write(MakeRequest()); }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("  write: " + error.Message); return null; }
            if (written < 0) { diagnostics.Add("  write: refused"); return null; }
            double deadline = monotonic() + TimeoutSeconds;
            while (monotonic() < deadline)
            {
                byte[] report;
                try { token.ThrowIfCancellationRequested(); report = dev.Read(ReportLength, 100); }
                catch (Exception error) when (IsIo(error)) { diagnostics.Add("  read: " + error.Message); return null; }
                if (report.Length == 0) continue;
                diagnostics.Add("  report: " + ProviderFormatting.Hexdump(report, 12));
                var payload = Payload(report);
                if (payload.Length == 0 || payload[0] != Tag) continue;
                if (ParseReply(report) is { } parsed) return parsed;
            }
            diagnostics.Add("  no status reply"); return null;
        }
        finally { try { dev.Dispose(); } catch (Exception) { } }
    }
}
