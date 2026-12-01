using System.Globalization;
using System.Text.RegularExpressions;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers;

public sealed class BluetoothPnpProvider(IBluetoothSnapshotSource? source = null, IClock? clock = null) : IDeviceProvider, IProviderHealth
{
    private readonly IBluetoothSnapshotSource source = source ?? new BluetoothNativeSource();
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly Dictionary<string, int> levels = new();
    private readonly Dictionary<string, DeviceStatus> shown = new();
    private readonly Dictionary<string, int> misses = new();
    private readonly Dictionary<string, double> phoneOff = new();
    public string Name => "bluetooth";
    public IReadOnlyList<string> Diagnostics { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> ReadErrors { get; private set; } = Array.Empty<string>();

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ReadErrors = Array.Empty<string>();
            try
            {
                var snapshot = await source.ReadAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                ReadErrors = snapshot.Connections
                    .Where(connection => connection.Error && connection.Connected is null)
                    .Select(connection => $"Bluetooth connection {connection.Address}: native state unavailable; fallback may be uncertain.")
                    .ToArray();
                var fresh = Group(snapshot);
                Diagnostics = new[]
                {
                    $"[Bluetooth] native: {snapshot.Nodes.Count} nodes, {fresh.Count} shown"
                };
                return Merge(fresh);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                ReadErrors = new[]
                {
                    "Bluetooth native snapshot failed: " + e.GetType().Name
                };
                Diagnostics = new[]
                {
                    "[Bluetooth] native snapshot failed: " + e.GetType().Name
                };
                return shown.Values.Select(AsStale).ToArray();
            }
        }
        finally
        {
            pollGate.Release();
        }
    }

    public static int? BatteryLevel(object? value)
    {
        if (value is int parsedLevel)
            return parsedLevel is >= 0 and <= 100 ? parsedLevel : null;
        if (value is uint unsignedLevel)
            return unsignedLevel <= 100 ? (int)unsignedLevel : null;
        if (value is string text && text.Length <= 16 && Regex.IsMatch(text.Trim(), @"^[0-9]{1,3}$") && int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out parsedLevel) && parsedLevel <= 100)
            return parsedLevel;
        return null;
    }

    public static string? MacOf(string instanceId)
    {
        var root = Regex.Match(instanceId, @"DEV_([0-9A-F]{12})(?![0-9A-F])", RegexOptions.IgnoreCase);
        if (root.Success)
            return root.Groups[1].Value.ToUpperInvariant();
        var matches = Regex.Matches(instanceId, @"(?<![0-9A-F])([0-9A-F]{12})(?![0-9A-F])", RegexOptions.IgnoreCase);
        return matches.Count == 0 ? null : matches[^1].Groups[1].Value.ToUpperInvariant();
    }

    public static string Kind(uint? rawClass, bool lowEnergy)
    {
        if (rawClass is null)
            return "";
        uint value = rawClass.Value;
        if (lowEnergy)
        {
            uint category = value >> 6, subcategory = value & 63;
            return category switch
            {
                1 when subcategory == 0 => "phone",
                15 => subcategory switch
                {
                    1 => "keyboard",
                    2 => "mouse",
                    3 or 4 => "gamepad",
                    _ => ""
                },
                37 => "headset",
                _ => ""
            };
        }

        uint majorClass = (value >> 8) & 31, minorClass = (value >> 2) & 63;
        return majorClass switch
        {
            2 when minorClass <= 3 => "phone",
            4 when minorClass is 1 or 2 or 6 => "headset",
            5 => (minorClass & 15)is 1 or 2 ? "gamepad" : (minorClass >> 4) switch
            {
                1 => "keyboard",
                2 => "mouse",
                3 => "keyboard",
                _ => ""
            },
            _ => ""
        };
    }

    private sealed class GroupState
    {
        public int? Level;
        public bool StatusOk, WinError, Audio;
        public bool? Pnp, Win;
        public string? RootName, NodeName, WinName;
        public string Kind = "";
    }

    private List<DeviceStatus> Group(BluetoothSnapshot snapshot)
    {
        var groups = new Dictionary<string, GroupState>();
        GroupState GetGroup(string mac)
        {
            if (!groups.TryGetValue(mac, out var deviceState))
                groups[mac] = deviceState = new();
            return deviceState;
        }

        foreach (var node in snapshot.Nodes)
        {
            string? mac = MacOf(node.InstanceId);
            if (mac is null)
                continue;
            var deviceState = GetGroup(mac);
            if (Regex.IsMatch(node.InstanceId, @"^(BTHENUM|BTHLE)\\DEV_", RegexOptions.IgnoreCase) && !string.IsNullOrEmpty(node.Name))
                deviceState.RootName = node.Name;
            if (new[]
            {
                "0000110b-",
                "0000111e-",
                "00001108-",
                "00001131-"
            }.Any(status => node.InstanceId.Contains(status, StringComparison.OrdinalIgnoreCase)))
                deviceState.Audio = true;
            int? level = BatteryLevel(node.Battery);
            if (level is not null)
            {
                deviceState.Level = level;
                deviceState.NodeName ??= node.Name;
                deviceState.StatusOk |= node.Status.Equals("OK", StringComparison.OrdinalIgnoreCase);
            }

            if (node.Connected is not null)
                deviceState.Pnp = (deviceState.Pnp ?? false) || node.Connected.Value;
        }

        foreach (var connection in snapshot.Connections)
        {
            string mac = connection.Address.Replace(":", "").Replace("-", "").ToUpperInvariant();
            if (!Regex.IsMatch(mac, @"^[0-9A-F]{12}$"))
                continue;
            var deviceState = GetGroup(mac);
            if (connection.Connected is not null)
                deviceState.Win = (deviceState.Win ?? false) || connection.Connected.Value;
            deviceState.WinError |= connection.Error;
            deviceState.WinName ??= connection.Name;
            if (deviceState.Kind.Length == 0)
                deviceState.Kind = Kind(connection.Class, connection.LowEnergy);
        }

        var nextLevels = new Dictionary<string, int>(levels);
        var result = new List<DeviceStatus>();
        foreach (var(mac, deviceState)in groups)
        {
            bool cached = deviceState.Level is null;
            int? level = deviceState.Level;
            if (level is not null)
                nextLevels[mac] = level.Value;
            else if (nextLevels.TryGetValue(mac, out int saved))
                level = saved;
            if (level is null)
                continue;
            bool connected = deviceState.Win ?? deviceState.Pnp ?? (!deviceState.WinError && deviceState.StatusOk);
            if (!connected)
                continue;
            result.Add(new("bt:" + mac, (deviceState.RootName ?? deviceState.WinName ?? deviceState.NodeName ?? ("Bluetooth " + mac)).Trim(), level, Online: !cached, Source: Name, Kind: deviceState.Kind.Length > 0 ? deviceState.Kind : deviceState.Audio ? "headset" : "", ChargingKnown: !cached, PollingStale: cached));
        }

        levels.Clear();
        foreach (var pair in nextLevels)
            levels[pair.Key] = pair.Value;
        return result;
    }

    private static DeviceStatus AsStale(DeviceStatus status) => status with
    {
        Online = false,
        Charging = false,
        ChargingKnown = false,
        PollingStale = true
    };
    private IReadOnlyList<DeviceStatus> Merge(List<DeviceStatus> fresh)
    {
        var current = fresh.ToDictionary(status => status.Key);
        var result = new List<DeviceStatus>(fresh);
        foreach (var status in fresh)
        {
            shown[status.Key] = status;
            misses[status.Key] = 0;
            phoneOff.Remove(status.Key);
        }

        foreach (string key in shown.Keys.ToArray())
        {
            if (current.ContainsKey(key))
                continue;
            var status = shown[key];
            if (status.Kind == "phone" && misses.GetValueOrDefault(key) == 0)
            {
                if (!phoneOff.TryGetValue(key, out double since))
                    phoneOff[key] = since = clock.UnixSeconds;
                if (clock.UnixSeconds - since < 30)
                {
                    result.Add(status with { Charging = false, ChargingKnown = false });
                    continue;
                }

                phoneOff.Remove(key);
            }

            int count = misses.GetValueOrDefault(key) + 1;
            misses[key] = count;
            if (count < 2)
                result.Add(AsStale(status));
            else
            {
                shown.Remove(key);
                misses.Remove(key);
                phoneOff.Remove(key);
            }
        }

        return result;
    }
}
