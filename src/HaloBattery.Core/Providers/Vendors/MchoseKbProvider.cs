using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Exact M HUB K87/G98 Pro output protocol from providers/mchose_kb.py and
/// tests/test_device_pr352_mchose_kb.py. Manufacturer main-DQZs6ZzX.js SHA256
/// 61588300659c7802018831d78a98af1dfd7967d70a8d286bfbd3e4d424173227.
/// The 19-byte command body receives its checksum before HIDAPI: only 20-byte
/// replies/requests are sourced. No 19-byte wired exception is implemented.
/// MCHOSE G75 Pro on the shared Compx receiver 3554:FA09 (Python 494617d8 #612, 938b6da3 #636):
/// the same interface-1 FF02:0002 collection and the same getBattery frame, measured on a
/// G75 Pro (13 4A 01 00 02 2F 01 .. 90 = 47 %); the 0x4A command and its level byte on this
/// receiver were first published by baigegege/halobattery-mchose-zh (providers/compx.py).
/// The id is shared with AULA / LEOBOG keyboards that take the 17-byte Compx frame, so the
/// frame is sent only when Windows reports the 20-byte output report, a silent FA09 receiver
/// gets no placeholder icon, and the icon is named after the receiver.
/// 3554:FB40 is the same BY keyboard receiver layout per BatteryHub 1.1.4 src/drivers/aula.cpp
/// (kReceivers, 1f964ae1, GPL-3.0, protocol reference only; untested there and in Halo). It is
/// shared with IO by Red Square mice that take 17-byte Compx frames, so it gets the same
/// 20-byte output gate and no placeholder as FA09.</summary>
public sealed class MchoseKbProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null) : IDeviceProvider
{
    public const ushort Vendor = 0x41e4;
    public const int ReportSize = 20;
    private readonly IHidTransport transport = transport ?? throw new ArgumentNullException(nameof(transport));
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly CompXProtocol compx = new(caps);
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, string Name)> retained = new(StringComparer.Ordinal);
    public string Name => "mchose_kb";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <summary>mchose_kb.py PRODUCTS: (vendor id, product id) to tray name.</summary>
    public static IReadOnlyDictionary<(ushort Vid, ushort Pid), string> Products { get; } = new Dictionary<(ushort, ushort), string>
    { [(Vendor, 0x2001)] = "MCHOSE K87", [(Vendor, 0x2004)] = "MCHOSE G98 Pro", [(0x3554, 0xfa09)] = "Compx 2.4 GHz keyboard", [(0x3554, 0xfb40)] = "Compx 2.4 GHz keyboard" };
    /// <summary>mchose_kb.py PLACEHOLDER: receivers that keep a "no reading yet" icon while silent.</summary>
    public static bool HasPlaceholder(ushort vid, ushort pid) => vid == Vendor && pid is 0x2001 or 0x2004;
    /// <summary>mchose_kb.py SHARED: written to only when Windows reports the 20-byte output report.</summary>
    public static bool IsShared(ushort vid, ushort pid) => vid == 0x3554 && pid is 0xfa09 or 0xfb40;
    /// <summary>mchose_kb.py VENDORS, sorted as Python sorts them.</summary>
    public static IReadOnlyList<ushort> Vendors { get; } = Products.Keys.Select(id => id.Vid).Distinct().Order().ToArray();
    /// <summary>mchose_kb.py _key: MCHOSE's own ids keep their original keys.</summary>
    public static string Key(int vid, int pid) => vid == Vendor ? $"mchose_kb:{pid:x4}" : $"mchose_kb:{vid:x4}{pid:x4}";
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
        diagnostics.Clear(); var infos = new List<HidDeviceInfo>();
        foreach (ushort vendor in Vendors)
        {
            token.ThrowIfCancellationRequested();
            try { infos.AddRange(transport.Enumerate(vendor)); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add($"enumerate {vendor:x4}: " + error.Message); }
        }
        token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in infos)
        {
            token.ThrowIfCancellationRequested();
            if (!Products.TryGetValue((info.VendorId, info.ProductId), out string? name) ||
                info.UsagePage != 0xff02 || info.Usage != 2 || info.InterfaceNumber != 1) continue;
            string key = Key(info.VendorId, info.ProductId); if (seen.Contains(key)) continue;
            if (IsShared(info.VendorId, info.ProductId) && compx.OutputLength(info.Path, token) is var length && length != ReportSize)
            {
                diagnostics.Add($"[MCHOSE-KB] {info.VendorId:x4}:{info.ProductId:x4} output={(length?.ToString() ?? "None")} is not the {ReportSize}-byte report; not an MCHOSE receiver, nothing sent");
                continue;
            }
            var got = ReadCore(info.Path, token); if (got is null) continue;
            token.ThrowIfCancellationRequested(); bool? charging = ParseCharging(got.Value.Flags);
            seen.Add(key); retained[key] = (got.Value.Level, name);
            result.Add(new(key, name, got.Value.Level, charging ?? false, true, Name, Kind: "keyboard", WakeOnInput: true, ChargingKnown: charging.HasValue));
            diagnostics.Add($"  -> {key}: {got.Value.Level}% (flags 0x{got.Value.Flags:x2})");
        }
        // Python intentionally adds offline statuses only when NO model answered.
        // Its ASLEEP_KEEP constant is not used; the per-model level cache is indefinite.
        // Only MCHOSE's own receivers get a placeholder; the shared Compx one keeps a known level.
        if (seen.Count == 0)
        foreach (var (vid, pid) in infos.Select(info => (info.VendorId, info.ProductId)).Where(Products.ContainsKey).Distinct().Order())
        {
            string key = Key(vid, pid);
            if (retained.TryGetValue(key, out var saved)) result.Add(new(key, saved.Name, saved.Level, false, false, Name, Kind: "keyboard", WakeOnInput: true));
            else if (HasPlaceholder(vid, pid)) result.Add(new(key, Products[(vid, pid)], null, false, false, Name, Kind: "keyboard", WakeOnInput: true));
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
