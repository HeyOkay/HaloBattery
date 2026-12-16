using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers;

public sealed class BluetoothPnpProvider(IBluetoothSnapshotSource? source = null, IClock? clock = null,
    ConnectedBluetoothDevices? connectedDevices = null) : IBackgroundDeviceProvider, IProviderHealth
{
    private readonly IBluetoothSnapshotSource source = source ?? new BluetoothNativeSource();
    // Every valid snapshot's connected devices, for readers that contact a device directly (#663).
    private readonly ConnectedBluetoothDevices? connectedDevices = connectedDevices;
    private readonly IClock clock = clock ?? new BluetoothMonotonicClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly Dictionary<string, int> levels = new();
    private readonly Dictionary<string, DeviceStatus> shown = new();
    private readonly Dictionary<string, int> misses = new();
    private readonly Dictionary<string, double> phoneOff = new();
    private readonly object stateGate = new();
    private readonly Dictionary<string, DeviceStatus> published = new();
    private object? owner;
    private long ownershipVersion;
    private readonly SemaphoreSlim watchGate = new(1, 1);
    private NativeBluetoothWatcher? activeWatcher;
    public string Name => "bluetooth";
    public IReadOnlyList<string> Diagnostics { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> ReadErrors { get; private set; } = Array.Empty<string>();

    public async Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publish);
        if (!await watchGate.WaitAsync(0, cancellationToken).ConfigureAwait(false)) throw new InvalidOperationException("Bluetooth already has a watch session.");
        try
        {
            // Reuse the provider's source and its underlying native-read guard across sessions.
            // A cancelled WaitAsync does not imply a blocked cfgmgr32 worker has returned.
            var watcher = new NativeBluetoothWatcher(this, _ => { },
                source as IBluetoothWatchSource ?? new SnapshotOnlyWatchSource(source), clock, publish);
            lock (stateGate) activeWatcher = watcher;
            await watcher.RunAsync(cancellationToken).ConfigureAwait(false);
            if (watcher.Failed) throw new IOException("Bluetooth native watcher failed at " + watcher.FailureStep + ".", watcher.LastFailure);
        }
        finally
        {
            lock (stateGate) activeWatcher = null;
            watchGate.Release();
        }
    }
    public void RequestBackgroundRefresh() { lock (stateGate) activeWatcher?.RequestRefresh(); }
    private sealed class SnapshotOnlyWatchSource(IBluetoothSnapshotSource source) : IBluetoothWatchSource
    {
        public bool WinRtAvailable => false;
        public Task<BluetoothSnapshot> ReadAsync(CancellationToken token) => source.ReadAsync(token);
        public Task<IReadOnlyList<BluetoothConnection>> ReadConnectionsAsync(IReadOnlyList<(string Address, bool LowEnergy)> roots, CancellationToken token) => throw new InvalidOperationException("Connection-only reads unavailable.");
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        long readVersion;
        try
        {
            lock (stateGate)
            {
                if (owner is not null) return published.Values.ToArray();
                readVersion = ownershipVersion;
                ReadErrors = Array.Empty<string>();
            }
            try
            {
                var snapshot = await source.ReadAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var errors = snapshot.Connections
                    .Where(connection => connection.Error && connection.Connected is null)
                    .Select(ConnectionError)
                    .ToArray();
                lock (stateGate)
                {
                    // A watcher that claimed the provider during a one-shot read owns the
                    // cache now; the late one-shot result must not overwrite its state.
                    if (owner is not null || ownershipVersion != readVersion) return published.Values.ToArray();
                    ReadErrors = errors;
                    var fresh = snapshot.IsValid ? Group(snapshot) : null;
                    Diagnostics = SnapshotDiagnostics(snapshot, fresh);
                    return MergeCore(fresh);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                lock (stateGate)
                {
                    if (owner is not null || ownershipVersion != readVersion) return published.Values.ToArray();
                    ReadErrors = ["Bluetooth native snapshot failed: " + BluetoothNativeFailure.Describe(e)];
                    Diagnostics = ["[Bluetooth] native snapshot failed: " + BluetoothNativeFailure.Describe(e)];
                    return MergeCore(null);
                }
            }
        }
        finally
        {
            pollGate.Release();
        }
    }

    private static string ConnectionError(BluetoothConnection connection) =>
        $"Bluetooth connection {connection.Address}: native state unavailable; fallback may be uncertain." +
        (connection.NativeError is null ? "" : " " + connection.NativeError);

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

    public static string? MacOf(string? instanceId)
    {
        instanceId ??= "";
        var root = Regex.Match(instanceId, @"DEV_([0-9A-F]{12})(?![0-9A-F])", RegexOptions.IgnoreCase);
        if (root.Success)
            return root.Groups[1].Value.ToUpperInvariant();
        var matches = Regex.Matches(instanceId, @"(?<![0-9A-F])([0-9A-F]{12})(?![0-9A-F])", RegexOptions.IgnoreCase);
        return matches.Count == 0 ? null : matches[^1].Groups[1].Value.ToUpperInvariant();
    }

    /// <summary>The product id in an Apple or Beats profile node's instance id, which Windows names
    /// after the Device ID record the device gave when it paired: vendor <c>004C</c> with source
    /// <c>0001</c> (a Bluetooth SIG company id), e.g.
    /// <c>BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&amp;0001004C_PID&amp;2014\7&amp;...</c>.
    /// A node without that record (<c>_LOCALMFG&amp;</c>) or with Apple's USB vendor id gives null.
    /// Fact from qu1ncky/BatteryTray src/providers/bluetooth/windows.rs @0d0cb99 (MIT).</summary>
    public static ushort? AppleProductOf(string? instanceId)
    {
        var match = Regex.Match(instanceId ?? "", @"_VID&0001004C_PID&([0-9A-F]{4})(?![0-9A-F])", RegexOptions.IgnoreCase);
        return match.Success ? ushort.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : null;
    }

    public static bool IsRoot(string? instanceId) => Regex.IsMatch(instanceId ?? "", @"^(BTHENUM|BTHLE)\\DEV_[0-9A-F]{12}", RegexOptions.IgnoreCase);
    public static string? NormalizeAddress(string? address)
    {
        string value = Regex.Replace(address ?? "", "[^0-9A-Fa-f]", "").ToUpperInvariant();
        return value.Length == 12 ? value : null;
    }
    public static bool? AsBoolean(object? value) => value switch
    {
        bool boolean => boolean,
        string text when text.Equals("true", StringComparison.OrdinalIgnoreCase) => true,
        string text when text.Equals("false", StringComparison.OrdinalIgnoreCase) => false,
        int integer => integer != 0,
        long integer => integer != 0,
        double number => number != 0,
        _ => null
    };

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
        public object? RootName, NodeName, WinName;
        public string Kind = "";
        // #774: which Bluetooth transports this address has nodes or a connection on. Not part of
        // the Python-parity Snapshot(); only used to fold a phone's hands-free copy into its LE copy.
        public bool LowEnergy, Classic;
        // #774: the Windows container ids (DEVPKEY_Device_ContainerId) of this address's nodes, without the
        // empty and local-computer ids. Also outside Snapshot(); a shared one links the hands-free and LE copies.
        public readonly HashSet<Guid> Containers = [];
        // Every charging state a node of this address reported: 0, 1, or null for anything else.
        public readonly HashSet<int?> ChargeStates = [];
        // The Apple product id from a profile node's instance id; outside Snapshot(), only listed for
        // the AirPods reader.
        public ushort? AppleProduct;
        public IReadOnlyDictionary<string, object?> Snapshot() => new Dictionary<string, object?>
        {
            ["level"] = Level, ["pnp_conn"] = Pnp, ["aep_conn"] = Win,
            ["name"] = NodeName, ["root_name"] = RootName, ["aep_name"] = WinName,
            ["status_ok"] = StatusOk, ["aep_err"] = WinError, ["kind"] = Kind, ["audio"] = Audio,
            ["charge_states"] = new Dictionary<string, object?> { ["set"] = ChargeStates.OrderBy(value => value is null ? "null" : value.Value.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal).ToArray() }
        };
    }
    private sealed record GroupNode(string Id, object? Name, string Status, Guid? Container = null);
    // ChargeReported: the node has a System.Devices.ChargingState property, whatever its value.
    private sealed record GroupProperty(string Id, object? Battery, bool? Connected, bool ChargeReported = false, object? Charge = null);
    private readonly List<string> groupNotes = [];
    private List<DeviceStatus> Group(BluetoothSnapshot snapshot)
    {
        groupNotes.Clear();
        var connected = connectedDevices is null ? null : new List<ConnectedBluetoothDevice>();
        var result = GroupRows(
            snapshot.Nodes.Select(node => new GroupNode(node.InstanceId, node.Name, node.Status, node.ContainerId)).ToArray(),
            snapshot.Nodes.Select(node => new GroupProperty(node.InstanceId, node.Battery, node.Connected, node.ChargeState is not null, node.ChargeState)).ToArray(),
            snapshot.Connections, levels, null, groupNotes, ForgetShown, connected);
        if (connected is not null) connectedDevices!.Publish(connected);
        return result;
    }
    private string[] SnapshotDiagnostics(BluetoothSnapshot snapshot, IReadOnlyList<DeviceStatus>? fresh) =>
        [$"[Bluetooth] native: {snapshot.Nodes.Count} nodes, {fresh?.Count ?? 0} shown", .. groupNotes];
    // providers/bluetooth.py (#608): only an integer 0 (not charging) or 1 (charging) is a state.
    private static int? ChargeState(object? value) => value switch
    {
        int integer when integer is 0 or 1 => integer,
        uint integer when integer is 0 or 1 => (int)integer,
        _ => null
    };

    private static List<DeviceStatus> GroupRows(IReadOnlyList<GroupNode> nodes, IReadOnlyList<GroupProperty> properties,
        IReadOnlyList<BluetoothConnection> connections, IDictionary<string, int> savedLevels,
        Action<string, IReadOnlyDictionary<string, object?>>? observeSlot, ICollection<string>? notes = null,
        Action<string>? onFold = null, List<ConnectedBluetoothDevice>? connectedOut = null)
    {
        var groups = new Dictionary<string, GroupState>();
        GroupState Slot(string mac)
        {
            if (!groups.TryGetValue(mac, out var state)) groups[mac] = state = new();
            observeSlot?.Invoke(mac, state.Snapshot());
            return state;
        }
        foreach (var node in nodes)
        {
            string? mac = MacOf(node.Id);
            if (mac is null) continue;
            var state = Slot(mac);
            if (IsRoot(node.Id) && Truthy(node.Name)) state.RootName = node.Name;
            if (node.Id.StartsWith("BTHLE", StringComparison.OrdinalIgnoreCase)) state.LowEnergy = true;
            else if (node.Id.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase)) state.Classic = true;
            if (node.Container is Guid container && IsDeviceContainer(container)) state.Containers.Add(container);
            state.AppleProduct ??= AppleProductOf(node.Id);
            if (new[] { "0000110b-", "0000111e-", "00001108-", "00001131-" }.Any(service => node.Id.Contains(service, StringComparison.OrdinalIgnoreCase))) state.Audio = true;
        }
        var info = nodes.GroupBy(node => node.Id).ToDictionary(group => group.Key, group => group.Last());
        foreach (var property in properties)
        {
            string? mac = MacOf(property.Id);
            if (mac is null) continue;
            var state = Slot(mac);
            int? level = BatteryLevel(property.Battery);
            if (level is not null)
            {
                state.Level = level;
                if (info.TryGetValue(property.Id, out var node))
                {
                    if (!Truthy(state.NodeName)) state.NodeName = node.Name;
                    state.StatusOk |= node.Status.Equals("OK", StringComparison.OrdinalIgnoreCase);
                }
            }
            if (property.ChargeReported) state.ChargeStates.Add(ChargeState(property.Charge));
            if (property.Connected is not null) state.Pnp = (state.Pnp ?? false) || property.Connected.Value;
        }
        foreach (var connection in connections)
        {
            string? mac = NormalizeAddress(connection.Address);
            if (mac is null) continue;
            var state = Slot(mac);
            if (connection.Connected is not null) state.Win = (state.Win ?? false) || connection.Connected.Value;
            state.WinError |= connection.Error;
            if (!Truthy(state.WinName)) state.WinName = connection.Name;
            if (state.Kind.Length == 0) state.Kind = Kind(connection.Class, connection.LowEnergy);
            if (connection.LowEnergy) state.LowEnergy = true; else state.Classic = true;
        }
        var result = new List<DeviceStatus>();
        foreach (var (mac, state) in groups)
        {
            // Connected devices are listed with or without a level, for direct readers (#663).
            if (connectedOut is not null && (state.Win ?? state.Pnp ?? (!state.WinError && state.StatusOk)) &&
                (Truthy(state.RootName) ? state.RootName : Truthy(state.WinName) ? state.WinName : state.NodeName) is string listed &&
                listed.Trim().Length > 0)
                connectedOut.Add(new(mac, listed.Trim(), state.Kind.Length > 0 ? state.Kind : state.Audio ? "headset" : "", state.Classic,
                    state.AppleProduct));
            bool cached = state.Level is null;
            int? level = state.Level;
            if (level is not null) savedLevels[mac] = level.Value;
            else if (savedLevels.TryGetValue(mac, out int saved)) level = BatteryLevel(saved);
            if (level is null) continue;
            object name = Truthy(state.RootName) ? state.RootName! : Truthy(state.WinName) ? state.WinName! : Truthy(state.NodeName) ? state.NodeName! : "Bluetooth " + mac;
            if (name is not string text) throw new InvalidOperationException("Invalid Bluetooth name.");
            bool connected = state.Win ?? state.Pnp ?? (!state.WinError && state.StatusOk);
            if (!connected) continue;
            var states = state.ChargeStates;
            bool charging = !cached && states.Count == 1 && states.Contains(1);
            // Keep level-only devices eligible for their existing battery notifications.
            // An explicit Unknown or conflicting service-node reports suppress those alerts.
            bool known = !cached && (states.Count == 0 || (states.Count == 1 && (states.Contains(0) || states.Contains(1))));
            result.Add(new("bt:" + mac, text.Trim(), level, charging, Online: !cached, Source: "bluetooth",
                Kind: state.Kind.Length > 0 ? state.Kind : state.Audio ? "headset" : "", ChargingKnown: known, PollingStale: cached));
        }
        return FoldPhoneHandsFreeCopies(result, groups.ToDictionary(pair => "bt:" + pair.Key,
            pair => new PhoneLinks(pair.Value.LowEnergy, pair.Value.Classic, pair.Value.Containers)), notes, onFold);
    }

    // Windows gives nodes without a physical device of their own (the PC's radio and its services) the
    // local-computer container; neither it nor the empty id says that two addresses are one phone.
    private static readonly Guid LocalComputerContainer = new("00000000-0000-0000-FFFF-FFFFFFFFFFFF");
    private static bool IsDeviceContainer(Guid container) => container != Guid.Empty && container != LocalComputerContainer;
    private sealed record PhoneLinks(bool LowEnergy, bool Classic, IReadOnlySet<Guid> Containers)
    {
        public static readonly PhoneLinks None = new(false, false, new HashSet<Guid>());
    }

    /// <summary>#774: Windows lists an iPhone (or another phone) twice, once for its classic
    /// hands-free link and once for its Bluetooth LE link. The hands-free copy only moves in five
    /// steps (the HFP battery bars), so it sits at 80 or 100 % while the LE copy follows the real
    /// level. A classic-only phone is hidden only when a live LE-only phone has the same name AND
    /// Windows puts both under one device container. A name alone can't tell one phone on two
    /// transports from two different phones called "iPhone", so without a shared container both
    /// stay. Phones on one transport, other kinds, and differently named phones are unchanged.</summary>
    private static List<DeviceStatus> FoldPhoneHandsFreeCopies(List<DeviceStatus> rows,
        IReadOnlyDictionary<string, PhoneLinks> links, ICollection<string>? notes, Action<string>? onFold)
    {
        PhoneLinks Of(DeviceStatus row) => links.TryGetValue(row.Key, out var value) ? value : PhoneLinks.None;
        static string Ids(IEnumerable<Guid> ids) => ids.Any() ? string.Join(", ", ids.Select(id => id.ToString("B"))) : "none";
        var le = rows.Where(row => row.Kind == "phone" && row.Online && !row.PollingStale && Of(row) is { LowEnergy: true, Classic: false }).ToArray();
        if (le.Length == 0) return rows;
        var kept = new List<DeviceStatus>(rows.Count);
        foreach (var row in rows)
        {
            if (row.Kind == "phone" && Of(row) is { LowEnergy: false, Classic: true } classic)
            {
                var twins = le.Where(other => string.Equals(other.Name, row.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (twins.Length > 0)
                {
                    var twin = twins.FirstOrDefault(other => Of(other).Containers.Overlaps(classic.Containers));
                    if (twin is not null)
                    {
                        notes?.Add($"[Bluetooth] {row.Name} ({row.Key[3..]}): hands-free copy of the Bluetooth LE phone {twin.Key[3..]} " +
                            $"(same Windows container {Ids(Of(twin).Containers.Intersect(classic.Containers))}), not shown");
                        // A confirmed duplicate must not return through the missing-phone grace period.
                        onFold?.Invoke(row.Key);
                        continue;
                    }
                    notes?.Add($"[Bluetooth] {row.Name} ({row.Key[3..]}): same name as the Bluetooth LE phone {string.Join(", ", twins.Select(other => other.Key[3..]))} " +
                        $"but no shared Windows container (hands-free: {Ids(classic.Containers)}; LE: {Ids(twins.SelectMany(other => Of(other).Containers).Distinct())}), both shown");
                }
            }
            kept.Add(row);
        }
        return kept;
    }
    private static bool Truthy(object? value) => value is not null && value is not false && value is not "" && value is not 0;

    public static DeviceStatus AsStale(DeviceStatus status) => status with
    {
        Online = false,
        Charging = false,
        ChargingKnown = false,
        PollingStale = true
    };
    public void Claim(object newOwner) { ArgumentNullException.ThrowIfNull(newOwner); lock (stateGate) { owner = newOwner; ownershipVersion++; } }
    public void Release(object oldOwner) { lock (stateGate) if (ReferenceEquals(owner, oldOwner)) { owner = null; ownershipVersion++; } }
    public IReadOnlyList<DeviceStatus>? Handle(string? raw, object? snapshotOwner = null)
    {
        lock (stateGate)
        {
            if (!ReferenceEquals(owner, snapshotOwner)) return null;
            return MergeCore(ParseCore(raw));
        }
    }
    public IReadOnlyList<DeviceStatus>? HandleSnapshot(BluetoothSnapshot snapshot, object? snapshotOwner = null)
        => HandleSnapshotUpdate(snapshot, snapshotOwner)?.Statuses;
    public BackgroundDeviceUpdate? HandleSnapshotUpdate(BluetoothSnapshot snapshot, object? snapshotOwner = null)
    {
        lock (stateGate)
        {
            if (!ReferenceEquals(owner, snapshotOwner)) return null;
            var fresh = snapshot.IsValid ? Group(snapshot) : null;
            ReadErrors = snapshot.IsValid ? snapshot.Connections.Where(connection => connection.Error && connection.Connected is null)
                .Select(ConnectionError).ToArray() : ["Bluetooth native snapshot invalid."];
            Diagnostics = snapshot.IsValid ? SnapshotDiagnostics(snapshot, fresh) : ["[Bluetooth] native snapshot invalid"];
            return new(MergeCore(fresh), fresh?.Where(status => status.Online && !status.PollingStale && status.Level is not null)
                .Select(status => status.Key).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal));
        }
    }
    public IReadOnlyList<DeviceStatus>? Parse(string? raw) { lock (stateGate) return ParseCore(raw); }
    private IReadOnlyList<DeviceStatus>? ParseCore(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        try
        {
            // Python's legacy JSON parser accepts these numeric constants. Preserve the
            // snapshot as authoritative but refuse the non-integral battery value.
            using var document = JsonDocument.Parse(NormalizeLegacyNumbers(raw));
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("devs", out _)) return null;
            var copy = new Dictionary<string, int>(levels);
            var grouped = GroupDevices(document.RootElement, copy);
            levels.Clear();
            foreach (var pair in copy) levels[pair.Key] = pair.Value;
            return grouped;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException) { return null; }
    }

    private static string NormalizeLegacyNumbers(string raw) => Regex.Replace(raw,
        "\"(?:\\\\.|[^\"\\\\])*\"|(?<![A-Za-z0-9_])(?:-?Infinity|NaN)(?![A-Za-z0-9_])",
        match => match.Value.StartsWith('"') ? match.Value : "null");

    public static IReadOnlyList<JsonElement> AsList(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => [],
        JsonValueKind.Object => [value],
        JsonValueKind.Array => value.EnumerateArray().ToArray(),
        _ => throw new ArgumentException("Invalid Bluetooth collection.")
    };
    private static JsonElement Field(JsonElement value, string name) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var item) ? item : default;
    private static string? JsonText(JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (value.ValueKind != JsonValueKind.String) throw new ArgumentException("Invalid Bluetooth text field.");
        return value.GetString();
    }
    private static object? Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number when value.TryGetInt32(out int integer) => integer,
        JsonValueKind.Number => value.GetDouble(),
        _ => null
    };
    /// <summary>System.Devices.ChargingState, the K_CHARGE of providers/bluetooth_native.py (#608).</summary>
    public const string ChargeKey = "{49CD1F76-5626-4B17-A4E8-18B4AA1A2213} 11";
    public static IReadOnlyList<DeviceStatus> GroupDevices(JsonElement data, IDictionary<string, int>? lastLevels = null,
        Action<string, IReadOnlyDictionary<string, object?>>? observeSlot = null)
    {
        var devs = AsList(Field(data, "devs"));
        var props = AsList(Field(data, "props"));
        var aep = AsList(Field(data, "aep"));
        if (devs.Concat(props).Concat(aep).Any(value => value.ValueKind != JsonValueKind.Object)) throw new ArgumentException("Invalid Bluetooth row.");
        var nodes = devs.Select(value => new GroupNode(JsonText(Field(value, "id")) ?? "", Scalar(Field(value, "name")), JsonText(Field(value, "status")) ?? "")).ToArray();
        var properties = props.Select(property =>
        {
            string id = JsonText(Field(property, "id")) ?? "", key = JsonText(Field(property, "key")) ?? "";
            object? battery = key.Equals("{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2", StringComparison.OrdinalIgnoreCase) ? Scalar(Field(property, "data")) : null;
            bool? connected = key.Equals("{83DA6326-97A6-4088-9453-A1923F573B29} 15", StringComparison.OrdinalIgnoreCase) ? AsBoolean(Scalar(Field(property, "data"))) : null;
            // K_CHARGE / System.Devices.ChargingState (#608); the key is compared upper-cased like Python.
            bool charge = key.ToUpperInvariant() is ChargeKey or "SYSTEM.DEVICES.CHARGINGSTATE";
            return new GroupProperty(id, battery, connected, charge, charge ? Scalar(Field(property, "data")) : null);
        }).ToArray();
        var connections = aep.Select(value =>
        {
            object? rawClass = Scalar(Field(value, "cls"));
            uint? cls = rawClass switch
            {
                int integer when integer >= 0 => (uint)integer,
                double number when double.IsFinite(number) && number >= 0 && number <= uint.MaxValue => (uint)number,
                bool boolean => boolean ? 1u : 0u,
                string text when uint.TryParse(text, out uint number) => number,
                _ => null
            };
            return new BluetoothConnection(JsonText(Field(value, "addr")) ?? "", AsBoolean(Scalar(Field(value, "conn"))), JsonText(Field(value, "name")), cls,
                AsBoolean(Scalar(Field(value, "le"))) is true, Truthy(Scalar(Field(value, "err"))));
        }).ToArray();
        // Transactional update: malformed names/fields must not partially replace the live cache.
        var copy = lastLevels is null ? new Dictionary<string, int>() : new Dictionary<string, int>(lastLevels);
        var result = GroupRows(nodes, properties, connections, copy, observeSlot);
        if (lastLevels is not null)
        {
            lastLevels.Clear();
            foreach (var pair in copy) lastLevels[pair.Key] = pair.Value;
        }
        return result;
    }

    public IReadOnlyList<DeviceStatus> Merge(IReadOnlyList<DeviceStatus>? fresh) { lock (stateGate) return MergeCore(fresh); }
    public double? NextPhoneGraceDeadline()
    {
        lock (stateGate)
        {
            var deadlines = phoneOff.Where(pair => shown.TryGetValue(pair.Key, out var value) && value.Kind == "phone").Select(pair => pair.Value + 30).ToArray();
            return deadlines.Length == 0 ? null : deadlines.Min();
        }
    }
    public IReadOnlyList<DeviceStatus>? ExpirePhoneGraces(object? snapshotOwner = null)
    {
        lock (stateGate)
        {
            if (!ReferenceEquals(owner, snapshotOwner)) return null;
            var expired = phoneOff.Where(pair => clock.UnixSeconds - pair.Value >= 30).Select(pair => pair.Key).ToArray();
            if (expired.Length == 0) return null;
            foreach (string key in expired)
            {
                phoneOff.Remove(key);
                misses[key] = 1;
                if (published.TryGetValue(key, out var value)) published[key] = AsStale(value);
            }
            return published.Values.ToArray();
        }
    }
    private IReadOnlyList<DeviceStatus> Publish(IEnumerable<DeviceStatus> values)
    {
        published.Clear();
        foreach (var value in values) published[value.Key] = value;
        return published.Values.ToArray();
    }
    private void ForgetShown(string key)
    {
        shown.Remove(key);
        misses.Remove(key);
        phoneOff.Remove(key);
    }
    private IReadOnlyList<DeviceStatus> MergeCore(IReadOnlyList<DeviceStatus>? fresh)
    {
        if (fresh is null) return Publish(shown.Values.Select(AsStale));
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
                ForgetShown(key);
        }

        return Publish(result);
    }
}

/// <summary>Native watcher cadence from bluetooth.py, with a cancellable clock and owned source.</summary>
public sealed class NativeBluetoothWatcher(BluetoothPnpProvider provider,
    Action<IReadOnlyList<DeviceStatus>> onUpdate, IBluetoothWatchSource? source = null, IClock? clock = null,
    Action<BackgroundDeviceUpdate>? onPublication = null)
{
    private readonly IBluetoothWatchSource source = source ?? new BluetoothNativeSource();
    private readonly IClock clock = clock ?? new BluetoothMonotonicClock();
    private readonly CancellationTokenSource stop = new();
    private readonly object stopGate = new();
    private bool stopDisposed;
    private double beat;
    private int running, failed;
    private int refreshRequested;
    public int Snapshots { get; private set; }
    public int Stalls { get; private set; }
    public Exception? LastFailure { get; private set; }
    public string FailureStep { get; private set; } = "watch loop";
    public bool IsRunning => Volatile.Read(ref running) != 0;
    public bool Failed
    {
        get
        {
            if (Volatile.Read(ref failed) == 0 && IsRunning && clock.UnixSeconds - Volatile.Read(ref beat) > 180)
            {
                if (Interlocked.Exchange(ref failed, 1) == 0)
                {
                    Stalls++;
                    LastFailure = new TimeoutException("Bluetooth watcher heartbeat exceeded 180 seconds.");
                    FailureStep = "watcher heartbeat";
                    Stop();
                }
            }
            return Volatile.Read(ref failed) != 0;
        }
    }
    public void Stop() { lock (stopGate) if (!stopDisposed) stop.Cancel(); }
    public void RequestRefresh() => Interlocked.Exchange(ref refreshRequested, 1);
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref running, 1, 0) != 0) throw new InvalidOperationException("Bluetooth watcher is already running.");
        lock (stopGate)
        {
            if (stopDisposed)
            {
                Volatile.Write(ref running, 0);
                throw new InvalidOperationException("Bluetooth watcher has already completed.");
            }
        }
        Volatile.Write(ref beat, clock.UnixSeconds);
        provider.Claim(this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancellationToken);
        var token = linked.Token;
        Exception? primaryFailure = null;
        try
        {
            IReadOnlyList<(string Address, bool LowEnergy)> roots = [];
            string? previous = null;
            var queue = new Queue<double>();
            double nextFull = 0;
            bool first = true;
            int failures = 0;
            while (!token.IsCancellationRequested)
            {
                string step = "watch cadence";
                try
                {
                    double now = clock.UnixSeconds;
                    bool due = first || Interlocked.Exchange(ref refreshRequested, 0) != 0;
                    if (!first)
                    {
                        if (roots.Count > 0 && source.WinRtAvailable)
                        {
                            step = "connection snapshot";
                            string key = BluetoothNativeSource.ConnectionKey(await source.ReadConnectionsAsync(roots, token).ConfigureAwait(false));
                            if (key != previous)
                            {
                                previous = key;
                                queue = new Queue<double>(new[] { 0, 3, 8, 15 }.Select(offset => now + offset));
                            }
                        }
                        while (queue.TryPeek(out double at) && at <= now) { queue.Dequeue(); due = true; }
                    }
                    if (due || now >= nextFull)
                    {
                        step = "full PnP/connection snapshot";
                        var snapshot = await source.ReadAsync(token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        step = "merge Bluetooth snapshot";
                        var update = provider.HandleSnapshotUpdate(snapshot, this);
                        if (update is not null)
                        {
                            Snapshots++;
                            // Presentation failure must not invalidate an otherwise valid native read.
                            try { onUpdate(update.Statuses); } catch (Exception) { }
                            try { onPublication?.Invoke(update); } catch (Exception) { }
                        }
                        roots = BluetoothNativeSource.Roots(snapshot.Nodes);
                        previous = BluetoothNativeSource.ConnectionKey(snapshot.Connections);
                        nextFull = clock.UnixSeconds + 60;
                        first = false;
                    }
                    step = "expire phone grace";
                    double? deadline = provider.NextPhoneGraceDeadline();
                    if (deadline is not null && clock.UnixSeconds >= deadline && !token.IsCancellationRequested)
                    {
                        var statuses = provider.ExpirePhoneGraces(this);
                        if (statuses is not null)
                        {
                            try { onUpdate(statuses); } catch (Exception) { }
                            try { onPublication?.Invoke(new(statuses, new HashSet<string>(StringComparer.Ordinal), IsSnapshot: false)); } catch (Exception) { }
                        }
                    }
                    failures = 0;
                    LastFailure = null;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception error)
                {
                    BluetoothNativeFailure.At(error, step);
                    // Preserve the causal first failure in a consecutive failed round,
                    // rather than replacing a timeout with a later admission rejection.
                    if (LastFailure is null) { LastFailure = error; FailureStep = step; }
                    if (++failures >= 3) { primaryFailure = LastFailure; Volatile.Write(ref failed, 1); return; }
                }
                Volatile.Write(ref beat, clock.UnixSeconds);
                double wait = 2;
                double? next = provider.NextPhoneGraceDeadline();
                if (next is not null && next - clock.UnixSeconds is > 0 and < 2) wait = next.Value - clock.UnixSeconds;
                await clock.DelayAsync(TimeSpan.FromSeconds(wait), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (Volatile.Read(ref failed) != 0) primaryFailure = LastFailure;
        }
        catch (Exception error) { LastFailure = primaryFailure = error; throw; }
        finally
        {
            provider.Release(this);
            try { await source.DisposeAsync().ConfigureAwait(false); }
            catch (Exception error) when (BluetoothNativeFailure.PreserveCleanup(ref primaryFailure, error, "Bluetooth source retirement")) { }
            finally
            {
                lock (stopGate)
                {
                    Volatile.Write(ref running, 0);
                    stopDisposed = true;
                    stop.Dispose();
                }
            }
        }
    }
}

internal sealed class BluetoothMonotonicClock : IClock
{
    public double UnixSeconds => (double)System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency;
}
