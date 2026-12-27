using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers;

// Port of providers/hid_battery.py (#570, VENDOR_OWNED from #583): the standard-HID
// battery fallback. Many peripherals publish the battery fields the HID specification
// defines instead of a vendor protocol; StandardHidBattery (halo/hidp.py) reads them
// through Windows' own parser. Deliberately narrow and last:
// - only collections whose own top-level usage is a battery level are opened - a
//   keyboard's or a pen tablet's vendor collection is never touched (polling a
//   digitizer flipped an XP-Pen's Y axis, BatteryHub issue #232);
// - only feature and input reports are read, never written;
// - a reading that does not parse, or a level outside 0-100, is dropped, not guessed;
// - one icon per (vendor, product), even if the device exposes several collections;
// - a receiver in VendorOwned is skipped: its vendor reader owns it, and its standard
//   battery field is not the device's level (a switched-off MAONO PD200W's receiver
//   reports 0 %).
// A vendor driver always wins: DeviceDeduplicator.DropHidBatteryDuplicates removes this
// provider's reading when another provider already reports the same device.
public sealed class HidBatteryProvider(IHidTransport transport, IStandardHidBatteryReader? reader = null) : IDeviceProvider
{
    public const string ProviderName = "hid_battery";
    public static readonly IReadOnlySet<(ushort Vid, ushort Pid)> VendorOwned = new HashSet<(ushort, ushort)>
    {
        (0x352F, 0x040E), // MAONO PD200W receiver (providers/maono.py)
    };
    private readonly IStandardHidBatteryReader reader = reader ?? new WindowsStandardHidBattery();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private List<string> diagnostics = [];

    public string Name => ProviderName;
    public IReadOnlyList<string> Diagnostics => diagnostics.TakeLast(20).ToArray();

    internal static string Key(ushort vid, ushort pid) => $"hid:{vid:x4}:{pid:x4}";

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        PollInterfacesAsync(null, cancellationToken);

    internal async Task<IReadOnlyList<DeviceStatus>> PollInterfacesAsync(
        IReadOnlySet<(ushort Vid, ushort Pid)>? interfaces, CancellationToken cancellationToken)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return Poll(cancellationToken, interfaces); }
        finally { pollGate.Release(); }
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token, IReadOnlySet<(ushort Vid, ushort Pid)>? interfaces)
    {
        diagnostics = [];
        token.ThrowIfCancellationRequested();
        if (!reader.Available) return [];
        IReadOnlyList<HidDeviceInfo> devices;
        try
        {
            devices = interfaces is null ? transport.Enumerate(0) :
                interfaces.SelectMany(d => transport.Enumerate(d.Vid, d.Pid)).ToArray();
        }
        catch (Exception error) when (error is not OperationCanceledException) { return []; }
        var found = new Dictionary<string, DeviceStatus>(StringComparer.Ordinal);
        foreach (var device in devices)
        {
            token.ThrowIfCancellationRequested();
            if (device is null || !StandardHidBattery.IsLevelUsage(device.UsagePage, device.Usage)) continue;
            ushort vid = device.VendorId, pid = device.ProductId;
            if (vid == 0 || device.Path is not { Length: > 0 } path || VendorOwned.Contains((vid, pid))) continue;
            if (interfaces is not null && !interfaces.Contains((vid, pid))) continue;
            string key = Key(vid, pid);
            if (found.ContainsKey(key)) continue;
            StandardBattery? reading;
            try { reading = reader.Read(path, vid); }
            catch (Exception error) when (error is not OperationCanceledException) { reading = null; }
            if (reading is null) continue;
            string name = (device.Product ?? "").Trim() is { Length: > 0 } product ? product : "Wireless device";
            found[key] = new(key, name, reading.Level, reading.Charging, true, ProviderName, ChargingKnown: reading.ChargingKnown);
            diagnostics.Add($"[HID] {vid:x4}:{pid:x4} '{name}' {reading.Level}%{(reading.Charging ? " charging" : "")}");
        }
        return found.Values.ToArray();
    }
}
