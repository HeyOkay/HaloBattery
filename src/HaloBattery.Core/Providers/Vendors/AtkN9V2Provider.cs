using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>ATK N9 V2 Ultimate / PRO / Ultra headsets on their 2.4 GHz dongles (373b:1262 / 12d4 / 12d6),
/// which answer the "55 65" battery read on their 64-byte vendor collection ff90:0001 (report 55 both
/// ways; the dongles also expose ff82:0001, which is never written).
/// Request 55 65 01 (zero-padded to 64 bytes, read-only). Reply 55 65 &lt;level&gt; &lt;state&gt;:
/// state 02 on battery, 03 charging, 04 full, 1a headset gone; 55 0a = headset off. Off or gone
/// shows nothing; a dongle that stops answering keeps its last reading greyed for
/// <see cref="AsleepKeepSeconds"/>. A dongle is listed only after a valid reply.
/// Clean-room port of BatteryHub src/drivers/hub_5565_headsets.cpp @ 1f964ae1 (GPL-3.0; protocol
/// reference only). BatteryHub took the N9 V2 protocol from BrimDeck (Brands/AtkHeadsets.cs, after
/// Voltide's provider, checked there on an Ultimate dongle) and marks the file untested itself;
/// nothing here has been tested by Halo on hardware.
/// Not ported from that file: the VXE V1 (10d6:0016) and Havit H2039BG (10d6:b011) dongles. They are
/// Actions 10d6 dongles with the same ff90/ff82 pair, and on that vendor's dongles a write to report 55
/// on ff90 is a firmware-update (ADFU) trigger (docs/protocols.md, "Actions ATS28xx dongles").
/// The family name is atk_n9, so these share the ATK N9 Settings toggle.</summary>
public sealed class AtkN9V2Provider : IDeviceProvider
{
    public sealed record Model(ushort Vid, ushort Pid, string Key, string Name);
    public const ushort AtkVid = 0x373b;
    public const int ReportLength = 64;
    public const double DeadlineSeconds = 1.5, AsleepKeepSeconds = 300;
    public static IReadOnlyList<Model> Models { get; } =
    [
        new(AtkVid, 0x1262, "atk_n9v2:1262", "ATK N9 V2 Ultimate"),
        new(AtkVid, 0x12d4, "atk_n9v2:12d4", "ATK N9 V2 PRO"),
        new(AtkVid, 0x12d6, "atk_n9v2:12d6", "ATK N9 V2 Ultra"),
    ];
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (DeviceStatus Status, double When)> last = new(StringComparer.Ordinal);
    public string Name => "atk_n9";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <param name="monotonicSeconds">Reply deadlines and the asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public AtkN9V2Provider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] MakeRequest() { var r = new byte[ReportLength]; r[0] = 0x55; r[1] = 0x65; r[2] = 0x01; return r; }

    /// <summary>A battery reply: <c>Off</c> for 55 0a or state 1a, else the level and power state; null when the
    /// report is not a battery reply.</summary>
    public static (bool Off, int Level, bool Charging, bool Full)? ParseReply(ReadOnlySpan<byte> r)
    {
        if (r.Length < 2 || r[0] != 0x55) return null;
        if (r[1] == 0x0a) return (true, 0, false, false);
        if (r[1] != 0x65 || r.Length < 4) return null;
        int level = r[2], state = r[3];
        if (state == 0x1a) return (true, 0, false, false);
        if (state == 0x04) return (false, level is >= 1 and <= 100 ? level : 100, false, true);
        if (state is 0x02 or 0x03 && level <= 100) return (false, level, state == 0x03, false);
        return null;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var before = new Dictionary<string, (DeviceStatus, double)>(last, StringComparer.Ordinal);
        try { return Poll(cancellationToken); }
        catch (OperationCanceledException) { last.Clear(); foreach (var row in before) last[row.Key] = row.Value; throw; }
        finally { gate.Release(); }
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested();
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(AtkVid); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        var output = new List<DeviceStatus>();
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var model in Models)
        {
            token.ThrowIfCancellationRequested();
            var collections = infos.Where(d => d.ProductId == model.Pid && d.VendorId == model.Vid && d.UsagePage == 0xff90 && d.Usage == 0x0001).ToArray();
            if (collections.Length == 0) continue;
            present.Add(model.Key);
            (bool Off, int Level, bool Charging, bool Full)? reading = null;
            foreach (var d in collections)
            {
                if (!OemHeadsetHid.LengthIs(caps, d, ReportLength, token)) continue;
                diagnostics.Add($"[{model.Name}] {model.Vid:x4}:{model.Pid:x4} iface={d.InterfaceNumber}");
                reading = OemHeadsetHid.Exchange(transport, d.Path, MakeRequest(), ReportLength, DeadlineSeconds, 32, monotonic,
                    reply => ParseReply(reply), diagnostics, nativeWriteErrorsAsNegative, token);
                if (reading is not null) break;
            }
            token.ThrowIfCancellationRequested();
            if (reading is { Off: true })
            {
                diagnostics.Add("  -> headset off"); last.Remove(model.Key); continue;
            }
            if (reading is { } live)
            {
                var status = new DeviceStatus(model.Key, model.Name, live.Level, live.Charging, true, Name, Kind: "headset", Via: "2.4 GHz receiver", Full: live.Full);
                last[model.Key] = (status, monotonic()); output.Add(status); continue;
            }
            if (last.TryGetValue(model.Key, out var old) && monotonic() - old.When <= AsleepKeepSeconds)
                output.Add(old.Status with { Charging = false, Full = false, Online = false, ChargingKnown = false, Asleep = true });
            else last.Remove(model.Key);
        }
        foreach (var key in last.Keys.Where(key => !present.Contains(key)).ToArray()) last.Remove(key);
        return output;
    }
}
