using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/piao.py (#577); BatteryHub 1.1.1 src/drivers/piao.cpp
// (GPL-3.0-or-later; protocol reference only), from IPI's web driver and hardware
// captures. Feature report 03 <sum> 50 00 00 <cmd> <sub>: only the read-only
// online check 47 00 (wireless 1014 only, also the link poke) and battery query
// 4f 81 are sent. Only 1014/1015/1028/1056 are claimed; other 372E ids have
// their own drivers. Battery byte: bit 7 charging, bits 0..6 percent.
public sealed class PiaoProvider : IDeviceProvider
{
    public const ushort VendorId = 0x372e, Wireless = 0x1014;
    public const byte ReportId = 0x03, LinkCommand = 0x47, BatteryCommand = 0x4f, BatterySub = 0x81;
    public const int ReportLength = 64;
    /// <summary>Shortest Windows feature length the exchange fits in: 03 sum 50 00 00 cmd sub, both
    /// for the request and the shortest reply frame. Longer is accepted.</summary>
    public const int MinFeatureLength = 7;
    public const double AttemptDelaySeconds = .12, AsleepKeepSeconds = 600;   // BatteryHub's grace for this family
    public const string ModelName = "IPI PIAO mouse";
    /// <summary>Python PIDS in insertion order: pid -> wireless.</summary>
    public static IReadOnlyList<(ushort Pid, bool Wireless)> Pids { get; } =
        [(0x1014, true), (0x1015, false), (0x1028, false), (0x1056, false)];
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private Dictionary<ushort, (int Level, bool Charging, double When)> last = [];
    public string Name => "piao";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <param name="monotonicSeconds">Reply deadlines and the asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public PiaoProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] MakeRequest(byte command, byte sub)
    {
        var r = new byte[ReportLength]; r[0] = ReportId; r[2] = 0x50; r[5] = command; r[6] = sub;
        int sum = 0; for (int i = 1; i < r.Length; i++) sum += r[i];
        r[1] = (byte)(sum & 0xff); return r;
    }

    /// <summary>piao._payload: the report without a leading 0x00, or null when it is no reply frame.</summary>
    public static byte[]? Payload(ReadOnlySpan<byte> report)
    {
        var b = report;
        if (b.Length > 1 && b[0] == 0 && b[1] == ReportId) b = b[1..];
        if (b.Length < 7 || b[0] != ReportId || b[2] != 0 || b[4] != 0) return null;
        return b.ToArray();
    }

    /// <summary>The data bytes from a reply to (command, sub), or null.</summary>
    /// <remarks>
    /// Windows hands back only the bytes the mouse sent, not the full 64-byte report: a
    /// receiver and a cable in #659 answered with 12 bytes whose length byte says 11, which
    /// counts from byte 1 rather than from the data. Requiring <c>offset + length</c> bytes
    /// threw those real replies away, so the data is cut to the bytes received; at least one
    /// data byte has to be there.
    /// </remarks>
    public static byte[]? ParseData(ReadOnlySpan<byte> report, byte command, byte sub)
    {
        if (Payload(report) is not { } b) return null;
        int offset = 0;
        if (b[5] == command) offset = 7;
        else if (b[5] == sub || b[5] == (sub & 0x0f) || b[5] == (sub & 0x7f)) offset = 6;
        if (offset == 0) return null;
        int length = Math.Min(b[3], b.Length - offset);
        if (length <= 0) return null;
        return b.AsSpan(offset, length).ToArray();
    }

    public static (int Level, bool Charging)? ParseBattery(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return null;
        int level = data[0] & 0x7f;
        if (level > 100) return null;
        return (level, (data[0] & 0x80) != 0);
    }

    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, ushort pid, CancellationToken token = default)
    {
        return infos.FirstOrDefault(d => d.ProductId == pid && d.UsagePage == 0xff00 && d.Usage == 0x0001
            && BatteryHubHid.Fits(caps, d, HidReportField.Feature, MinFeatureLength, token));
    }

    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = new Dictionary<ushort, (int, bool, double)>(last);
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }

    private async Task<byte[]?> Query(byte[] path, byte command, byte sub, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            BatteryHubHid.SendFeature(device, MakeRequest(command, sub), nativeWriteErrorsAsNegative);
            for (int attempt = 0; attempt < 6; attempt++)
            {
                token.ThrowIfCancellationRequested();
                if (attempt == 3 && command == BatteryCommand)
                {
                    try { BatteryHubHid.SendFeature(device, MakeRequest(LinkCommand, 0x00), nativeWriteErrorsAsNegative); }
                    catch (Exception e) when (BatteryHubHid.IsIo(e)) { }
                }
                await clock.DelayAsync(TimeSpan.FromSeconds(AttemptDelaySeconds), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested(); var reply = device.GetFeatureReport(ReportId, ReportLength); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                diagnostics.Add("  reply: " + VendorHid.Hex(reply, 12));
                if (ParseData(reply, command, sub) is { } data) return data;
            }
            return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => Poll(cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var output = new List<DeviceStatus>();
        foreach (var (pid, wireless) in Pids)
        {
            if (Pick(infos, pid, token) is not { } d) { last.Remove(pid); continue; }
            diagnostics.Add($"[Piao] pid={pid:x4}");
            (int Level, bool Charging)? parsed = null;
            byte[]? link = wireless ? await Query(d.Path, LinkCommand, 0x00, token).ConfigureAwait(false) : [0x01];
            if (link is null || link.Length == 0 || link[0] == 0) diagnostics.Add("  mouse asleep or off");
            else
            {
                var data = await Query(d.Path, BatteryCommand, BatterySub, token).ConfigureAwait(false);
                parsed = data is { Length: > 0 } ? ParseBattery(data) : null;
            }
            token.ThrowIfCancellationRequested();
            string key = $"piao:{pid:x4}";
            if (parsed is { } reading)
            {
                last[pid] = (reading.Level, reading.Charging, monotonic());
                output.Add(new(key, ModelName, reading.Level, reading.Charging, true, "piao", Kind: "mouse"));
                continue;
            }
            if (last.TryGetValue(pid, out var old) && monotonic() - old.When <= AsleepKeepSeconds)
                output.Add(new(key, ModelName, old.Level, false, false, "piao", Kind: "mouse", WakeOnInput: true, ChargingKnown: false, Asleep: true));
            else last.Remove(pid);
        }
        return output;
    }
}
