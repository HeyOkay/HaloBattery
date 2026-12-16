using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/areson.py and test_device_wdbm_areson.py: Redragon
// Areson/CompX GetPower, report8 feature on FF02:2, report9 input on FF01:0.
// ONLY 25A7:FA07/FA08 and the Xtrfy M4 RGB Wireless FA99 (Python ceae4fa9, from
// BatteryHub 1.1.2 src/drivers/areson.cpp). FA7B/FA7C are the separate Fantech protocol/scale.
// 25A7:FA4A, the ARDOR GAMING Renegade receiver: same feature request and report-9 reply, level
// in tens. qu1ncky/BatteryTray src/providers/oem_mouse.rs @0d0cb99 (MIT): its owner captured
// a level byte of 07 while Ardor's software showed 70 %; hardware-tested there, not in Halo.
public sealed class AresonProvider : IDeviceProvider
{
    public const ushort VendorId = 0x25a7;
    public static IReadOnlyList<ushort> Pids { get; } = new ushort[] { 0xfa07, 0xfa08, 0xfa99, 0xfa4a };
    /// <summary>areson.py FLEXIBLE_PIDS: ids whose Fantech-style reply layouts are accepted.</summary>
    public static bool IsFlexible(ushort pid) => pid == 0xfa99;
    /// <summary>areson.py NAMES, falling back to the generic NAME.</summary>
    public static string ModelName(ushort pid) => pid switch
    {
        0xfa99 => "Xtrfy M4 RGB Wireless",
        0xfa4a => "ARDOR GAMING Renegade",
        _ => "Redragon wireless mouse"
    };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly CompXProtocol compx;
    private readonly Dictionary<string, (HidReportLengths? Lengths, double FailedAt)> caps = new(StringComparer.Ordinal);
    private readonly Func<double> capsMonotonic;
    private readonly List<string> diagnostics = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    public string Name => "areson";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <param name="capsMonotonicSeconds">The clock of the failed-lookup retry window (default: a stopwatch).</param>
    public AresonProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? capsMonotonicSeconds = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); compx = new(caps); capsMonotonic = capsMonotonicSeconds ?? ProviderMonotonic.Now; this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public IReadOnlyDictionary<string, HidReportLengths?> SnapshotCaps() => caps.ToDictionary(item => item.Key, item => item.Value.Lengths, StringComparer.Ordinal);
    public static byte[] BuildRequest() => CompXProtocol.MakeRequest();
    public static (int Level, bool Charging)? ParseReply(ReadOnlySpan<byte> r, bool flexible = false,
        Action<byte[], (int Level, bool Charging)?>? flexibleProbe = null, Action<int, int, (int Level, bool Charging)?>? plausibleProbe = null)
    {
        if (r.Length < 17 || r[16] != CompXProtocol.Checksum(r[..16])) return null;
        if (r[0] == 9 && r[1] == 4 && r[2] == 0) return r[6] > 10 ? null : (r[6] * 10, r[7] != 0);
        if (!flexible) return null;
        byte[] b = r[..17].ToArray(); var result = Flexible(b, plausibleProbe); flexibleProbe?.Invoke(b, result); return result;
    }
    /// <summary>areson.py _flexible: the Xtrfy M4's Fantech-style frame. The 0x04 command leads
    /// at byte 0 (level 5, charging 6) or byte 1 (level 6, charging 7). BatteryHub's third layout
    /// (level 4/5) is deliberately refused: a real 1 % frame at byte 5 looks identical.</summary>
    public static (int Level, bool Charging)? Flexible(ReadOnlySpan<byte> b, Action<int, int, (int Level, bool Charging)?>? plausibleProbe = null)
    {
        (int, bool)? Plausible(ReadOnlySpan<byte> frame, int levelAt, int chargeAt)
        {
            (int, bool)? value = frame.Length <= chargeAt || frame[levelAt] is < 1 or > 100 || frame[chargeAt] > 1 ? null : (frame[levelAt], frame[chargeAt] != 0);
            plausibleProbe?.Invoke(levelAt, chargeAt, value); return value;
        }
        if (b.Length > 0 && b[0] == 4) return Plausible(b, 5, 6);
        if (b.Length > 1 && b[1] == 4) return Plausible(b, 6, 7);
        return null;
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    // A Windows answer is kept; a failed lookup (null) is asked again after
    // HidReportLengthLookup.RetrySeconds instead of being remembered for the life of the app
    // (hidlist _CAPS_RETRY_S; PR #1 review). The retry window is real elapsed time, so it runs on
    // its own monotonic source, not on the injected IClock.
    private HidReportLengths? Caps(byte[] path, CancellationToken token)
    {
        string key = Convert.ToHexString(path); token.ThrowIfCancellationRequested();
        if (caps.TryGetValue(key, out var entry) && (entry.Lengths is not null || capsMonotonic() - entry.FailedAt < HidReportLengthLookup.RetrySeconds))
            return entry.Lengths;
        var value = compx.QueryReportLengths(path, token); token.ThrowIfCancellationRequested();
        caps[key] = (value, value is null ? capsMonotonic() : 0); return value;
    }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = new Dictionary<string, (HidReportLengths?, double)>(caps, StringComparer.Ordinal); var outputBefore = compx.SnapshotCaps();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { caps.Clear(); foreach (var item in before) caps[item.Key] = item.Value; compx.RestoreCaps(outputBefore); throw; }
        finally { gate.Release(); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> ReadAsync(byte[] cmdPath, byte[] repPath, CancellationToken cancellationToken = default, ushort pid = 0) => Guarded(() => Read(cmdPath, repPath, pid, cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        foreach (ushort pid in Pids)
        {
            // areson.py (#687): length_at_least(d, field, LEN) - a length Windows could not tell is not zero.
            var cmd = infos.FirstOrDefault(d => d.ProductId == pid && d.InterfaceNumber == 1 && d.UsagePage == 0xff02 && d.Usage == 2 && (Caps(d.Path, token)?.Feature is not int feature || feature >= 17));
            var rep = infos.FirstOrDefault(d => d.ProductId == pid && d.InterfaceNumber == 1 && d.UsagePage == 0xff01 && d.Usage == 0 && (Caps(d.Path, token)?.Input is not int input || input >= 17));
            if (cmd is null || rep is null) continue;
            var result = await Read(cmd.Path, rep.Path, pid, token).ConfigureAwait(false);
            if (result is not { } got) continue;
            diagnostics.Add($"  -> {got.Level}% charging={got.Charging}");
            return [new($"areson:{pid:x4}", ModelName(pid), got.Level, got.Charging, true, Name, Kind: "mouse", Via: "2.4 GHz receiver")];
        }
        return [];
    }
    private async Task<(int Level, bool Charging)?> Read(byte[] cmdPath, byte[] repPath, ushort pid, CancellationToken token)
    {
        IHidDevice? cmd = null, rep = null;
        try
        {
            token.ThrowIfCancellationRequested(); rep = transport.OpenPath(repPath); token.ThrowIfCancellationRequested();
            cmd = transport.OpenPath(cmdPath); token.ThrowIfCancellationRequested();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (attempt != 0) { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.2), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
                try
                {
                    token.ThrowIfCancellationRequested();
                    try { cmd.SendFeatureReport(BuildRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
                    token.ThrowIfCancellationRequested();
                }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("  feature write: " + e.Message); break; }
                double end = clock.UnixSeconds + 1.8;
                while (clock.UnixSeconds < end)
                {
                    token.ThrowIfCancellationRequested(); var frame = rep.Read(64, 250); token.ThrowIfCancellationRequested(); if (frame.Length == 0) continue;
                    diagnostics.Add("  " + string.Join(" ", frame.Take(16).Select(b => b.ToString("x2"))));
                    if (ParseReply(frame, IsFlexible(pid)) is { } result) return result;
                }
            }
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  error: " + e.Message); }
        finally
        {
            // Source closes command first, then reply, even after partial open.
            if (cmd is not null) try { cmd.Dispose(); } catch (Exception) { }
            if (rep is not null) try { rep.Dispose(); } catch (Exception) { }
        }
        return null;
    }
}
