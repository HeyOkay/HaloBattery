using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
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
    /// <summary>Darmoshark M3 PRO, from BatteryHub 1.1.4 src/drivers/darmoshark.cpp PollDarmosharkNrf
    /// @ 1f964ae1 (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0; clean-room port, protocol
    /// reference only; untested on hardware there; frames from a USB capture of Darmoshark's
    /// software): receivers 0725 / 0734 answer the 41 00 81 01 query with a checksummed
    /// 41 00 8C 01 reply, the mouse on its cable 072D answers 01 00 81 01 with 01 00 8C 01 and no
    /// checksum. Percent in byte 6, charging in byte 5, on the 65-byte FF0A:0001 collection. The
    /// cable and both receivers share one entry; the cable is asked first.</summary>
    public const ushort M3ProCablePid = 0x072d;
    public static IReadOnlyList<ushort> M3ProReceiverPids { get; } = [0x0725, 0x0734];
    public const string M3ProName = "Darmoshark M3 PRO", M3ProKey = "darmoshark:m3pro";
    public const double M3ProReplySeconds = .6, M3ProAsleepKeepSeconds = 300;
    private (int Level, bool Charging, double When)? m3ProLast;
    private readonly Func<double> monotonic;
    private readonly IHidTransport transport;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "darmoshark";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public DarmosharkProvider(IHidTransport transport, IClock? clock = null)
    { this.transport = transport; sessions = AuroraHidBackend.Sessions(transport); monotonic = ProviderMonotonic.Resolve(null, clock); }
    /// <summary>The M3 PRO reply: the request's opcode echoed, 8C 01, the 0xA1 frame sum on a
    /// receiver, a level of at most 100 (at least 1 on the cable).</summary>
    public static (int Level, bool Charging)? ParseM3Pro(ReadOnlySpan<byte> r, bool wired)
    {
        if (r.Length < 64 || r[0] != (wired ? 0x01 : 0x41) || r[2] != 0x8c || r[3] != 0x01) return null;
        if (!wired && r[63] != Checksum(r)) return null;
        if (r[6] > 100 || (wired && r[6] == 0)) return null;
        return (r[6], r[5] != 0);
    }
    private (int Level, bool Charging)? ReadM3Pro(HidDeviceInfo info, bool wired, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(info.Path); token.ThrowIfCancellationRequested();
            int sent = device.Write(MakeQuery(!wired)); token.ThrowIfCancellationRequested();
            if (sent < 0) { diagnostics.Add($"  write refused ({sent})"); return null; }
            double deadline = monotonic() + M3ProReplySeconds;
            while (true)
            {
                int left = (int)Math.Round((deadline - monotonic()) * 1000); if (left <= 0) break;
                token.ThrowIfCancellationRequested(); var response = device.Read(64, Math.Min(100, left)); token.ThrowIfCancellationRequested();
                if (response.Length == 0) continue;
                diagnostics.Add("  reply: " + VendorHid.Hex(response, 8));
                if (ParseM3Pro(response, wired) is { } reading) return reading;
            }
            diagnostics.Add("  no power reply");
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  error: " + e.Message); }
        finally { if (device is not null) try { device.Dispose(); } catch { } }
        return null;
    }
    private DeviceStatus? PollM3Pro(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        bool present = false;
        foreach (ushort pid in (ushort[])[M3ProCablePid, .. M3ProReceiverPids])
        {
            bool wired = pid == M3ProCablePid;
            foreach (var info in infos.Where(d => d.ProductId == pid && d.UsagePage == 0xff0a && d.Usage == 1))
            {
                present = true; diagnostics.Add($"[Darmoshark M3 PRO] pid={pid:x4} iface={info.InterfaceNumber}");
                if (ReadM3Pro(info, wired, token) is not { } reading) continue;
                token.ThrowIfCancellationRequested(); m3ProLast = (reading.Level, reading.Charging, monotonic());
                return new(M3ProKey, M3ProName, reading.Level, reading.Charging, true, Name, Kind: "mouse");
            }
        }
        // A silent mouse (asleep) keeps its last reading greyed for a bounded time while a
        // receiver or the cable is still plugged in; unplugged, it is dropped.
        if (present && m3ProLast is { } last && monotonic() - last.When < M3ProAsleepKeepSeconds)
            return new(M3ProKey, M3ProName, last.Level, false, false, Name, Kind: "mouse", WakeOnInput: true, Asleep: true);
        if (!present) m3ProLast = null;
        return null;
    }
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
        await gate.WaitAsync(token).ConfigureAwait(false); var before = m3ProLast;
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException) { m3ProLast = before; throw; }
        finally { gate.Release(); }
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
        token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>();
        foreach (var info in Candidates(infos))
        {
            diagnostics.Add($"[Darmoshark] pid={info.ProductId:x4} iface={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4}");
            if (Read(info, token) is not int level) continue;
            token.ThrowIfCancellationRequested(); string name = info.ProductId == ReceiverProductId ? ModelName : ModelName + " (USB cable)";
            diagnostics.Add($"  -> {level}%"); result.Add(new(Key, name, level, false, true, Name, Kind: "mouse", ChargingKnown: false)); break;
        }
        if (PollM3Pro(infos, token) is { } m3) result.Add(m3);
        token.ThrowIfCancellationRequested(); return result;
    }
}
