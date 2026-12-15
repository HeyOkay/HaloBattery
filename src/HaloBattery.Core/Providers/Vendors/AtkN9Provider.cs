using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/atk_n9.py (#604): ATK N9 Pro serial battery reader (373b:11cb receiver).
// Source: ibroxiim/atk-n9-mac at d95a2d36f673456d7cada9aa2db102d2b01064e6,
// tools/diagnose.py lines 36-78 (run, status and battery) and native/native_host.py
// lines 68-82 (9600 baud, 8N1). Only category 0 GETs 4 and 3 are sent; no EQ,
// microphone, firmware or configuration writes. N9 Pro is untested in that source.
// Windows uses the original 64-byte command, without the macOS CDC workaround.
//
// The same serial exchange (9600 8N1, category 0 GETs 4 and 3) also reads the N9 Pro on its
// USB cable (373b:11ca) and the first-generation N9 Ultra on its receiver (373b:1204) or cable
// (373b:1203): clean-room port of BatteryHub src/drivers/atk_serial.cpp @ 1f964ae1 (GPL-3.0;
// protocol reference only), which takes the ids and serial settings from ATK HUB's "n9-pro"
// model. BatteryHub lists the N9 Ultra receiver as hardware-tested; the cables are untested.
// Those models live in a second registry instance (ExtraModels) so the N9 Pro receiver reader
// keeps its recorded behaviour; the Ultra reports its level in 10 % steps.
//
// Cable and receiver plugged in together: both answer, and the exchange (GETs 4 and 3) carries no
// headset serial or other identity, so nothing ties the two ports to one headset. The only ids are
// the COM port name and the USB serial string of the port's own device (the receiver's or the
// cable's, not the headset's). Halo does not merge them: each port keeps its own icon, and the
// ported ids put their product id in the key so a receiver and a cable reporting the same USB
// serial string (a fixed vendor string, say) can't collide into one key that flips between them.
public sealed record AtkN9Model(ushort Pid, string Name, string Via);

public sealed class AtkN9Provider : IDeviceProvider, IRefreshIntervalProvider
{
    public const ushort VendorId = 0x373b, ProductId = 0x11cb;
    public const ushort ProCableProductId = 0x11ca, UltraProductId = 0x1204, UltraCableProductId = 0x1203;
    /// <summary>The N9 Pro receiver, as recorded (no connection label).</summary>
    public static IReadOnlyList<AtkN9Model> ProReceiverModels { get; } = [new(ProductId, "ATK N9 Pro", "")];
    /// <summary>BatteryHub atk_serial.cpp's other three ids.</summary>
    public static IReadOnlyList<AtkN9Model> ExtraModels { get; } =
    [
        new(ProCableProductId, "ATK N9 Pro", "USB cable"),
        new(UltraProductId, "ATK N9 Ultra", "2.4 GHz receiver"),
        new(UltraCableProductId, "ATK N9 Ultra", "USB cable"),
    ];
    /// <summary>Every serial id either instance may open (the transport rechecks it before opening).</summary>
    public static bool IsSerialProduct(ushort? vid, ushort? pid) =>
        vid == VendorId && pid is ProductId or ProCableProductId or UltraProductId or UltraCableProductId;
    public const int FrameSize = 64, BaudRate = 9600, ReadTimeoutMilliseconds = 100, WriteTimeoutMilliseconds = 500;
    public const double ReplyTimeoutSeconds = 1.0;
    /// <summary>Power cycling the headset leaves the USB receiver present, so hotplug cannot
    /// wake the ordinary battery polling interval: re-read every five seconds instead.</summary>
    public const double Refresh = 5.0;
    public const string ModelName = "ATK N9 Pro";
    private readonly IAtkN9SerialTransport serial;
    private readonly IReadOnlyList<AtkN9Model> models;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "atk_n9";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public double? RefreshInterval { get; private set; }
    /// <param name="monotonicSeconds">The reply deadline's clock (default: a stopwatch, or the injected test clock).</param>
    /// <param name="models">The serial ids this instance reads (default: the N9 Pro receiver).</param>
    public AtkN9Provider(IAtkN9SerialTransport? serial = null, IClock? clock = null, Func<double>? monotonicSeconds = null,
        IReadOnlyList<AtkN9Model>? models = null)
    {
        this.serial = serial ?? new AtkN9SerialTransport(); monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock);
        this.models = models ?? ProReceiverModels;
    }

    public static byte[] MakeRequest(int command)
    {
        if (command is not (3 or 4)) throw new ArgumentOutOfRangeException(nameof(command), "Only battery and link queries are supported");
        var frame = new byte[FrameSize]; frame[0] = 2; frame[2] = (byte)command; return frame;
    }
    // parse_reply: a complete, matching GET reply; the value is the second payload byte.
    private static int? Value(ReadOnlySpan<byte> frame, int command) =>
        frame.Length == FrameSize && frame[0] is >= 4 and <= 63 && frame[1] == 0 && frame[2] == command ? frame[4] : null;
    /// <summary>Command 4: 1 = the headset is linked, 0 = it is off; anything else is no reply.</summary>
    public static bool? ParseLink(ReadOnlySpan<byte> frame) => Value(frame, 4) switch { 0 => false, 1 => true, _ => null };
    /// <summary>Command 3: bits 0-6 the percentage (0..100), bit 7 charging.</summary>
    public static (int Level, bool Charging)? ParsePower(ReadOnlySpan<byte> frame) =>
        Value(frame, 3) is int value && (value & 0x7f) <= 100 ? (value & 0x7f, (value & 0x80) != 0) : null;

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return Poll(cancellationToken); }
        finally { gate.Release(); }
    }

    /// <summary>_query: one GET, then 64-byte frames (assembled across reads) until a matching
    /// reply or the one-second deadline. Returns the matching frame, or null.</summary>
    public byte[]? Query(IAtkN9SerialConnection port, int command, CancellationToken token = default)
    {
        port.ResetInputBuffer();
        var request = MakeRequest(command);
        if (port.Write(request) != request.Length) { diagnostics.Add("  incomplete serial write"); return null; }
        var buffer = new List<byte>(FrameSize);
        double deadline = monotonic() + ReplyTimeoutSeconds;
        while (monotonic() < deadline)
        {
            token.ThrowIfCancellationRequested();
            buffer.AddRange(port.Read(FrameSize - buffer.Count));
            if (buffer.Count < FrameSize) continue;
            byte[] frame = buffer.ToArray(); buffer.Clear();
            diagnostics.Add($"  command {command}: {Hex(frame, 12)}");
            if (command == 4 ? ParseLink(frame) is not null : ParsePower(frame) is not null) return frame;
        }
        diagnostics.Add($"  no matching reply to command {command}");
        return null;
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); RefreshInterval = null; token.ThrowIfCancellationRequested();
        if (!serial.Available) { diagnostics.Add("[ATK N9] serial transport is unavailable"); return []; }
        IReadOnlyList<AtkN9SerialPort> ports;
        try { ports = serial.Ports(); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add($"[ATK N9] enumeration: {e.Message}"); return []; }
        var output = new List<DeviceStatus>();
        foreach (var info in ports)
        {
            token.ThrowIfCancellationRequested();
            if (info.Vid != VendorId || models.FirstOrDefault(m => m.Pid == info.Pid) is not { } model) continue;
            RefreshInterval = Refresh;
            diagnostics.Add($"[{model.Name}] {VendorId:x4}:{model.Pid:x4} {info.Device}");
            try
            {
                using var port = serial.Open(info.Device, BaudRate, ReadTimeoutMilliseconds, WriteTimeoutMilliseconds);
                var link = Query(port, 4, token);
                if (link is null || ParseLink(link) is not bool connected) continue;
                string id = string.IsNullOrEmpty(info.SerialNumber) ? info.Device : info.SerialNumber;
                // The N9 Pro receiver keeps its recorded key; the ported ids add their product id
                // (no headset identity to merge cable and receiver on, see the header).
                string key = model.Pid == ProductId ? "atk_n9:" + id : $"atk_n9:{model.Pid:x4}:{id}";
                if (!connected)
                {
                    // The recorded N9 Pro receiver reader lists a greyed entry; the ported models
                    // show nothing while the receiver says the headset is off.
                    if (model.Pid == ProductId) output.Add(new(key, ModelName, null, false, false, Name, Kind: "headset", ChargingKnown: false));
                    continue;
                }
                if (Query(port, 3, token) is { } power && ParsePower(power) is { } reading)
                    output.Add(new(key, model.Name, reading.Level, reading.Charging, true, Name, Kind: "headset", Via: model.Via));
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
            { diagnostics.Add($"  serial: {e.Message}"); }
        }
        return output;
    }
    private static string Hex(byte[] data, int limit) => string.Join(" ", data.Take(limit).Select(b => b.ToString("x2")));
}
