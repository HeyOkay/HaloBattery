using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/darmoshark.py; OpenLogi Darmoshark BASE_INFO/power framing and
// issue430 literal ack1F then reply41/8E/01=>63%. Response opcode/checksum
// are deliberately NOT gates: source parses the type/subcommand and layouts.
public sealed class DarmosharkProvider : IDeviceProvider
{
    public const ushort VendorId = 0x1915, ReceiverProductId = 0x0723, WiredProductId = 0x073c;
    public const string ModelName = "Darmoshark N5", Key = "darmoshark:n5";
    public static IReadOnlySet<ushort> Pids { get; } = new HashSet<ushort> { ReceiverProductId, WiredProductId };
    private readonly IHidTransport transport;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "darmoshark";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public DarmosharkProvider(IHidTransport transport, IClock? clock = null)
    { this.transport = transport; sessions = AuroraHidBackend.Sessions(transport); }
    public static int Checksum(ReadOnlySpan<byte> frame)
    { int sum = 0; foreach (byte value in frame[..Math.Min(frame.Length, 63)]) sum += value; return (0xa1 - (sum & 255)) & 255; }
    public static byte[] MakeQuery(bool wireless)
    { var frame = new byte[64]; frame[0] = wireless ? (byte)0x41 : (byte)1; frame[2] = 129; frame[3] = 1; frame[63] = (byte)Checksum(frame); return frame; }
    public static int? ParseReply(ReadOnlySpan<byte> response)
    {
        if (response.Length < 12 || (response[0] & 0x3f) != 1 || response[3] != 1) return null;
        int level = response[6] == 0x15 && response[7] == 0x19 ? response[11] : response[6]; return level <= 100 ? level : null;
    }
    public static IReadOnlyList<HidDeviceInfo> Candidates(IReadOnlyList<HidDeviceInfo> infos) => infos.Where(d => Pids.Contains(d.ProductId) && d.UsagePage == 0xff0a && d.Usage == 1)
        .OrderBy(d => d.ProductId != WiredProductId).ThenBy(d => d.InterfaceNumber == 0 ? 99 : d.InterfaceNumber).ToArray();
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; } finally { gate.Release(); }
    }
    public Task<int?> ReadAsync(HidDeviceInfo info, CancellationToken cancellationToken = default) => Guarded(() => Read(info, cancellationToken), cancellationToken);
    private int? Read(HidDeviceInfo info, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(info.Path); token.ThrowIfCancellationRequested();
            int sent = device.Write(MakeQuery(info.ProductId == ReceiverProductId)); token.ThrowIfCancellationRequested();
            if (sent < 0) { diagnostics.Add($"  write refused ({sent})"); return null; }
            for (int i = 0; i < 4; i++)
            {
                token.ThrowIfCancellationRequested(); var response = device.Read(64, 500); token.ThrowIfCancellationRequested();
                if (response.Length != 0) diagnostics.Add($"  reply {i + 1}: " + VendorHid.Hex(response, 14));
                if (ParseReply(response) is int level) return level;
            }
            diagnostics.Add("  no power reply");
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  error: " + e.Message); }
        finally { if (device is not null) try { device.Dispose(); } catch { } }
        return null;
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        foreach (var info in Candidates(infos))
        {
            diagnostics.Add($"[Darmoshark] pid={info.ProductId:x4} iface={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4}");
            if (Read(info, token) is not int level) continue;
            token.ThrowIfCancellationRequested(); string name = info.ProductId == ReceiverProductId ? ModelName : ModelName + " (USB cable)";
            diagnostics.Add($"  -> {level}%"); return [new(Key, name, level, false, true, Name, Kind: "mouse", ChargingKnown: false)];
        }
        token.ThrowIfCancellationRequested(); return [];
    }
}
