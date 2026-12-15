using HaloBattery.Core.Providers.Vendors.Shared;

namespace HaloBattery.Core.Providers;

/// <summary>A Bluetooth device the Bluetooth reader saw connected to this PC. <paramref name="Address"/>
/// is 12 upper-case hex digits; <paramref name="Classic"/> means Windows has a Bluetooth Classic
/// (BR/EDR) node or connection for it, not only Bluetooth LE.</summary>
public sealed record ConnectedBluetoothDevice(string Address, string Name, string Kind = "", bool Classic = true);

/// <summary>One valid Bluetooth snapshot's connected devices: when (monotonic seconds) and which.</summary>
public sealed record ConnectedBluetoothSnapshot(long Version, double At, IReadOnlyList<ConnectedBluetoothDevice> Devices);

/// <summary>
/// The devices the Bluetooth reader's last valid snapshot showed as connected to this PC, with or
/// without a battery level (#663). Readers that talk to a Bluetooth device directly (the HUAWEI
/// FreeBuds reader) use it to contact only devices that are connected here, without a Windows
/// query of their own. An invalid or failed snapshot publishes nothing, so the last list simply
/// ages; with the Bluetooth reader turned off it is never refreshed.
/// </summary>
public sealed class ConnectedBluetoothDevices(Func<double>? monotonicSeconds = null)
{
    private readonly Func<double> now = monotonicSeconds ?? ProviderMonotonic.Now;
    private readonly object gate = new();
    private ConnectedBluetoothSnapshot? latest;
    private long version;

    public ConnectedBluetoothSnapshot? Latest { get { lock (gate) return latest; } }

    public void Publish(IEnumerable<ConnectedBluetoothDevice> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        var list = devices.ToArray();
        lock (gate) latest = new(++version, now(), Array.AsReadOnly(list));
    }
}
