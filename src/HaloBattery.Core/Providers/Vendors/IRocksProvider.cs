using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/irocks.py + test_irocks.py. jimchen5209 M31R309 captures:
// feature17 FF02:2 / input17 FF01:0,09or08 checksummedreply;receiver03 then04.
// Own CompX instance, no invented caps query/gate, no voltage reads.
public sealed record IRocksSnapshot(IReadOnlyDictionary<string, (string Name, int Level, bool Charging, double When)> Last, IReadOnlyDictionary<string, int?> Caps);
public sealed class IRocksProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [0xc009] = "iRocks M31R (2.4 GHz)", [0xc010] = "iRocks M31R (wired)" };
    public static IReadOnlyDictionary<ushort, string> Keys { get; } = new Dictionary<ushort, string> { [0xc009] = "irocks:c009", [0xc010] = "irocks:c010" };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly CompXProtocol compx;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (string Name, int Level, bool Charging, double When)> last = new(StringComparer.Ordinal);
    public string Name => "irocks";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public IRocksProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); compx = new(caps); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public IRocksSnapshot SnapshotState() => new(new Dictionary<string, (string, int, bool, double)>(last, StringComparer.Ordinal), compx.SnapshotCaps());
    private void Restore(IRocksSnapshot before) { last.Clear(); foreach (var item in before.Last) last[item.Key] = item.Value; compx.RestoreCaps(before.Caps); }
    public static int Checksum(ReadOnlySpan<byte> frame) => CompXProtocol.Checksum(frame);
    public static byte[] MakeRequest(int command = 4) { var r = new byte[17]; r[0] = 8; r[1] = checked((byte)command); r[16] = (byte)Checksum(r.AsSpan(0, 16)); return r; }
    public static bool ChecksumOk(ReadOnlySpan<byte> frame) => frame.Length >= 17 && frame[16] == Checksum(frame[..16]);
    public static (int Level, bool Charging)? ParsePower(ReadOnlySpan<byte> r) => r.Length < 17 || r[0] is not (8 or 9) || r[1] != 4 || !ChecksumOk(r) || r[6] > 100 ? null : (r[6], r[7] != 0);
    public static bool? ParseOnline(ReadOnlySpan<byte> r) => r.Length < 17 || r[0] is not (8 or 9) || r[1] != 3 || !ChecksumOk(r) || r[2] != 0 ? null : r[6] == 1;
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    private int Send(IHidDevice writer, int command, CancellationToken token)
    { token.ThrowIfCancellationRequested(); int n; try { n = writer.SendFeatureReport(MakeRequest(command)); } catch (IOException) when (nativeWriteErrorsAsNegative) { n = -1; } token.ThrowIfCancellationRequested(); return n; }
    private static void Drain(IHidDevice reader, CancellationToken token)
    { for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); var r = reader.Read(17, 30); token.ThrowIfCancellationRequested(); if (r.Length == 0) return; } }
    private async Task<byte[]?> ReadReply(IHidDevice reader, bool online, CancellationToken token)
    {
        for (int i = 0; i < 8; i++)
        {
            token.ThrowIfCancellationRequested(); var r = reader.Read(17, online ? 500 : 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) break;
            diagnostics.Add($"  reply {i + 1}: " + Convert.ToHexString(r));
            if (online ? ParseOnline(r).HasValue : ParsePower(r).HasValue) return r.ToArray();
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.02), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
        }
        diagnostics.Add($"  no {(online ? "online" : "power")} reply (events and short frames are ignored)"); return null;
    }
    public Task<(bool? Online, byte[]? Reply)> QueryAsync(IReadOnlyList<HidDeviceInfo> infos, bool checkOnline, CancellationToken cancellationToken = default) => Guarded(() => Query(infos, checkOnline, cancellationToken), cancellationToken);
    private async Task<(bool? Online, byte[]? Reply)> Query(IReadOnlyList<HidDeviceInfo> infos, bool checkOnline, CancellationToken token)
    {
        var command = infos.FirstOrDefault(d => d.UsagePage == 0xff02 && d.Usage == 2); var replies = infos.FirstOrDefault(d => d.UsagePage == 0xff01 && d.Usage == 0);
        if (command is null || replies is null) { diagnostics.Add("  needs the ff02:0002 and ff01:0000 collections; " + (command is null ? "ff02:0002" : "ff01:0000") + " not found"); return (null, null); }
        var opened = new List<IHidDevice>(); bool? state = null; IHidDevice? acquired = null;
        try
        {
            foreach (var d in new[] { replies, command })
            {
                try { token.ThrowIfCancellationRequested(); acquired = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); opened.Add(acquired); acquired = null; }
                catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("  open: " + e.Message); return (null, null); }
            }
            var reader = opened[0]; var writer = opened[1]; if (checkOnline) state = false; Drain(reader, token);
            if (checkOnline)
            {
                if (Send(writer, 3, token) < 0) { diagnostics.Add("  online query: send refused"); return (false, null); }
                var answer = await ReadReply(reader, true, token).ConfigureAwait(false); var online = ParseOnline(answer);
                diagnostics.Add($"  online: {online?.ToString() ?? "no answer"}" + (online == true ? "" : " - treated as offline or asleep"));
                if (online != true) return (false, null); state = true; Drain(reader, token);
            }
            if (Send(writer, 4, token) < 0) { diagnostics.Add("  send: refused"); return (state, null); }
            return (state, await ReadReply(reader, false, token).ConfigureAwait(false));
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  query error: " + e.Message); return (state, null); }
        finally { if (acquired is not null) try { acquired.Dispose(); } catch { } foreach (var dev in opened) try { dev.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x14a5); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>(); var present = new HashSet<string>(StringComparer.Ordinal); var found = new HashSet<string>(StringComparer.Ordinal); double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
        foreach (var item in Pids)
        {
            var mine = infos.Where(d => d.ProductId == item.Key).ToArray(); if (mine.Length == 0) continue; string key = Keys[item.Key]; present.Add(key);
            diagnostics.Add($"[iRocks] pid=14a5:{item.Key:x4} '{item.Value}'"); var (online, reply) = await Query(mine, item.Key == 0xc009, token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            if (online == false) { diagnostics.Add("    mouse offline or asleep; no battery read"); continue; }
            var parsed = ParsePower(reply); if (parsed is not { } reading) { diagnostics.Add("    no good power reply"); continue; }
            last[key] = (item.Value, reading.Level, reading.Charging, now); found.Add(key); output.Add(new(key, item.Value, reading.Level, reading.Charging, true, Name, Kind: "mouse"));
        }
        foreach (var item in last.ToArray())
        {
            if (found.Contains(item.Key)) continue;
            if (!present.Contains(item.Key) || now - item.Value.When >= 300) last.Remove(item.Key);
            else if (item.Key == "irocks:c009") output.Add(new(item.Key, item.Value.Name, item.Value.Level, item.Value.Charging, false, Name, Kind: "mouse"));
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
