using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/cherry.py + test_device_wdbm_cherry.py. Wire description:
// B1Chat/BatteryWatch(MIT), CHERRY MX3.0S FF1C:0092 status type1A, checksumLE.
// MX-LP 2.1 Compact Wireless (dongle 01B7, cable 01B2): the same query and reply, per BatteryHub
// 1.1.4 src/drivers/cherry.cpp (1f964ae1, GPL-3.0, protocol reference only), which reports both
// ids tested on hardware (receiver 33 %, the cable sets byte 9 while USB powered). Halo has not
// tested it. It gets its own key; the cable is asked first and wins, and a silent keyboard keeps
// its last level greyed as asleep for MxLpAsleepKeepSeconds, tied to the collection it was read
// from: a successful enumeration without that path (dongle or cable gone, or another one in its
// place) drops it. The MX 3.0S path is unchanged.
public sealed class CherryProvider : IDeviceProvider
{
    public static IReadOnlyList<ushort> Pids { get; } = new ushort[] { 0x00e3, 0x00ea };
    public const string DeviceKey = "cherry:mx30s", DeviceName = "CHERRY MX 3.0S Wireless";
    public const ushort MxLpCablePid = 0x01b2, MxLpReceiverPid = 0x01b7;
    public const string MxLpKey = "cherry:mxlp21", MxLpName = "CHERRY MX-LP 2.1 Compact Wireless";
    public const double MxLpAsleepKeepSeconds = 1800;
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, bool Charging)? last;
    private (int Level, double When, byte[] Path)? mxLpLast;
    private readonly Func<double> monotonic;
    public string Name => "cherry";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public CherryProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; monotonic = Shared.ProviderMonotonic.Resolve(null, clock); }
    public (int Level, bool Charging)? SnapshotLast() => last;
    public static byte[] BuildQuery() { var r = new byte[64]; r[0] = 4; r[3] = 0x1a; r[4] = 3; r[7] = 0x55; int sum = r.AsSpan(3).ToArray().Sum(b => b); r[1] = (byte)sum; r[2] = (byte)(sum >> 8); return r; }
    public static (int Level, bool Charging)? ParseReply(ReadOnlySpan<byte> r) => r.Length < 10 || r[0] != 4 || r[3] != 0x1a || r[8] > 100 ? null : (r[8], r[9] != 0);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last; var beforeMxLp = mxLpLast;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; mxLpLast = beforeMxLp; throw; } finally { gate.Release(); }
    }
    public Task<(int Level, bool Charging)?> QueryAsync(byte[] path, ushort pid, CancellationToken cancellationToken = default) => Guarded(() => Query(path, pid, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<(int Level, bool Charging)?> Query(byte[] path, ushort pid, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add($"  open {pid:x4}: {e.Message}"); return null; }
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (attempt != 0) { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.1), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
                try
                {
                    token.ThrowIfCancellationRequested();
                    try { dev.Write(BuildQuery()); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
                    token.ThrowIfCancellationRequested();
                }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("  write: " + e.Message); continue; }
                double deadline = clock.UnixSeconds + .4;
                while (clock.UnixSeconds < deadline)
                {
                    token.ThrowIfCancellationRequested(); var r = dev.Read(64, 250); token.ThrowIfCancellationRequested();
                    if (r.Length != 0 && ParseReply(r) is { } parsed) return parsed;
                }
            }
            return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x046a); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var output = new List<DeviceStatus>();
        if (await PollMx30s(infos, token).ConfigureAwait(false) is { } mx30s) output.Add(mx30s);
        if (await PollMxLp(infos, token).ConfigureAwait(false) is { } mxLp) output.Add(mxLp);
        return output;
    }
    private bool Eligible(HidDeviceInfo d, CancellationToken token)
    {
        if (d.UsagePage != 0xff1c || d.Usage != 0x92) return false;
        // cherry.py (#687): length_is - only a known length other than LEN (64) refuses the collection.
        token.ThrowIfCancellationRequested(); var lengths = HidReportLengthLookup.For(caps);
        bool matches = lengths.LengthIs(d.Path, HidReportField.Input, 64) && lengths.LengthIs(d.Path, HidReportField.Output, 64);
        token.ThrowIfCancellationRequested(); return matches;
    }
    private async Task<DeviceStatus?> PollMx30s(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        bool eligible = false;
        foreach (var d in infos)
        {
            if (!Pids.Contains(d.ProductId) || !Eligible(d, token)) continue;
            eligible = true; var got = await Query(d.Path, d.ProductId, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); if (got is not { } reading) continue;
            last = reading; diagnostics.Add($"  -> {reading.Level}% charging={reading.Charging}");
            return new(DeviceKey, DeviceName, reading.Level, reading.Charging, true, Name, Kind: "keyboard", Via: d.ProductId == 0x00e3 ? "USB cable" : "2.4 GHz receiver");
        }
        if (!eligible) return null;
        diagnostics.Add("  no answer (keyboard off or asleep)");
        return new(DeviceKey, DeviceName, last?.Level, last?.Charging ?? false, false, Name, Kind: "keyboard");
    }
    private async Task<DeviceStatus?> PollMxLp(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        if (mxLpLast is { } held && !infos.Any(d => d.ProductId is MxLpCablePid or MxLpReceiverPid && held.Path.AsSpan().SequenceEqual(d.Path)))
        {
            mxLpLast = null; diagnostics.Add("  MX-LP 2.1: the collection of the held level is gone or moved: dropped");
        }
        bool present = false;
        foreach (ushort pid in new[] { MxLpCablePid, MxLpReceiverPid })
            foreach (var d in infos)
            {
                if (d.ProductId != pid || !Eligible(d, token)) continue;
                present = true; var got = await Query(d.Path, pid, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); if (got is not { } reading) continue;
                mxLpLast = (reading.Level, monotonic(), d.Path.ToArray()); diagnostics.Add($"  MX-LP 2.1 -> {reading.Level}% charging={reading.Charging}");
                return new(MxLpKey, MxLpName, reading.Level, reading.Charging, true, Name, Kind: "keyboard", Via: pid == MxLpCablePid ? "USB cable" : "2.4 GHz receiver");
            }
        if (present && mxLpLast is { } old && monotonic() - old.When <= MxLpAsleepKeepSeconds)
            return new(MxLpKey, MxLpName, old.Level, false, false, Name, Kind: "keyboard", WakeOnInput: true, ChargingKnown: false, Asleep: true);
        mxLpLast = null; return null;
    }
}
