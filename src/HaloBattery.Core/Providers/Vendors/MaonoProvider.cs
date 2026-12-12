using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>MAONO PD200W microphone on its 2.4 GHz receiver 352F:040E (interface 3, usage
/// 000C:0001, 64-byte input/output reports, no feature reports). The battery is a register read:
///     request  C4 09 00 00 04 42 00 &lt;checksum lo&gt; &lt;checksum hi&gt; ...
///     reply    C4 &lt;len&gt; 00 00 04 &lt;register lo&gt; &lt;register hi&gt; &lt;value lo&gt; &lt;value hi&gt; ... &lt;checksum&gt;
/// The request checksum is the two's complement of the sum of bytes 0..6; the reply checksum
/// sits at len - 2 and covers bytes 0..len - 3. Only GET (04) is used, never SET. Register
/// 0042 carries the percentage. The receiver stays enumerated when the microphone is off, so
/// silence is the offline signal. Charging and link-state registers are not established.
/// Source: providers/maono.py and tests/test_bh_batch6.py (Python #583, 49c418cd), from
/// BatteryHub 1.1.1 src/drivers/maono.cpp (GPL-3.0-or-later; protocol reference only), itself
/// from the PD200W owner's hardware test and the PD100W/PD200W protocol documents.</summary>
public sealed class MaonoProvider : IDeviceProvider
{
    public const ushort Vid = 0x352f, Pid = 0x040e;
    public const byte ReportId = 0xc4, Get = 0x04;
    public const int ReportLength = 64, BatteryRegister = 0x0042;
    public const double TimeoutSeconds = 1.0;
    public const string Key = "maono:pd200w", DeviceName = "MAONO PD200W";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? caps;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];

    /// <param name="caps">Optional read-only report lengths; unknown is accepted as in Python.</param>
    public MaonoProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.clock = clock ?? new SystemClock();
        this.caps = caps;
        monotonic = monotonicSeconds ?? (clock is null or SystemClock
            ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency
            : () => this.clock.UnixSeconds);
    }

    public string Name => "maono";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static int Checksum(ReadOnlySpan<byte> data)
    {
        int sum = 0;
        foreach (byte value in data) sum += value;
        return -sum & 0xffff;
    }

    public static byte[] MakeRequest()
    {
        var request = new byte[ReportLength];
        request[0] = ReportId;
        request[1] = 9;
        request[4] = Get;
        request[5] = BatteryRegister & 0xff;
        request[6] = BatteryRegister >> 8;
        int value = Checksum(request.AsSpan(0, 7));
        request[7] = (byte)(value & 0xff);
        request[8] = (byte)(value >> 8);
        return request;
    }

    public static int ReadLe16(ReadOnlySpan<byte> data, int offset) => data[offset] | (data[offset + 1] << 8);

    public static int? ParseReply(ReadOnlySpan<byte> b)
    {
        if (b.Length < 11 || b[0] != ReportId) return null;
        int length = b[1];
        if (length < 11 || length > b.Length) return null;
        if (b[2] != 0 || b[3] != 0 || b[4] != Get) return null;
        int bodyEnd = length - 2;
        if (bodyEnd < 5 || (bodyEnd - 5) % 4 != 0) return null;
        if (ReadLe16(b, bodyEnd) != Checksum(b[..bodyEnd])) return null;
        for (int offset = 5; offset < bodyEnd; offset += 4)
        {
            if (ReadLe16(b, offset) != BatteryRegister) continue;
            int value = ReadLe16(b, offset + 2);
            return value <= 100 ? value : null;
        }
        return null;
    }

    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    private static int? Known(int? length) => length is > 0 ? length : null;

    private HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        foreach (var d in infos)
        {
            if (d.VendorId != Vid || d.ProductId != Pid || d.InterfaceNumber != 3 || d.UsagePage != 0x000c || d.Usage != 0x0001) continue;
            var lengths = caps?.Get(d.Path);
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
            diagnostics.Add($"[MAONO PD200W] pid={Pid:x4} iface={d.InterfaceNumber}");
            var level = Query(d.Path, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (level is null) return [new(Key, DeviceName, null, false, false, "maono", Kind: "microphone", ChargingKnown: false)];
            return [new(Key, DeviceName, level, false, true, "maono", Kind: "microphone", ChargingKnown: false)];
        }
        finally { gate.Release(); }
    }

    private int? Query(byte[] path, CancellationToken token)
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
                diagnostics.Add("  reply: " + ProviderFormatting.Hexdump(report, 12));
                if (ParseReply(report) is int level) return level;
            }
            diagnostics.Add("  no battery reply"); return null;
        }
        finally { try { dev.Dispose(); } catch (Exception) { } }
    }
}
