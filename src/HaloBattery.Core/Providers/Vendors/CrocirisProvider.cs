using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/crociris.py (#576); BatteryHub 1.1.1 src/drivers/crociris.cpp
// (GPL-3.0-or-later; protocol reference only), decoded from the vendor's WebHID
// driver. Only the read-only status request 00 AA 12 00 00 is written to the 8K
// receiver 36f9:aa20 (ff0a:0001). A zero level while the mouse sleeps is refused.
public sealed class CrocirisProvider : IDeviceProvider
{
    public const ushort VendorId = 0x36f9, ProductId = 0xaa20;
    public const int ReportLength = 65, ReadTimeoutMs = 100;
    /// <summary>Shortest Windows report lengths the exchange fits in (the reply up to its level byte,
    /// the request 00 AA 12 00 00). Longer is accepted.</summary>
    public const int MinInputLength = 6, MinOutputLength = 5;
    public const byte RequestHeader = 0xaa, ReplyHeader = 0x55, StatusCommand = 0x12;
    public const double DeadlineSeconds = 1.0, AsleepKeepSeconds = 300;
    public const string Key = "crociris:x7", FallbackName = "CROCIRIS X7";
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, bool Charging, double When, string Name)? last;
    public string Name => "crociris";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <param name="monotonicSeconds">Reply deadlines and the asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public CrocirisProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] MakeRequest() { var r = new byte[ReportLength]; r[1] = RequestHeader; r[2] = StatusCommand; return r; }

    /// <summary>(percent, charging) from the status reply, or null when it is not one.</summary>
    public static (int Level, bool Charging)? ParseReply(ReadOnlySpan<byte> report)
    {
        var b = report;
        if (b.Length > 1 && b[0] == 0 && b[1] == ReplyHeader) b = b[1..];
        if (b.Length < 6 || b[0] != ReplyHeader || b[1] != StatusCommand) return null;
        int length = b[2];
        if (length < 2 || b.Length < 4 + length) return null;
        if (b[4] is not (0 or 1) || b[5] is < 1 or > 100) return null;
        return (b[5], b[4] == 1);
    }

    public static string DisplayName(string? product)
    {
        string name = (product ?? "").Trim();
        return name.Length != 0 && !name.ToLowerInvariant().Contains("receiver", StringComparison.Ordinal) ? name : FallbackName;
    }

    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token = default)
    {
        return infos.FirstOrDefault(d => d.ProductId == ProductId && d.UsagePage == 0xff0a && d.Usage == 0x0001
            && BatteryHubHid.Fits(caps, d, HidReportField.Input, MinInputLength, token)
            && BatteryHubHid.Fits(caps, d, HidReportField.Output, MinOutputLength, token));
    }

    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }

    private (int Level, bool Charging)? Query(byte[] path, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (device.Read(ReportLength, 30).Length == 0) break; }
            token.ThrowIfCancellationRequested(); BatteryHubHid.Write(device, MakeRequest(), nativeWriteErrorsAsNegative);
            double deadline = monotonic() + DeadlineSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); var reply = device.Read(ReportLength, ReadTimeoutMs); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                diagnostics.Add("  reply: " + VendorHid.Hex(reply, 12));
                if (ParseReply(reply) is { } parsed) return parsed;
            }
            diagnostics.Add("  no status reply");
            return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => Poll(cancellationToken), cancellationToken);

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        if (Pick(infos, token) is not { } d) { last = null; return []; }
        diagnostics.Add($"[CROCIRIS] pid={ProductId:x4} iface={d.InterfaceNumber} product={d.Product}");
        if (Query(d.Path, token) is { } parsed)
        {
            token.ThrowIfCancellationRequested();
            string name = DisplayName(d.Product);
            last = (parsed.Level, parsed.Charging, monotonic(), name);
            return [new(Key, name, parsed.Level, parsed.Charging, true, "crociris", Kind: "mouse")];
        }
        if (last is { } old && monotonic() - old.When <= AsleepKeepSeconds)
            return [new(Key, old.Name, old.Level, false, false, "crociris", Kind: "mouse", WakeOnInput: true, ChargingKnown: false, Asleep: true)];
        last = null;
        return [];
    }
}
