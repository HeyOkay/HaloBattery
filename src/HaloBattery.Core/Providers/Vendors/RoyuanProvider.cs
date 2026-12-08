using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/royuan.py + test_device_560_royuan.py. Protocol-only
// reference dniminenn/sharkfin docs/PROTOCOL.md: receiver F7/bit7 status.
// No GPL implementation copied. Cable4015 presence is source's only charge signal.
public sealed class RoyuanProvider : IDeviceProvider
{
    public const ushort VendorId = 0x3151, ProductId = 0x4011, CablePid = 0x4015;
    public const string DeviceKey = "royuan:4011", DeviceName = "ROYUAN 2.4G keyboard";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? last;
    public string Name => "royuan";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public RoyuanProvider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public (int Level, double When)? SnapshotLast() => last;
    public static byte[] StatusRequest() { var r = new byte[65]; r[1] = 0xf7; r[8] = 8; return r; }
    public static (int Level, bool Online)? ParseStatus(ReadOnlySpan<byte> r)
    {
        ReadOnlySpan<byte> frame;
        if (r.Length >= 65 && r[0] == 0) frame = r.Slice(1, 64); else if (r.Length >= 64) frame = r[..64]; else return null;
        if (frame[6] is not (1 or 3) || frame[1] is < 1 or > 100) return null;
        return (frame[1], frame[3] == 0);
    }
    public static DeviceStatus Status(int? level, bool online, bool charging = false, bool chargingKnown = false) => new(DeviceKey, DeviceName, level, charging, online, "royuan", Kind: "keyboard", ChargingKnown: chargingKnown);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private int? Kept(CancellationToken token) { token.ThrowIfCancellationRequested(); if (last is not { } old) return null; double now = clock.UnixSeconds; token.ThrowIfCancellationRequested(); return now - old.When < 300 ? old.Level : null; }
    public int? KeptLevel(CancellationToken cancellationToken = default)
    { gate.Wait(cancellationToken); try { return Kept(cancellationToken); } finally { gate.Release(); } }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }
    public Task<(int Level, bool Online)?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<(int Level, bool Online)?> Query(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or Win32Exception) { diagnostics.Add("    open: " + e.Message); return null; }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    try { dev.SendFeatureReport(StatusRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
                    token.ThrowIfCancellationRequested();
                }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("    send: " + e.Message); return null; }
                token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.02), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                byte[] reply;
                try { token.ThrowIfCancellationRequested(); reply = dev.GetFeatureReport(0, 65); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { continue; }
                if (ParseStatus(reply) is { } parsed) { diagnostics.Add($"    answer (attempt {attempt + 1}): " + Convert.ToHexString(reply.AsSpan(0, Math.Min(12, reply.Length)))); return parsed; }
            }
            diagnostics.Add("    no 0xF7 answer"); return null;
        }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var mine = infos.Where(d => d.ProductId == ProductId && d.UsagePage == 0xffff && d.Usage == 2).OrderBy(d => d.InterfaceNumber != 2).ToArray();
        bool onCable = infos.Any(d => d.ProductId == CablePid);
        if (onCable) diagnostics.Add("[ROYUAN] cable keyboard 4015 is present");
        if (mine.Length == 0) return onCable ? [Status(Kept(token), true, true, true)] : [];
        foreach (var d in mine)
        {
            diagnostics.Add($"[ROYUAN] pid=4011 iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            var got = await Query(d.Path, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); if (got is not { } reading) continue;
            if (reading.Online) { double when = clock.UnixSeconds; token.ThrowIfCancellationRequested(); last = (reading.Level, when); }
            if (onCable) { diagnostics.Add($"  -> {reading.Level}% on its USB cable"); return [Status(reading.Level, true, true, true)]; }
            if (reading.Online) { diagnostics.Add($"  -> {reading.Level}%"); return [Status(reading.Level, true)]; }
            diagnostics.Add("  keyboard offline (switched off or out of range)"); return [Status(Kept(token), false)];
        }
        diagnostics.Add("  no 0xF7 answer"); return [Status(Kept(token), onCable, onCable, onCable)];
    }
}
