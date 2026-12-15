using System.Globalization;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Earbuds;

/// <summary>
/// HUAWEI FreeBuds (experimental, off until turned on): earbud and case levels over Huawei's
/// private control protocol on Bluetooth Classic RFCOMM channel <see cref="Channel"/> (#663); see
/// <see cref="HuaweiBudsProtocol"/>. Windows itself shows only one level for these earbuds.
///
/// Kept short and rare on purpose, because in practice one app at a time holds this channel:
/// <list type="bullet">
/// <item>only devices the Bluetooth reader's last snapshot shows as connected to this PC are
/// contacted (<see cref="ConnectedBluetoothDevices"/>), and only those named "FreeBuds" or
/// "HUAWEI" (any case) that Windows knows over Bluetooth Classic - a "HUAWEI" name without
/// "FreeBuds" also has to be an audio device, so a Huawei phone, watch or laptop is never
/// contacted;</item>
/// <item>at most one session per device every <see cref="SessionEverySeconds"/>, one session at a
/// time: connect (<see cref="ConnectTimeout"/>), send the one battery request, wait for the reply
/// (<see cref="ReplyWait"/>), close;</item>
/// <item>nothing else is ever written to the earbuds.</item>
/// </list>
/// Between sessions the last reading is shown; it greys after <see cref="LiveSeconds"/> and is
/// dropped after <see cref="KeepSeconds"/>. A device that refuses the connection or gives no valid
/// battery reply gets no entry from this reader (Windows' own Bluetooth entry stays) and a
/// diagnostics line saying why. Readings are forgotten when the device disconnects, when the type
/// is turned off and on sleep (<see cref="ForgetReadings"/>). While this reader shows the earbuds,
/// <see cref="HaloBattery.Core.Scheduling.DeviceDeduplicator"/> hides Windows' own entry for the same address.
/// Diagnostics never show a full Bluetooth address.
/// </summary>
public sealed class HuaweiBudsProvider : IBackgroundDeviceProvider
{
    public const string ProviderName = "huawei_buds";
    /// <summary>Entry keys: "huawei:&lt;address&gt;" and "huawei:&lt;address&gt;:case" (the Python test build's).</summary>
    public const string KeyPrefix = "huawei:";
    /// <summary>The RFCOMM channel of Huawei's control protocol on the FreeBuds Pro 5.</summary>
    public const int Channel = 1;
    public const double SessionEverySeconds = 300;   // at most one session per device this often
    public const double LiveSeconds = 360;           // a reading this recent is live; older ones are greyed
    public const double KeepSeconds = 1800;          // then dropped (Windows' own entry shows again)
    public const double SnapshotMaxAgeSeconds = 240; // an older list of connected devices counts as none
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan ReplyWait = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DefaultRecheck = TimeSpan.FromSeconds(30);
    private const int MaxReceived = 4096;
    private const string Tag = "[HUAWEI FreeBuds]";
    private const string NoEntry = "no entry from this reader; Windows' own Bluetooth level stays";

    private sealed record Reading(HuaweiBudsBattery Battery, double At);

    private readonly ConnectedBluetoothDevices connected;
    private readonly IRfcommTransport rfcomm;
    private readonly Func<double> now;
    private readonly TimeSpan recheck;
    private readonly object gate = new();
    private readonly SemaphoreSlim cycleGate = new(1, 1);
    private readonly SemaphoreSlim wake = new(0, 1);
    private readonly Dictionary<string, Reading> readings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> tried = new(StringComparer.Ordinal);
    private long generation;
    private long ignoreSnapshotsThrough;
    private IReadOnlyList<DeviceStatus> lastStatuses = [];
    private IReadOnlyList<string> diagnostics = [];

    public HuaweiBudsProvider(ConnectedBluetoothDevices? connected = null, IRfcommTransport? rfcomm = null,
        Func<double>? monotonicSeconds = null, TimeSpan? recheck = null)
    {
        this.connected = connected ?? new ConnectedBluetoothDevices(monotonicSeconds);
        this.rfcomm = rfcomm ?? WinsockRfcommTransport.Instance;
        now = monotonicSeconds ?? ProviderMonotonic.Now;
        this.recheck = recheck ?? DefaultRecheck;
    }

    public string Name => ProviderName;
    public IReadOnlyList<string> Diagnostics { get { lock (gate) return diagnostics; } }
    public TimeSpan BackgroundStallTimeout => TimeSpan.FromMinutes(3);   // republished every 30 s

    /// <summary>"FreeBuds" or "HUAWEI" anywhere in the Windows Bluetooth name, any case (#663: the
    /// reporter's earbuds are named just "FreeBuds").</summary>
    public static bool NameMatches(string? name) => name is not null &&
        (name.Contains("FreeBuds", StringComparison.OrdinalIgnoreCase) || name.Contains("HUAWEI", StringComparison.OrdinalIgnoreCase));

    /// <summary>"xx:xx:xx:xx:EE:FF": only the last two bytes of an address, for diagnostics.</summary>
    public static string MaskAddress(string address) =>
        address.Length == 12 ? "xx:xx:xx:xx:" + address[8..10] + ":" + address[10..12] : "xx:xx:xx:xx:xx:xx";

    // ---- the coordinator's lease
    private static string MaskDeviceAddresses(string line, IReadOnlyList<ConnectedBluetoothDevice> devices)
    {
        foreach (var device in devices)
        {
            string address = device.Address;
            if (address.Length != 12) continue;
            string masked = MaskAddress(address);
            line = line.Replace(address, masked, StringComparison.OrdinalIgnoreCase);
            foreach (string separator in new[] { ":", "-", " " })
            {
                string formatted = string.Join(separator, Enumerable.Range(0, 6).Select(i => address.Substring(i * 2, 2)));
                line = line.Replace(formatted, masked, StringComparison.OrdinalIgnoreCase);
            }
        }
        return line;
    }

    public async Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publish);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (statuses, fresh) = await CycleAsync(cancellationToken).ConfigureAwait(false);
            publish(new(statuses, fresh));
            await wake.WaitAsync(recheck, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>One check (probe, or the coordinator's fallback after repeated watch failures).</summary>
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        (await CycleAsync(cancellationToken).ConfigureAwait(false)).Statuses;

    public void RequestBackgroundRefresh()
    {
        try { wake.Release(); } catch (SemaphoreFullException) { }
    }

    /// <summary>Turned off or going to sleep: drop every reading, and ignore the current list of
    /// connected devices until the Bluetooth reader publishes a newer one. The session spacing is
    /// kept, so turning the type off and on never makes the earbuds be asked more often.</summary>
    public void ForgetReadings()
    {
        long through = connected.Latest?.Version ?? 0;
        lock (gate)
        {
            generation++;
            ignoreSnapshotsThrough = Math.Max(ignoreSnapshotsThrough, through);
            readings.Clear();
            lastStatuses = []; diagnostics = [];
        }
    }

    /// <summary>Sleep also drops the rows the coordinator already shows for this reader.</summary>
    public bool ForgetsReadings => true;

    // ---- one check: who is connected, at most one session, the entries
    internal async Task<(IReadOnlyList<DeviceStatus> Statuses, IReadOnlySet<string> Fresh)> CycleAsync(CancellationToken cancellationToken)
    {
        await cycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var lines = new List<string>();
            var fresh = new HashSet<string>(StringComparer.Ordinal);
            var snapshot = connected.Latest;
            double time = now();
            long started;
            lock (gate) started = generation;
            bool usable;
            lock (gate) usable = snapshot is not null && snapshot.Version > ignoreSnapshotsThrough && time - snapshot.At <= SnapshotMaxAgeSeconds;
            IReadOnlyList<ConnectedBluetoothDevice> devices = usable ? snapshot!.Devices : [];
            if (!usable)
                lines.Add($"{Tag} no recent list of connected Bluetooth devices (the Bluetooth reader is off or has not read yet); nothing is contacted");

            var mine = new List<ConnectedBluetoothDevice>();
            foreach (var device in devices.Where(d => NameMatches(d.Name)).OrderBy(d => d.Address, StringComparer.Ordinal))
            {
                string who = $"{Tag} {device.Name} ({MaskAddress(device.Address)})";
                if (!device.Classic) lines.Add($"{who}: connected over Bluetooth LE only; not contacted");
                else if (!device.Name.Contains("FreeBuds", StringComparison.OrdinalIgnoreCase) && device.Kind != "headset")
                    lines.Add($"{who}: not an audio device (kind {(device.Kind.Length > 0 ? device.Kind : "unknown")}); not contacted");
                else mine.Add(device);
            }
            if (usable && !devices.Any(d => NameMatches(d.Name)))
                lines.Add($"{Tag} no connected Bluetooth device named FreeBuds or HUAWEI");

            ConnectedBluetoothDevice? due;
            lock (gate)
            {
                // Gone from this PC: no entry of ours, and nothing kept for its return.
                foreach (string address in readings.Keys.Where(a => !mine.Any(d => d.Address == a)).ToArray())
                {
                    readings.Remove(address);
                    lines.Add($"{Tag} {MaskAddress(address)}: no longer connected; reading dropped");
                }
                due = mine.Where(d => !tried.TryGetValue(d.Address, out double at) || time - at >= SessionEverySeconds)
                    .OrderBy(d => tried.TryGetValue(d.Address, out double at) ? at : double.NegativeInfinity).FirstOrDefault();
                if (due is not null) tried[due.Address] = time;
            }

            var statuses = new List<DeviceStatus>();
            foreach (var device in mine)
            {
                string who = $"{Tag} {device.Name} ({MaskAddress(device.Address)})";
                bool explained = false;
                if (ReferenceEquals(device, due))
                {
                    var battery = await SessionAsync(device, who, lines, cancellationToken).ConfigureAwait(false);
                    explained = battery is null;
                    if (battery is not null && !StillConnected(snapshot!, device.Address))
                    {
                        // Windows published a newer list without these earbuds while the reply
                        // was awaited: neither the reply nor an earlier reading is shown or kept
                        // (review on #780).
                        lock (gate) readings.Remove(device.Address);
                        lines.Add($"{who}: disconnected while the reply was awaited; reply dropped, {NoEntry}");
                        continue;
                    }
                    if (battery is not null)
                        lock (gate)
                            if (generation == started)
                            {
                                readings[device.Address] = new(battery, now());
                                fresh.Add(KeyPrefix + device.Address);
                                if (battery.CaseLevel is not null) fresh.Add(KeyPrefix + device.Address + ":case");
                            }
                }
                else
                {
                    double next;
                    lock (gate) next = tried.TryGetValue(device.Address, out double at) ? SessionEverySeconds - (time - at) : 0;
                    lines.Add(next > 0 ? $"{who}: next read in {Seconds(next)} s" : $"{who}: waiting for another device's read");
                }
                Reading? reading;
                double current = now();
                lock (gate)
                {
                    readings.TryGetValue(device.Address, out reading);
                    if (reading is not null && current - reading.At > KeepSeconds)
                    {
                        readings.Remove(device.Address);
                        lines.Add($"{who}: last reading {Seconds(current - reading.At)} s old; dropped, {NoEntry}");
                        reading = null;
                        explained = true;
                    }
                }
                if (reading is null)
                {
                    // A failed session or a dropped reading has said so already.
                    if (!explained) lines.Add($"{who}: no reading yet; {NoEntry}");
                    continue;
                }
                double age = current - reading.At;
                bool live = age <= LiveSeconds;
                Entries(device, reading.Battery, live, statuses);
                if (!live) { fresh.Remove(KeyPrefix + device.Address); fresh.Remove(KeyPrefix + device.Address + ":case"); }
                lines.Add($"{who}: {reading.Battery.Describe()}, read {Seconds(age)} s ago{(live ? "" : " (greyed)")}");
            }
            // The RFCOMM round trip can outlive the connection or the listening session.
            cancellationToken.ThrowIfCancellationRequested();
            var latest = connected.Latest;
            lock (gate)
            {
                if (generation != started) return (Array.Empty<DeviceStatus>(), new HashSet<string>(StringComparer.Ordinal));
                if (usable && (latest != snapshot || now() - snapshot!.At > SnapshotMaxAgeSeconds))
                {
                    foreach (var device in mine)
                    {
                        if (latest is not null && now() - latest.At <= SnapshotMaxAgeSeconds && latest.Devices.Contains(device)) continue;
                        readings.Remove(device.Address);
                        string key = KeyPrefix + device.Address;
                        statuses.RemoveAll(status => status.Key == key || status.Key == key + ":case");
                        lines.Add($"{Tag} {MaskAddress(device.Address)}: connection changed or expired; reading dropped");
                    }
                }
                fresh.IntersectWith(statuses.Select(status => status.Key));
                lastStatuses = statuses.ToArray();
                diagnostics = lines.Select(line => MaskDeviceAddresses(line, devices)).ToArray();
                return (lastStatuses, fresh);
            }
        }
        finally { cycleGate.Release(); }
    }

    /// <summary>Whether the newest list of connected devices still has this address. A session
    /// can outlast the list it started from; a newer list without the device means it left.</summary>
    private bool StillConnected(ConnectedBluetoothSnapshot started, string address)
    {
        var latest = connected.Latest;
        return latest is null || latest.Version == started.Version || latest.Devices.Any(d => d.Address == address);
    }

    /// <summary>One entry for the earbuds (the one that runs out first; charging if either
    /// charges) and one for the case while its level is known.</summary>
    private static void Entries(ConnectedBluetoothDevice device, HuaweiBudsBattery battery, bool live, List<DeviceStatus> into)
    {
        string key = KeyPrefix + device.Address;
        if (battery.BudsLevel is int level)
            into.Add(Status(key, device.Name, level, battery.BudsCharging, battery.ChargingKnown, live));
        if (battery.CaseLevel is int caseLevel)
            into.Add(Status(key + ":case", device.Name + " case", caseLevel, battery.CaseCharging, battery.ChargingKnown, live));
    }

    private static DeviceStatus Status(string key, string name, int level, bool charging, bool chargingKnown, bool live) =>
        new(key, name, level, live && charging, live, ProviderName, Kind: "headset",
            ChargingKnown: live && chargingKnown, PollingStale: !live);

    /// <summary>One session: connect, send the battery request, read until a battery frame or
    /// <see cref="ReplyWait"/>, close. Every outcome other than a battery adds a line saying what
    /// happened and what was received. Cancellation closes the channel and propagates.</summary>
    private async Task<HuaweiBudsBattery?> SessionAsync(ConnectedBluetoothDevice device, string who, List<string> lines, CancellationToken cancellationToken)
    {
        string where = $"{who} channel {Channel}";
        ulong address = ulong.Parse(device.Address, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        IRfcommConnection connection;
        try { connection = await rfcomm.ConnectAsync(address, Channel, ConnectTimeout, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (TimeoutException)
        {
            lines.Add($"{where}: no answer to the connection within {ConnectTimeout.TotalSeconds:0} s; {NoEntry}");
            return null;
        }
        catch (RfcommException error)
        {
            lines.Add($"{where}: connection refused or failed at {error.Step} ({RfcommException.Describe(error.Error)}); {NoEntry}");
            return null;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException or ArgumentException)
        {
            lines.Add($"{where}: connection failed ({error.GetType().Name}); {NoEntry}");
            return null;
        }
        using (connection)
        {
            byte[] request = HuaweiBudsProtocol.BatteryRequest.ToArray();
            try { await connection.SendAsync(request, ReplyWait, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is IOException or TimeoutException or InvalidOperationException or ObjectDisposedException)
            {
                lines.Add($"{where}: connected, but sending the battery request failed ({Why(error)}); {NoEntry}");
                return null;
            }
            lines.Add($"{where}: connected, sent {HuaweiBudsProtocol.Hex(request)}");
            var pending = new List<byte>();
            var received = new List<byte>();
            var chunk = new byte[512];
            string ended = $"no battery reply within {ReplyWait.TotalSeconds:0} s";
            double deadline = now() + ReplyWait.TotalSeconds;
            while (true)
            {
                double left = deadline - now();
                if (left <= 0) break;
                int count;
                try { count = await connection.ReceiveAsync(chunk, TimeSpan.FromSeconds(left), cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (TimeoutException) { break; }
                catch (Exception error) when (error is IOException or InvalidOperationException or ObjectDisposedException)
                {
                    ended = $"reading the reply failed ({Why(error)})";
                    break;
                }
                if (count <= 0) { ended = "the earbuds closed the channel without a battery reply"; break; }
                if (received.Count < MaxReceived) received.AddRange(chunk.AsSpan(0, Math.Min(count, MaxReceived - received.Count)).ToArray());
                pending.AddRange(chunk.AsSpan(0, count).ToArray());
                foreach (var frame in HuaweiBudsProtocol.Split(pending))
                {
                    if (!HuaweiBudsProtocol.IsBattery(frame))
                    {
                        lines.Add($"{where}: other frame {frame.Command:X4} ignored");
                        continue;
                    }
                    var battery = HuaweiBudsProtocol.ParseBattery(frame);
                    lines.Add($"{where}: reply {frame.Command:X4}: {frame.Describe()}");
                    if (battery is not null) return battery;
                }
                if (received.Count >= MaxReceived) { ended = $"{MaxReceived} bytes without a battery reply"; break; }
            }
            lines.Add($"{where}: {ended}; received {received.Count} byte(s)" +
                (received.Count > 0 ? ": " + HuaweiBudsProtocol.Hex(received) : "") + $"; {NoEntry}");
            return null;
        }
    }

    private static string Why(Exception error) => error switch
    {
        RfcommException rfcomm => RfcommException.Describe(rfcomm.Error),
        TimeoutException => "timed out",
        _ => error.GetType().Name
    };

    private static string Seconds(double value) => Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
}
