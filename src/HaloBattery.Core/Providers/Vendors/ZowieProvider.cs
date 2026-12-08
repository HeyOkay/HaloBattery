using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/zowie.py; MIT zowie-battery / zowie-battery-tray: ONLY CW00/A5/03
// battery query or DW08/B4/15. Other EC-CW commands can reboot the receiver.
public sealed record ZowieSnapshot(IReadOnlyDictionary<ushort, (bool Initialized, bool Charging, int Peak, int Trough)> Trend, IReadOnlyList<HidDeviceInfo> Infos);
public sealed class ZowieProvider : IDeviceProvider
{
    public const ushort VendorId = 0x04a5, CwCable = 0x8005, CwReceiver = 0x8006, DwReceiver = 0x800a, U2Receiver = 0x8008;
    public static IReadOnlyList<ushort> AllPids { get; } = [CwCable, CwReceiver, DwReceiver, U2Receiver];
    public static IReadOnlyList<int> Voltages { get; } = [4200, 4000, 3890, 3760, 3680, 3500];
    public static IReadOnlyList<int> Percents { get; } = [100, 75, 50, 25, 10, 0];
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<ushort, (bool Initialized, bool Charging, int Peak, int Trough)> trend = [];
    private IReadOnlyList<HidDeviceInfo> infos = [];
    public string Name => "zowie";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public ZowieProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); sessions = AuroraHidBackend.Sessions(transport); }
    public ZowieSnapshot SnapshotState() => new(new Dictionary<ushort, (bool, bool, int, int)>(trend), infos.Select(d => d with { Path = d.Path.ToArray() }).ToArray());
    public void RestoreState(ZowieSnapshot snapshot) { trend.Clear(); foreach (var item in snapshot.Trend) trend[item.Key] = item.Value; infos = snapshot.Infos.Select(d => d with { Path = d.Path.ToArray() }).ToArray(); }
    public static int PercentFor(int millivolts)
    {
        if (millivolts >= Voltages[0]) return 100; if (millivolts <= Voltages[^1]) return 0;
        for (int i = 0; i < Voltages.Count - 1; i++)
            if (Voltages[i + 1] <= millivolts && millivolts <= Voltages[i]) return (int)Math.Round(Percents[i + 1] + (double)(millivolts - Voltages[i + 1]) * (Percents[i] - Percents[i + 1]) / (Voltages[i] - Voltages[i + 1]), MidpointRounding.ToEven);
        return 0;
    }
    public static byte[] MakeCwRequest() { var r = new byte[65]; r[1] = 0xa5; r[2] = 3; return r; }
    public static byte[] MakeDwRequest() { var r = new byte[16]; r[0] = 8; r[1] = 0xb4; r[2] = 0x15; return r; }
    public bool UpdateTrend(ushort pid, int millivolts) { gate.Wait(); try { return UpdateTrendCore(pid, millivolts); } finally { gate.Release(); } }
    private bool UpdateTrendCore(ushort pid, int mv)
    {
        if (!trend.TryGetValue(pid, out var state)) { bool initial = mv >= 4250; trend[pid] = (true, initial, mv, mv); return initial; }
        var (_, charging, peak, trough) = state;
        if (charging) { peak = Math.Max(peak, mv); if (mv <= (long)peak - 20) { charging = false; trough = mv; } }
        else { trough = Math.Min(trough, mv); if (mv >= (long)trough + 50) { charging = true; peak = mv; } }
        trend[pid] = (true, charging, peak, trough); return charging;
    }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    private static void Close(IHyperXSession? device) { if (device is not null) try { device.Dispose(); } catch { } }
    public Task<(int Level, bool Charging, int Millivolts)?> ReadCwAsync(HidDeviceInfo info, CancellationToken cancellationToken = default) => Guarded(() => ReadCw(info, new(StringComparer.Ordinal), cancellationToken), cancellationToken);
    private (int Level, bool Charging, int Millivolts)? ReadCw(HidDeviceInfo info, Dictionary<string, HidReportLengths?> metadata, CancellationToken token)
    {
        if (VendorMouseQueryCaps.Get(caps, info, metadata, token)?.Output != 65 || (info.UsagePage != 0xff && info.UsagePage < 0xff00)) return null;
        IHyperXSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(info.Path); token.ThrowIfCancellationRequested(); device.Write(MakeCwRequest()); token.ThrowIfCancellationRequested();
            double end = clock.UnixSeconds + 1;
            while (clock.UnixSeconds < end)
            {
                token.ThrowIfCancellationRequested(); var r = device.Read(64, 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
                diagnostics.Add("  CW " + VendorHid.Hex(r, 16)); if (r.Length < 3) continue;
                int mv = r[0] | (r[1] << 8); if (mv != 0 && (mv is < 3000 or > 4500)) continue; if (mv == 0) return null;
                return (r[2] is >= 1 and <= 100 ? r[2] : PercentFor(mv), info.ProductId == CwCable, mv);
            }
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  CW error: " + e.Message); }
        finally { Close(device); }
        return null;
    }
    public Task<(int Level, bool Charging, int Millivolts)?> ReadDwAsync(IReadOnlyList<HidDeviceInfo> inventory, ushort pid, CancellationToken cancellationToken = default) => Guarded(() => { infos = inventory.ToArray(); return ReadDw(pid, new(StringComparer.Ordinal), cancellationToken); }, cancellationToken);
    private (int Level, bool Charging, int Millivolts)? ReadDw(ushort pid, Dictionary<string, HidReportLengths?> metadata, CancellationToken token)
    {
        var command = infos.FirstOrDefault(d => d.ProductId == pid && d.UsagePage == 0xff03 && VendorMouseQueryCaps.Get(caps, d, metadata, token)?.Output == 16);
        var reply = infos.FirstOrDefault(d => d.ProductId == pid && d.UsagePage == 0xff04 && VendorMouseQueryCaps.Get(caps, d, metadata, token)?.Input == 16);
        if (command is null || reply is null) return null; IHyperXSession? input = null, output = null;
        try
        {
            token.ThrowIfCancellationRequested(); input = sessions.Open(reply.Path); token.ThrowIfCancellationRequested(); output = sessions.Open(command.Path); token.ThrowIfCancellationRequested();
            output.Write(MakeDwRequest()); token.ThrowIfCancellationRequested(); double end = clock.UnixSeconds + 1;
            while (clock.UnixSeconds < end)
            {
                token.ThrowIfCancellationRequested(); var r = input.Read(16, 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
                diagnostics.Add("  DW " + VendorHid.Hex(r, 16)); if (r.Length < 5 || r[0] != 9 || r[1] == 0xe6 || r[4] != 0xc8) continue;
                int mv = ((r[1] * 256) + r[2]) * 10; if (mv == 0) return null;
                // Source has NO DW voltage-range gate; keep all nonzero values.
                return (PercentFor(mv), UpdateTrendCore(pid, mv), mv);
            }
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  DW error: " + e.Message); }
        finally { Close(input); Close(output); }
        return null;
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> inventory;
        try { inventory = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); infos = inventory; var metadata = new Dictionary<string, HidReportLengths?>(StringComparer.Ordinal); var result = new List<DeviceStatus>();
        foreach (ushort pid in AllPids)
            foreach (var d in inventory.Where(d => d.ProductId == pid))
            {
                var got = pid is CwCable or CwReceiver ? ReadCw(d, metadata, token) : ReadDw(pid, metadata, token); if (got is not { } reading) continue;
                string key = $"zowie:{pid:x4}", name = pid == U2Receiver ? "ZOWIE U2" : pid is CwCable or CwReceiver ? "ZOWIE EC-CW" : string.IsNullOrEmpty(d.Product) ? "ZOWIE DW mouse" : d.Product;
                diagnostics.Add($"[{key}] {reading.Level}% charging={reading.Charging} mv={reading.Millivolts}");
                result.Add(new(key, name, reading.Level, reading.Charging, true, Name, Kind: "mouse", Via: pid == CwCable ? "USB cable" : "2.4 GHz receiver")); break;
            }
        token.ThrowIfCancellationRequested(); return result;
    }
}
