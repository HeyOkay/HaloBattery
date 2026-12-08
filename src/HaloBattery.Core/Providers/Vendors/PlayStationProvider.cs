using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Protocol source: providers/playstation.py; Linux hid-playstation.c commit
// 666539eecdf4db623f5e3c3e55cf9f2dfad24aa4 battery lines 1610-1638/2550-2588;
// SDL c8da179691f909734cd1b124c930e49311428996 SDL_hidapi_ps4.c:266-277,317-344,
// SDL_hidapi_ps5.c:375-433 for USB identity GET_FEATURE 12/64 and 09/128.
// Existing calibration triggers DS4 02 / DS5 05 are never read on Bluetooth
// without explicit SwitchBluetooth opt-in. See docs/protocols.md Sony section.
public sealed class PlayStationProvider(IHidTransport transport, IClock? clock = null, bool switchBluetooth = false) : IDeviceProvider
{
    public sealed record IdentityRequest(byte ReportId, int Maximum, int Minimum);
    public sealed record Connection(int Pid, string Name, bool Bluetooth, string Mac, (int Level, bool Charging)? Reading,
        bool Basic, bool Fault, string Usb, string Identity, string Serial, IReadOnlySet<string>? LegacySerials = null);
    public sealed record ReadResult((int Level, bool Charging)? Reading, bool Basic = false, bool Fault = false, string IdentityMac = "");
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, double> pendingSince = [];
    private readonly HashSet<string> gaveUp = [];
    private IReadOnlyDictionary<string, string> aliases = new Dictionary<string, string>();
    private bool switchBluetoothEnabled = switchBluetooth;
    public string Name => "playstation";
    // UI revocation is visible to future read admissions without waiting for HID I/O.
    public bool SwitchBluetooth
    {
        get => Volatile.Read(ref switchBluetoothEnabled);
        set => Volatile.Write(ref switchBluetoothEnabled, value);
    }
    public bool Pending { get; private set; }
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public IReadOnlyDictionary<string, string> LegacyKeyAliases => new Dictionary<string, string>(aliases);
    private static readonly IReadOnlyDictionary<int, (string Name, bool DualSense)> Known = new Dictionary<int, (string, bool)>
    {
        [0x05c4] = ("Sony DualShock 4", false), [0x09cc] = ("Sony DualShock 4", false),
        [0x05c5] = ("Sony DualShock 4", false), [0x0ba0] = ("Sony DualShock 4", false),
        [0x0ce6] = ("Sony DualSense", true), [0x0df2] = ("Sony DualSense Edge", true)
    };
    public static bool IsBluetooth(byte[] path) => VendorHid.IsBluetooth(path);
    public static int BatteryFirst(HidDeviceInfo info) => EightBitDoProvider.GamepadFirst(info);
    public static string Instance(byte[] path)
    {
        var parts = VendorHid.Text(path).Split('#');
        if (parts.Length <= 2) return "";
        var instance = parts[2].ToLowerInvariant();
        var end = instance.LastIndexOf('&');
        return end < 0 ? instance : instance[..end];
    }
    public static string Mac(object? serial)
    {
        if (serial is not string text || !Regex.IsMatch(text, @"\A(?:[0-9a-fA-F]{12}|(?:[0-9a-fA-F]{2}:){5}[0-9a-fA-F]{2}|(?:[0-9a-fA-F]{2}-){5}[0-9a-fA-F]{2})\z", RegexOptions.CultureInvariant)) return "";
        var value = text.Replace(":", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
        return value is "000000000000" or "ffffffffffff" ? "" : value;
    }
    public static string EndpointIdentity(byte[] path, string prefix = "usb")
    {
        var instance = Instance(path);
        if (instance.Length > 0) return prefix + "-" + instance;
        // Python bytes.lower() changes ASCII only; retain arbitrary path bytes.
        var lower = path.Select(value => value is >= 65 and <= 90 ? (byte)(value + 32) : value).ToArray();
        return prefix + "-path-" + Convert.ToHexStringLower(SHA256.HashData(lower));
    }
    public static IdentityRequest? UsbIdentityRequest(HidDeviceInfo info)
    {
        if (info.VendorId != 0x054c || info.UsagePage != 1 || info.Usage != 5 || IsBluetooth(info.Path) || info.BusTypePresent && info.BusType != 1) return null;
        var request = info.ProductId switch { 0x05c4 or 0x09cc => new IdentityRequest(0x12, 64, 16), 0x0ce6 or 0x0df2 => new IdentityRequest(9, 128, 20), _ => null };
        if (request is null) return null;
        return Regex.IsMatch(VendorHid.Text(info.Path), @"(?:^|#)vid_054c&pid_" + info.ProductId.ToString("x4") + @"(?:[&#]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ? request : null;
    }
    public static string ParseUsbIdentity(ReadOnlySpan<byte> report, IdentityRequest request)
    {
        if (report.Length < request.Minimum || report.Length > request.Maximum || report[0] != request.ReportId) return "";
        Span<byte> address = stackalloc byte[6];
        for (var index = 0; index < 6; index++) address[index] = report[6 - index];
        return Mac(Convert.ToHexStringLower(address));
    }
    public static (int Level, bool Charging)? ParseDs4(object? value)
    {
        if (value is not int number || number is < 0 or > 255) return null;
        var raw = number & 15;
        var charging = (number & 16) != 0;
        if (raw <= 10) return (raw * 10, charging);
        return charging && raw == 11 ? (100, true) : null;
    }
    public static (int Level, bool Charging)? ParseDualSense(object? value)
    {
        if (value is not int number || number is < 0 or > 255) return null;
        var raw = number & 15;
        var charge = number >> 4;
        if (charge == 2) return (100, true);
        return charge is 0 or 1 && raw <= 10 ? (raw * 10, charge == 1) : null;
    }
    public static (int Level, bool Charging)? Prefer(IEnumerable<(int Level, bool Charging)?> readings)
    {
        var present = readings.Where(reading => reading.HasValue).ToArray();
        return present.FirstOrDefault(reading => reading!.Value.Charging) ?? present.FirstOrDefault();
    }
    public static IReadOnlyList<Connection> Merge(IReadOnlyList<Connection> connections)
    {
        List<Connection> output = [];
        foreach (var group in connections.GroupBy(connection => connection.Pid))
        {
            var wireless = group.Where(connection => connection.Bluetooth && Mac(connection.Mac).Length > 0).GroupBy(connection => Mac(connection.Mac)).ToDictionary(g => g.Key, g => g.ToArray());
            var wired = group.Where(connection => !connection.Bluetooth && Mac(connection.Mac).Length > 0).GroupBy(connection => Mac(connection.Mac)).ToDictionary(g => g.Key, g => g.ToArray());
            // Reference identity matters: two equal cloned metadata records are still two endpoints.
            var pairs = new Dictionary<Connection, Connection>(ReferenceEqualityComparer.Instance);
            foreach (var mac in wireless.Keys.Intersect(wired.Keys))
                if (wireless[mac].Length == 1 && wired[mac].Length == 1) pairs[wireless[mac][0]] = wired[mac][0];
            var merged = new HashSet<Connection>(pairs.Values, ReferenceEqualityComparer.Instance);
            foreach (var connection in group)
            {
                if (pairs.TryGetValue(connection, out var cable)) output.Add(connection with { Reading = Prefer([cable.Reading, connection.Reading]), Usb = cable.Usb, Fault = connection.Fault || cable.Fault });
                else if (!merged.Contains(connection))
                {
                    var mac = Mac(connection.Mac);
                    output.Add((wireless.GetValueOrDefault(mac)?.Length ?? 0) > 1 || (wired.GetValueOrDefault(mac)?.Length ?? 0) > 1 ? connection with { Mac = "" } : connection);
                }
            }
        }
        return output;
    }

    public async Task<ReadResult> ReadAsync(byte[] path, bool isDualSense, double window = 1.5, bool adapter = false, HidDeviceInfo? identityInfo = null, CancellationToken cancellationToken = default)
    {
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    open: " + error.Message); return new(null); }
        var identityMac = "";
        var fault = false;
        try
        {
            VendorHid.NonBlocking(device, diagnostics);
            var bluetooth = IsBluetooth(path);
            if (!bluetooth && identityInfo is not null && UsbIdentityRequest(identityInfo) is { } identityRequest)
            {
                try
                {
                    identityMac = ParseUsbIdentity(device.GetFeatureReport(identityRequest.ReportId, identityRequest.Maximum), identityRequest);
                    diagnostics.Add("    USB physical identity read: " + (identityMac.Length > 0 ? "valid" : "unavailable"));
                }
                catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    USB identity read unavailable: " + error.Message); }
            }
            var reportId = bluetooth ? isDualSense ? 0x31 : 0x11 : 1;
            var offset = isDualSense ? bluetooth ? 54 : 53 : bluetooth ? 32 : 30;
            var reportSize = bluetooth ? 78 : 64;
            var listenOnly = bluetooth && !SwitchBluetooth;
            diagnostics.Add($"    {(bluetooth ? "Bluetooth" : "USB")}: waiting for report 0x{reportId:x2}, battery byte {offset}");
            if (!listenOnly)
            {
                var trigger = isDualSense ? (byte)5 : (byte)2;
                try { device.GetFeatureReport(trigger, 64); }
                catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add($"    feature 0x{trigger:x2}: {error.Message}"); }
            }
            var deadline = clock.UnixSeconds + window;
            var invalid = 0;
            while (clock.UnixSeconds < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] data;
                try { data = device.Read(78, 0); }
                catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    read: " + error.Message); break; }
                if (data.Length == 0)
                {
                    if (fault) break;
                    await clock.DelayAsync(TimeSpan.FromMilliseconds(5), cancellationToken).ConfigureAwait(false);
                    continue;
                }
                if (data[0] != reportId || data.Length < reportSize)
                {
                    if (listenOnly && data[0] == 1)
                    {
                        diagnostics.Add("    basic Bluetooth mode (report 0x01): not switched to the full report, see #96");
                        return new(null, Basic: true, Fault: fault, IdentityMac: identityMac);
                    }
                    continue;
                }
                if (adapter && (data[31] & 4) != 0)
                {
                    diagnostics.Add("    the adapter reports no controller attached, so this is not a reading");
                    return new(null, Fault: fault, IdentityMac: identityMac);
                }
                diagnostics.Add($"    report 0x{data[0]:x2} len={data.Length}: {VendorHid.Hex(data, 64)}");
                var reading = isDualSense ? ParseDualSense((int)data[offset]) : ParseDs4((int)data[offset]);
                if (reading is not null) return new(reading, IdentityMac: identityMac);
                fault = true;
                diagnostics.Add($"    battery status 0x{data[offset]:x2}: error or reserved; ignored");
                if (++invalid >= 8) break;
            }
            diagnostics.Add($"    no 0x{reportId:x2} report received");
            return new(null, Fault: fault, IdentityMac: identityMac);
        }
        finally { VendorHid.Close(device, diagnostics); }
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); aliases = new Dictionary<string, string>(); Pending = false;
            var now = clock.UnixSeconds;
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(0x054c); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            List<Connection> connections = [];
            foreach (var group in infos.Where(info => Known.ContainsKey(info.ProductId)).GroupBy(info => (info.ProductId, Bluetooth: IsBluetooth(info.Path), Identity: EndpointIdentity(info.Path, IsBluetooth(info.Path) ? "bt" : "usb"))))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (pid, bluetooth, identity) = group.Key;
                var (name, dualSense) = Known[pid];
                var serials = group.Select(info => info.SerialNumber).Where(serial => !string.IsNullOrEmpty(serial)).Select(serial => serial!).ToHashSet(StringComparer.Ordinal);
                var normalized = serials.Select(Mac).ToHashSet(StringComparer.Ordinal);
                var serial = serials.Count > 0 && normalized.Count == 1 && !normalized.Contains("") ? serials.Order(StringComparer.Ordinal).First() : "";
                diagnostics.Add($"[PlayStation] {name} pid={pid:x4} {(bluetooth ? "Bluetooth" : "USB")} interfaces={group.Count()} '{group.First().Product?.Trim() ?? ""}'");
                (int Level, bool Charging)? reading = null;
                var basic = false; var fault = false; var physicalMac = ""; var identityAttempted = false;
                var end = clock.UnixSeconds + 2.5;
                foreach (var info in group.OrderBy(info => UsbIdentityRequest(info) is null).ThenBy(BatteryFirst))
                {
                    diagnostics.Add($"  iface={info.InterfaceNumber} usage={info.UsagePage:x4}:{info.Usage:x4}");
                    var left = end - clock.UnixSeconds;
                    if (left <= 0) { diagnostics.Add("  out of time for this controller: the remaining interfaces are skipped"); break; }
                    var identityInfo = !identityAttempted && UsbIdentityRequest(info) is not null ? info : null;
                    identityAttempted |= identityInfo is not null;
                    var result = await ReadAsync(info.Path, dualSense, Math.Min(1.5, left), pid == 0x0ba0, identityInfo, cancellationToken).ConfigureAwait(false);
                    reading = result.Reading; fault |= result.Fault;
                    if (result.IdentityMac.Length > 0) physicalMac = result.IdentityMac;
                    if (reading is not null) break;
                    if (result.Basic) { basic = true; break; }
                }
                if (reading is { } valid) diagnostics.Add($"  -> {valid.Level}%{(valid.Charging ? " charging" : "")}");
                var metadataMac = Mac(serial);
                if (physicalMac.Length > 0 && metadataMac.Length > 0 && physicalMac != metadataMac)
                {
                    diagnostics.Add("    conflicting USB physical identity and serial metadata; keeping endpoint separate");
                    physicalMac = metadataMac = "";
                }
                connections.Add(new(pid, name, bluetooth, physicalMac.Length > 0 ? physicalMac : metadataMac, reading, basic, fault, bluetooth ? "" : identity, identity, serial,
                    serials.Count > 0 ? serials : new HashSet<string> { bluetooth ? "" : "usb-" + Instance(group.First().Path) }));
            }
            var devices = Merge(connections);
            List<DeviceStatus> output = [];
            var results = new Dictionary<(int Pid, bool Bluetooth, string Identity), string>();
            foreach (var device in devices)
            {
                if (device.Bluetooth && device.Usb.Length > 0) diagnostics.Add($"[PlayStation] pid={device.Pid:x4}: matching physical address; showing one icon");
                var key = $"ps:{device.Pid:x4}:{(device.Mac.Length > 0 ? device.Mac : device.Identity)}";
                results[(device.Pid, device.Bluetooth, device.Identity)] = key;
                if (device.Usb.Length > 0) results[(device.Pid, false, device.Usb)] = key;
                if (device.Reading is { } valid)
                {
                    pendingSince.Remove(key); gaveUp.Remove(key);
                    output.Add(new(key, device.Name, valid.Level, valid.Charging, Source: Name));
                }
                else if (device.Fault || device.Basic)
                {
                    pendingSince.Remove(key); gaveUp.Remove(key);
                    output.Add(new(key, device.Name, Source: Name, Approx: device.Fault ? "battery status unavailable (controller reported an error)" : "level shown over Bluetooth only while Steam or a game uses it",
                        ChargingKnown: !device.Fault, UiMessage: device.Fault ? "state.poll_unavailable" : "state.playstation_basic"));
                }
                else
                {
                    if (!pendingSince.TryGetValue(key, out var since)) pendingSince[key] = since = now;
                    var pending = now - since < 120;
                    Pending |= pending;
                    if (!pending && gaveUp.Add(key)) diagnostics.Add($"  {device.Name}: no battery report for 120 s, another app may be holding the controller - back to the normal poll interval");
                    output.Add(new(key, device.Name, Source: Name, Approx: pending ? "connected, battery level not reported yet" : "connected, battery not readable (another app may hold it)", UiMessage: pending ? "state.pending" : "state.unreadable"));
                }
            }
            var present = output.Select(status => status.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var key in pendingSince.Keys.Where(key => !present.Contains(key)).ToArray()) pendingSince.Remove(key);
            gaveUp.IntersectWith(present);
            var legacyTargets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var conflicting = new HashSet<string>(StringComparer.Ordinal);
            foreach (var connection in connections)
            {
                var prefix = $"ps:{connection.Pid:x4}:";
                var target = results[(connection.Pid, connection.Bluetooth, connection.Identity)];
                if (connection.Mac.Length == 0 || target != prefix + connection.Mac) continue;
                foreach (var serial in connection.LegacySerials!)
                {
                    if (Mac(serial).Length == 0 || Mac(serial) != connection.Mac) continue;
                    var old = prefix + serial;
                    if (!legacyTargets.TryGetValue(old, out var targets)) legacyTargets[old] = targets = [];
                    targets.Add(target);
                    if (connection.LegacySerials.Count > 1) conflicting.Add(old);
                }
            }
            aliases = legacyTargets.Where(pair => pair.Value.Count == 1 && !conflicting.Contains(pair.Key) && !present.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value.Single(), StringComparer.Ordinal);
            return output;
        }
        finally { pollGate.Release(); }
    }
}
