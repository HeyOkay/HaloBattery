using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>VGN and iLovBee keyboard receivers that take the M HUB "BY" battery frame
/// (<see cref="MchoseKbProvider"/>: 13 4A 01 .. 5E, 20-byte reply, level byte 5, charging high nibble of
/// byte 6) on their FF02:0002 collection: 258A:024F and 258A:027F (VGN V98 Pro V3), 258A:027B (VGN V87 V2),
/// 391D:2A01 (VGN N75 V2), 391D:2A02 (VGN V108), 258A:01BB (the receiver of the iLovBee B75, which other
/// brands' keyboards come with too) and 258A:0233 (SinoWealth's "Gaming KB" receiver, shipped with EWEADN X98
/// Touch, RK X98 and iRocks K107R keyboards). Ids, names and the exact 20-byte gate from qu1ncky/BatteryTray
/// src/providers/aula_mchose.rs @0d0cb99 (MIT; facts only, own C#), whose sources are
/// myfinder-device-battery's notes on VGN's receivers, cheshub's iLovBee B75 protocol notes and replies owners
/// captured on 258A:024F (99 %, then the same with the cable in: flags 0x10) and on 258A:01BB (100 %). Untested
/// on hardware there and in Halo. 258A:0233 is not in BatteryTray: an EWEADN X98 Touch owner read 75 % through it
/// with this frame in myfinder-device-battery (issue #1933, matching EWEADN's web driver; AGPL, facts only), and
/// BatteryHub's device-library/rules/258A-0233.json (GPL; facts only) asks it the same way. Confirmed in Halo on an
/// iRocks K107R (#954): level, charging on the cable, and the keyboard still sleeps.
/// Unrelated devices carry these ids (258A is a SinoWealth vendor id, 391D VGN's
/// mouse id), so a receiver is asked only when its FF02:0002 collection reports exactly 20-byte input and
/// output reports, and a level of 0 (what such a receiver answers for a keyboard that is off) is no reading.
/// A separate class under the mchose_kb name and Settings toggle, so the MCHOSE keyboard reader's pinned
/// enumeration stays unchanged. Each receiver has its own key; a silent one keeps its last level greyed as
/// asleep for <see cref="AsleepKeepSeconds"/>, tied to the collection it was read from.</summary>
public sealed class MchoseKbVgnProvider : IDeviceProvider
{
    public const double AsleepKeepSeconds = 1800;
    public static IReadOnlyDictionary<(ushort Vid, ushort Pid), string> Receivers { get; } = new Dictionary<(ushort, ushort), string>
    {
        [(0x258a, 0x024f)] = "VGN V98 Pro V3",
        [(0x258a, 0x027f)] = "VGN V98 Pro V3",
        [(0x258a, 0x027b)] = "VGN V87 V2",
        [(0x391d, 0x2a01)] = "VGN N75 V2",
        [(0x391d, 0x2a02)] = "VGN V108",
        [(0x258a, 0x01bb)] = "2.4 GHz keyboard (iLovBee receiver)",
        [(0x258a, 0x0233)] = "2.4 GHz keyboard (SinoWealth receiver)",
    };
    public static IReadOnlyList<ushort> Vendors { get; } = Receivers.Keys.Select(id => id.Vid).Distinct().Order().ToArray();
    public static string Key(ushort vid, ushort pid) => $"mchose_kb:{vid:x4}{pid:x4}";
    private readonly IHidTransport transport;
    private readonly MchoseKbProvider reader;
    private readonly CompXProtocol compx;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, double When, byte[] Path)> held = new(StringComparer.Ordinal);
    public string Name => "mchose_kb";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public MchoseKbVgnProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, Func<double>? monotonicSeconds = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        reader = new MchoseKbProvider(transport, clock, caps); compx = new CompXProtocol(caps);
        monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock);
    }

    /// <summary>The receiver's BY collection: FF02:0002 with exactly 20-byte input and output reports.</summary>
    public HidDeviceInfo? Pick(IEnumerable<HidDeviceInfo> infos, CancellationToken token = default)
    {
        foreach (var d in infos.Where(d => d.UsagePage == 0xff02 && d.Usage == 2))
        {
            var lengths = compx.QueryReportLengths(d.Path, token);
            if (lengths is { Input: MchoseKbProvider.ReportSize, Output: MchoseKbProvider.ReportSize }) return d;
            diagnostics.Add($"  {d.VendorId:x4}:{d.ProductId:x4} ff02:0002 reports {lengths?.Input.ToString() ?? "?"}/{lengths?.Output.ToString() ?? "?"} bytes, not {MchoseKbProvider.ReportSize}: nothing sent");
        }
        return null;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var before = new Dictionary<string, (int Level, double When, byte[] Path)>(held, StringComparer.Ordinal);
        try
        {
            diagnostics.Clear(); var infos = new List<HidDeviceInfo>(); var failed = new HashSet<ushort>();
            foreach (ushort vendor in Vendors)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try { infos.AddRange(transport.Enumerate(vendor)); }
                catch (Exception e) when (e is not OperationCanceledException) { failed.Add(vendor); diagnostics.Add($"enumerate {vendor:x4}: " + e.Message); }
            }
            cancellationToken.ThrowIfCancellationRequested();
            var output = new List<DeviceStatus>();
            foreach (var ((vid, pid), name) in Receivers)
            {
                if (failed.Contains(vid)) continue;   // nothing known this poll: a held level stays as it was
                string key = Key(vid, pid);
                var d = Pick(infos.Where(i => i.VendorId == vid && i.ProductId == pid), cancellationToken);
                if (held.TryGetValue(key, out var old) && (d is null || !old.Path.AsSpan().SequenceEqual(d.Path)))
                {
                    held.Remove(key); diagnostics.Add($"[MCHOSE-KB {vid:x4}:{pid:x4}] receiver gone or at another path: held level dropped");
                }
                if (d is null) continue;
                diagnostics.Add($"[MCHOSE-KB {vid:x4}:{pid:x4}] {name}");
                var got = await reader.ReadAsync(d.Path, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (got is { Level: > 0 } reading)
                {
                    bool? charging = MchoseKbProvider.ParseCharging(reading.Flags);
                    held[key] = (reading.Level, monotonic(), d.Path.ToArray());
                    diagnostics.Add($"  -> {reading.Level}% flags=0x{reading.Flags:x2}");
                    output.Add(new(key, name, reading.Level, charging ?? false, true, Name, Kind: "keyboard", Via: "2.4 GHz receiver", WakeOnInput: true, ChargingKnown: charging.HasValue));
                    continue;
                }
                diagnostics.Add(got is null ? "  no answer (keyboard off or asleep)" : "  level 0: keyboard off, no reading");
                if (held.TryGetValue(key, out var last) && monotonic() - last.When <= AsleepKeepSeconds)
                    output.Add(new(key, name, last.Level, false, false, Name, Kind: "keyboard", Via: "2.4 GHz receiver", WakeOnInput: true, ChargingKnown: false, Asleep: true));
                else held.Remove(key);
            }
            return output;
        }
        catch (OperationCanceledException)
        {
            held.Clear(); foreach (var row in before) held[row.Key] = row.Value; throw;
        }
        finally { gate.Release(); }
    }
}
