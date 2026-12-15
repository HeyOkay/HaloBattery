using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>XIBERIA K03S Wireless 7.1 headset on its 2.4 GHz receiver 36f9:c001 (interface 0, usage
/// ff90:0001, 64-byte input and output reports). The receiver id is shared by other XIBERIA models
/// (S21, K05S) whose answers are not known, so the product string must be exactly
/// "XIBERIA K03S Wireless 7.1".
/// Request: the read-only BLK battery query 55 65 01, zero-padded to 64 bytes. Reply (64 bytes):
/// 55 65 &lt;level&gt; 02 = level on battery; 55 65 &lt;level&gt; 00 with level above 1 = on the charger,
/// where the level has not been validated, so only "charging" is shown (with the last battery level
/// as "before it was plugged in" when one is known). 55 65 00 00 / 55 65 01 00 are the receiver
/// echoing a query, never a 0 % or 1 % reading, and any other state is refused. No reply keeps the
/// last reading greyed for <see cref="AsleepKeepSeconds"/>.
/// Clean-room port of BatteryHub src/drivers/xiberia.cpp and docs/xiberia-k03s.md @ 1f964ae1
/// (GPL-3.0; protocol reference only), hardware-tested there on Windows (discharging level and
/// charging detection). Untested by Halo on hardware.</summary>
public sealed class XiberiaProvider : IDeviceProvider
{
    public const ushort VendorId = 0x36f9, ProductId = 0xc001;
    public const int ReportLength = 64, MaxReports = 32;
    public const double DeadlineSeconds = 1.0, AsleepKeepSeconds = 300;
    public const string Product = "XIBERIA K03S Wireless 7.1", Key = "xiberia:k03s:c001", DeviceName = "XIBERIA K03S Wireless 7.1";
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private int? batteryLevel;     // the last level read on battery
    private double? lastSeen;      // the last valid reply
    public string Name => "xiberia";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <param name="monotonicSeconds">Reply deadlines and the asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public XiberiaProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] MakeRequest() { var r = new byte[ReportLength]; r[0] = 0x55; r[1] = 0x65; r[2] = 0x01; return r; }

    /// <summary>(level, charging) from a 64-byte reply: level on battery, or (null, true) on the charger;
    /// null for an echo, a foreign frame or an unobserved state.</summary>
    public static (int? Level, bool Charging)? ParseReply(ReadOnlySpan<byte> r)
    {
        if (r.Length != ReportLength || r[0] != 0x55 || r[1] != 0x65 || r[2] > 100) return null;
        if (r[3] == 0x02) return (r[2], false);
        if (r[3] == 0x00 && r[2] > 1) return (null, true);
        return null;
    }

    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token = default) =>
        infos.FirstOrDefault(d => d.VendorId == VendorId && d.ProductId == ProductId && d.InterfaceNumber == 0 && d.UsagePage == 0xff90 && d.Usage == 0x0001
            && string.Equals((d.Product ?? "").Trim(), Product, StringComparison.Ordinal) && OemHeadsetHid.LengthIs(caps, d, ReportLength, token));

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var before = (batteryLevel, lastSeen);
        try { return Poll(cancellationToken); }
        catch (OperationCanceledException) { (batteryLevel, lastSeen) = before; throw; }
        finally { gate.Release(); }
    }

    private void Forget() { batteryLevel = null; lastSeen = null; }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        if (Pick(infos, token) is not { } d) { Forget(); return []; }
        diagnostics.Add($"[XIBERIA K03S] pid={ProductId:x4} iface={d.InterfaceNumber}");
        var reading = OemHeadsetHid.Exchange(transport, d.Path, MakeRequest(), ReportLength, DeadlineSeconds, MaxReports, monotonic,
            reply => ParseReply(reply), diagnostics, nativeWriteErrorsAsNegative, token);
        token.ThrowIfCancellationRequested();
        if (reading is { } live)
        {
            lastSeen = monotonic();
            if (live.Level is int level)
            {
                batteryLevel = level;
                return [new(Key, DeviceName, level, false, true, Name, Kind: "headset", Via: "2.4 GHz receiver")];
            }
            // On the charger the reported level is not validated: show charging, never that number.
            if (batteryLevel is int before)
                return [new(Key, DeviceName, before, true, true, Name, $"charging (about {before}% before it was plugged in)", "headset", "2.4 GHz receiver",
                    UiMessage: "state.charging_was", UiParams: new Dictionary<string, object?> { ["level"] = before })];
            return [new(Key, DeviceName, null, true, true, Name, "charging (level not reported while charging)", "headset", "2.4 GHz receiver",
                UiMessage: "state.charging_level_unknown")];
        }
        if (batteryLevel is int kept && lastSeen is double seen && monotonic() - seen <= AsleepKeepSeconds)
            return [new(Key, DeviceName, kept, false, false, Name, Kind: "headset", Via: "2.4 GHz receiver", ChargingKnown: false, Asleep: true)];
        Forget();
        return [];
    }
}
