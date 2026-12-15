using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/attackshark_r11.py and test_device_525_attackshark_r11.py.
// Named source: CompX notes behind69 (blak0p R1/X6), LAMZU Atlantis framing;
// hardware525 confirmsR11receiver3554:FB44. Reuse unchangedCompX power request.
// Prechargehold belongs to one session: silence<=300s, freshgap>330s resets.
public sealed record AttackSharkR11Snapshot((int Level, bool Charging, double When)? Last, int? Precharge, IReadOnlyDictionary<string, int?> Caps);
public sealed class AttackSharkR11Provider : IDeviceProvider
{
    public const ushort VendorId = 0x3554, ProductId = 0xfb44;
    /// <summary>The mouse on its USB cable: BatteryHub 1.1.4 src/drivers/kysona.cpp IsR11Ultra
    /// (krisgfx9/Wireless-Device-Battery-Monitor @ 1f964ae1, GPL-3.0; clean-room port, protocol
    /// reference only; BatteryHub PR #3297). Same CompX power query; it reports under the
    /// receiver's key, so the mouse stays one icon.</summary>
    public const ushort CablePid = 0xfb43;
    public const string DeviceKey = "attackshark:fb44", DeviceName = "Attack Shark R11 Ultra";
    public const double AsleepKeep = 300, SessionGap = 330;
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly CompXProtocol compx;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, bool Charging, double When)? last;
    private int? precharge;
    public string Name => "attackshark_r11";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AttackSharkR11Provider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); compx = new(caps); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public AttackSharkR11Snapshot SnapshotState() => new(last, precharge, compx.SnapshotCaps());
    private void Restore(AttackSharkR11Snapshot before) { last = before.Last; precharge = before.Precharge; compx.RestoreCaps(before.Caps); }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; }
        finally { gate.Release(); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cancellationToken), cancellationToken);
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken cancellationToken = default)
    {
        gate.Wait(cancellationToken); var before = SnapshotState();
        try { var result = PickCore(infos, cancellationToken); cancellationToken.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; }
        finally { gate.Release(); }
    }
    private HidDeviceInfo? PickCore(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var control = infos.Where(d => d.UsagePage == 0xff02 && d.Usage == 2).ToArray();
        // Source evaluates the entire sized list, including metadata for later
        // control paths, before selecting its first entry.
        var sized = control.Where(d => compx.OutputLength(d.Path, token) is null or 17).ToArray();
        return sized.FirstOrDefault() ?? control.FirstOrDefault();
    }
    private async Task<(int Level, bool Charging)?> Query(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
            for (int i = 0; i < 4; i++)
            { token.ThrowIfCancellationRequested(); var stale = dev.Read(17, 30); token.ThrowIfCancellationRequested(); if (stale.Length == 0) break; }
            token.ThrowIfCancellationRequested();
            try { dev.Write(CompXProtocol.MakeRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
            token.ThrowIfCancellationRequested();
            for (int attempt = 0; attempt < 6; attempt++)
            {
                token.ThrowIfCancellationRequested(); var reply = dev.Read(17, 250); token.ThrowIfCancellationRequested(); if (reply.Length == 0) break;
                diagnostics.Add($"  reply {attempt + 1}: " + string.Join(" ", reply.Take(32).Select(b => b.ToString("x2"))));
                if (CompXProtocol.ParsePower(reply) is { } result) return result;
                token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.02), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            }
            diagnostics.Add("  no power reply (mouse idle or no response)");
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  query error: " + e.Message); }
        finally { if (dev is not null) try { dev.Dispose(); } catch (Exception) { } }
        return null;
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); HidDeviceInfo[] infos, cable;
        try { var all = transport.Enumerate(VendorId); infos = all.Where(d => d.ProductId == ProductId).ToArray(); cable = all.Where(d => d.ProductId == CablePid).ToArray(); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        if (infos.Length == 0 && cable.Length == 0) { last = null; precharge = null; return []; }
        (int Level, bool Charging)? parsed = null;
        // The cable is asked first: with both plugged in, the charging mouse answers there.
        if (cable.Length != 0) parsed = await Ask(cable, "fb43 (cable)", token).ConfigureAwait(false);
        if (parsed is null && infos.Length != 0) parsed = await Ask(infos, "fb44", token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (parsed is { } result)
        {
            int level = result.Level; bool charging = result.Charging;
            if (last is { } old && clock.UnixSeconds - old.When > SessionGap) { last = null; precharge = null; }
            if (charging)
            {
                if (precharge is null && last is { Charging: false } battery) precharge = battery.Level;
                if (precharge is int held) level = Math.Max(level, held);
            }
            else precharge = null;
            token.ThrowIfCancellationRequested(); last = (level, charging, clock.UnixSeconds);
            return [new(DeviceKey, DeviceName, level, charging, true, Name, Kind: "mouse")];
        }
        if (last is { } cached && clock.UnixSeconds - cached.When <= AsleepKeep)
            return [new(DeviceKey, DeviceName, cached.Level, cached.Charging, false, Name, Kind: "mouse", WakeOnInput: true, Asleep: true)];
        last = null; precharge = null; return [];
    }
    private async Task<(int Level, bool Charging)?> Ask(HidDeviceInfo[] infos, string label, CancellationToken token)
    {
        diagnostics.Add($"[Attack Shark R11] pid={label} interfaces={infos.Length}");
        if (PickCore(infos, token) is not { } picked) { diagnostics.Add("  no ff02:0002 control collection"); return null; }
        diagnostics.Add($"  listening on iface={picked.InterfaceNumber} {picked.UsagePage:x4}:{picked.Usage:x4}");
        var parsed = await Query(picked.Path, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); return parsed;
    }
}
