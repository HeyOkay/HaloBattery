using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/eweadn.py: hub.eweadn.cn/deviceJson/pq.json and pq/web S9
// zhanli-receiver exchange, PR352. ONLY089D:062F FF01:0010 receives00/30.
// Wired088D:062E held. D1 is prose-only: executable parser accepts ONLY30.
public sealed class EweadnProvider : IDeviceProvider
{
    public const ushort ReceiverVendorId = 0x089d, ReceiverProductId = 0x062f, WiredVendorId = 0x088d, WiredProductId = 0x062e;
    public const int Attempts = 3, ReadTimeoutMs = 120;
    public const double AttemptGap = .18, AsleepKeep = 300; // Source constant is UNUSED; retention is indefinite.
    public static IReadOnlyDictionary<string, string> DeviceIds { get; } = new Dictionary<string, string> { ["M156"] = "EWEADN S9", ["M302"] = "EWEADN H2" };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, string Name, double When)> last = [];
    public string Name => "eweadn";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public EweadnProvider(IHidTransport transport, IClock? clock = null) { this.transport = transport; this.clock = clock ?? new SystemClock(); sessions = AuroraHidBackend.Sessions(transport); }
    public IReadOnlyDictionary<string, (int Level, string Name, double When)> SnapshotState() => new Dictionary<string, (int Level, string Name, double When)>(last);
    public void RestoreState(IReadOnlyDictionary<string, (int Level, string Name, double When)> snapshot) { last.Clear(); foreach (var item in snapshot) last[item.Key] = item.Value; }
    public static byte[] MakeRequest(int command = 0x30) { if (command is < 0 or > 255) throw new ArgumentOutOfRangeException(nameof(command)); var frame = new byte[33]; frame[1] = (byte)command; return frame; }
    public static (int Level, bool Charging, string DeviceId)? ParseInfo(ReadOnlySpan<byte> response)
    {
        if (response.Length < 15 || response[0] != 0x30 || response[1] != 0 || response[13] > 100) return null;
        string id = new(response.Slice(4, 4).ToArray().Where(b => b is >= 32 and < 127).Select(b => (char)b).ToArray());
        return (response[13], response[12] != 0, id.Trim());
    }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    private static bool Io(Exception error) => error is IOException or ArgumentException;
    private static void Close(IHyperXSession? device) { try { device?.Dispose(); } catch (Exception e) when (e is not OperationCanceledException) { } }
    public Task<(int Level, bool Charging, string DeviceId)?> ReadInfoAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => ReadInfo(path, cancellationToken), cancellationToken);
    private (int Level, bool Charging, string DeviceId)? ReadInfo(byte[] path, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); device = sessions.Open(path); token.ThrowIfCancellationRequested(); }
            catch (IOException e) { diagnostics.Add("    open: " + e.Message); return null; }
            try { token.ThrowIfCancellationRequested(); device.SetNonBlocking(true); } catch (Exception e) when (e is not OperationCanceledException) { }
            token.ThrowIfCancellationRequested();
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                try { token.ThrowIfCancellationRequested(); device.Write(MakeRequest()); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (Io(e)) { diagnostics.Add("    write: " + e.Message); return null; }
                double deadline = clock.UnixSeconds + AttemptGap;
                while (clock.UnixSeconds < deadline)
                {
                    token.ThrowIfCancellationRequested(); byte[] response;
                    try { response = device.Read(33, ReadTimeoutMs); } catch (Exception e) when (Io(e)) { break; }
                    token.ThrowIfCancellationRequested(); if (response.Length == 0) continue;
                    if (ParseInfo(response) is { } got) { diagnostics.Add($"    answer (attempt {attempt + 1}): " + VendorHid.Hex(response, 16)); return got; }
                    if (response.Length > 1 && response[0] == 0x30 && response[1] == 2) { diagnostics.Add("    cmd 02: mouse asleep"); break; }
                }
            }
            return null;
        }
        finally { Close(device); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); var targets = new List<HidDeviceInfo>();
        try
        {
            token.ThrowIfCancellationRequested(); var receivers = transport.Enumerate(ReceiverVendorId); token.ThrowIfCancellationRequested();
            foreach (var d in receivers)
            {
                if (d.VendorId != ReceiverVendorId || d.ProductId != ReceiverProductId) continue;
                if (d.UsagePage == 0xff01 && d.Usage == 0x10) targets.Add(d);
                else diagnostics.Add("[EWEADN] receiver collection is not ff01:0010; no battery request sent");
            }
            token.ThrowIfCancellationRequested(); var wired = transport.Enumerate(WiredVendorId); token.ThrowIfCancellationRequested();
            foreach (var d in wired) if (d.VendorId == WiredVendorId && d.ProductId == WiredProductId) diagnostics.Add("[EWEADN] wired 088d:062e not queried: no sourced battery exchange for this transport");
        }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("hid.enumerate(eweadn): " + e.Message); return []; }
        foreach (var d in targets)
        {
            token.ThrowIfCancellationRequested(); var got = ReadInfo(d.Path, token); token.ThrowIfCancellationRequested(); if (got is null) continue;
            var (level, charging, id) = got.Value; string product = KeyboardReceiverIdentity.Strip(d.Product ?? "");
            string model = DeviceIds.TryGetValue(id, out var known) ? known : product.Length > 0 ? product : "EWEADN mouse";
            double now = clock.UnixSeconds; token.ThrowIfCancellationRequested(); last[Name] = (level, model, now);
            return [new(Name, model, level, charging, true, Name, Kind: "mouse", WakeOnInput: true)];
        }
        if (targets.Count == 0) return [];
        if (last.TryGetValue(Name, out var cached)) return [new(Name, cached.Name, cached.Level, false, false, Name, Kind: "mouse", WakeOnInput: true)];
        return [new(Name, "EWEADN S9", null, false, false, Name, Kind: "mouse", WakeOnInput: true)];
    }
}
