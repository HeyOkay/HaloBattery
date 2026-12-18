using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>HECATE G5 Max Wireless headset on its USB cable (35bb:a211) or 2.4 GHz receiver (35bb:a00b),
/// vendor collection ff02:0002 with 64-byte input and output reports. One read-only status query each:
/// <code>
/// cable     E0 35 BB 01 00 ...  ->  E0 35 BB 07 00 01 LL CH
/// receiver  D0 35 BB 01 00 ...  ->  D0 35 BB 0A 00 01 LL CH     LL = level 1..100, CH = charging (non-zero)
/// </code>
/// Both ids are one headset under one key. While the cable id is present only the cable is asked
/// (as BatteryHub does: the headset is then on its cable). No reply keeps the last reading greyed for
/// <see cref="AsleepKeepSeconds"/>. HECATE's mice on other 35bb ids belong to the Pulsar/CompX reader.
/// Clean-room port of BatteryHub src/drivers/hecate_mojhon.cpp (PollHecateG5) @ 1f964ae1 (GPL-3.0;
/// protocol reference only). BatteryHub says the protocol was captured from HECATE's software by a
/// user and verified on the headset over both connections, while the file itself says untested there.
/// Untested by Halo on hardware.</summary>
public sealed class HecateProvider : IDeviceProvider
{
    public sealed record Link(ushort Pid, byte Report, byte Kind, string Via);
    public const ushort VendorId = 0x35bb, CableProductId = 0xa211, ReceiverProductId = 0xa00b;
    public const int ReportLength = 64;
    public const double DeadlineSeconds = 0.8, AsleepKeepSeconds = 300;
    public const string Key = "hecate:g5max", DeviceName = "HECATE G5 Max";
    /// <summary>Asked in this order; the first link present is the only one asked.</summary>
    public static IReadOnlyList<Link> Links { get; } = [new(CableProductId, 0xe0, 0x07, "USB cable"), new(ReceiverProductId, 0xd0, 0x0a, "2.4 GHz receiver")];
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (DeviceStatus Status, double When)? last;
    public string Name => "hecate";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <param name="monotonicSeconds">Reply deadlines and the asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public HecateProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] MakeRequest(Link link) { var r = new byte[ReportLength]; r[0] = link.Report; r[1] = 0x35; r[2] = 0xbb; r[3] = 0x01; return r; }

    /// <summary>(level, charging) from the link's status reply, or null.</summary>
    public static (int Level, bool Charging)? ParseReply(Link link, ReadOnlySpan<byte> r) =>
        r.Length >= 8 && r[0] == link.Report && r[1] == 0x35 && r[2] == 0xbb && r[3] == link.Kind && r[4] == 0x00 && r[5] == 0x01 && r[6] is >= 1 and <= 100
            ? (r[6], r[7] != 0) : null;

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var before = last;
        try { return Poll(cancellationToken); }
        catch (OperationCanceledException) { last = before; throw; }
        finally { gate.Release(); }
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        foreach (var link in Links)
        {
            var collections = infos.Where(d => d.VendorId == VendorId && d.ProductId == link.Pid && d.UsagePage == 0xff02 && d.Usage == 0x0002
                && OemHeadsetHid.LengthIs(caps, d, ReportLength, token)).ToArray();
            if (collections.Length == 0) continue;
            foreach (var d in collections)
            {
                diagnostics.Add($"[HECATE G5 Max] pid={link.Pid:x4} ({link.Via}) iface={d.InterfaceNumber}");
                var reading = OemHeadsetHid.Exchange(transport, d.Path, MakeRequest(link), ReportLength, DeadlineSeconds, 32, monotonic,
                    reply => ParseReply(link, reply), diagnostics, nativeWriteErrorsAsNegative, token);
                token.ThrowIfCancellationRequested();
                if (reading is not { } live) continue;
                var status = new DeviceStatus(Key, DeviceName, live.Level, live.Charging, true, Name, Kind: "headset", Via: link.Via);
                last = (status, monotonic());
                return [status];
            }
            // The first link present was asked; the headset is not read over the other one this poll.
            break;
        }
        if (last is { } old && infos.Any(d => d.VendorId == VendorId && d.ProductId is CableProductId or ReceiverProductId) && monotonic() - old.When <= AsleepKeepSeconds)
            return [old.Status with { Charging = false, Online = false, ChargingKnown = false, Asleep = true }];
        last = null;
        return [];
    }
}
