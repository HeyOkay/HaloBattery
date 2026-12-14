using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Source: providers/eightbitdo.py and SDL SDL_hidapi_8bitdo.c, enhanced input
// report byte 14. Deliberately NEVER request feature 0x06 (issues #101/#96).
public sealed class EightBitDoProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "8bitdo";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public const string NotSwitched = "level shown only while Steam or a game uses the controller";
    public const string DInputWait = "controller is on; no status report with a level arrived";
    private static readonly IReadOnlyDictionary<int, string> Known = new Dictionary<int, string>
    {
        [0x6000] = "8BitDo SF30 Pro", [0x6100] = "8BitDo SF30 Pro",
        [0x6001] = "8BitDo SN30 Pro", [0x6101] = "8BitDo SN30 Pro",
        [0x6003] = "8BitDo Pro 2", [0x6006] = "8BitDo Pro 2",
        [0x6009] = "8BitDo Pro 3", [0x6012] = "8BitDo Ultimate 2"
    };
    // More D-input ids from BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) at
    // 1f964ae1, src/drivers/eightbitdo.cpp (kModels entries without the feature-06 switch, read by
    // PollDInputGamepad): the gamepad collection's input report 01 or 04 carries byte 14 (bits 0-6
    // percent, bit 7 charging) as SDL's layout. Clean-room port, protocol reference only; listened
    // to, never written. Only a group with a gamepad collection (0001:0004/0005) is read, so the
    // Retro 87 keyboard receiver that shares 202E is left alone. BatteryHub's own test covers 3106
    // (34-byte report 01); the others are untested there, and Halo has tested none of them. A null
    // name means the USB product string, as BatteryHub names 3106.
    private static readonly IReadOnlyDictionary<int, string?> BatteryHubDInput = new Dictionary<int, string?>
    {
        [0x202F] = "8BitDo Ultimate 3-mode", [0x202E] = "8BitDo Ultimate 3-mode",
        [0x301B] = "8BitDo Ultimate 2C Wireless", [0x301A] = "8BitDo Ultimate 2C Wireless", [0x310A] = "8BitDo Ultimate 2C Wireless",
        [0x3012] = "8BitDo Ultimate 2.4G", [0x3013] = "8BitDo Ultimate 2.4G",
        [0x6007] = "8BitDo Ultimate Bluetooth",
        [0x3106] = null
    };
    public static bool IsBatteryHubDInput(int pid) => BatteryHubDInput.ContainsKey(pid);
    public static string BatteryHubName(int pid, string? product)
    {
        if (BatteryHubDInput.GetValueOrDefault(pid) is { } name) return name;
        string text = (product ?? "").Trim();
        if (text.Length == 0) return "8BitDo controller";
        return text.StartsWith("8BitDo", StringComparison.OrdinalIgnoreCase) ? text : "8BitDo " + text;
    }

    // #758: a receiver in XInput mode (the Ultimate 2C's 310A) shows Windows' own gamepad collection
    // ("&IG_" in its path, made by Microsoft). Reading it makes XInput drop the pad (#461), so the
    // BatteryHub ids never listen on it; the XInput provider reads those pads instead.
    public static bool IsXInputFacing(HidDeviceInfo info) =>
        System.Text.Encoding.ASCII.GetString(info.Path).Contains("&ig_", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(info.Manufacturer?.Trim(), "Microsoft", StringComparison.OrdinalIgnoreCase);

    public static bool IsBluetooth(byte[] path) => VendorHid.IsBluetooth(path);
    public static int GamepadFirst(HidDeviceInfo info) => info.UsagePage == 1 && info.Usage is 4 or 5 ? 0 : 1;
    public static byte EnhancedReport(int pid, bool bluetooth) => pid switch { 0x6009 => 4, 0x6012 => 1, _ => bluetooth ? (byte)1 : (byte)4 };
    public static (int Level, bool Charging)? ParseBattery(int value)
    {
        var level = value & 0x7f;
        return level is > 0 and <= 100 ? (level, (value & 0x80) != 0) : null;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(0x2dc8); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            List<DeviceStatus> output = [];
            foreach (var group in infos.Where(info => Known.ContainsKey(info.ProductId) || IsBatteryHubDInput(info.ProductId)).GroupBy(info => (info.ProductId, Serial: info.SerialNumber ?? "", Bluetooth: IsBluetooth(info.Path))))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (pid, serial, bluetooth) = group.Key;
                bool ported = !Known.ContainsKey(pid);
                var collections = ported ? group.Where(info => GamepadFirst(info) == 0 && !IsXInputFacing(info)).ToArray() : group.OrderBy(GamepadFirst).ToArray();
                if (collections.Length == 0) continue;   // a BatteryHub id without a gamepad collection (e.g. a keyboard receiver)
                string name = ported ? BatteryHubName(pid, collections[0].Product) : Known[pid];
                diagnostics.Add($"[8BitDo] {name} pid={pid:x4} {(bluetooth ? "Bluetooth" : "USB")} interfaces={group.Count()} (listen only, the controller is never switched)");
                (int Level, bool Charging)? reading = null;
                var end = clock.UnixSeconds + 1;
                foreach (var info in collections)
                {
                    diagnostics.Add($"  iface={info.InterfaceNumber} usage={info.UsagePage:x4}:{info.Usage:x4}");
                    var left = end - clock.UnixSeconds;
                    if (left <= 0) { diagnostics.Add("  out of time for this controller"); break; }
                    reading = await ReadAsync(info.Path, EnhancedReport(pid, bluetooth), Math.Min(.4, left), cancellationToken, eitherReport: ported).ConfigureAwait(false);
                    if (reading is not null) break;
                }
                if (reading is { } valid) diagnostics.Add($"  -> {valid.Level}%{(valid.Charging ? " charging" : "")}");
                bool waits = pid == 0x6012 || ported;   // these send the level without a mode switch
                output.Add(new($"8bitdo:{pid:x4}:{serial}", name, reading?.Level, reading?.Charging ?? false, Source: Name,
                    Approx: reading is null ? waits ? DInputWait : NotSwitched : "", Kind: "gamepad", Via: bluetooth ? "bluetooth" : "",
                    UiMessage: reading is null ? waits ? "state.pending" : "state.8bitdo_basic" : ""));
            }
            return output;
        }
        finally { pollGate.Release(); }
    }

    /// <param name="eitherReport">BatteryHub's D-input read accepts report 01 or 04 (used for its ids only).</param>
    public async Task<(int Level, bool Charging)?> ReadAsync(byte[] path, byte reportId, double window, CancellationToken cancellationToken = default, bool eitherReport = false)
    {
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    open: " + error.Message); return null; }
        try
        {
            VendorHid.NonBlocking(device, diagnostics);
            var seen = new Dictionary<byte, byte[]>();
            var deadline = clock.UnixSeconds + window;
            var count = 0;
            while (clock.UnixSeconds < deadline && count < 16)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] data;
                try { data = device.Read(64, 0); }
                catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    read: " + error.Message); break; }
                if (data.Length == 0) { await clock.DelayAsync(TimeSpan.FromMilliseconds(5), cancellationToken).ConfigureAwait(false); continue; }
                seen.TryAdd(data[0], data);
                count++;
                if ((data[0] == reportId || (eitherReport && data[0] is 1 or 4)) && data.Length > 14 && ParseBattery(data[14]) is { } reading)
                {
                    diagnostics.Add($"    report 0x{data[0]:x2} len={data.Length}: {VendorHid.Hex(data, 32)}");
                    return reading;
                }
            }
            if (seen.Count == 0) diagnostics.Add(FormattableString.Invariant($"    nothing received in {window:F1} s: ordinary mode (not switched by Steam or a game), see #101"));
            foreach (var data in seen.Values) diagnostics.Add($"    report 0x{data[0]:x2} len={data.Length}, no level in byte 14: {VendorHid.Hex(data, 32)}");
            return null;
        }
        finally { VendorHid.Close(device, diagnostics); }
    }
}

internal static class VendorHid
{
    public static string Text(byte[] path) => Encoding.ASCII.GetString(path.Where(value => value < 128).ToArray());
    public static bool IsBluetooth(byte[] path)
    {
        var text = Text(path);
        return text.Contains("vid&", StringComparison.OrdinalIgnoreCase) || text.Contains("{00001124-0000-1000-8000-00805f9b34fb}", StringComparison.OrdinalIgnoreCase);
    }
    public static string Hex(byte[] data, int maximum) => string.Join(" ", data.Take(maximum).Select(value => value.ToString("x2")));
    public static bool IsIo(Exception error) => error is IOException or ArgumentException;
    public static void NonBlocking(IHidDevice device, List<string> diagnostics)
    {
        try { device.SetNonBlocking(true); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("    nonblocking unavailable: " + error.Message); }
    }
    public static void Close(IHidDevice device, List<string> diagnostics)
    {
        try { device.Dispose(); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("    close: " + error.Message); }
    }
}
