using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/shield.py and tests/test_device_pr250_shield.py.
// Linux hid-nvidia-shield.c at8fa7292fee5c5240402371ea89ab285ec856c916:
// hostcmd/thunderstrike battery7, charger3A and board10, ONLY sourced33-byte queries.
// Board identity is read afresh every time; no serial, battery or charge cache.
public sealed class ShieldProvider : IDeviceProvider
{
    public const ushort VendorId = 0x0955, ProductId = 0x7214;
    private const string BluetoothGuid = "{00001124-0000-1000-8000-00805f9b34fb}";
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly Func<IHidDevice, int, CancellationToken, Task<byte[]>>? queryOverride;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "shield";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public ShieldProvider(IHidTransport transport, IClock? clock = null, Func<double>? monotonicSeconds = null,
        Func<IHidDevice, int, CancellationToken, Task<byte[]>>? queryOverride = null)
    {
        this.transport = transport; this.queryOverride = queryOverride;
        monotonic = monotonicSeconds ?? (clock is null or SystemClock
            ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency : () => clock.UnixSeconds);
    }
    public static bool IsBluetooth(byte[] path) => IsBluetooth(Encoding.ASCII.GetString(path.Where(b => b < 128).ToArray()));
    public static bool IsBluetooth(string path) => path.Contains("vid&", StringComparison.OrdinalIgnoreCase) || path.Contains(BluetoothGuid, StringComparison.OrdinalIgnoreCase);
    private static bool Header(ReadOnlySpan<byte> report, byte command) => report.Length is 33 or 65 && report[0] == 3 && report[1] == command && report[2] == 0;
    public static int? ParseBattery(ReadOnlySpan<byte> report) => Header(report, 7) && report[14] <= 100 ? report[14] : null;
    public static bool? ParseCharger(ReadOnlySpan<byte> report)
    {
        if (!Header(report, 0x3a) || report[3] > 1 || report[4] > 2 || report[5] is not (0 or 1 or 2 or 3 or 8) || report[3] != 0 && report[5] == 0) return null;
        return report[3] != 0 && report[5] == 2;
    }
    public static string? ParseSerial(ReadOnlySpan<byte> report)
    {
        if (!Header(report, 0x10)) return null;
        var serial = report.Slice(5, 14); bool any = false; foreach (byte value in serial) any |= value != 0;
        return any ? Convert.ToHexString(serial).ToLowerInvariant() : null;
    }
    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        finally { gate.Release(); }
    }
    private async Task<byte[]> Query(IHidDevice device, int command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Explicit injected source-test seam for tests which patch Python _query.
        // The normal provider never selects it, and it cannot add fallback I/O.
        if (queryOverride is not null)
        {
            var supplied = await queryOverride(device, command, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); return supplied;
        }
        var request = new byte[33]; request[0] = 4; request[1] = checked((byte)command);
        int sent = device.Write(request); token.ThrowIfCancellationRequested(); if (sent != request.Length) throw new IOException("Incomplete HID write");
        double deadline = monotonic() + 1;
        while (monotonic() < deadline)
        {
            token.ThrowIfCancellationRequested(); int timeout = Math.Max(1, (int)((deadline - monotonic()) * 1000));
            var data = device.Read(65, timeout); token.ThrowIfCancellationRequested();
            if (data.Length >= 3 && data[0] == 3 && data[1] == command && data[2] == 0)
            { diagnostics.Add($"    reply cmd=0x{command:x2} len={data.Length}: {Convert.ToHexString(data)}"); return data; }
        }
        diagnostics.Add($"    cmd=0x{command:x2}: no matching reply within 1.0 s"); return [];
    }
    public Task<byte[]> QueryAsync(IHidDevice device, int command, CancellationToken cancellationToken = default) => Guarded(() => Query(device, command, cancellationToken), cancellationToken);
    private async Task<(int Level, bool? Charging, string? Serial)?> Read(byte[] path, CancellationToken token)
    {
        IHidDevice? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            int? level = ParseBattery(await Query(device, 7, token).ConfigureAwait(false));
            if (level is null) { diagnostics.Add("    no valid battery reply"); return null; }
            diagnostics.Add($"    battery: {level}%"); bool? charging = null;
            try { charging = ParseCharger(await Query(device, 0x3a, token).ConfigureAwait(false)); }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("    charger: " + error.Message); }
            token.ThrowIfCancellationRequested(); diagnostics.Add("    charging: " + (charging is bool value ? value.ToString() : "unknown")); string? serial = null;
            // ALWAYS reread identity, including after a charger I/O failure: a new
            // USB controller can reuse the same physical port and collection path.
            try { serial = ParseSerial(await Query(device, 0x10, token).ConfigureAwait(false)); }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("    board info: " + error.Message); }
            token.ThrowIfCancellationRequested(); return (level.Value, charging, serial);
        }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("    HID: " + error.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch { } }
    }
    public Task<(int Level, bool? Charging, string? Serial)?> ReadAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Read(path, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> devices;
        try { token.ThrowIfCancellationRequested(); devices = transport.Enumerate(VendorId); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
        token.ThrowIfCancellationRequested(); var results = new Dictionary<string, DeviceStatus>(StringComparer.Ordinal);
        foreach (var info in devices)
        {
            if (info.ProductId != ProductId) continue;
            bool bluetooth = IsBluetooth(info.Path);
            string fallback = string.IsNullOrEmpty(info.SerialNumber) ? Convert.ToHexString(SHA256.HashData(info.Path))[..16].ToLowerInvariant() : info.SerialNumber;
            diagnostics.Add($"[SHIELD] NVIDIA SHIELD Controller (2017), {(bluetooth ? "Bluetooth" : "USB")} pid=7214");
            diagnostics.Add($"  iface={info.InterfaceNumber} usage={info.UsagePage:x4}:{info.Usage:x4}");
            var got = await Read(info.Path, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); if (got is not { } reading) continue;
            string key = reading.Serial is not null ? "shield:board:" + reading.Serial : "shield:" + ShieldIdentity.Lower(fallback);
            var status = new DeviceStatus(key, "NVIDIA SHIELD Controller", reading.Level, reading.Charging ?? false,
                Source: Name, Kind: "gamepad", Via: bluetooth ? "bluetooth" : "", ChargingKnown: reading.Charging is not null);
            if (!results.TryGetValue(key, out var previous) || !bluetooth && previous.Via == "bluetooth") results[key] = status;
        }
        return results.Values.ToArray();
    }
}
