using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/evga.py (#577); BatteryHub 1.1.1 src/drivers/evga.cpp and
// evga_protocol.h (GPL-3.0-or-later; protocol reference only), from EVGA Unleash
// captures and OpenRGB's EVGAMouseController. The only request is the read-only
// SET_FEATURE 00 00 00 LL 02 00 83 (LL 00 cable, 02 receiver) on IF2 ffff:0000,
// repeated with GET_FEATURE while the status is A0 (not ready) until a 2 s deadline.
// The cable is asked first so a cabled mouse is never duplicated by its receiver.
public sealed class EvgaProvider : IDeviceProvider
{
    public const ushort VendorId = 0x3842, Cable = 0x2420, Receiver = 0x2402;
    public const int ReportLength = 65;
    /// <summary>Shortest Windows feature length the exchange fits in: the reply up to its level
    /// byte. Longer is accepted.</summary>
    public const int MinFeatureLength = 9;
    public const byte LinkWired = 0x00, LinkWireless = 0x02;
    public const byte StatusNotReady = 0xa0, StatusOk = 0xa1, StatusRejected = 0xa3, StatusAsleep = 0xa4;
    public const double DeadlineSeconds = 2.0, RetryDelaySeconds = .01, AsleepKeepSeconds = 1800;
    public const string Key = "evga:x20", ModelName = "EVGA X20";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, bool Charging, double When)? last;
    public string Name => "evga";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <param name="monotonicSeconds">Reply deadlines and the asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public EvgaProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] MakeRequest(byte link) { var r = new byte[ReportLength]; r[3] = link; r[4] = 0x02; r[6] = 0x83; return r; }

    private static bool IsStatus(byte value) => value is StatusNotReady or StatusOk or StatusRejected or StatusAsleep;

    /// <summary>_reply_payload: the reply with its leading report ID 0, or null for any other report.</summary>
    public static byte[]? ReplyPayload(ReadOnlySpan<byte> report)
    {
        if (report.Length >= 9 && report[0] == 0 && IsStatus(report[1])) return report.ToArray();
        if (report.Length >= 8 && IsStatus(report[0]) && report[1] == 0) return [0, .. report];
        return null;
    }

    /// <summary>(status, percent, charging) for a reply to <paramref name="link"/>, or null.</summary>
    public static (byte Status, int Level, bool Charging)? ParseReply(ReadOnlySpan<byte> report, byte link)
    {
        if (ReplyPayload(report) is not { } b || !b.AsSpan(2, 5).SequenceEqual(new byte[] { 0x00, link, 0x02, 0x00, 0x83 })) return null;
        byte status = b[1];
        if (status is StatusNotReady or StatusRejected or StatusAsleep) return (status, -1, false);
        if (status != StatusOk || b[8] > 100) return null;
        return (status, b[8], b[7] != 0);
    }

    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, ushort pid, CancellationToken token = default)
    {
        return infos.FirstOrDefault(d => d.ProductId == pid && d.InterfaceNumber is 2 or -1 && d.UsagePage == 0xffff && d.Usage == 0x0000
            && BatteryHubHid.Fits(caps, d, HidReportField.Feature, MinFeatureLength, token));
    }

    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }

    private async Task<(byte Status, int Level, bool Charging)?> Query(HidDeviceInfo d, byte link, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(d.Path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            double deadline = monotonic() + DeadlineSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); BatteryHubHid.SendFeature(device, MakeRequest(link), nativeWriteErrorsAsNegative);
                await clock.DelayAsync(TimeSpan.FromSeconds(RetryDelaySeconds), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested(); var reply = device.GetFeatureReport(0x00, ReportLength); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                if (ParseReply(reply, link) is not { } parsed)
                {
                    diagnostics.Add("  unexpected reply: " + VendorHid.Hex(reply, 12));
                    return null;
                }
                if (parsed.Status == StatusNotReady) continue;
                diagnostics.Add(parsed.Status == StatusOk ? $"  {parsed.Level}%{(parsed.Charging ? " charging" : "")}" : $"  status {parsed.Status:x2}");
                return parsed;
            }
            diagnostics.Add("  still not ready");
            return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => Poll(cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var cable = Pick(infos, Cable, token);
        var receiver = Pick(infos, Receiver, token);
        foreach (var (d, link) in new[] { (cable, LinkWired), (receiver, LinkWireless) })
        {
            if (d is null) continue;
            var got = await Query(d, link, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (got is { Status: StatusOk } ok)
            {
                last = (ok.Level, ok.Charging, monotonic());
                return [new(Key, ModelName, ok.Level, ok.Charging, true, "evga", Kind: "mouse")];
            }
        }
        if ((cable is not null || receiver is not null) && last is { } old && monotonic() - old.When <= AsleepKeepSeconds)
            return [new(Key, ModelName, old.Level, false, false, "evga", Kind: "mouse", WakeOnInput: true, ChargingKnown: false, Asleep: true)];
        last = null;
        return [];
    }
}
