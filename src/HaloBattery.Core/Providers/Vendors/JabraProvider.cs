using System.ComponentModel;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/jabra.py / test_device_pr337_jabra.py.
// Named source: Watchdog0x/jabridge cmd/jabridge/jabraApi.go (Apache-2.0), GNP.
// Only headset name02/00 and STATUS__HS_BATTERY12/02 queries, dst04/report05.
public sealed record JabraSnapshot(int Sequence, IReadOnlyDictionary<string, string> Names);
public sealed class JabraProvider : IDeviceProvider
{
    public const ushort VendorId = 0x0b0e;
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string>
    { [0x24c7] = "Jabra Link 380", [0x24c8] = "Jabra Link 380", [0x24c9] = "Jabra Link 380", [0x24ca] = "Jabra Link 380", [0x24e9] = "Jabra Link 380", [0x2e57] = "Jabra Link 390" };
    private readonly IHidTransport transport;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, string> names = new(StringComparer.Ordinal);
    private int sequence = 0x20;
    public string Name => "jabra";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public JabraProvider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public JabraSnapshot SnapshotState() => new(sequence, new Dictionary<string, string>(names, StringComparer.Ordinal));
    private void Restore(JabraSnapshot state) { sequence = state.Sequence; names.Clear(); foreach (var p in state.Names) names.Add(p.Key, p.Value); }
    public int NextSequence() { int value = sequence; sequence = (sequence + 1) & 255; return value; }
    public static byte[] MakeRequest(int seq, int cls, int op)
    { var r = new byte[64]; r[0] = 5; r[1] = 4; r[3] = (byte)(seq & 255); r[4] = 0x46; r[5] = checked((byte)cls); r[6] = checked((byte)op); return r; }
    public static byte[]? ReplyPayload(ReadOnlySpan<byte> r, int seq, int cls, int op)
    {
        if (r.Length < 6 || r[0] != 5 || r[1] != 0 || r[2] != 4 || r[3] != (seq & 255) || (r[4] & 0xc0) != 0xc0) return null;
        if (r[5] == 0xfe) return [];
        if (r.Length < 7 || r[5] != cls || r[6] != op) return null;
        int length = r[4] & 0x3f; return length < 6 || length + 1 > r.Length ? null : r[7..(length + 1)].ToArray();
    }
    public static string? ParseName(ReadOnlySpan<byte> payload)
    {
        if (payload.Length == 0 || payload[0] == 0 || payload[0] > payload.Length - 1) return null;
        string name = KeyboardReceiverIdentity.Strip(Encoding.UTF8.GetString(payload.Slice(1, payload[0]))); return name.Length == 0 ? null : name;
    }
    public static (int Level, bool Charging)? ParseBattery(ReadOnlySpan<byte> payload) => payload.Length < 2 || payload[1] > 100 ? null : (payload[1], (payload[0] & 1) != 0);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    private byte[]? Query(IHidDevice dev, int cls, int op, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int seq = NextSequence();
        try { dev.Write(MakeRequest(seq, cls, op)); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
        token.ThrowIfCancellationRequested();
        for (int i = 0; i < 6; i++)
        {
            token.ThrowIfCancellationRequested(); var r = dev.Read(64, 300); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
            var payload = ReplyPayload(r, seq, cls, op); if (payload is null) continue;
            diagnostics.Add($"  {cls:x2}/{op:x2}: {string.Join(" ", r.Take(16).Select(b => b.ToString("x2")))}"); return payload;
        }
        diagnostics.Add($"  {cls:x2}/{op:x2}: no reply"); return null;
    }
    public Task<byte[]?> QueryAsync(IHidDevice dev, int cls, int op, CancellationToken cancellationToken = default) => Guarded(() => Query(dev, cls, op, cancellationToken), cancellationToken);
    public Task<(string? Name, int Level, bool Charging)?> ReadAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Read(path, cancellationToken), cancellationToken);
    private (string? Name, int Level, bool Charging)? Read(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("  open: " + e.Message); return null; }
            var battery = ParseBattery(Query(dev, 0x12, 2, token)); string key = Convert.ToHexString(path);
            if (battery is not { } reading) { names.Remove(key); return null; }
            if (!names.TryGetValue(key, out string? name)) { name = ParseName(Query(dev, 2, 0, token)); if (!string.IsNullOrEmpty(name)) names[key] = name; }
            return (name, reading.Level, reading.Charging);
        }
        // Source open catches only OSError; ValueError during open escapes.
        catch (Exception e) when (dev is not null && IsIo(e)) { diagnostics.Add("  error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>();
        foreach (var d in infos)
        {
            if (!Pids.TryGetValue(d.ProductId, out string? dongleName) || d.UsagePage != 0xff00 || d.Usage != 1) continue;
            diagnostics.Add($"[Jabra] pid={d.ProductId:x4} '{dongleName}' iface={d.InterfaceNumber}"); var got = Read(d.Path, token); token.ThrowIfCancellationRequested();
            if (got is not { } reading) continue;
            result.Add(new($"jabra:{d.ProductId:x4}", reading.Name ?? $"Jabra headset ({dongleName})", reading.Level, reading.Charging, true, Name, Kind: "headset"));
        }
        return result;
    }
}
