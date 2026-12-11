using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/niceboy.py (#577); BatteryHub 1.1.1 src/drivers/niceboy.cpp
// (GPL-3.0-or-later; protocol reference only), from the Niceboy MW400 app and
// hardware replies. Only the read-only request 05 24 FA 48 is written to the
// receiver 248a:fa02 (IF0, 0001:0000, 33-byte reports). 248A is shared with other
// Telink receivers, so only fa02 is claimed. mV = raw * 990 / 240 -> 10 % steps.
public sealed class NiceboyProvider : IDeviceProvider
{
    public const ushort VendorId = 0x248a, ProductId = 0xfa02;
    public const byte ReportId = 0x05;
    public const int ReportLength = 33;
    /// <summary>Shortest Windows report lengths the exchange fits in: a reply up to its charging byte
    /// (05 xx FA 48 lo hi chg) and the four request bytes 05 24 FA 48. Longer is accepted.</summary>
    public const int MinInputLength = 7, MinOutputLength = 4;
    public const double AsleepKeepSeconds = 1800;
    public const string Key = "niceboy:fa02", ModelName = "Niceboy MW400";
    public static IReadOnlyList<int> Millivolts { get; } = [4200, 4100, 4000, 3900, 3800, 3700, 3500, 3400, 3200];
    public static IReadOnlyList<int> Percents { get; } = [100, 90, 80, 70, 60, 50, 40, 30, 20];
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, bool Charging, double When)? last;
    public string Name => "niceboy";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <param name="monotonicSeconds">Reply deadlines and the asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public NiceboyProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static int PercentFromMillivolts(int mv)
    {
        for (int i = 0; i < Millivolts.Count; i++) if (mv >= Millivolts[i]) return Percents[i];
        return 10;
    }

    public static byte[] MakeRequest() { var r = new byte[ReportLength]; r[0] = ReportId; r[1] = 0x24; r[2] = 0xfa; r[3] = 0x48; return r; }

    /// <summary>niceboy._payload: the report without a leading 0x00 before report id 5.</summary>
    public static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> report) =>
        report.Length > 1 && report[0] == 0 && report[1] == ReportId ? report[1..] : report;

    /// <summary>True for a battery reply whose payload is all zero (mouse asleep or off).</summary>
    public static bool IsAsleepReply(ReadOnlySpan<byte> report)
    {
        var b = Payload(report);
        return b.Length >= 7 && b[0] == ReportId && b[2] == 0xfa && b[3] == 0x48 && (b[4] | b[5] | b[6]) == 0;
    }

    /// <summary>(percent, charging) from a battery reply, or null for another report.</summary>
    public static (int Level, bool Charging)? ParseReply(ReadOnlySpan<byte> report)
    {
        var b = Payload(report);
        if (b.Length < 7 || b[0] != ReportId || b[2] != 0xfa || b[3] != 0x48) return null;
        if ((b[4] | b[5] | b[6]) == 0) return null;
        int mv = (b[4] | b[5] << 8) * 990 / 240;
        return (PercentFromMillivolts(mv), b[6] != 0);
    }

    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token = default)
    {
        return infos.FirstOrDefault(d => d.ProductId == ProductId && d.InterfaceNumber == 0 && d.UsagePage == 0x0001 && d.Usage == 0x0000
            && BatteryHubHid.Fits(caps, d, HidReportField.Input, MinInputLength, token)
            && BatteryHubHid.Fits(caps, d, HidReportField.Output, MinOutputLength, token));
    }

    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }

    private (int Level, bool Charging)? Query(byte[] path, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (device.Read(ReportLength, 30).Length == 0) break; }
            token.ThrowIfCancellationRequested(); BatteryHubHid.Write(device, MakeRequest(), nativeWriteErrorsAsNegative);
            for (int i = 0; i < 6; i++)
            {
                token.ThrowIfCancellationRequested(); var reply = device.Read(ReportLength, 80); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                diagnostics.Add("  reply: " + VendorHid.Hex(reply, 10));
                if (ParseReply(reply) is { } parsed) return parsed;
                if (IsAsleepReply(reply)) break;            // the receiver answered for a sleeping mouse
            }
            diagnostics.Add("  no battery reply (mouse asleep or off)");
            return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => Poll(cancellationToken), cancellationToken);

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        if (Pick(infos, token) is not { } d) { last = null; return []; }
        diagnostics.Add($"[Niceboy] pid={ProductId:x4} iface={d.InterfaceNumber}");
        if (Query(d.Path, token) is { } parsed)
        {
            token.ThrowIfCancellationRequested();
            last = (parsed.Level, parsed.Charging, monotonic());
            return [new(Key, ModelName, parsed.Level, parsed.Charging, true, "niceboy", Kind: "mouse")];
        }
        if (last is { } old && monotonic() - old.When <= AsleepKeepSeconds)
            return [new(Key, ModelName, old.Level, false, false, "niceboy", Kind: "mouse", WakeOnInput: true, ChargingKnown: false, Asleep: true)];
        last = null;
        return [];
    }
}
