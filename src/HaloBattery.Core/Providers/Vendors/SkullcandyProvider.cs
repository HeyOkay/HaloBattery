using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/skullcandy.py; patalbansishashank/Headroom bin/headroom_race.py87a9892,
// Skull-HQ issue104 capture: headsetrecipient80/op0CD6/role00, no settings.
public sealed class SkullcandyProvider : IDeviceProvider
{
    public const ushort VendorId = 0x34f0;
    public static IReadOnlyDictionary<ushort, string> Known { get; } = new Dictionary<ushort, string> { [0x3210] = "Skullcandy PLYR", [0x5310] = "Skullcandy Crusher PLYR 720" };
    public static byte[] Ask => Convert.FromHexString("060780055A0300D60C00");
    public static byte[] PaddedAsk => Ask.Concat(new byte[52]).ToArray();
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly ISkullcandySessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "skullcandy";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public SkullcandyProvider(IHidTransport transport, IClock? clock = null, ISkullcandySessionFactory? sessions = null, Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); this.sessions = sessions ?? NativeSkullcandySessionFactory.FromTransport(transport);
        monotonic = monotonicSeconds ?? (clock is null or SystemClock ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency : () => clock.UnixSeconds);
    }
    public static int? BatteryPercent(ReadOnlySpan<byte> report)
    {
        if (report.Length < 9) return null;
        if (report[0] == 7) { if (report[2] != 0x80 || 3 + report[1] > report.Length) return null; report = report.Slice(3, report[1]); }
        else if (report[0] != 5) return null;
        int i = 0;
        while (i + 6 <= report.Length)
        {
            if (report[i] != 5) { i++; continue; }
            int type = report[i + 1], length = report[i + 2] | report[i + 3] << 8;
            if (length < 2 || i + 4 + length > report.Length) break;
            int opcode = report[i + 4] | report[i + 5] << 8;
            var payload = report.Slice(i + 6, length - 2);
            if (type == 0x5d && opcode == 0x0cd6 && payload.Length >= 3 && payload[0] == 0 && payload[1] == 0 && payload[2] <= 100) return payload[2];
            i += 4 + length;
        }
        int k = report.IndexOf(new byte[] { 5, 0x5d, 5, 0, 0xd6, 0xc });
        return k >= 0 && report.Length >= k + 9 && report[k + 6] == 0 && report[k + 7] == 0 && report[k + 8] <= 100 ? report[k + 8] : null;
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    { await gate.WaitAsync(token).ConfigureAwait(false); try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; } finally { gate.Release(); } }
    public Task<int?> ReadAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Read(path, cancellationToken), cancellationToken);
    private async Task<int?> Read(byte[] path, CancellationToken token)
    {
        ISkullcandySession? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); token.ThrowIfCancellationRequested(); } catch (Exception e) when (IsIo(e)) { diagnostics.Add("    open: " + e.Message); return null; }
            byte[]? before = null;
            try { token.ThrowIfCancellationRequested(); before = dev.GetInputReport(7, 62); token.ThrowIfCancellationRequested(); } catch (Exception e) when (IsIo(e) || e is NotSupportedException) { }
            bool interrupt = dev.CanRead;
            if (interrupt)
            {
                double deadline = monotonic() + .3; bool quiet = false;
                for (int i = 0; i < 16; i++)
                {
                    byte[] old;
                    try { token.ThrowIfCancellationRequested(); old = dev.Read(62, 1); token.ThrowIfCancellationRequested(); } catch (Exception e) when (IsIo(e)) { interrupt = false; break; }
                    if (old.Length == 0) { quiet = true; break; } if (monotonic() >= deadline) break;
                }
                if (interrupt && !quiet) { diagnostics.Add("    input backlog did not drain; battery query deferred"); return null; }
            }
            int sent;
            try { token.ThrowIfCancellationRequested(); sent = dev.Write(PaddedAsk); token.ThrowIfCancellationRequested(); } catch (Exception e) when (IsIo(e)) { diagnostics.Add("    write: " + e.Message); return null; }
            if (sent != 62) { diagnostics.Add($"    write returned {sent} of 62 bytes"); return null; }
            int skipped = 0;
            for (int i = 0; i < 12; i++)
            {
                token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(60), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                if (interrupt)
                {
                    try { var incoming = dev.Read(62, 1); token.ThrowIfCancellationRequested(); if (BatteryPercent(incoming) is int level) { diagnostics.Add($"    -> {level}% (fresh interrupt report)"); return level; } }
                    catch (Exception e) when (IsIo(e)) { interrupt = false; }
                }
                if (before is null) continue;
                byte[] report;
                try { token.ThrowIfCancellationRequested(); report = dev.GetInputReport(7, 62); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e) || e is NotSupportedException) { before = null; continue; }
                if (report.AsSpan().SequenceEqual(before)) { skipped++; continue; }
                if (BatteryPercent(report) is int changed) { diagnostics.Add($"    -> {changed}% (changed input snapshot)"); return changed; }
            }
            if (skipped > 0) diagnostics.Add($"    ({skipped} unchanged snapshot(s) refused as stale)"); diagnostics.Add("    no battery indication (headset off or asleep?)"); return null;
        }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>();
        foreach (var d in infos)
        {
            if (!Known.TryGetValue(d.ProductId, out string? name) || d.UsagePage != 0xff13) continue;
            diagnostics.Add($"[Skullcandy] {name} pid={d.ProductId:x4} usage={d.UsagePage:x4}:{d.Usage:x4}"); int? level = await Read(d.Path, token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            result.Add(new($"skullcandy:{d.ProductId:x4}", name, level, false, true, Name, Kind: "headset"));
        }
        return result;
    }
}
