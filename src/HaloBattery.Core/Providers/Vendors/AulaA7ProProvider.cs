using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>AULA A7Pro headset on its 2.4 GHz receiver 38A6:0001 (interface 0, usage FF90:0001,
/// 64-byte input/output reports, no feature reports). The AULA Audio Center's read-only query
/// 55 65 01 is answered with 55 65 &lt;percent&gt; &lt;power&gt; ...; power is 00 on the cable and 02 on
/// battery. At 100 % on the cable the charge light is off, so 00 means external power: charging
/// only below 100 %, fully charged at 100 %. The A700 shares the VID:PID, so the product string
/// must be AULA-A7Pro.
/// Source: providers/aula_a7pro.py and tests/test_bh_batch4.py (Python #581, b90bf6b8), from
/// BatteryHub 1.1.1 src/drivers/aula_headset.cpp (GPL-3.0-or-later; protocol reference only),
/// verified by its author on hardware.</summary>
public sealed class AulaA7ProProvider : IDeviceProvider
{
    public const ushort Vid = 0x38a6, Pid = 0x0001;
    public const int ReportLength = 64, TimeoutMilliseconds = 750;
    public const string Product = "aula-a7pro", Key = "aula:a7pro", DeviceName = "AULA A7Pro";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? caps;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];

    /// <param name="caps">Optional read-only report lengths; unknown is accepted as in Python.</param>
    public AulaA7ProProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.clock = clock ?? new SystemClock();
        this.caps = caps;
        monotonic = monotonicSeconds ?? (clock is null or SystemClock
            ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency
            : () => this.clock.UnixSeconds);
    }

    public string Name => "aula_a7pro";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static byte[] MakeRequest()
    {
        var request = new byte[ReportLength];
        request[0] = 0x55; request[1] = 0x65; request[2] = 0x01;
        return request;
    }

    /// <summary>(percent, power) from a valid reply, or null. Power 0 = cable, 2 = battery.</summary>
    public static (int Level, int Power)? ParseReply(ReadOnlySpan<byte> report)
    {
        if (report.Length < 4 || report[0] != 0x55 || report[1] != 0x65) return null;
        if (report[2] > 100 || report[3] is not (0x00 or 0x02)) return null;
        return (report[2], report[3]);
    }

    /// <summary>Python's DeviceStatus.full for a reading: a full battery on external power.</summary>
    public static bool IsFull(int level, int power) => power == 0x00 && level == 100;

    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    private static int? Known(int? length) => length is > 0 ? length : null;

    // A caps lookup that fails is treated as unknown (null), never as a poll failure.
    private HidReportLengths? Lengths(byte[] path)
    {
        if (caps is null) return null;
        try { return caps.Get(path); }
        catch (Exception error) when (error is not OperationCanceledException) { return null; }
    }

    private HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        foreach (var d in infos)
        {
            if (d.VendorId != Vid || d.ProductId != Pid || !string.Equals((d.Product ?? "").Trim().ToLowerInvariant(), Product, StringComparison.Ordinal)
                || d.InterfaceNumber != 0 || d.UsagePage != 0xff90 || d.Usage != 0x0001) continue;
            var lengths = Lengths(d.Path);
            if ((Known(lengths?.Input) ?? ReportLength) != ReportLength || (Known(lengths?.Output) ?? ReportLength) != ReportLength
                || Known(lengths?.Feature) is not null) continue;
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
            diagnostics.Add($"[AULA A7Pro] pid={Pid:x4} iface={d.InterfaceNumber}");
            var parsed = Query(d.Path, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (parsed is null) return [];
            var (level, power) = parsed.Value;
            bool externalPower = power == 0x00;
            // At 100 % on the cable the vendor app shows no charge light: a full
            // battery on external power is reported as 100 %, not as charging.
            bool charging = externalPower && level < 100;
            diagnostics.Add($"  -> {level}%, {(externalPower ? "external power" : "battery")}");
            return [new(Key, DeviceName, level, charging, true, "aula", Kind: "headset", Full: IsFull(level, power))];
        }
        finally { gate.Release(); }
    }

    private (int Level, int Power)? Query(byte[] path, CancellationToken token)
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
            try { token.ThrowIfCancellationRequested(); dev.Write(MakeRequest()); }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("  write: " + error.Message); return null; }
            double deadline = monotonic() + TimeoutMilliseconds / 1000.0;
            while (monotonic() < deadline)
            {
                byte[] report;
                try { token.ThrowIfCancellationRequested(); report = dev.Read(ReportLength, 100); }
                catch (Exception error) when (IsIo(error)) { diagnostics.Add("  read: " + error.Message); return null; }
                if (report.Length == 0) continue;
                diagnostics.Add("  reply: " + ProviderFormatting.Hexdump(report, 8));
                if (ParseReply(report) is { } parsed) return parsed;
            }
            diagnostics.Add("  no battery reply"); return null;
        }
        finally { try { dev.Dispose(); } catch (Exception) { } }
    }
}
