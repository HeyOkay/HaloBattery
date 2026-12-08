using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/io_aurora.py; lavandiI/lamzu-battery ef51ad02, compx.rs7-14,65-121,
// hid.rs125-158; issue493 diagnostics-charging84-99 fixes IF1/FF02:0002 for
// BOTH identities. Only the sourced report8 read-only power query is written.
public sealed class IoAuroraProvider : IDeviceProvider
{
    public const ushort VendorId = 0x3554, ProductId = 0xfb08, WiredProductId = 0xfb09;
    public const string ModelName = "IO Aurora", Key = "io_aurora:fb08";
    public static IReadOnlyDictionary<ushort, string> Products { get; } = new Dictionary<ushort, string> { [ProductId] = "io aurora receiver", [WiredProductId] = "io aurora" };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly CompXProtocol compx;
    private readonly bool supplementCaps;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, bool Charging, double When, bool ChargingKnown)? last;
    public string Name => "io_aurora";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public IoAuroraProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); compx = new(caps); supplementCaps = caps is not null || AuroraHidBackend.IsNative(transport); }
    public (int Level, bool Charging, double When, bool ChargingKnown)? SnapshotState() => last;
    public void RestoreState((int Level, bool Charging, double When, bool ChargingKnown)? snapshot) => last = snapshot;
    public static byte[] MakeRequest() => CompXProtocol.MakeRequest();
    public static bool IsAurora(HidDeviceInfo info, ushort? pid = null) => info.VendorId == VendorId && (pid is null || info.ProductId == pid) &&
        Products.TryGetValue(info.ProductId, out var wanted) && info.Product is not null &&
        ShieldIdentity.Lower(KeyboardReceiverIdentity.Strip(info.Product)) == wanted;
    public static HidDeviceInfo? Candidate(IReadOnlyList<HidDeviceInfo> infos, ushort? pid = null)
    {
        var selected = infos.Where(d => IsAurora(d, pid) && d.Path.Length != 0 && d.InterfaceNumber == 1 && d.UsagePage == 0xff02 && d.Usage == 2).ToArray();
        return selected.Length == 1 ? selected[0] : null;
    }
    public static (int Level, bool Charging, bool ChargingKnown)? PowerReply(ReadOnlySpan<byte> response)
    {
        if (CompXProtocol.ParsePower(response) is not { } parsed || response[7] > 3) return null;
        bool known = response[7] != 3; return (parsed.Level, known && parsed.Charging, known);
    }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }
    public Task<(int Level, bool Charging, bool ChargingKnown)?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cancellationToken), cancellationToken);
    private async Task<(int Level, bool Charging, bool ChargingKnown)?> Query(byte[] path, CancellationToken token)
    {
        IHidDevice? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            int expectedWrite = 17, featureLength = 17;
            var lengths = device.GetReportLengths(); token.ThrowIfCancellationRequested();
            // Legacy backends have no metadata. Native hidapi cannot expose caps;
            // use ONLY the accepted read-only desired-access-zero caps adapter.
            if (lengths is null && supplementCaps) { lengths = compx.QueryReportLengths(path, token); if (lengths is null) { diagnostics.Add("  incompatible cached report lengths; not querying"); return null; } }
            if (lengths is { } caps)
            {
                if (caps.Input is < 17 or > 32768 || caps.Output is < 17 or > 32768 || caps.Feature is < 0 or > 32768)
                { diagnostics.Add("  incompatible cached report lengths; not querying"); return null; }
                expectedWrite = caps.Output; featureLength = caps.Feature >= 17 ? caps.Feature : 0;
            }
            bool empty = false;
            for (int i = 0; i < 4; i++)
            {
                token.ThrowIfCancellationRequested(); var stale = device.Read(17, 30); token.ThrowIfCancellationRequested();
                if (stale.Length == 0) { empty = true; break; }
            }
            if (!empty) { diagnostics.Add("  input queue did not drain; not querying"); return null; }
            int sent = device.Write(MakeRequest()); token.ThrowIfCancellationRequested();
            if (sent != expectedWrite) { diagnostics.Add($"  power query write refused or incomplete ({sent})"); return null; }
            for (int attempt = 0; attempt < CompXProtocol.ReadAttempts; attempt++)
            {
                var response = device.Read(17, CompXProtocol.ReadTimeoutMs); token.ThrowIfCancellationRequested(); if (response.Length == 0) break;
                diagnostics.Add($"  reply {attempt + 1}: " + Convert.ToHexString(response));
                if (PowerReply(response) is { } result)
                { if (CompXProtocol.VoltageMv(response) is > 0 and var mv) diagnostics.Add($"  {mv} mV"); return result; }
                await clock.DelayAsync(TimeSpan.FromMilliseconds(20), token).ConfigureAwait(false);
            }
            byte[] feature = [];
            try { if (featureLength != 0) feature = device.GetFeatureReport(8, featureLength); }
            catch (Exception e) when (VendorHid.IsIo(e)) { }
            token.ThrowIfCancellationRequested();
            if (feature.Length != 0) { diagnostics.Add("  feature reply: " + Convert.ToHexString(feature)); if (PowerReply(feature) is { } result) return result; }
            diagnostics.Add("  no power reply (mouse idle or no response)");
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  query error: " + e.Message); }
        finally { if (device is not null) try { device.Dispose(); } catch { } }
        return null;
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); if (!infos.Any(d => IsAurora(d))) return [];
        diagnostics.Add("[IO Aurora] looking for the cable, then the receiver");
        foreach (var (pid, label) in new (ushort, string)[] { (WiredProductId, "cable"), (ProductId, "receiver") })
        {
            var endpoint = Candidate(infos, pid); if (endpoint is null) continue;
            diagnostics.Add($"  pid={pid:x4} ({label}) iface={endpoint.InterfaceNumber} {endpoint.UsagePage:x4}:{endpoint.Usage:x4}");
            if (await Query(endpoint.Path, token).ConfigureAwait(false) is not { } reading) continue;
            last = (reading.Level, reading.Charging, clock.UnixSeconds, reading.ChargingKnown);
            diagnostics.Add($"  -> {reading.Level}%{(reading.Charging ? " charging" : "")} ({label})");
            return [new(Key, ModelName, reading.Level, reading.Charging, true, Name, Kind: "mouse", ChargingKnown: reading.ChargingKnown)];
        }
        token.ThrowIfCancellationRequested();
        if (last is { } old && clock.UnixSeconds - old.When < 300) return [new(Key, ModelName, old.Level, old.Charging, false, Name, Kind: "mouse", WakeOnInput: true, ChargingKnown: old.ChargingKnown)];
        return [new(Key, ModelName, null, false, false, Name, Kind: "mouse", WakeOnInput: true, ChargingKnown: false)];
    }
}
