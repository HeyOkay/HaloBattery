using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>MCHOSE K87 / K99 receivers that come as 05AC:024F (Apple's vendor id, also used by SONiX
/// dongles, the AULA F108 Pro and the Lofree Flow Lite84). Clean-room port (protocol reference only,
/// no code copied) of BatteryHub 1.1.4 src/drivers/aula.cpp (kReceivers, HasMchoseLayout) at
/// 1f964ae1, GPL-3.0; from BatteryHub issue #1417 (MCHOSE K87), not marked tested there, and not
/// tested in Halo. The battery frame is the existing M HUB one (<see cref="MchoseKbProvider"/>:
/// 13 4A 01 .. 5E, 20-byte reply, level byte 5, charging high nibble of byte 6). Only the MCHOSE
/// layout is asked: the interface-1 FF02:0002 collection whose output report Windows reports as
/// 20 bytes, next to an interface-1 FF04:0002 collection. Lofree's 17-byte FF02 collection and the
/// SONiX/F108 FF60 collection never get the frame. A separate class (same Settings family as
/// mchose_kb) so the MCHOSE keyboard reader's pinned enumeration stays unchanged. A silent receiver
/// keeps its last level greyed as asleep, tied to the collection it was read from: a successful
/// enumeration that lists another MCHOSE collection, or no longer lists that path, drops it.</summary>
public sealed class MchoseKbAppleProvider : IDeviceProvider
{
    public const ushort VendorId = 0x05ac, ProductId = 0x024f;
    public const string Key = "mchose_kb:05ac024f", DisplayName = "MCHOSE wireless keyboard";
    public const double AsleepKeepSeconds = 1800;
    private readonly IHidTransport transport;
    private readonly MchoseKbProvider reader;
    private readonly CompXProtocol compx;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When, byte[] Path)? last;
    public string Name => "mchose_kb";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public MchoseKbAppleProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, Func<double>? monotonicSeconds = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        reader = new MchoseKbProvider(transport, clock, caps); compx = new CompXProtocol(caps);
        monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock);
    }

    /// <summary>The BY collection of an MCHOSE receiver on this id, or null.</summary>
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token = default)
    {
        var mine = infos.Where(d => d.VendorId == VendorId && d.ProductId == ProductId && d.InterfaceNumber == 1).ToArray();
        if (!mine.Any(d => d.UsagePage == 0xff04 && d.Usage == 2)) return null;
        foreach (var d in mine.Where(d => d.UsagePage == 0xff02 && d.Usage == 2))
        {
            if (compx.OutputLength(d.Path, token) == MchoseKbProvider.ReportSize) return d;
            diagnostics.Add($"[MCHOSE-KB 05ac:024f] output report is not {MchoseKbProvider.ReportSize} bytes; nothing sent");
        }
        return null;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); cancellationToken.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); }
            catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
            cancellationToken.ThrowIfCancellationRequested();
            var d = Pick(infos, cancellationToken);
            if (last is { } held && (d is not null ? !held.Path.AsSpan().SequenceEqual(d.Path)
                    : !infos.Any(i => i.ProductId == ProductId && held.Path.AsSpan().SequenceEqual(i.Path))))
            {
                last = null; diagnostics.Add("[MCHOSE-KB 05ac:024f] receiver gone or at another path: held level dropped");
            }
            if (d is null) return [];
            var got = await reader.ReadAsync(d.Path, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (got is { } reading)
            {
                bool? charging = MchoseKbProvider.ParseCharging(reading.Flags);
                last = (reading.Level, monotonic(), d.Path.ToArray());
                diagnostics.Add($"[MCHOSE-KB 05ac:024f] {reading.Level}% flags=0x{reading.Flags:x2}");
                return [new(Key, DisplayName, reading.Level, charging ?? false, true, Name, Kind: "keyboard", Via: "2.4 GHz receiver", WakeOnInput: true, ChargingKnown: charging.HasValue)];
            }
            if (last is { } old && monotonic() - old.When <= AsleepKeepSeconds)
                return [new(Key, DisplayName, old.Level, false, false, Name, Kind: "keyboard", Via: "2.4 GHz receiver", WakeOnInput: true, ChargingKnown: false, Asleep: true)];
            last = null;
            return [];
        }
        finally { gate.Release(); }
    }
}
