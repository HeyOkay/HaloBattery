using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/sony_h9ii.py. marcinjakubowski/zoneout49ebedb protocol.py8-43,
// device.py139-167/SPECS.md; Windows054C:0FA8 IF5 FF04:1 confirmed in PR387.
// ONLY literal audio-status query; no H9 serial initialization or fallbacks.
public sealed record SonyH9IISnapshot(int Cursor);
public sealed class SonyH9IIProvider : IDeviceProvider
{
    public const ushort VendorId = 0x054c, ProductId = 0x0fa8;
    private static readonly byte[] query = Convert.FromHexString("020C0100FC0896C34106010100A2").Concat(new byte[50]).ToArray();
    public static byte[] Query => query.ToArray();
    private readonly IHidTransport transport;
    private readonly IGenericHidReportCaps caps;
    private readonly Func<double> monotonic;
    private readonly bool legacyWithoutReportMetadata;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private int cursor;
    public string Name => "sony_h9ii";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public SonyH9IIProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, Func<double>? monotonicSeconds = null, bool legacyWithoutReportMetadata = false)
    {
        this.transport = transport; this.caps = caps ?? new GenericWindowsReportCaps(); this.legacyWithoutReportMetadata = legacyWithoutReportMetadata;
        monotonic = monotonicSeconds ?? (clock is null or SystemClock ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency : () => clock.UnixSeconds);
    }
    public SonyH9IISnapshot SnapshotState() => new(cursor);
    public static (int Level, bool Charging, bool ChargingKnown)? ParseStatus(ReadOnlySpan<byte> data)
    {
        if (data.Length != 64 || data[0] != 2 || data[9] != 6 || data.SequenceEqual(query) || data[15] > 100) return null;
        return (data[15], data[14] == 1, data[14] is 0 or 1);
    }
    public static (int Level, bool Charging, bool ChargingKnown)? ParseStatusValues(IReadOnlyList<int?>? values)
    {
        if (values is null || values.Count != 64) return null;
        var data = new byte[64]; for (int i = 0; i < 64; i++) { if (values[i] is not int v || v is < 0 or > 255) return null; data[i] = (byte)v; } return ParseStatus(data);
    }
    public static string? PathKey(byte[]? path)
    { if (path is null) return null; try { return PathKey(KeyboardReceiverIdentity.StrictUtf8.GetString(path)); } catch (System.Text.DecoderFallbackException) { return null; } }
    public static string? PathKey(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\0')) return null;
        try { _ = KeyboardReceiverIdentity.StrictUtf8.GetByteCount(path); return "sony_h9ii:" + Convert.ToHexString(SHA256.HashData(KeyboardReceiverIdentity.StrictUtf8.GetBytes(KeyboardReceiverIdentity.CaseFold(path)))).ToLowerInvariant(); }
        catch (System.Text.EncoderFallbackException) { return null; }
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); int before = cursor;
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; } catch { cursor = before; throw; } finally { gate.Release(); }
    }
    public Task<(int Level, bool Charging, bool ChargingKnown)?> ReadAsync(byte[] path, double deadline, CancellationToken cancellationToken = default) => Guarded(() => Read(path, deadline, cancellationToken), cancellationToken);
    private (int Level, bool Charging, bool ChargingKnown)? Read(byte[] path, double deadline, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); int? expectedWrite = null;
            if (!legacyWithoutReportMetadata)
            {
                token.ThrowIfCancellationRequested(); var contract = caps.Get(path); token.ThrowIfCancellationRequested();
                if (contract is null || contract.Input < 64 || contract.Output < 64) { diagnostics.Add("  incompatible input/output report contract; not querying"); return null; }
                expectedWrite = contract.Output;
            }
            bool quiet = false;
            for (int i = 0; i < 32; i++)
            {
                if (monotonic() >= deadline) return null;
                token.ThrowIfCancellationRequested(); var stale = dev.Read(64, 1); token.ThrowIfCancellationRequested(); if (stale.Length == 0) { quiet = true; break; }
            }
            if (!quiet) { diagnostics.Add("  input queue did not drain; not querying"); return null; }
            if (monotonic() >= deadline) return null;
            token.ThrowIfCancellationRequested(); int sent = dev.Write(query); token.ThrowIfCancellationRequested();
            if (sent < 64 || expectedWrite is int expected && sent != expected) { diagnostics.Add($"  status write refused or short ({sent})"); return null; }
            for (int i = 0; i < 40; i++)
            {
                double remaining = deadline - monotonic(); if (remaining <= 0) break;
                token.ThrowIfCancellationRequested(); var data = dev.Read(64, Math.Max(1, Math.Min(25, (int)(remaining * 1000)))); token.ThrowIfCancellationRequested();
                if (ParseStatus(data) is { } result) { diagnostics.Add("  audio status: " + string.Join(" ", data.Take(16).Select(b => b.ToString("x2")))); return result; }
            }
            diagnostics.Add("  no matching audio-status reply"); return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  HID: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch (Exception e) when (IsIo(e)) { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); double deadline = monotonic() + 3; IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var candidates = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var d in infos) if (d.VendorId == VendorId && d.ProductId == ProductId && d.InterfaceNumber == 5 && d.UsagePage == 0xff04 && d.Usage == 1 && PathKey(d.Path) is string key) candidates.TryAdd(key, d.Path);
        var keys = candidates.Keys.ToArray(); if (keys.Length == 0) { cursor = 0; return []; }
        int start = cursor % keys.Length; var ordered = keys.Skip(start).Concat(keys.Take(start)).ToArray(); var result = new List<DeviceStatus>();
        for (int offset = 0; offset < ordered.Length; offset++)
        {
            double now = monotonic(); if (now >= deadline) { diagnostics.Add("  poll budget reached; remaining receivers deferred"); break; }
            cursor = (start + offset + 1) % keys.Length; string key = ordered[offset]; diagnostics.Add($"[Sony H9 II] pid=0fa8 iface=5 ff04:0001 {key}");
            var got = Read(candidates[key], Math.Min(deadline, now + 1), token); token.ThrowIfCancellationRequested();
            if (got is { } reading) result.Add(new(key, "Sony INZONE H9 II", reading.Level, reading.Charging, true, Name, Kind: "headset", ChargingKnown: reading.ChargingKnown));
        }
        return result;
    }
}
