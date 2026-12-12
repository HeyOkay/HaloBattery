using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Alienware AW920H Tri-Mode headset on its 2.4 GHz dongle 413C:A515 (interface 5,
/// usage FF13:0001, 62-byte reports). Read-only request 06 C0 0A 00 ..., answered with
///     07 C0 0A 09 00 &lt;linked&gt; &lt;percent&gt; &lt;charging&gt; &lt;critical&gt; .. &lt;critical pct&gt; ...
/// Byte 13 is the XOR of bytes 3..12 and byte 6 must be nonzero; when byte 8 is 1 the level
/// is byte 11 instead of byte 6. Charging is byte 7 == 1. A reply of 07 00 80 means "not
/// ready"; about one query in a hundred is dropped, so it is resent (three attempts within
/// 600 ms). Replies are read from the interrupt pipe, then the control pipe. A silent
/// headset keeps its last level for 180 s, not current and with charging unknown.
/// The Bluetooth identity 413C:A514 is not claimed (Windows reports that level itself).
/// Source: providers/alienware_aw920h.py and tests/test_bh_batch4.py (Python #581, b90bf6b8),
/// from BatteryHub 1.1.1 src/drivers/alienware.cpp (GPL-3.0-or-later; protocol reference only),
/// itself from Alienware Command Center's AW920H plugin.</summary>
public sealed class AlienwareAw920hProvider : IDeviceProvider
{
    public const ushort Vid = 0x413c, Pid = 0xa515;
    public const int ReportLength = 62, Attempts = 3;
    public const byte ReportIn = 0x07, ReportOut = 0x06;
    public const double TotalTimeoutSeconds = 0.6, AttemptSeconds = 0.18, HoldSeconds = 180;
    public const string Key = "alienware:a515", DeviceName = "Alienware AW920H";
    private static readonly byte[] Command = [0xc0, 0x0a, 0x09];
    private readonly IHidTransport transport;
    private readonly IHyperXSessionFactory sessions;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? caps;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double At)? last;

    /// <param name="sessions">Same-handle session with interrupt reads and hid_get_input_report;
    /// the registry passes its native factory.</param>
    /// <param name="caps">Optional read-only report lengths; unknown is accepted as in Python.</param>
    public AlienwareAw920hProvider(IHidTransport transport, IClock? clock = null, IHyperXSessionFactory? sessions = null,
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

    public string Name => "alienware_aw920h";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static byte[] MakeRequest()
    {
        var request = new byte[ReportLength];
        request[0] = ReportOut; request[1] = Command[0]; request[2] = Command[1];
        return request;
    }

    /// <summary>(percent, charging) from a valid AW920H battery reply, or null.</summary>
    public static (int Level, bool Charging)? ParseReply(ReadOnlySpan<byte> report)
    {
        byte[] b = report.ToArray();
        if (b.Length >= 2 && b[0] == Command[0] && b[1] == Command[1] && b[0] != ReportIn) b = [ReportIn, .. b];
        if (b.Length < 14 || b[0] != ReportIn) return null;
        if (b[1] != Command[0] || b[2] != Command[1] || b[3] != Command[2] || b[6] == 0) return null;
        int checksum = 0;
        for (int i = 3; i < 13; i++) checksum ^= b[i];
        if (checksum != b[13]) return null;
        int level = b[8] == 1 ? b[11] : b[6];
        if (level > 100) return null;
        return (level, b[7] == 1);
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
            if (d.VendorId != Vid || d.ProductId != Pid || d.InterfaceNumber != 5 || d.UsagePage != 0xff13 || d.Usage != 0x0001) continue;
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
            diagnostics.Add($"[Alienware AW920H] pid={Pid:x4} iface={d.InterfaceNumber}");
            var parsed = await Query(d.Path, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (parsed is null)
            {
                if (last is { } held && monotonic() - held.At < HoldSeconds)
                {
                    diagnostics.Add("  keeping the last reading");
                    return [new(Key, DeviceName, held.Level, false, false, "alienware", Kind: "headset",
                        ChargingKnown: false, PollingStale: true)];
                }
                return [];
            }
            last = (parsed.Value.Level, monotonic());
            return [new(Key, DeviceName, parsed.Value.Level, parsed.Value.Charging, true, "alienware", Kind: "headset")];
        }
        finally { gate.Release(); }
    }

    private async Task<(int Level, bool Charging)?> Query(byte[] path, CancellationToken token)
    {
        IHyperXSession dev;
        try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("  open: " + error.Message); return null; }
        try
        {
            double deadline = monotonic() + TotalTimeoutSeconds;
            byte[]? logged = null;
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                if (monotonic() >= deadline) break;
                try { token.ThrowIfCancellationRequested(); dev.Write(MakeRequest()); }
                catch (Exception error) when (IsIo(error)) { diagnostics.Add("  write: " + error.Message); return null; }
                double attemptEnd = Math.Min(deadline, monotonic() + AttemptSeconds);
                while (monotonic() < attemptEnd)
                {
                    await clock.DelayAsync(TimeSpan.FromMilliseconds(15), token).ConfigureAwait(false);
                    // Interrupt, then control-pipe replies, in that order; the control
                    // pipe is only asked when the interrupt reply was not a battery reply.
                    byte[]? report;
                    try { token.ThrowIfCancellationRequested(); report = dev.Read(ReportLength, 10); }
                    catch (Exception error) when (IsIo(error)) { report = null; }
                    if (report is { Length: > 0 } && Accept(report) is { } fromInterrupt) return fromInterrupt;
                    try { token.ThrowIfCancellationRequested(); report = dev.GetInputReport(ReportIn, ReportLength); }
                    catch (Exception error) when (IsIo(error)) { continue; }
                    if (report.Length > 0 && Accept(report) is { } fromControl) return fromControl;
                }
            }
            diagnostics.Add("  no valid battery reply"); return null;

            (int Level, bool Charging)? Accept(byte[] report)
            {
                if (logged is null || !report.AsSpan().SequenceEqual(logged))
                {   // "not ready" replies repeat
                    logged = report; diagnostics.Add("  report: " + ProviderFormatting.Hexdump(report, 16));
                }
                return ParseReply(report);
            }
        }
        finally { try { dev.Dispose(); } catch (Exception) { } }
    }
}
