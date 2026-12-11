using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/fractal.py / test_device_wdbm_fractal.py.
// Named source: Fractal Adjust Pro WebHID GET_DEVICE_STATE (02,type,21) only.
public sealed class FractalProvider : IDeviceProvider
{
    public const ushort VendorId = 0x36bc, DonglePid = 1, CablePid = 0x2001;
    public static IReadOnlyList<ushort> Pids { get; } = new ushort[] { DonglePid, CablePid };
    public const string DeviceKey = "fractal:scape", DeviceName = "Fractal Scape";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "fractal";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public FractalProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    public static byte[]? ParseState(ReadOnlySpan<byte> r, int deviceType) => r.Length >= 24 && r[0] == 2 && r[1] == deviceType && r[2] == 0x21 ? r.ToArray() : null;
    /// <summary>fractal.py _too_short (158408f1, #656): true only when Windows REPORTED a length
    /// below <paramref name="minimum"/>. A missing (null) length is unknown, not zero; a reported 0
    /// is known (hidlist.report_length: Windows says the collection has no such report), so it is
    /// too short, as hidlist.length_at_least treats it.</summary>
    public static bool TooShort(int? length, int minimum) => length is { } known && known < minimum;
    public static byte[] MakeRequest(int deviceType, int outputLength = 64)
    { var r = new byte[Math.Max(3, outputLength)]; r[0] = 2; r[1] = checked((byte)deviceType); r[2] = 0x21; return r; }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    { await gate.WaitAsync(token).ConfigureAwait(false); try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; } finally { gate.Release(); } }
    private bool Send(IHidDevice dev, int deviceType, int outputLength, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); try { dev.Write(MakeRequest(deviceType, outputLength)); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
        token.ThrowIfCancellationRequested(); return true;
    }
    public Task<bool> SendAsync(IHidDevice dev, int deviceType, int outputLength, CancellationToken cancellationToken = default) => Guarded(() => Task.FromResult(Send(dev, deviceType, outputLength, cancellationToken)), cancellationToken);
    private byte[]? Wait(IHidDevice dev, int deviceType, CancellationToken token)
    {
        double end = clock.UnixSeconds + 1;
        while (clock.UnixSeconds < end)
        {
            token.ThrowIfCancellationRequested(); var r = dev.Read(64, 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
            diagnostics.Add("  " + string.Join(" ", r.Take(24).Select(b => b.ToString("x2"))));
            if (ParseState(r, deviceType) is { } parsed) return parsed;
        }
        return null;
    }
    public Task<byte[]?> WaitAsync(IHidDevice dev, int deviceType, CancellationToken cancellationToken = default) => Guarded(() => Task.FromResult(Wait(dev, deviceType, cancellationToken)), cancellationToken);
    public Task<(int Level, bool Charging)?> ReadAsync(HidDeviceInfo d, bool cable, int outputLength = 64, CancellationToken cancellationToken = default) => Guarded(() => Task.FromResult(Read(d.Path, cable, outputLength, cancellationToken)), cancellationToken);
    private (int Level, bool Charging)? Read(byte[] path, bool cable, int outputLength, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            if (!cable)
            {
                Send(dev, 0x11, outputLength, token); var dongle = Wait(dev, 0x11, token);
                if (dongle is null || dongle[4] != 1) { diagnostics.Add("  dongle says the headset is not linked"); return null; }
            }
            Send(dev, 0xf1, outputLength, token); var r = Wait(dev, 0xf1, token); if (r is null) return null;
            if (r[15] > 100) { diagnostics.Add($"  level out of range: {r[15]}"); return null; }
            return (r[15], r[23] == 1);
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Task.FromResult(Poll(cancellationToken)), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); bool eligible = false;
        var seen = infos.Where(d => Pids.Contains(d.ProductId)).ToArray();
        foreach (var d in infos)
        {
            if (!Pids.Contains(d.ProductId) || d.UsagePage != 0xff00 || d.Usage != 1) continue;
            HidReportLengths? lengths;
            try { token.ThrowIfCancellationRequested(); lengths = caps.Get(d.Path); token.ThrowIfCancellationRequested(); } catch (Exception e) when (e is not OperationCanceledException) { lengths = null; }
            // Python 158408f1 (#656): an unknown (null) length is not zero; only a REPORTED short one (0 included) skips
            token.ThrowIfCancellationRequested(); if (TooShort(lengths?.Output, 4) || TooShort(lengths?.Input, 24)) continue;
            eligible = true; bool cable = d.ProductId == CablePid; var got = Read(d.Path, cable, lengths is { Output: > 0 } known ? known.Output : 64, token); token.ThrowIfCancellationRequested();
            if (got is not { } reading) continue;
            diagnostics.Add($"  -> {reading.Level}% charging={reading.Charging}");
            return [new(DeviceKey, DeviceName, reading.Level, reading.Charging, true, Name, Kind: "headset", Via: cable ? "USB cable" : "2.4 GHz dongle")];
        }
        if (!eligible)
        {
            // say why, instead of a silent empty poll
            if (seen.Length != 0)
                diagnostics.Add($"[Fractal] {VendorId:x4} present but no usable ff00:0001 collection: " + string.Join(", ", seen.Select(d => $"{d.ProductId:x4} if={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}")));
            return [];
        }
        diagnostics.Add("  no answer (headset off or out of range)"); return [new(DeviceKey, DeviceName, Online: false, Source: Name, Kind: "headset")];
    }
}
