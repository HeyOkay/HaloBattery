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
    // BatteryHub ports (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0, src/drivers/jabra.cpp at 1f964ae1;
    // protocol reference only). Its README marks both hardware-tested; Halo has not tested them:
    //  * 2E51: a Link 390 whose GNP collection is FF00:0005 (with an Evolve3 75 behind it), address 04.
    //  * 2548: an Evolve3 75 on its own USB cable, which answers at the USB-headset address 08 on FF00:0005.
    // Only the two documented reads (battery 12/02, name 02/00) are sent, as for the other dongles.
    //   Both expose GNP on FF00:0005 (BatteryHub prefers 0005 and falls back to 0001), and are read in this
    //   separate pass so the original dongles' recorded exchanges stay as they are.
    public const int DongleAddress = 4, CableAddress = 8;
    // The other Jabra Direct variants of the same products, from HeadsetControl lib/devices/jabra_link_390.hpp,
    // jabra_evolve2_65_flex.hpp and jabra_evolve3_75.hpp at 34831c9a (each lists all its ids with one firmware and
    // tests only one) and qu1ncky/BatteryTray src/providers/devices/usb_headsets.rs @0d0cb99 (MIT): Link 390 2E50
    // (USB-A UC) and 2E56 (USB-C UC) at the dongle address; Evolve2 65 Flex 2517 / 2518 / 2519 (UC / Data / MS) on
    // its cable, GNP on FF00:0001; Evolve3 75 2546 / 2547 (UC / Data) on its cable. Untested here.
    public static IReadOnlyDictionary<ushort, (string Name, int Address)> GnpPids { get; } = new Dictionary<ushort, (string Name, int Address)>
    {
        [0x2e51] = ("Jabra Link 390", DongleAddress), [0x2548] = ("Jabra Evolve3 75", CableAddress),
        [0x2e50] = ("Jabra Link 390", DongleAddress), [0x2e56] = ("Jabra Link 390", DongleAddress),
        [0x2517] = ("Jabra Evolve2 65 Flex", CableAddress), [0x2518] = ("Jabra Evolve2 65 Flex", CableAddress),
        [0x2519] = ("Jabra Evolve2 65 Flex", CableAddress), [0x2546] = ("Jabra Evolve3 75", CableAddress),
        [0x2547] = ("Jabra Evolve3 75", CableAddress)
    };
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
    public static byte[] MakeRequest(int seq, int cls, int op, int address = DongleAddress)
    { var r = new byte[64]; r[0] = 5; r[1] = checked((byte)address); r[3] = (byte)(seq & 255); r[4] = 0x46; r[5] = checked((byte)cls); r[6] = checked((byte)op); return r; }
    public static byte[]? ReplyPayload(ReadOnlySpan<byte> r, int seq, int cls, int op, int address = DongleAddress)
    {
        if (r.Length < 6 || r[0] != 5 || r[1] != 0 || r[2] != address || r[3] != (seq & 255) || (r[4] & 0xc0) != 0xc0) return null;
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
    private byte[]? Query(IHidDevice dev, int cls, int op, CancellationToken token, int address = DongleAddress)
    {
        token.ThrowIfCancellationRequested(); int seq = NextSequence();
        try { dev.Write(MakeRequest(seq, cls, op, address)); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
        token.ThrowIfCancellationRequested();
        for (int i = 0; i < 6; i++)
        {
            token.ThrowIfCancellationRequested(); var r = dev.Read(64, 300); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
            var payload = ReplyPayload(r, seq, cls, op, address); if (payload is null) continue;
            diagnostics.Add($"  {cls:x2}/{op:x2}: {string.Join(" ", r.Take(16).Select(b => b.ToString("x2")))}"); return payload;
        }
        diagnostics.Add($"  {cls:x2}/{op:x2}: no reply"); return null;
    }
    public Task<byte[]?> QueryAsync(IHidDevice dev, int cls, int op, CancellationToken cancellationToken = default) => Guarded(() => Query(dev, cls, op, cancellationToken), cancellationToken);
    public Task<(string? Name, int Level, bool Charging)?> ReadAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Read(path, cancellationToken), cancellationToken);
    private (string? Name, int Level, bool Charging)? Read(byte[] path, CancellationToken token, int address = DongleAddress)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("  open: " + e.Message); return null; }
            var battery = ParseBattery(Query(dev, 0x12, 2, token, address)); string key = Convert.ToHexString(path);
            if (battery is not { } reading) { names.Remove(key); return null; }
            if (!names.TryGetValue(key, out string? name)) { name = ParseName(Query(dev, 2, 0, token, address)); if (!string.IsNullOrEmpty(name)) names[key] = name; }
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
        foreach (var (pid, model) in GnpPids)
        {
            var candidates = infos.Where(d => d.ProductId == pid && d.UsagePage == 0xff00 && d.Usage is 5 or 1).OrderBy(d => d.Usage == 5 ? 0 : 1).ToArray();
            foreach (var d in candidates)
            {
                diagnostics.Add($"[Jabra] pid={pid:x4} '{model.Name}' iface={d.InterfaceNumber} ff00:{d.Usage:x4} address {model.Address:x2}");
                var got = Read(d.Path, token, model.Address); token.ThrowIfCancellationRequested();
                if (got is not { } reading) continue;
                result.Add(new($"jabra:{pid:x4}", reading.Name ?? (model.Address == CableAddress ? model.Name : $"Jabra headset ({model.Name})"), reading.Level, reading.Charging, true, Name, Kind: "headset"));
                break;
            }
        }
        return result;
    }
}
