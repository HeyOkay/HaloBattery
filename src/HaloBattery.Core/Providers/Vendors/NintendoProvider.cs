using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Source: providers/nintendo.py, SDL SDL_hidapi_switch.c and dekuNukem's
// Nintendo_Switch_Reverse_Engineering notes (docs/protocols.md, Nintendo).
// Only report 01 / subcommand 02 device-info, 49 bytes, neutral 00 01 40 40
// rumble per motor. NEVER send a USB handshake or an input-mode switch.
public sealed class NintendoProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, ((int Level, bool Charging, string Text) Reading, double At)> last = [];
    private readonly HashSet<string> failing = [];
    private int counter;
    public string Name => "nintendo";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public static bool IsBluetooth(byte[] path) => VendorHid.IsBluetooth(path);
    public static string Grade(int level) => level switch { 100 => "full", 75 => "medium", 50 => "low", 25 => "critical", 0 => "empty", _ => throw new ArgumentOutOfRangeException(nameof(level)) };
    public static (int Level, bool Charging, string Text)? ParseBattery(int value)
    {
        var raw = (value & 0xe0) >> 4;
        if (raw > 8) return null;
        var level = raw * 100 / 8;
        var charging = (value & 0x10) != 0;
        return (level, charging, $"about {level}% ({Grade(level)})" + (charging ? ", charging" : ""));
    }
    public static byte[] SubcommandPacket(int counter, int subcommand)
    {
        var packet = new byte[49];
        byte[] prefix = [1, (byte)(counter & 15), 0, 1, 0x40, 0x40, 0, 1, 0x40, 0x40, checked((byte)subcommand)];
        prefix.CopyTo(packet, 0);
        return packet;
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(0x057e); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            var now = clock.UnixSeconds;
            List<DeviceStatus> output = [];
            foreach (var info in infos)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = info.ProductId switch { 0x2006 => "Nintendo Joy-Con (L)", 0x2007 => "Nintendo Joy-Con (R)", 0x2009 => "Nintendo Switch Pro Controller", _ => "" };
                if (name.Length == 0) continue;
                if (!IsBluetooth(info.Path)) { diagnostics.Add($"[Nintendo] {name} pid={info.ProductId:x4}: USB, not read (it charges on the cable)"); continue; }
                var key = $"switch:{info.ProductId:x4}:{info.SerialNumber ?? ""}";
                diagnostics.Add($"[Nintendo] {name} pid={info.ProductId:x4} Bluetooth usage={info.UsagePage:x4}:{info.Usage:x4}");
                var reading = await ReadAsync(info.Path, cancellationToken).ConfigureAwait(false);
                if (reading is { } valid)
                {
                    failing.Remove(key);
                    last[key] = (valid, now);
                    output.Add(new(key, name, valid.Level, valid.Charging, Source: Name, Approx: valid.Text, Kind: "gamepad", Via: "bluetooth", UiMessage: "state.approx_grade",
                        UiParams: new Dictionary<string, object?> { ["level"] = valid.Level, ["grade"] = Grade(valid.Level), ["charging"] = valid.Charging }));
                }
                else
                {
                    failing.Add(key);
                    if (last.TryGetValue(key, out var previous) && now - previous.At < 300)
                    {
                        output.Add(new(key, name, previous.Reading.Level, Online: false, Source: Name, Approx: previous.Reading.Text.Split(',')[0] + " (last known value)", Kind: "gamepad", Via: "bluetooth", UiMessage: "state.approx_grade",
                            UiParams: new Dictionary<string, object?> { ["level"] = previous.Reading.Level, ["grade"] = Grade(previous.Reading.Level), ["last_known"] = true }));
                    }
                }
            }
            return output;
        }
        finally { pollGate.Release(); }
    }
    public async Task<(int Level, bool Charging, string Text)?> ReadAsync(byte[] path, CancellationToken cancellationToken = default)
    {
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    open: " + error.Message); return null; }
        try
        {
            VendorHid.NonBlocking(device, diagnostics);
            var start = clock.UnixSeconds;
            List<double> sent = [];
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var now = clock.UnixSeconds;
                if (sent.Count == 0 && now - start >= .1 || sent.Count == 1 && now - sent[0] >= .3)
                {
                    var packet = SubcommandPacket(counter, 2);
                    counter = (counter + 1) & 15;
                    try
                    {
                        if (device.Write(packet) < 0) { diagnostics.Add("    write failed"); return null; }
                    }
                    catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    write: " + error.Message); return null; }
                    diagnostics.Add("    sent subcommand 0x02 (request device info)");
                    sent.Add(now);
                }
                if (sent.Count > 0 && now - sent[0] >= .6) { diagnostics.Add("    no report with the battery"); return null; }
                byte[] data;
                try { data = device.Read(64, 0); }
                catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    read: " + error.Message); return null; }
                if (data.Length == 0) { await clock.DelayAsync(TimeSpan.FromMilliseconds(5), cancellationToken).ConfigureAwait(false); continue; }
                if (data[0] is not (0x21 or 0x30 or 0x31) || data.Length < 3) continue;
                diagnostics.Add($"    report 0x{data[0]:x2}{(sent.Count == 0 ? " (no write)" : "")}: {VendorHid.Hex(data, 16)}");
                var reading = ParseBattery(data[2]);
                if (reading is null) diagnostics.Add($"    battery byte 0x{data[2]:x2}: level not defined, ignored");
                return reading;
            }
        }
        finally { VendorHid.Close(device, diagnostics); }
    }
}
