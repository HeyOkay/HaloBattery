using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/areson.py and test_device_wdbm_areson.py: Redragon
// Areson/CompX GetPower, report8 feature on FF02:2, report9 input on FF01:0.
// ONLY25A7:FA07/FA08. FA7B/FA7C are the separate Fantech protocol/scale.
public sealed class AresonProvider : IDeviceProvider
{
    public const ushort VendorId = 0x25a7;
    public static IReadOnlyList<ushort> Pids { get; } = new ushort[] { 0xfa07, 0xfa08 };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly CompXProtocol compx;
    private readonly Dictionary<string, HidReportLengths?> caps = new(StringComparer.Ordinal);
    private readonly List<string> diagnostics = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    public string Name => "areson";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AresonProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); compx = new(caps); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public IReadOnlyDictionary<string, HidReportLengths?> SnapshotCaps() => new Dictionary<string, HidReportLengths?>(caps, StringComparer.Ordinal);
    public static byte[] BuildRequest() => CompXProtocol.MakeRequest();
    public static (int Level, bool Charging)? ParseReply(ReadOnlySpan<byte> r)
    {
        if (r.Length < 17 || r[0] != 9 || r[1] != 4 || r[2] != 0 || r[6] > 10 || r[16] != CompXProtocol.Checksum(r[..16])) return null;
        return (r[6] * 10, r[7] != 0);
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private HidReportLengths? Caps(byte[] path, CancellationToken token)
    { string key = Convert.ToHexString(path); token.ThrowIfCancellationRequested(); if (!caps.TryGetValue(key, out var value)) { value = compx.QueryReportLengths(path, token); token.ThrowIfCancellationRequested(); caps[key] = value; } return value; }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotCaps(); var outputBefore = compx.SnapshotCaps();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { caps.Clear(); foreach (var item in before) caps[item.Key] = item.Value; compx.RestoreCaps(outputBefore); throw; }
        finally { gate.Release(); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> ReadAsync(byte[] cmdPath, byte[] repPath, CancellationToken cancellationToken = default) => Guarded(() => Read(cmdPath, repPath, cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        foreach (ushort pid in Pids)
        {
            var cmd = infos.FirstOrDefault(d => d.ProductId == pid && d.InterfaceNumber == 1 && d.UsagePage == 0xff02 && d.Usage == 2 && (Caps(d.Path, token)?.Feature ?? 0) >= 17);
            var rep = infos.FirstOrDefault(d => d.ProductId == pid && d.InterfaceNumber == 1 && d.UsagePage == 0xff01 && d.Usage == 0 && (Caps(d.Path, token)?.Input ?? 0) >= 17);
            if (cmd is null || rep is null) continue;
            var result = await Read(cmd.Path, rep.Path, token).ConfigureAwait(false);
            if (result is not { } got) continue;
            diagnostics.Add($"  -> {got.Level}% charging={got.Charging}");
            return [new($"areson:{pid:x4}", "Redragon wireless mouse", got.Level, got.Charging, true, Name, Kind: "mouse", Via: "2.4 GHz receiver")];
        }
        return [];
    }
    private async Task<(int Level, bool Charging)?> Read(byte[] cmdPath, byte[] repPath, CancellationToken token)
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
                    if (ParseReply(frame) is { } result) return result;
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
