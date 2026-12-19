using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/lamzu.py: Maya X Aurora command from Sheroune/lamzu-battery-monitory,
// Quitsoon/gnome-shell-extension-lamzu-battery and anany1702/lamzu-ctl (MIT).
// Thorn/Atlantis CompX report8 from OpenMouse-Project/mouse-protocol PR85.
// The two source classes remain independent providers, both named lamzu.
public sealed class LamzuProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    public const ushort VendorId = 0x373e, Dongle = 0x001e, Wired = 0x001c;
    public const string ModelName = "LAMZU Maya X";
    // BatteryHub 1.1.4 src/drivers/lamzu.cpp ModelName @ 1f964ae1 (krisgfx9/Wireless-Device-Battery-
    // Monitor, GPL-3.0; clean-room port, protocol reference only; ids from lamzu.net
    // Config/env-models.json, untested there): the Maya X's other receiver 001D and the Maya X V2
    // receiver 0016 answer the same Aurora 0x83 feature query.
    public const ushort MayaXDongle2 = 0x001d, MayaXV2Dongle = 0x0016;
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [Dongle] = "dongle", [Wired] = "cable", [MayaXDongle2] = "dongle", [MayaXV2Dongle] = "dongle" };
    public static string NameOf(ushort pid) => pid == MayaXV2Dongle ? "LAMZU Maya X V2" : ModelName;
    private string lastName = ModelName;
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly IHyperXSessionFactory sessions = AuroraHidBackend.Sessions(transport);
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, bool Charging, double When)? last;
    public string Name => "lamzu";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public (int Level, bool Charging, double When)? SnapshotState() => last;
    public void RestoreState((int Level, bool Charging, double When)? snapshot) => last = snapshot;
    public static byte[] MakeRequest() => WLmouseProvider.BuildQuery();
    public static (int Level, bool Charging)? ParseFeature(ReadOnlySpan<byte> response) => WLmouseProvider.ParseFeature(response);
    public static HidDeviceInfo? VendorCollection(IReadOnlyList<HidDeviceInfo> infos) => infos.FirstOrDefault(d => d.InterfaceNumber == 2 && d.UsagePage == 0xffff);
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }
    public Task<(int Level, bool Charging)?> ReadAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Read(path, cancellationToken), cancellationToken);
    private async Task<(int Level, bool Charging)?> Read(byte[] path, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(path); token.ThrowIfCancellationRequested();
            try { device.SendFeatureReport(MakeRequest()); }
            catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("    send: " + e.Message); return null; }
            token.ThrowIfCancellationRequested();
            for (int attempt = 0; attempt < 10; attempt++)
            {
                await clock.DelayAsync(TimeSpan.FromMilliseconds(50), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                byte[] response;
                try { response = device.GetFeatureReport(0, 65); }
                catch (Exception e) when (VendorHid.IsIo(e)) { response = []; }
                token.ThrowIfCancellationRequested();
                if (ParseFeature(response) is { } result) { diagnostics.Add("    reply: " + VendorHid.Hex(response, 12)); return result; }
            }
            diagnostics.Add("    no a1 reply to request 0x83 (mouse asleep or off)"); return null;
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("    open: " + e.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var groups = infos.Where(d => Pids.ContainsKey(d.ProductId)).GroupBy(d => d.ProductId).ToArray();
        if (groups.Length == 0) return [];
        foreach (var group in groups.OrderBy(g => g.Key != Wired))
        {
            diagnostics.Add($"[Lamzu] pid={group.Key:x4} ({Pids[group.Key]}) '{(group.First().Product ?? "").Trim()}'");
            var endpoint = VendorCollection(group.ToArray()); if (endpoint is null) { diagnostics.Add("  no interface 2 collection with usage page ffff: nothing sent"); continue; }
            if (await Read(endpoint.Path, token).ConfigureAwait(false) is not { } reading) continue;
            token.ThrowIfCancellationRequested(); last = (reading.Level, reading.Charging, clock.UnixSeconds); lastName = NameOf(group.Key);
            return [new("lamzu", lastName, reading.Level, reading.Charging, true, Name, Kind: "mouse")];
        }
        token.ThrowIfCancellationRequested();
        return last is { } old && clock.UnixSeconds - old.When < 300 ? [new("lamzu", lastName, old.Level, old.Charging, false, Name, Kind: "mouse", Asleep: true)] : [];
    }
}

public sealed record LamzuAtlantisSnapshot((string Key, string Name, int Level, bool Charging, double When)? Last, IReadOnlyDictionary<string, int?> Caps);
public sealed class LamzuAtlantisProvider : IDeviceProvider
{
    public const ushort VendorId = 0x3554;
    public const string ThornKey = "lamzu:3554f510", AtlantisCableKey = "pulsar:3554f50d";
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [0xf510] = "LAMZU Thorn (4K receiver)", [0xf50f] = "LAMZU Thorn (wired)" };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly CompXProtocol compx;
    private readonly IHyperXSessionFactory sessions;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (string Key, string Name, int Level, bool Charging, double When)? last;
    public string Name => "lamzu";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public LamzuAtlantisProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); compx = new(caps); sessions = AuroraHidBackend.Sessions(transport); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? false; }
    public LamzuAtlantisSnapshot SnapshotState() => new(last, compx.SnapshotCaps());
    public void RestoreState(LamzuAtlantisSnapshot snapshot) { last = snapshot.Last; compx.RestoreCaps(snapshot.Caps); }
    // Unicode16 scalar audit: for the ASCII ATLANTIS needle, Python upper is
    // equivalent to full fold with dotless-I mapped and capital dotted-I/sharp-S
    // kept as barriers (upper leaves them non-ASCII; casefold expands them).
    private static bool IsAtlantisProduct(string product) => KeyboardReceiverIdentity.CaseFold(product.Replace('\u0131', 'I').Replace('\u0130', '\ufffd').Replace('\u1e9e', '\ufffd')).Contains("atlantis", StringComparison.Ordinal);
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    public HidDeviceInfo? PickCompX(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token = default)
    {
        gate.Wait(token); var before = SnapshotState();
        try { var result = PickCore(infos, token); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    private HidDeviceInfo? PickCore(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        foreach (var d in infos.Where(d => d.UsagePage == 0xff02 && d.Usage == 2).Concat(infos))
        { int? size = compx.OutputLength(d.Path, token); if (size is null or 17) return d; diagnostics.Add($"  {d.UsagePage:x4}:{d.Usage:x4} output={size} cannot take a 17-byte frame; skipped"); }
        return infos.FirstOrDefault();
    }
    public Task<(byte[] Raw, (int Level, bool Charging) Power)?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cancellationToken), cancellationToken);
    private async Task<(byte[] Raw, (int Level, bool Charging) Power)?> Query(byte[] path, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(path); token.ThrowIfCancellationRequested();
            for (int i = 0; i < 4; i++) { var stale = device.Read(17, 30); token.ThrowIfCancellationRequested(); if (stale.Length == 0) break; }
            try { device.Write(CompXProtocol.MakeRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < CompXProtocol.ReadAttempts; i++)
            {
                var response = device.Read(17, CompXProtocol.ReadTimeoutMs); token.ThrowIfCancellationRequested(); if (response.Length == 0) break;
                diagnostics.Add($"  reply {i + 1}: " + Convert.ToHexString(response));
                if (CompXProtocol.ParsePower(response) is { } power) return (response, power);
                await clock.DelayAsync(TimeSpan.FromMilliseconds(20), token).ConfigureAwait(false);
            }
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
        token.ThrowIfCancellationRequested(); var groups = infos.Where(d => Pids.ContainsKey(d.ProductId)).GroupBy(d => d.ProductId).ToArray(); double now = clock.UnixSeconds;
        foreach (var group in groups.OrderBy(g => g.Key != 0xf50f))
        {
            string name = Pids[group.Key], key = ThornKey;
            if (group.Key == 0xf50f && group.Select(d => KeyboardReceiverIdentity.Strip(d.Product ?? "")).FirstOrDefault(IsAtlantisProduct) is { } product)
            { name = ShieldIdentity.Lower(product).Contains("wired", StringComparison.Ordinal) ? product : product + " (wired)"; key = AtlantisCableKey; }
            diagnostics.Add($"[Lamzu Thorn] pid=3554:{group.Key:x4} '{name}'");
            var endpoint = PickCore(group.ToArray(), token); if (endpoint is null) continue;
            diagnostics.Add($"  iface={endpoint.InterfaceNumber} {endpoint.UsagePage:x4}:{endpoint.Usage:x4} output={compx.OutputLength(endpoint.Path, token)}");
            if (await Query(endpoint.Path, token).ConfigureAwait(false) is not { } result) continue;
            if (CompXProtocol.VoltageMv(result.Raw) is > 0 and var mv) diagnostics.Add($"  {mv} mV");
            last = (key, name, result.Power.Level, result.Power.Charging, now);
            return [new(key, name, result.Power.Level, result.Power.Charging, true, Name, Kind: "mouse")];
        }
        token.ThrowIfCancellationRequested();
        if (groups.Length != 0 && last is { } old && now - old.When < 300) return [new(old.Key, old.Name, old.Level, old.Charging, false, Name, Kind: "mouse", WakeOnInput: true, Asleep: true)];
        if (groups.Length == 0) last = null; return [];
    }
}
