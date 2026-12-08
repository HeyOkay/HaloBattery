using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Exact M HUB K87/G98 Pro output protocol from providers/mchose_kb.py and
/// tests/test_device_pr352_mchose_kb.py. Manufacturer main-DQZs6ZzX.js SHA256
/// 61588300659c7802018831d78a98af1dfd7967d70a8d286bfbd3e4d424173227.
/// The 19-byte command body receives its checksum before HIDAPI: only 20-byte
/// replies/requests are sourced. No 19-byte wired exception is implemented.</summary>
public sealed class MchoseKbProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private readonly IHidTransport transport = transport ?? throw new ArgumentNullException(nameof(transport));
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, string Name)> retained = new(StringComparer.Ordinal);
    public string Name => "mchose_kb";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public static IReadOnlyDictionary<ushort, string> Products { get; } = new Dictionary<ushort, string>
    { [0x2001] = "MCHOSE K87", [0x2004] = "MCHOSE G98 Pro" };
    public static byte[] Request()
    {
        var result = new byte[20]; result[0] = 0x13; result[1] = 0x4a; result[2] = 1; result[19] = 0x5e; return result;
    }
    public static (int Level, int Flags)? ParseReply(ReadOnlySpan<byte> reply)
    {
        if (reply.Length != 20 || reply[0] != 0x13 || reply[1] != 0x4a || reply[2] != 1 || reply[3] != 0) return null;
        int sum = 0; foreach (byte value in reply[..19]) sum += value;
        if ((sum & 0xff) != reply[19] || reply[5] > 100) return null;
        return (reply[5], reply[6]);
    }
    public static bool? ParseCharging(int flags) => ((flags >> 4) & 15) switch { 0 => false, 1 => true, _ => null };
    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    public Task<(int Level, int Flags)?> ReadAsync(byte[] path, CancellationToken token = default) => Guarded(() => ReadCore(path, token), token);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => PollCore(cancellationToken), cancellationToken);
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        var snapshot = new Dictionary<string, (int Level, string Name)>(retained, StringComparer.Ordinal);
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException) { retained.Clear(); foreach (var pair in snapshot) retained.Add(pair.Key, pair.Value); throw; }
        finally { pollGate.Release(); }
    }
    private IReadOnlyList<DeviceStatus> PollCore(CancellationToken token)
    {
        diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x41e4); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
        token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in infos)
        {
            token.ThrowIfCancellationRequested();
            if (info.VendorId != 0x41e4 || !Products.TryGetValue(info.ProductId, out string? name) ||
                info.UsagePage != 0xff02 || info.Usage != 2 || info.InterfaceNumber != 1) continue;
            string key = $"mchose_kb:{info.ProductId:x4}"; if (seen.Contains(key)) continue;
            var got = ReadCore(info.Path, token); if (got is null) continue;
            token.ThrowIfCancellationRequested(); bool? charging = ParseCharging(got.Value.Flags);
            seen.Add(key); retained[key] = (got.Value.Level, name);
            result.Add(new(key, name, got.Value.Level, charging ?? false, true, Name, Kind: "keyboard", WakeOnInput: true, ChargingKnown: charging.HasValue));
            diagnostics.Add($"  -> {key}: {got.Value.Level}% (flags 0x{got.Value.Flags:x2})");
        }
        // Python intentionally adds offline statuses only when NO model answered.
        // Its ASLEEP_KEEP constant is not used; the per-model level cache is indefinite.
        if (seen.Count == 0)
        foreach (ushort pid in infos.Where(info => info.VendorId == 0x41e4 && Products.ContainsKey(info.ProductId)).Select(info => info.ProductId).Distinct().Order())
        {
            string key = $"mchose_kb:{pid:x4}"; var has = retained.TryGetValue(key, out var saved);
            result.Add(new(key, has ? saved.Name : Products[pid], has ? saved.Level : null, false, false, Name, Kind: "keyboard", WakeOnInput: true));
        }
        token.ThrowIfCancellationRequested(); return result;
    }
    private (int Level, int Flags)? ReadCore(byte[] path, CancellationToken token)
    {
        IHidDevice? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            try { device.SetNonBlocking(true); } catch (Exception error) when (error is not OperationCanceledException) { }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    int sent = device.Write(Request()); token.ThrowIfCancellationRequested();
                    if (sent != 20) { diagnostics.Add($"    write refused/short ({sent})"); return null; }
                }
                catch (Exception error) when (IsIo(error)) { diagnostics.Add("    write: " + error.Message); return null; }
                double deadline = clock.UnixSeconds + .15;
                while (clock.UnixSeconds < deadline)
                {
                    token.ThrowIfCancellationRequested(); byte[] reply;
                    try { reply = device.Read(20, 100); }
                    catch (Exception error) when (IsIo(error)) { break; }
                    token.ThrowIfCancellationRequested(); if (reply.Length == 0) continue;
                    var parsed = ParseReply(reply); if (parsed is not null) return parsed;
                }
            }
            return null;
        }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("    open/read: " + error.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch (Exception) { } }
    }
}

