using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/dareu.py + test_device_pr212_dareu.py. MousePower MIT
// dareu_compx.py684b5aa: feature17 onFF02:2, input17/header09 onFF01:0.
// This consumer owns its own CompX instance; source uses NO caps queries/gates.
public sealed record DareuSnapshot(IReadOnlyDictionary<string, (string Name, int Level, bool Charging)> Last, IReadOnlyDictionary<string, int?> Caps);
public sealed class DareuProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [0x1074] = "DAREU A950 (2.4 GHz)", [0x1084] = "DAREU mouse (2.4 GHz)",
        // The EM901X on its USB cable: same feature 08 / input 09 pair on FF02:0002 + FF01:0000.
        // BatteryHub src/drivers/dareu.cpp @ 1f964ae1 (GPL-3.0, protocol reference only, clean-room
        // port) reads it and lists it as hardware-tested on the cable; untested in Halo.
        [0x1090] = "DAREU EM901X (USB cable)",
        // The KLIM Blaze's 2.4 GHz CompX receiver: same feature 08 / input 09 pair on FF02:0002 + FF01:0000
        // (its owner's Diagnostics list both). Its owner reports the level byte counts 0..10, read x10
        // (a raw 9 is 90 %), from their own local patch of the 1.17 reader; confirmed in Halo by the owner (#899):
        // level and charging.
        [0x1026] = "KLIM Blaze (2.4 GHz)" };
    /// <summary>Receivers whose level byte counts in tenths: the byte must be 0..100/scale and is
    /// multiplied by the scale. Every other id reads the byte as a percentage.</summary>
    public static IReadOnlyDictionary<ushort, int> LevelScale { get; } = new Dictionary<ushort, int> { [0x1026] = 10 };
    private readonly IHidTransport transport;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly CompXProtocol compx;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (string Name, int Level, bool Charging)> last = new(StringComparer.Ordinal);
    public string Name => "dareu";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public DareuProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; compx = new(caps); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public DareuSnapshot SnapshotState() => new(new Dictionary<string, (string, int, bool)>(last, StringComparer.Ordinal), compx.SnapshotCaps());
    private void Restore(DareuSnapshot before) { last.Clear(); foreach (var item in before.Last) last[item.Key] = item.Value; compx.RestoreCaps(before.Caps); }
    public static byte[] MakeRequest() => CompXProtocol.MakeRequest();
    public static (int Level, bool Charging)? ParsePower(ReadOnlySpan<byte> r, int scale = 1)
    { if (r.Length < 17 || r[0] != 9 || r[1] != 4 || r[2] != 0 || r[16] != CompXProtocol.Checksum(r[..16]) || r[6] > 100 / scale) return null; return (r[6] * scale, r[7] != 0); }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    public Task<(int Level, bool Charging)?> QueryAsync(byte[] commandPath, byte[] replyPath, CancellationToken cancellationToken = default) => Guarded(() => Query(commandPath, replyPath, cancellationToken), cancellationToken);
    private (int Level, bool Charging)? Query(byte[] commandPath, byte[] replyPath, CancellationToken token, int scale = 1)
    {
        IHidDevice? reply = null, command = null;
        try
        {
            token.ThrowIfCancellationRequested(); reply = transport.OpenPath(replyPath); token.ThrowIfCancellationRequested();
            command = transport.OpenPath(commandPath); token.ThrowIfCancellationRequested();
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); var stale = reply.Read(17, 30); token.ThrowIfCancellationRequested(); if (stale.Length == 0) break; }
            token.ThrowIfCancellationRequested(); try { command.SendFeatureReport(MakeRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < 4; i++)
            {
                token.ThrowIfCancellationRequested(); var r = reply.Read(17, 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) break;
                diagnostics.Add($"  reply {i + 1}: " + Convert.ToHexString(r)); if (ParsePower(r, scale) is { } result) return result;
            }
            diagnostics.Add("  no power reply (the mouse may be asleep or off)"); return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  query error: " + e.Message); return null; }
        finally { if (reply is not null) try { reply.Dispose(); } catch { } if (command is not null) try { command.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x260d); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>();
        foreach (var item in Pids)
        {
            var paths = new Dictionary<(ushort, ushort), byte[]>(); foreach (var d in infos) if (d.ProductId == item.Key) paths[(d.UsagePage, d.Usage)] = d.Path;
            if (paths.Count == 0) continue; string key = $"dareu:260d{item.Key:x4}"; diagnostics.Add($"[DAREU] pid=260d:{item.Key:x4} '{item.Value}'");
            if (!paths.TryGetValue((0xff02, 2), out var command) || !paths.TryGetValue((0xff01, 0), out var reply)) { diagnostics.Add("  missing the ff02:0002 or ff01:0000 collection"); continue; }
            int scale = LevelScale.TryGetValue(item.Key, out int tenths) ? tenths : 1;
            if (scale != 1) diagnostics.Add($"  level byte read x{scale} (0..{100 / scale})");
            var got = Query(command, reply, token, scale); token.ThrowIfCancellationRequested();
            if (got is { } reading) { last[key] = (item.Value, reading.Level, reading.Charging); output.Add(new(key, item.Value, reading.Level, reading.Charging, true, Name, Kind: "mouse")); }
            else if (last.TryGetValue(key, out var old)) { diagnostics.Add($"  keeping {old.Level}% greyed (the receiver is still plugged in)"); output.Add(new(key, item.Value, old.Level, old.Charging, false, Name, Kind: "mouse", WakeOnInput: true, Asleep: true)); }
        }
        var retained = output.Select(s => s.Key).ToHashSet(StringComparer.Ordinal); foreach (string key in last.Keys.ToArray()) if (!retained.Contains(key)) last.Remove(key);
        token.ThrowIfCancellationRequested(); return output;
    }
}
