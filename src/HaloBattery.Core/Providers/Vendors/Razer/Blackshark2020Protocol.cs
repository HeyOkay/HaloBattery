using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Razer;

// providers/blackshark2020.py: OpenRazer issue #1280 Synapse capture and
// Modzeleczek/RazerNariBatteryLevel. State/voltage/level semantics are from
// direct Windows HID reads of 1532:0528 documented in that Python source.
public class Blackshark2020Protocol(IHidTransport transport, IClock? clock = null)
{
    private readonly IClock clock = clock is null or SystemClock ? new RazerMonotonicClock() : clock;
    public const ushort ProductId = 0x0528, CableProductId = 0x052e;
    private static readonly byte[] Prefix = [0xff, 0x0f, 5, 0xfe, 0x12, 4, 0x1f, 8, 5];
    private static readonly byte[] StalePrefix = [0xff, 1, 0, 0xfe, 0x12, 4, 0x1f, 8, 5];
    public static byte[] Request()
    {
        var frame = new byte[64]; new byte[] { 0xff, 0x0a, 0, 0xfd, 4, 0x12, 0xf1, 2, 5 }.CopyTo(frame, 0); return frame;
    }
    public static bool IsCandidate(HidDeviceInfo info) => info.UsagePage == 0xff00 && info.Usage == 1;
    public static (int State, int Millivolts, int RawLevel)? ParseReply(ReadOnlySpan<byte> data) =>
        data.Length == 64 && data.StartsWith(Prefix) ? (data[11], data[12] << 8 | data[13], data[14]) : null;
    // Battery Hub 2.1.2, drivers/table.js LI_ION and exchange.js fromVoltage.
    private static readonly (int Mv, int Percent)[] BarracudaCurve =
        [(3320, 0), (3500, 8), (3600, 20), (3700, 35), (3800, 55), (3900, 70), (4000, 85), (4150, 100)];
    private static int EstimateBarracuda(int mv)
    {
        if (mv <= BarracudaCurve[0].Mv) return 0;
        for (int i = 1; i < BarracudaCurve.Length; i++)
        {
            var (top, high) = BarracudaCurve[i];
            if (mv > top) continue;
            var (bottom, low) = BarracudaCurve[i - 1];
            int span = top - bottom;
            return low + ((mv - bottom) * (high - low) + span / 2) / span;
        }
        return 100;
    }
    public virtual Task<(string State, int? Level, bool? Charging)> ReadBatteryAsync(byte[] path, List<string> diagnostics, CancellationToken token = default)
        => ReadFeatureAsync(path, diagnostics, token, false);
    internal Task<(string State, int? Level, bool? Charging)> ReadBarracudaAsync(byte[] path, List<string> diagnostics, CancellationToken token)
        => ReadFeatureAsync(path, diagnostics, token, true);
    private async Task<(string State, int? Level, bool? Charging)> ReadFeatureAsync(byte[] path, List<string> diagnostics, CancellationToken token, bool barracuda)
    {
        IHidDevice? device = null;
        try
        {
            token.ThrowIfCancellationRequested();
            device = transport.OpenPath(path);
            var written = device.SendFeatureReport(Request());
            if (written != 64) { diagnostics.Add($"    [2020] short feature write: {written}"); return ("fail", null, false); }
            var deadline = clock.UnixSeconds + .5;
            while (true)
            {
                await clock.DelayAsync(TimeSpan.FromSeconds(.1), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var data = device.GetFeatureReport(0xff, 64);
                diagnostics.Add("    [2020] feature ff: " + Convert.ToHexString(data.AsSpan(0, Math.Min(data.Length, 16))).ToLowerInvariant());
                if (ParseReply(data) is { } parsed)
                {
                    var (state, voltage, raw) = parsed;
                    diagnostics.Add($"    [2020] power={state:x2} voltage={voltage}mV byte14={raw:x2}");
                    if (voltage == 0) return ("offline", null, false);
                    bool? charging = state == 9 ? true : state is 1 or 2 or 3 or 6 ? false : null;
                    if (charging is null) diagnostics.Add($"    [2020] unknown power state: {state:x2}; keeping fresh reading, charging unknown");
                    if (barracuda)
                    {
                        if (voltage is < 2500 or > 4500) return ("fail", null, null);
                        // The cell voltage reads higher on the charger, so, like the 0528 path below, no
                        // estimate is shown while charging (#882 review).
                        if (charging == true) { diagnostics.Add("    [0536] level hidden: voltage reads high while charging"); return ("ok", null, true); }
                        int estimate = state == 6 ? 100 : EstimateBarracuda(voltage);
                        diagnostics.Add($"    [0536] voltage estimate={estimate}%");
                        return ("ok", estimate, charging);
                    }
                    int? level = raw <= 100 ? raw : null;
                    diagnostics.Add($"    [2020] device-reported level={level?.ToString() ?? "None"}");
                    if (charging == true) { diagnostics.Add("    [2020] level hidden: unreliable during charging"); level = null; }
                    return ("ok", level, charging);
                }
                if (clock.UnixSeconds >= deadline)
                {
                    if (data.Length == 64 && data.AsSpan().StartsWith(StalePrefix)) { diagnostics.Add("    [2020] no fresh headset reply (off / out of range)"); return ("offline", null, false); }
                    diagnostics.Add("    [2020] no valid battery reply"); return ("fail", null, false);
                }
            }
        }
        catch (Exception error) when (error is IOException or ArgumentException) { diagnostics.Add("    [2020] HID: " + error.Message); return ("fail", null, false); }
        finally { try { device?.Dispose(); } catch (IOException) { } }
    }
}
