using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Exact port of providers/logitech_g435_rtk.py (issue #443). All report bytes
// below come from that file's ENTER/EXIT/REMOTE_ON/REMOTE_OFF/BATTERY constants,
// hardware-verified against https://github.com/fr0styJS/g435-lightspeed-battery.
// Only the Realtek 046d:0acb, page ffc0 supports this PA bridge. Bootloader
// mutes audio: the 900-second completed-session floor and both finally blocks
// are essential. Never apply this protocol to the Holtek 0adf receiver.
public sealed class LogitechG435RtkProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    // Python uses time.monotonic for both the audio-disruption floor and read
    // deadline. The host's ordinary SystemClock is wall time; replace that
    // production clock locally, while preserving explicit deterministic clocks.
    private readonly IClock clock = clock is null or SystemClock ? new G435MonotonicClock() : clock;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private int? level;
    private bool online;
    private double? when;
    private byte[]? path;
    public const ushort VendorId = 0x046d, ProductId = 0x0acb, VendorPage = 0xffc0;
    public const double PollFloorSeconds = 900;
    public string Name => "logitech_g435_rtk";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    private static readonly byte[] Enter = Frame([6, 1, 3]);
    private static readonly byte[] Exit = Frame([6, 8, 3]);
    private static readonly byte[] RemoteOn = Frame([6, 4, 3, 0, 7, 0x50, 0x41, 0x0e, 0, 2, 0xe1, 1]);
    private static readonly byte[] RemoteOff = Frame([6, 4, 3, 0, 7, 0x50, 0x41, 0x0e, 0, 2, 0xe1, 0]);
    private static readonly byte[] Battery = Frame([6, 4, 3, 0, 7, 0x50, 0x41, 6, 0, 1, 0, 0x31]);
    private static readonly (int Voltage, int Percent)[] Curve = [(4200, 100), (4100, 90), (4000, 80), (3900, 65), (3800, 50), (3750, 40), (3700, 30), (3650, 20), (3600, 10), (3500, 5), (3300, 0)];

    private static byte[] Frame(byte[] body) { var result = new byte[64]; body.CopyTo(result, 0); return result; }
    public static HidDeviceInfo? Pick(IEnumerable<HidDeviceInfo> infos) => infos.FirstOrDefault(info => info.UsagePage == VendorPage);
    public static int VoltsToPercent(int millivolts)
    {
        if (millivolts >= Curve[0].Voltage) return 100;
        for (var index = 1; index < Curve.Length; index++)
        {
            var (low, lowPercent) = Curve[index];
            var (high, highPercent) = Curve[index - 1];
            if (millivolts >= low) return (int)Math.Round(lowPercent + (highPercent - lowPercent) * (millivolts - low) / (double)(high - low), MidpointRounding.ToEven);
        }
        return 0;
    }
    public static int? ParseMillivolts(ReadOnlySpan<byte> frame)
    {
        // Search the first marker, matching bytes.find even if that marker is
        // truncated/invalid; a later marker must not rescue a bad first reply.
        var index = frame.IndexOf((ReadOnlySpan<byte>)[6, 0x80, 0]);
        if (index < 0 || frame.Length < index + 5) return null;
        var value = frame[index + 3] | frame[index + 4] << 8;
        return value is >= 3000 and <= 4300 ? value : null;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            var mine = infos.Where(info => info.ProductId == ProductId).ToArray();
            if (mine.Length == 0) { Forget(); return []; }
            var info = Pick(mine);
            if (info is null) return [];
            if (path is not null && !path.AsSpan().SequenceEqual(info.Path)) Forget();
            path = info.Path.ToArray();
            diagnostics.Add($"[G435] pid={ProductId:x4} 'Logitech G435 LIGHTSPEED' iface={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4}");
            var now = clock.UnixSeconds;
            if (when is { } previous && now - previous < PollFloorSeconds)
            {
                diagnostics.Add($"  cached ({(int)(now - previous)} s ago)");
                return [Status()];
            }
            var (started, millivolts) = await ReadAsync(info, cancellationToken).ConfigureAwait(false);
            if (!started)
            {
                diagnostics.Add("  no bootloader session; retrying on the next poll");
                return [Status()];
            }
            online = millivolts is not null;
            if (millivolts is { } voltage)
            {
                level = VoltsToPercent(voltage);
                diagnostics.Add($"  {voltage} mV -> about {level}%");
            }
            when = clock.UnixSeconds;
            return [Status()];
        }
        finally { pollGate.Release(); }
    }
    private void Forget() { level = null; online = false; when = null; path = null; }
    private DeviceStatus Status() => new("logitech:0acb", "Logitech G435 LIGHTSPEED", level, false, online, "logitech", level is null ? "" : $"about {level}%", "headset", ChargingKnown: false);

    public async Task<(bool Started, int? Millivolts)> ReadAsync(HidDeviceInfo info, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IHidDevice device;
        try { device = transport.OpenPath(info.Path); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  open: " + error.Message); return (false, null); }
        var started = false;
        try
        {
            if (!Send(device, Enter)) return (false, null);
            started = true;
            await clock.DelayAsync(TimeSpan.FromSeconds(.25), cancellationToken).ConfigureAwait(false);
            Get(device); // Drain the enter acknowledgement, never parse it as battery.
            try
            {
                Send(device, RemoteOn);
                await clock.DelayAsync(TimeSpan.FromSeconds(.12), cancellationToken).ConfigureAwait(false);
                Send(device, Battery);
                var deadline = clock.UnixSeconds + 1;
                while (clock.UnixSeconds < deadline)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (ParseMillivolts(Get(device)) is { } voltage) return (true, voltage);
                    await clock.DelayAsync(TimeSpan.FromSeconds(.05), cancellationToken).ConfigureAwait(false);
                }
                diagnostics.Add("  no battery reply");
                return (true, null);
            }
            finally { Send(device, RemoteOff); }
        }
        finally
        {
            // Cleanup deliberately ignores cancellation: restore USB audio even
            // if a cancellable delay or read failed. Retry EXIT once, as Python.
            if (started && !Send(device, Exit)) Send(device, Exit);
            try { device.Dispose(); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  close: " + error.Message); }
        }
    }
    private bool Send(IHidDevice device, byte[] frame)
    {
        try
        {
            var sent = device.SendFeatureReport(frame);
            if (sent >= 0) return true; // Python accepts every nonnegative return.
            diagnostics.Add($"  feature write refused ({sent})");
        }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  write: " + error.Message); }
        return false;
    }
    private byte[] Get(IHidDevice device)
    {
        try { return device.GetFeatureReport(6, 64); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  read: " + error.Message); return []; }
    }
}

internal sealed class G435MonotonicClock : IClock
{
    public double UnixSeconds => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}
