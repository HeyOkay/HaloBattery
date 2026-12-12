using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/scyrox.py (#576); BatteryHub 1.1.1 src/drivers/scyrox.cpp
// (GPL-3.0-or-later; protocol reference only), from late-autumn-gif/mousedock (MIT)
// and BrimDeck. Only the profile read 08 01 00 .. 00 09 is written to the V12M
// receiver 395a:0006 (ff00:0002); no setting is changed. Only the active profile
// frame is accepted; the 08 01 frame with [3]=0 ends the stream. No charging field.
public sealed class ScyroxProvider : IDeviceProvider
{
    public const ushort VendorId = 0x395a, ProductId = 0x0006;
    public const int ReportLength = 64, ReadTimeoutMs = 100;
    /// <summary>Shortest Windows report lengths the exchange fits in: the profile frame is parsed
    /// as a whole 64-byte report and the request ends with 09 at byte 63. Longer is accepted.</summary>
    public const int MinInputLength = ReportLength, MinOutputLength = ReportLength;
    public const double AsleepKeepSeconds = 1800;
    public const string Key = "scyrox:v12m", ModelName = "Scyrox V12M";
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? last;
    public string Name => "scyrox";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <summary>Python DEADLINE_S (1.5 s); its test widens it to prove the early stop.</summary>
    public double DeadlineSeconds { get; init; } = 1.5;

    /// <param name="monotonicSeconds">Reply deadlines and the asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public ScyroxProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] MakeRequest() { var r = new byte[ReportLength]; r[0] = 0x08; r[1] = 0x01; r[63] = 0x09; return r; }

    /// <summary>scyrox._frame: the report without a leading 0x00 before 0x08.</summary>
    public static ReadOnlySpan<byte> Frame(ReadOnlySpan<byte> report) =>
        report.Length > 1 && report[0] == 0 && report[1] == 0x08 ? report[1..] : report;

    /// <summary>True for the profile-stream terminator (or our own request echoed back).</summary>
    public static bool IsStreamEnd(ReadOnlySpan<byte> report)
    {
        var b = Frame(report);
        return b.Length >= ReportLength && b[0] == 0x08 && b[1] == 0x01 && b[3] == 0;
    }

    /// <summary>Battery percent from the active profile frame, or null.</summary>
    public static int? ParseProfile(ReadOnlySpan<byte> report)
    {
        var b = Frame(report);
        if (b.Length < ReportLength || b[0] != 0x08 || b[1] != 0x01) return null;
        if (b[3] == 0) return null;                         // end of the profile stream
        if (b[62] == 1 || b[4] > 3 || b[4] != b[5] || b[7] is < 1 or > 5) return null;
        int level = b[20];
        return level <= 100 ? level : null;
    }

    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token = default)
    {
        return infos.FirstOrDefault(d => d.ProductId == ProductId && d.UsagePage == 0xff00 && d.Usage == 0x0002
            && BatteryHubHid.Fits(caps, d, HidReportField.Input, MinInputLength, token)
            && BatteryHubHid.Fits(caps, d, HidReportField.Output, MinOutputLength, token));
    }

    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }

    private int? Query(byte[] path, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (device.Read(ReportLength, 30).Length == 0) break; }
            token.ThrowIfCancellationRequested(); BatteryHubHid.Write(device, MakeRequest(), nativeWriteErrorsAsNegative);
            double deadline = monotonic() + DeadlineSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); var reply = device.Read(ReportLength, ReadTimeoutMs); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                diagnostics.Add("  reply: " + VendorHid.Hex(reply, 24));
                if (ParseProfile(reply) is int level) return level;
                if (IsStreamEnd(reply)) break;              // no active profile in this stream
            }
            diagnostics.Add("  no active profile frame");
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
        diagnostics.Add($"[Scyrox] pid={ProductId:x4} iface={d.InterfaceNumber} product={d.Product}");
        if (Query(d.Path, token) is int level)
        {
            token.ThrowIfCancellationRequested();
            last = (level, monotonic());
            return [new(Key, ModelName, level, false, true, "scyrox", Kind: "mouse", ChargingKnown: false)];
        }
        if (last is { } old && monotonic() - old.When <= AsleepKeepSeconds)
            return [new(Key, ModelName, old.Level, false, false, "scyrox", Kind: "mouse", WakeOnInput: true, ChargingKnown: false, Asleep: true)];
        last = null;
        return [];
    }
}
