using System.ComponentModel;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/plantronics.py; Sapd/HeadsetControl plantronics_bt600.hpp.
// Exact Windows attach06/01, HELLO dongle/headset, batteryGET0A/1A. No settings.
public sealed class PlantronicsProvider : IDeviceProvider
{
    public const ushort VendorId = 0x047f;
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [0x02ee] = "Plantronics headset", [0x02f7] = "Plantronics headset" };
    private readonly IHidTransport transport;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "plantronics";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public PlantronicsProvider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public static byte[] Frame(int op, int grp, int item, int addr = 0x20)
    { var r = new byte[64]; new byte[] { 7, 1, 1, 0x10, op == 2 ? (byte)6 : (byte)7, checked((byte)addr), 0, 0, checked((byte)op), checked((byte)grp), checked((byte)item) }.CopyTo(r, 0); return r; }
    public static bool IsReplyFor(ReadOnlySpan<byte> r, int grp, int item, int addr) => r.Length > 10 && r[0] == 7 && r[1] == 1 && r[2] == 1 && r[3] == 0x10 && r[5] == addr && r[9] == grp && r[10] == item;
    // TODO(v2-behavior): Python matching 11-13-byte battery prefixes can raise
    // IndexError (count/charging); the native byte boundary refuses these
    // incomplete structures. Query also refuses <16 before minute fields.
    // The frozen corpus has no raises observation here; valid shapes unchanged.
    public static (int Level, bool Charging)? ParseBattery(ReadOnlySpan<byte> r)
    { if (r.Length < 14 || !IsReplyFor(r, 0xa, 0x1a, 2) || r[8] != 3 || r[12] < 2 || r[11] >= r[12]) return null; return (Math.Min(100, r[11] * 100 / (r[12] - 1)), r[13] != 0); }
    public static string PathOrderKey(ReadOnlySpan<byte> path)
    {
        char quote = path.Contains((byte)'\'') && !path.Contains((byte)'"') ? '"' : '\''; var text = new StringBuilder("b"); text.Append(quote);
        foreach (byte value in path)
        {
            if (value == quote || value == (byte)'\\') { text.Append('\\'); text.Append((char)value); }
            else if (value == 9) text.Append("\\t"); else if (value == 10) text.Append("\\n"); else if (value == 13) text.Append("\\r");
            else if (value is >= 32 and < 127) text.Append((char)value); else text.Append("\\x").Append(value.ToString("x2"));
        }
        return text.Append(quote).ToString();
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    { await gate.WaitAsync(token).ConfigureAwait(false); try { token.ThrowIfCancellationRequested(); var value = operation(); token.ThrowIfCancellationRequested(); return value; } finally { gate.Release(); } }
    private void Write(IHidDevice dev, byte[] request, CancellationToken token)
    { token.ThrowIfCancellationRequested(); try { dev.Write(request); } catch (IOException) when (nativeWriteErrorsAsNegative) { } token.ThrowIfCancellationRequested(); }
    private byte[]? Await(IHidDevice dev, int? op, int grp, int item, int addr, CancellationToken token)
    {
        for (int i = 0; i < 16; i++) { token.ThrowIfCancellationRequested(); var r = dev.Read(64, 1000); token.ThrowIfCancellationRequested(); if (r.Length == 0) return null; if (IsReplyFor(r, grp, item, addr) && (op is null || r[8] == op)) return r; } return null;
    }
    public Task<byte[]?> AwaitAsync(IHidDevice dev, int? op, int grp, int item, int addr, CancellationToken cancellationToken = default) => Guarded(() => Await(dev, op, grp, item, addr, cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cancellationToken), cancellationToken);
    private (int Level, bool Charging)? Query(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); } catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("  open: " + e.Message); return null; }
            try { Write(dev, [6, 1], token); } catch (Exception e) when (IsIo(e)) { diagnostics.Add("  nudge: " + e.Message); }
            foreach (var (addr, reply, label) in new[] { (0, 0, "dongle"), (0x20, 2, "headset") })
            {
                Write(dev, Frame(1, 1, 2, addr), token);
                if (Await(dev, 8, 1, 2, reply, token) is null)
                { diagnostics.Add($"  hello {label}: no answer"); if (addr == 0x20) { diagnostics.Add("  (the headset is not linked: off, out of range or not paired with the adapter)"); return null; } }
                else diagnostics.Add($"  hello {label}: ok");
            }
            Write(dev, Frame(2, 0xa, 0x1a), token); var r = Await(dev, 3, 0xa, 0x1a, 2, token);
            if (r is null) { diagnostics.Add("  no battery reply"); return null; }
            var got = ParseBattery(r); if (got is not { } reading || r.Length < 16) { diagnostics.Add("  battery reply out of shape: " + string.Join(" ", r.Take(16).Select(b => b.ToString("x2")))); return null; }
            diagnostics.Add($"  battery: {r[11]}/{Math.Max(1, r[12] - 1)} -> {reading.Level}%{(reading.Charging ? " (charging)" : "")}, {(r[14] << 8) | r[15]} min left"); return reading;
        }
        catch (Exception e) when (dev is not null && IsIo(e)) { diagnostics.Add("  query error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>();
        foreach (var (pid, name) in Pids)
        {
            var mine = infos.Where(d => d.ProductId == pid).ToArray(); if (mine.Length == 0) continue; var vendor = mine.Where(d => d.UsagePage == 0xffa2 && d.Usage == 3).ToArray(); diagnostics.Add($"[Plantronics] pid={pid:x4} '{name}'");
            if (vendor.Length == 0) { diagnostics.Add("  no ffa2:0003 collection"); continue; }
            foreach (var d in vendor.OrderBy(d => d.InterfaceNumber).ThenBy(d => PathOrderKey(d.Path), StringComparer.Ordinal))
            { diagnostics.Add($"  iface={d.InterfaceNumber} usage={d.UsagePage:x4}:{d.Usage:x4}"); var got = Query(d.Path, token); token.ThrowIfCancellationRequested(); if (got is not { } reading) continue; result.Add(new($"plantronics:{pid:x4}", name, reading.Level, reading.Charging, true, Name, Kind: "headset")); break; }
        }
        return result;
    }
}
