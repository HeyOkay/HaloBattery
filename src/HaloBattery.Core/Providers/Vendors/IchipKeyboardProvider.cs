using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// I-CHIP 2.4 GHz keyboard receiver 056D:C077 (Yunzii B87, MageGee Light87 and others). Clean-room
// port (protocol reference only, no code copied) of BatteryHub 1.1.4 src/drivers/ichip_keyboard.cpp
// at commit 1f964ae1 (GPL-3.0), whose protocol source is jordan-lee-code/yunzii-applet
// battery_reader.py (confirmed there on a Yunzii B87). BatteryHub did not test it itself; Halo has
// not tested it either.
//   collection  interface 1, FF00:0001, 64-byte input and output reports, no feature report
//   request     0A 05 00 .. 00 (64 bytes, report id 0A)
//   reply       0A 05 .. [14] level 1..100, [15] voltage in 100 mV steps
// The receiver caches the last level the keyboard reported when it connected, so a reading can be
// stale until the keyboard reconnects; there is no charging state and no asleep signal.
public sealed class IchipKeyboardProvider : IDeviceProvider
{
    public const ushort VendorId = 0x056d, ProductId = 0xc077;
    public const int ReportLength = 64, ReplyTimeoutMs = 500, LevelOffset = 14, VoltageOffset = 15;
    public const string Key = "ichip:056d:c077", FallbackName = "I-CHIP wireless keyboard";
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "ichip";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public IchipKeyboardProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] MakeRequest() { var r = new byte[ReportLength]; r[0] = 0x0a; r[1] = 0x05; return r; }

    /// <summary>(level, millivolts) from a battery reply, or null for another or an implausible report.</summary>
    public static (int Level, int Millivolts)? ParseReply(ReadOnlySpan<byte> r) =>
        r.Length > VoltageOffset && r[0] == 0x0a && r[1] == 0x05 && r[LevelOffset] is >= 1 and <= 100 ? (r[LevelOffset], r[VoltageOffset] * 100) : null;

    /// <summary>The receiver's product string, unless it only names the receiver.</summary>
    public static string DisplayName(string? product)
    {
        string name = (product ?? "").Trim();
        return name.Length == 0 || name.Contains("receiver", StringComparison.OrdinalIgnoreCase) ? FallbackName : name;
    }

    public bool IsBatteryCollection(HidDeviceInfo d, CancellationToken token = default) =>
        d.VendorId == VendorId && d.ProductId == ProductId && d.InterfaceNumber == 1 && d.UsagePage == 0xff00 && d.Usage == 0x0001
        && BatteryHubHid.Fits(caps, d, HidReportField.Output, ReportLength, token)
        && BatteryHubHid.Fits(caps, d, HidReportField.Input, VoltageOffset + 1, token);

    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        finally { gate.Release(); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);

    private (int Level, int Millivolts)? Query(byte[] path, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            if (BatteryHubHid.Write(device, MakeRequest(), nativeWriteErrorsAsNegative) < 0) { diagnostics.Add("  write refused"); return null; }
            double deadline = monotonic() + ReplyTimeoutMs / 1000.0;
            for (int reads = 0; reads < 32; reads++)
            {
                int left = (int)Math.Ceiling((deadline - monotonic()) * 1000);
                if (left <= 0) break;
                token.ThrowIfCancellationRequested(); var reply = device.Read(ReportLength, left); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                if (ParseReply(reply) is { } parsed) { diagnostics.Add($"  -> {parsed.Level}% {parsed.Millivolts} mV"); return parsed; }
                diagnostics.Add("  other report: " + VendorHid.Hex(reply, 16));
            }
            diagnostics.Add("  no battery reply");
            return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        foreach (var d in infos)
        {
            if (!IsBatteryCollection(d, token)) continue;
            diagnostics.Add($"[I-CHIP] {ProductId:x4} iface={d.InterfaceNumber}");
            if (Query(d.Path, token) is not { } reading) continue;
            return [new(Key, DisplayName(d.Product), reading.Level, false, true, Name, Kind: "keyboard", Via: "2.4 GHz receiver", ChargingKnown: false)];
        }
        return [];
    }
}
