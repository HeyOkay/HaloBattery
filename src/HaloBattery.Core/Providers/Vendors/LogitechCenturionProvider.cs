using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Sources: providers/logitech_centurion.py; Solaar e7304c4 base.py/device.py/
// centurion.py and PRO X 2 0AF7 dump; HeadsetControl 25dadae Centurion protocol.
// PRO X 3: HeadsetControl 1d2ccd1412246d85b2f8733d739cc865ba466aab,
// logitech_centurion_protocol.hpp L89-145,237-275,305-325,394-448,554-670;
// logitech_gpro_x3_lightspeed.hpp L14-24,46-64,80-93;
// tests/test_protocols.cpp L1589-1596,1643-1666. All requests read only.
// The PRO X 3 answers the 50/23 framing the diagnostic reader was built from: the
// three exchanges below were replayed against a 046D:0B45 receiver (bridge index 3,
// battery feature 5, level and charging state read), so normal polling reads it too.
public sealed class LogitechCenturionProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, (byte Bridge, Dictionary<int, byte> Features)> features = [];
    private readonly List<string> diagnostics = [];
    public string Name => "logitech_centurion";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public sealed class OfflineException(string message) : IOException(message);
    public static byte[] Frame(byte[] payload, byte flags = 0)
    {
        var result = new byte[64]; result[0] = 0x51; result[1] = checked((byte)(payload.Length + 1)); result[2] = flags;
        payload.AsSpan(0, Math.Min(payload.Length, 61)).CopyTo(result.AsSpan(3)); return result;
    }
    public static byte[] DirectFrame(byte index, byte function, byte[]? parameters = null) => Frame([index, (byte)((function & 0xf0) | 1), .. parameters ?? []]);
    public static byte[] BridgeFrame(byte bridge, byte index, byte function, byte[]? parameters = null)
    {
        byte[] sub = [0, index, (byte)((function & 0xf0) | 1), .. parameters ?? []];
        return Frame([bridge, 0x11, (byte)((sub.Length >> 8) & 15), (byte)sub.Length, ..sub]);
    }
    public static byte[]? PayloadOf(byte[] report) => report.Length < 4 || report[0] != 0x51 || report[1] <= 1 || report[1] + 2 > report.Length ? null : report[3..(2 + report[1])];
    public static (int Level, bool Charging)? ParseBattery(byte[] data) => data.Length == 0 || data[0] > 100 ? null : (data[0], data.Length >= 3 && data[2] is 1 or 2 or 3);
    public static (int Level, bool Charging)? ParseLegacy(byte[] data) => data.Length >= 13 && data[0] == 0x51 && data[1] == 11 && data[8] == 4 && data[10] <= 100 ? (data[10], data[12] == 2) : null;
    public static byte[]? X3Payload(byte[]? report) => report is null || report.Length < 5 || report[0] != 0x50 || report[1] != 0x23 || report[2] <= 1 || report[2] + 3 > Math.Min(report.Length, 64) || report[3] != 0 ? null : report[4..(3 + report[2])];

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(0x046d); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            List<DeviceStatus> output = [];
            foreach (var info in infos)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (info.ProductId == G735ProductId && info.UsagePage == 0xff03 && info.Usage == 1)
                {
                    const string g735 = "logitech-centurion:0ad8";
                    if (output.Any(status => status.Key == g735)) continue;
                    diagnostics.Add($"[Logitech] pid={info.ProductId:x4} 'Logitech G735' iface={info.InterfaceNumber}");
                    if (ReadG735(info.Path, cancellationToken) is { } g) output.Add(new(g735, "Logitech G735", g.Level, g.Charging, Source: "logitech", Kind: "headset", ChargingKnown: g.ChargingKnown));
                    continue;
                }
                if (PrefixedModels.TryGetValue(info.ProductId, out var model) && info.UsagePage == 0xffa0 && info.Usage == 1)
                {
                    string key = $"logitech-centurion:{info.ProductId:x4}";
                    if (output.Any(status => status.Key == key)) continue;
                    try
                    {
                        diagnostics.Add($"[Logitech] pid={info.ProductId:x4} '{model}' iface={info.InterfaceNumber}");
                        var value = await ReadPrefixedAsync(info.Path, cancellationToken).ConfigureAwait(false);
                        output.Add(new(key, model, value.Level, value.Charging, Source: "logitech", Kind: "headset", ChargingKnown: value.ChargingKnown));
                    }
                    catch (OfflineException error) { diagnostics.Add(error.Message); }
                    catch (Exception error) when (error is IOException or TimeoutException or ArgumentException or System.ComponentModel.Win32Exception) { diagnostics.Add(error.Message); }
                    continue;
                }
                if (info.ProductId == A20XCableProductId && info.UsagePage == 0xffa0 && info.Usage == 1)
                {
                    const string cableKey = "logitech-centurion:0b2e";
                    if (output.Any(status => status.Key == cableKey)) continue;
                    try
                    {
                        diagnostics.Add($"[Logitech] pid={info.ProductId:x4} 'Logitech ASTRO A20 X' (USB cable) iface={info.InterfaceNumber}");
                        if (await ReadDirectAsync(info.Path, cancellationToken).ConfigureAwait(false) is { } value)
                            output.Add(new(cableKey, "Logitech ASTRO A20 X", value.Level, value.Charging, Source: "logitech", Kind: "headset", Via: "USB cable", ChargingKnown: value.ChargingKnown));
                    }
                    catch (Exception error) when (error is IOException or TimeoutException or ArgumentException or System.ComponentModel.Win32Exception) { diagnostics.Add(error.Message); }
                    continue;
                }
                if (info.ProductId is not (0x0af7 or 0x0b45) || info.UsagePage != 0xffa0 || info.Usage != 1) continue;
                try
                {
                    if (info.ProductId == 0x0b45)
                    {
                        var x3 = await ReadX3Async(info.Path, cancellationToken).ConfigureAwait(false);
                        output.Add(new("logitech-centurion:0b45", "Logitech PRO X 3 LIGHTSPEED", x3.Level, x3.Charging, Source: "logitech", Kind: "headset", ChargingKnown: x3.ChargingKnown));
                        continue;
                    }
                    var reading = await ReadAsync(info.Path, cancellationToken).ConfigureAwait(false);
                    if (reading is { } value) output.Add(new("logitech-centurion:0af7", "Logitech G PRO X 2 LIGHTSPEED", value.Level, value.Charging, Source: "logitech", Kind: "headset"));
                }
                catch (OfflineException error) { diagnostics.Add(error.Message); }
                catch (Exception error) when (error is IOException or TimeoutException or ArgumentException or IndexOutOfRangeException)
                { diagnostics.Add(error.Message); features.Remove(Convert.ToHexString(info.Path)); }
            }
            return output;
        }
        finally { gate.Release(); }
    }
    public async Task<(int Level, bool Charging)?> ReadAsync(byte[] path, CancellationToken cancellationToken = default)
    {
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (IOException error) { diagnostics.Add("open: " + error.Message); return null; }
        try
        {
            var key = Convert.ToHexString(path);
            if (!features.TryGetValue(key, out var known)) features[key] = known = await Discover(device, cancellationToken).ConfigureAwait(false);
            if (!known.Features.TryGetValue(0x0104, out var index)) return await Legacy(device, cancellationToken).ConfigureAwait(false);
            return ParseBattery(await Bridge(device, known.Bridge, index, 0, [], cancellationToken).ConfigureAwait(false));
        }
        finally { Close(device); }
    }
    private void Close(IHidDevice device) { try { device.Dispose(); } catch (IOException error) { diagnostics.Add("close: " + error.Message); } }
    private IEnumerable<byte[]> Replies(IHidDevice device, CancellationToken token)
    {
        double end = clock.UnixSeconds + 1.5;
        while (clock.UnixSeconds < end) { token.ThrowIfCancellationRequested(); var reply = device.Read(64, 100); if (reply.Length != 0) yield return reply; }
    }
    private Task<byte[]> Direct(IHidDevice device, byte index, byte function, byte[] parameters, CancellationToken token)
    {
        device.Write(DirectFrame(index, function, parameters)); var fn = (function & 0xf0) | 1;
        foreach (var report in Replies(device, token))
        {
            var p = PayloadOf(report); if (p is null || p.Length < 2) continue;
            if (p[0] == 255 && p.Length >= 3 && p[1] == index && p[2] == fn) throw new ArgumentException($"receiver feature {index:x2}: error");
            if (p[0] == index && p[1] == fn) return Task.FromResult(p[2..]);
        }
        throw new TimeoutException($"no reply from receiver feature {index:x2}");
    }
    private Task<byte[]> Bridge(IHidDevice device, byte bridge, byte index, byte function, byte[] parameters, CancellationToken token)
    {
        device.Write(BridgeFrame(bridge, index, function, parameters)); bool ack = false; var fn = (function & 0xf0) | 1;
        foreach (var report in Replies(device, token))
        {
            var p = PayloadOf(report); if (p is null || p.Length < 2 || p[0] != bridge || (p[1] >> 4) != 1) continue;
            if ((p[1] & 15) == 1) { ack = true; continue; }
            if ((p[1] & 15) != 0 || p.Length < 7 || p[4] != 0) continue;
            if (p[5] == 255 && p[6] == index) throw new ArgumentException($"headset rejected feature {index:x2}");
            if (p[5] == index && p[6] == fn) return Task.FromResult(p[7..]);
        }
        if (ack) throw new OfflineException("the receiver acknowledged, the headset did not answer");
        throw new TimeoutException("no acknowledgement from the receiver");
    }
    private async Task<(byte, Dictionary<int, byte>)> Discover(IHidDevice device, CancellationToken token)
    {
        var fs = await Direct(device, 0, 0, [0, 1], token).ConfigureAwait(false);
        if (fs.Length == 0 || fs[0] == 0) throw new ArgumentException("receiver: no FeatureSet");
        var count = (await Direct(device, fs[0], 0, [], token).ConfigureAwait(false))[0]; byte? bridge = null;
        for (int n = 0; n < count; n++) { var d = await Direct(device, fs[0], 0x10, [(byte)n], token).ConfigureAwait(false); if (d.Length >= 3 && (d[1] << 8 | d[2]) == 3) { bridge = (byte)n; break; } }
        if (bridge is null) throw new ArgumentException("receiver: no Centurion bridge");
        var sfs = await Bridge(device, bridge.Value, 0, 0, [0, 1], token).ConfigureAwait(false);
        if (sfs.Length == 0 || sfs[0] == 0) throw new ArgumentException("headset: no FeatureSet");
        var subCount = (await Bridge(device, bridge.Value, sfs[0], 0, [], token).ConfigureAwait(false))[0]; Dictionary<int, byte> discovered = [];
        for (int n = 0; n < subCount; n++) { var d = await Bridge(device, bridge.Value, sfs[0], 0x10, [(byte)n], token).ConfigureAwait(false); if (d.Length >= 3) discovered[d[1] << 8 | d[2]] = (byte)n; }
        return (bridge.Value, discovered);
    }
    private Task<(int Level, bool Charging)?> Legacy(IHidDevice device, CancellationToken token)
    {
        var request = new byte[64]; byte[] prefix = [0x51, 8, 0, 3, 0x1a, 0, 3, 0, 4, 0x0a]; prefix.CopyTo(request, 0); device.Write(request); int seen = 0;
        foreach (var report in Replies(device, token))
        {
            if (report[0] != 0x51) continue; seen++;
            if (report.Length >= 7 && report[1] == 5 && report[6] == 0) throw new OfflineException("power report: headset off");
            if (ParseLegacy(report) is { } result) return Task.FromResult<(int, bool)?>(result);
            if (seen >= 4) break;
        }
        return Task.FromResult<(int, bool)?>(null);
    }
    // Explicit diagnostic entry point. Normal Poll reads the X3 through ReadX3Async as
    // well; this stays for the acknowledged, single-target diagnostic report.
    public async Task<DeviceStatus?> ProbeX3DiagnosticAsync(bool acknowledged, CancellationToken cancellationToken = default)
    {
        if (!acknowledged) return null;
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear();
            var matches = transport.Enumerate(0x046d).Where(d => d.VendorId == 0x046d && d.ProductId == 0x0b45 && d.InterfaceNumber == 3 && d.UsagePage == 0xffa0 && d.Usage == 1 && d.Path.Length > 0)
                .GroupBy(d => Encoding.UTF8.GetString(d.Path), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToArray();
            if (matches.Length != 1) { diagnostics.Add("PRO X 3 diagnostic requires exactly one receiver"); return null; }
            var value = await ReadX3Async(matches[0].Path, cancellationToken).ConfigureAwait(false);
            return new("logitech-centurion:0b45", "Logitech PRO X 3 LIGHTSPEED", value.Level, value.Charging, Source: "logitech", Kind: "headset", ChargingKnown: value.ChargingKnown);
        }
        catch (Exception error) when (error is IOException or TimeoutException or ArgumentException) { diagnostics.Add(error.Message); return null; }
        finally { gate.Release(); }
    }
    // G735 on its LIGHTSPEED dongle (046D:0AD8): no classic HID++ collections; Centurion-style HID++ 2.0 messages are
    // wrapped in vendor report F2 (271 bytes in and out) on FF03:0001. Clean-room port of BatteryHub
    // (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) src/drivers/logitech_g735.cpp at 1f964ae1, which comes from
    // a USB capture of G HUB and is marked tested on hardware there; Halo has not tested it.
    //   request  F2 01 05 1E FA 82 40 CE 00 00 00 20 00 00 00 00 | index | function << 4 | 0B | params
    //   reply    F2 00 .. (16-byte header)                        | index | function << 4 | 0B | data
    //   error    F2 00 ..                                         | FF | index | function << 4 | 0B | code
    // Root getFeature(0104) gives the battery feature index; its function 0 answers [level][next level][state],
    // state 1 / 2 = charging. Software id 0B keeps the replies apart from G HUB's (0D). Both requests share one
    // 1-second deadline. An error, no answer or an implausible level (headset off) gives no status.
    public const ushort G735ProductId = 0x0ad8;
    public const int G735ReportLength = 271, G735PayloadOffset = 16;
    public const byte G735SoftwareId = 0x0b;
    private static readonly byte[] G735Header = [0xf2, 0x01, 0x05, 0x1e, 0xfa, 0x82, 0x40, 0xce, 0, 0, 0, 0x20, 0, 0, 0, 0];
    public static byte[] G735Request(byte index, byte function, params byte[] parameters)
    {
        var report = new byte[G735ReportLength]; G735Header.CopyTo(report, 0);
        report[16] = index; report[17] = (byte)(function << 4 | G735SoftwareId); parameters.CopyTo(report, 18); return report;
    }
    private (bool Error, byte[]? Data) G735Call(IHidDevice device, double deadline, byte index, byte function, byte[] parameters, CancellationToken token)
    {
        for (int i = 0; i < 16; i++) { token.ThrowIfCancellationRequested(); if (device.Read(G735ReportLength, 0).Length == 0) break; }
        device.Write(G735Request(index, function, parameters)); byte fnsw = (byte)(function << 4 | G735SoftwareId);
        var now = Shared.ProviderMonotonic.Resolve(null, clock);
        while (true)
        {
            token.ThrowIfCancellationRequested(); int left = (int)Math.Ceiling((deadline - now()) * 1000); if (left <= 0) return (false, null);
            var r = device.Read(G735ReportLength, left);
            if (r.Length < G735PayloadOffset + 4 || r[0] != 0xf2 || r[1] != 0) continue;
            if (r[16] == index && r[17] == fnsw) return (false, r[18..]);
            if (r[16] == 0xff && r[17] == index && r[18] == fnsw) { diagnostics.Add($"  G735: HID++ error {r[19]:x2} for feature {index:x2}"); return (true, null); }
        }
    }
    public (int Level, bool Charging, bool ChargingKnown)? ReadG735(byte[] path, CancellationToken cancellationToken = default)
    {
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (error is IOException or ArgumentException or System.ComponentModel.Win32Exception) { diagnostics.Add("open: " + error.Message); return null; }
        try
        {
            var caps = device.GetReportLengths();
            if (caps is not null && (caps.Input != G735ReportLength || caps.Output != G735ReportLength)) { diagnostics.Add($"  G735: report lengths {caps.Input}/{caps.Output}, not {G735ReportLength}; not writing"); return null; }
            double deadline = Shared.ProviderMonotonic.Resolve(null, clock)() + 1;
            var (_, feature) = G735Call(device, deadline, 0, 0, [0x01, 0x04], cancellationToken);
            if (feature is not { Length: > 0 } || feature[0] == 0) { diagnostics.Add("  G735: no battery feature (headset off or out of range)"); return null; }
            var (_, data) = G735Call(device, deadline, feature[0], 0, [], cancellationToken);
            if (data is not { Length: > 0 } || data[0] > 100) { diagnostics.Add("  G735: no battery reading (headset off or out of range)"); return null; }
            bool known = data.Length >= 3;
            return (data[0], known && data[2] is 1 or 2, known);
        }
        catch (Exception error) when (error is IOException or ArgumentException or System.ComponentModel.Win32Exception) { diagnostics.Add("  G735: " + error.Message); return null; }
        finally { Close(device); }
    }
    // G522 LIGHTSPEED (0B18) and ASTRO A20 X (0B35): the Centurion exchange with the 50 23 prefix, read in normal
    // polling. Clean-room port of BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0)
    // src/drivers/logitech_centurion.cpp at 1f964ae1 (kModels: prefix 50 23, no PRO X 2 fixed-request fallback),
    // which follows HeadsetControl logitech_g522_lightspeed.hpp / logitech_astro_a20x.hpp. Untested there and here.
    // Three read-only exchanges: Root getFeature(0003) for the bridge, the headset's Root getFeature(0104), then
    // battery function 0: [level][..][state], state 1 / 2 = charging, 3 = charged (on the cable). A headset that is
    // off (bridge "disconnected", or no answer behind an acknowledged bridge) yields no status.
    public static IReadOnlyDictionary<ushort, string> PrefixedModels { get; } = new Dictionary<ushort, string>
    { [0x0b18] = "Logitech G522 LIGHTSPEED", [0x0b35] = "Logitech ASTRO A20 X" };
    public static (int Level, bool Charging, bool ChargingKnown)? ParsePrefixedBattery(byte[] data) =>
        data.Length == 0 || data[0] > 100 ? null : data.Length >= 3 && data[2] <= 3 ? (data[0], data[2] is 1 or 2 or 3, true) : (data[0], false, false);
    public Task<(int Level, bool Charging, bool ChargingKnown)> ReadPrefixedAsync(byte[] path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var device = transport.OpenPath(path);
        try
        {
            var caps = device.GetReportLengths(); int input = caps?.Input ?? 64, output = caps?.Output ?? 64;
            if (input is < 64 or > 32768 || output is < 64 or > 32768) throw new ArgumentException("collection cannot carry a 64-byte input/output report");
            var bridgeInfo = X3Exchange(device, [0, 1, 0, 3], input, output, null, null, cancellationToken);
            if (bridgeInfo.Length < 1 || bridgeInfo[0] is 0 or 255) throw new ArgumentException("receiver has no Centurion bridge");
            var bridge = bridgeInfo[0]; var batteryInfo = X3Exchange(device, [bridge, 0x11, 0, 5, 0, 0, 1, 1, 4], input, output, bridge, 0, cancellationToken);
            if (batteryInfo.Length < 1 || batteryInfo[0] is 0 or 255) throw new ArgumentException("headset has no battery feature 0104");
            byte index = batteryInfo[0]; var data = X3Exchange(device, [bridge, 0x11, 0, 3, 0, index, 1], input, output, bridge, index, cancellationToken);
            return Task.FromResult(ParsePrefixedBattery(data) ?? throw new ArgumentException("invalid battery percentage"));
        }
        finally { Close(device); }
    }
    // ASTRO A20 X on its USB cable (046D:0B2E, "A20 X - USB wired mode"): the same 50 23 frames on FFA0:0001, but the
    // headset is the USB device itself, so there is no bridge. Root getFeature(0104) is asked directly, then the
    // battery feature's function 0 at the index it gives. Facts: HeadsetControl lib/devices/logitech_astro_a20x.hpp at
    // 34831c9a (LogitechAstroA20X, verified on Windows there) and qu1ncky/BatteryTray src/providers/devices/centurion.rs
    // @0d0cb99 (MIT, on_its_cable). Untested here. Its own icon: the transmitter (0B35) keeps its key and is still
    // asked; nothing folds one into the other. No battery feature (index 0) or a refusal gives no status.
    public const ushort A20XCableProductId = 0x0b2e;
    public Task<(int Level, bool Charging, bool ChargingKnown)?> ReadDirectAsync(byte[] path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var device = transport.OpenPath(path);
        try
        {
            var caps = device.GetReportLengths(); int input = caps?.Input ?? 64, output = caps?.Output ?? 64;
            if (input is < 64 or > 32768 || output is < 64 or > 32768) throw new ArgumentException("collection cannot carry a 64-byte input/output report");
            var found = DirectExchange(device, 0, [0x01, 0x04], input, output, cancellationToken);
            if (found is null || found.Length < 1 || found[0] is 0 or 255) { diagnostics.Add("  A20 X cable: no battery feature 0104"); return Task.FromResult<(int, bool, bool)?>(null); }
            var data = DirectExchange(device, found[0], [], input, output, cancellationToken);
            if (data is null) { diagnostics.Add("  A20 X cable: the battery feature refused the read"); return Task.FromResult<(int, bool, bool)?>(null); }
            return Task.FromResult<(int, bool, bool)?>(ParsePrefixedBattery(data) ?? throw new ArgumentException("invalid battery percentage"));
        }
        finally { Close(device); }
    }
    /// <summary>One direct (unbridged) 50 23 request: feature index, function 0 with software id 1, parameters. The
    /// answer echoes index and 01; <c>FF index 01</c> is a refusal (null).</summary>
    private static byte[]? DirectExchange(IHidDevice device, byte index, byte[] parameters, int input, int output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        byte[] payload = [index, 1, .. parameters];
        var report = new byte[output]; report[0] = 0x50; report[1] = 0x23; report[2] = (byte)(payload.Length + 1); payload.CopyTo(report, 4);
        if (device.Write(report) != output) throw new IOException("A20 X cable: incomplete output report");
        for (int read = 0; read < 8; read++)
        {
            token.ThrowIfCancellationRequested(); var p = X3Payload(device.Read(input, 100)); if (p is null || p.Length < 2) continue;
            if (p[0] == 0xff && p.Length >= 3 && p[1] == index && p[2] == 1) return null;
            if (p[0] == index && p[1] == 1) return p[2..];
        }
        throw new TimeoutException("A20 X cable: no answer");
    }
    public Task<(int Level, bool Charging, bool ChargingKnown)> ReadX3Async(byte[] path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var device = transport.OpenPath(path);
        try
        {
            var caps = device.GetReportLengths(); int input = caps?.Input ?? 64, output = caps?.Output ?? 64;
            if (input is < 64 or > 32768 || output is < 64 or > 32768) throw new ArgumentException("PRO X 3 collection cannot carry a 64-byte input/output report");
            var bridgeInfo = X3Exchange(device, [0, 1, 0, 3], input, output, null, null, cancellationToken);
            if (bridgeInfo.Length < 3 || bridgeInfo[0] is 0 or 255) throw new ArgumentException("PRO X 3 receiver has no bridge");
            var bridge = bridgeInfo[0]; var batteryInfo = X3Exchange(device, [bridge, 0x11, 0, 5, 0, 0, 1, 1, 4], input, output, bridge, 0, cancellationToken);
            if (batteryInfo.Length < 3 || batteryInfo[0] is 0 or 255) throw new ArgumentException("PRO X 3 headset has no battery feature");
            byte index = batteryInfo[0]; var data = X3Exchange(device, [bridge, 0x11, 0, 3, 0, index, 1], input, output, bridge, index, cancellationToken);
            if (data.Length == 0 || data[0] > 100) throw new ArgumentException("PRO X 3 invalid battery percentage");
            bool known = data.Length >= 3 && data[2] is 0 or 1 or 2;
            return Task.FromResult(((int)data[0], known && data[2] is 1 or 2, known));
        }
        finally { Close(device); }
    }
    private static byte[] X3Exchange(IHidDevice device, byte[] payload, int input, int output, byte? bridge, byte? index, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var report = new byte[output]; report[0] = 0x50; report[1] = 0x23; report[2] = (byte)(payload.Length + 1); payload.CopyTo(report, 4);
        if (device.Write(report) != output) throw new IOException("PRO X 3 incomplete output report");
        for (int read = 0; read < 8; read++)
        {
            token.ThrowIfCancellationRequested(); var p = X3Payload(device.Read(input, 100)); if (p is null || p.Length < 2) continue;
            if (bridge is null) { if (p[0] == 0 && p[1] == 1) return p[2..]; continue; }
            if (p[0] != bridge) continue;
            if (p[1] == 0 && p.Length >= 4) { if (p[3] == 0) throw new OfflineException("PRO X 3 bridge reports headset disconnected"); continue; }
            if (p[1] == 0x11 || p[1] != 0x10 || p.Length < 7 || p[4] != 0 || (p[2] << 8 | p[3]) != p.Length - 4) continue;
            if (p[5] == 255 && p[6] == index) throw new ArgumentException("PRO X 3 headset rejected feature");
            if (p[5] == index && p[6] == 1) return p[7..];
        }
        throw new TimeoutException("PRO X 3 battery exchange did not answer");
    }
}
