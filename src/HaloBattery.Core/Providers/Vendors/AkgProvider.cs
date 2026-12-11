using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>AKG N9 Hybrid on its USB-C dongle 0ECB:20D9 (interface 3, usage FF13:0001,
/// 62-byte reports). One read-only RACE request, then control-input report 07 until the
/// 600 ms window ends; a failed read is retried inside that window.
///     write  06 07 80 05 5A 03 00 D6 0C 00 ...
///     read   07 &lt;valid&gt; 80 ... 05 5D 05 00 D6 0C 00 00 &lt;percent&gt; ...
/// Byte 1 is how many bytes from byte 3 are valid; only that window is searched and the
/// newest matching battery frame wins. There is no charging flag.
/// Source: providers/akg.py and tests/test_bh_batch4.py (Python #581, b90bf6b8), from
/// BatteryHub 1.1.1 src/drivers/akg.cpp (GPL-3.0-or-later; protocol reference only).</summary>
public sealed class AkgProvider : IDeviceProvider
{
    public const ushort Vid = 0x0ecb, Pid = 0x20d9;
    public const int ReportLength = 62;
    public const byte ReportId = 0x07;
    public const double TimeoutSeconds = 0.6;
    public const string Key = "akg:20d9", DeviceName = "AKG N9 Hybrid";
    private static readonly byte[] BatteryMark = [0x05, 0x5d, 0x05, 0x00, 0xd6, 0x0c, 0x00];
    private readonly IHidTransport transport;
    private readonly IHyperXSessionFactory sessions;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? caps;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];

    /// <param name="sessions">Same-handle session with hid_get_input_report (the frozen
    /// IHidDevice has no control-input call); the registry passes its native factory.</param>
    /// <param name="caps">Optional read-only report lengths. Python reads the lengths from the
    /// enumeration, where Windows hidapi omits them, so an unknown length is accepted.</param>
    public AkgProvider(IHidTransport transport, IClock? clock = null, IHyperXSessionFactory? sessions = null,
        IGenericHidReportCaps? caps = null, Func<double>? monotonicSeconds = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.clock = clock ?? new SystemClock();
        this.sessions = sessions ?? NativeHyperXSessionFactory.FromTransport(transport);
        this.caps = caps;
        monotonic = monotonicSeconds ?? (clock is null or SystemClock
            ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency
            : () => this.clock.UnixSeconds);
    }

    public string Name => "akg";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static byte[] MakeRequest()
    {
        var request = new byte[ReportLength];
        new byte[] { 0x06, 0x07, 0x80, 0x05, 0x5a, 0x03, 0x00, 0xd6, 0x0c, 0x00 }.CopyTo(request, 0);
        return request;
    }

    /// <summary>The newest valid battery level in a report 07 buffer, or null.</summary>
    public static int? FindLevel(ReadOnlySpan<byte> report)
    {
        if (report.Length < 4 || report[0] != ReportId) return null;
        int end = Math.Min(report.Length, 3 + report[1]);
        int? level = null;
        for (int i = 3; i < end - 8; i++)
        {
            if (!report.Slice(i, BatteryMark.Length).SequenceEqual(BatteryMark)) continue;
            if (report[i + 8] <= 100) level = report[i + 8];
        }
        return level;
    }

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
            if (d.VendorId != Vid || d.ProductId != Pid || d.InterfaceNumber != 3 || d.UsagePage != 0xff13 || d.Usage != 0x0001) continue;
            var lengths = Lengths(d.Path);
            if ((Known(lengths?.Input) ?? ReportLength) != ReportLength || (Known(lengths?.Output) ?? ReportLength) != ReportLength) continue;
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
            diagnostics.Add($"[AKG] pid={Pid:x4} iface={d.InterfaceNumber}");
            var level = await Query(d.Path, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (level is null) return [];
            return [new(Key, DeviceName, level, false, true, "akg", Kind: "headset", ChargingKnown: false)];
        }
        finally { gate.Release(); }
    }

    private async Task<int?> Query(byte[] path, CancellationToken token)
    {
        IHyperXSession dev;
        try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("  open: " + error.Message); return null; }
        try
        {
            try { dev.Write(MakeRequest()); }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("  write: " + error.Message); return null; }
            double deadline = monotonic() + TimeoutSeconds;
            bool readError = false; byte[]? logged = null;
            while (monotonic() < deadline)
            {
                await clock.DelayAsync(TimeSpan.FromMilliseconds(15), token).ConfigureAwait(false);
                byte[] report;
                try { token.ThrowIfCancellationRequested(); report = dev.GetInputReport(ReportId, ReportLength); }
                catch (Exception error) when (IsIo(error))
                {
                    // the reply may not be ready yet; keep asking until the deadline
                    if (!readError) diagnostics.Add("  read: " + error.Message);
                    readError = true; continue;
                }
                if (report.Length == 0) continue;
                if (logged is null || !report.AsSpan().SequenceEqual(logged))
                {   // one line per distinct report, not per read
                    logged = report; diagnostics.Add("  report: " + ProviderFormatting.Hexdump(report, 12));
                }
                if (FindLevel(report) is int level) return level;
            }
            diagnostics.Add("  no battery frame"); return null;
        }
        finally { try { dev.Dispose(); } catch (Exception) { } }
    }
}
