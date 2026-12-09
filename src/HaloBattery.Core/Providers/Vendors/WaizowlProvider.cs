using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Port of providers/waizowl.py (#613): Waizowl OGM mice on their 8K 2.4 GHz
// receiver (1915:0728, "OGM 8K") and the OGM Pro V2 on its USB cable (1915:07A2).
// Protocol from Waizowl's own web driver, Waizowl Hub (https://owlnest.waizowl.com/,
// bundle assets/js/index-BRQYaWvg.js): receiver module productId 1832, reportId 0,
// Validate {usage: 1, usagePage: 0xFF0A}, DRIVER_NOTIFY_CMD [65, 0, 129, 1] and
// DRIVER_NOTIFY_DONGLE_STATUS [1, 0, 129, 1]; cable module productId 1954 with
// DRIVER_NOTIFY_CMD [1, 0, 129, 1]. Every command goes through the hub's getCheckSum:
// zero-pad to 63 bytes, then byte 63 = (0xA1 - sum) & 0xFF, sent on report id 0.
// Replies are routed by their first byte and byte 3 only; no checksum is checked
// (a hardware 29 % reply broke the request rule). The receiver has no charging flag;
// the cable reply says 100 % while charging, so its level is never shown.
// Only the FF0A:0001 collection is written to, and only with these read requests.
public sealed class WaizowlProvider : IDeviceProvider
{
    public const ushort VendorId = 0x1915, Receiver = 0x0728, Wired = 0x07A2;
    public const string Key = "waizowl:0728"; // one icon per mouse: the cabled OGM Pro V2 sits on the 8K receiver
    public const ushort UsagePage = 0xFF0A, Usage = 0x0001;
    public const byte ReportId = 0x00;
    public const int FrameLength = 64, ChecksumBase = 0xA1, Attempts = 2, ReadTimeoutMs = 50;
    public const double ReplyWaitSeconds = 0.25;
    public static readonly byte[] CmdNotify = [0x41, 0x00, 0x81, 0x01];
    public static readonly byte[] CmdDongle = [0x01, 0x00, 0x81, 0x01];
    public static readonly byte[] CmdWiredNotify = [0x01, 0x00, 0x81, 0x01]; // the wired module's DRIVER_NOTIFY_CMD
    public static readonly IReadOnlyDictionary<ushort, string> Products = new Dictionary<ushort, string>
    {
        [Receiver] = "Waizowl OGM 8K",
        [Wired] = "Waizowl OGM Pro V2",
    };

    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private int? last;

    public WaizowlProvider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock();
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public string Name => "waizowl";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <summary>The hub's getCheckSum: zero-pad to 63 bytes, then (0xA1 - sum) &amp; 0xFF.</summary>
    public static byte[] MakeFrame(ReadOnlySpan<byte> command)
    {
        var frame = new byte[FrameLength];
        command.CopyTo(frame);
        int sum = 0;
        for (int index = 0; index < FrameLength - 1; index++) sum += frame[index];
        frame[FrameLength - 1] = (byte)((ChecksumBase - sum) & 0xFF);
        return frame;
    }

    // A full 64-byte reply, or null. No checksum check: see the header comment.
    private static bool Valid(ReadOnlySpan<byte> reply) => reply.Length >= FrameLength;

    /// <summary>Battery level from a DRIVER_NOTIFY_DATA reply, or null.</summary>
    public static int? ParseNotify(ReadOnlySpan<byte> reply)
    {
        if (!Valid(reply) || reply[0] != 0x41 || reply[3] is not (1 or 3)) return null;
        return reply[6] > 100 ? null : reply[6];
    }

    /// <summary>Battery level from the cabled mouse's DRIVER_NOTIFY_DATA reply, or null.</summary>
    public static int? ParseWiredNotify(ReadOnlySpan<byte> reply)
    {
        if (!Valid(reply) || reply[0] != 0x01 || reply[3] is not (1 or 3)) return null;
        return reply[6] > 100 ? null : reply[6];
    }

    /// <summary>True when the receiver says the mouse is awake, false asleep, null if not this reply.</summary>
    public static bool? ParseDongle(ReadOnlySpan<byte> reply)
    {
        if (!Valid(reply) || reply[0] != 0x01 || reply[3] != 0x01) return null;
        return ((reply[4] >> 3) & 1) != 0;
    }

    private delegate T? Parser<T>(ReadOnlySpan<byte> reply) where T : struct;

    private T? Ask<T>(IHidDevice device, byte[] command, Parser<T> parse, CancellationToken token) where T : struct
    {
        var frame = MakeFrame(command);
        var packet = new byte[FrameLength + 1];
        packet[0] = ReportId; frame.CopyTo(packet, 1);
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            int sent;
            try { sent = device.Write(packet); }
            catch (IOException) when (nativeWriteErrorsAsNegative) { sent = -1; }
            catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    write: " + error.Message); return null; }
            // the backends report the padded length of the collection's output report
            if (sent < FrameLength + 1)
            {
                // a refused write must not pick up an unrelated reply still queued
                diagnostics.Add($"    write refused/short ({sent})");
                return null;
            }
            double deadline = clock.UnixSeconds + ReplyWaitSeconds;
            while (clock.UnixSeconds < deadline)
            {
                token.ThrowIfCancellationRequested();
                byte[] reply;
                try { reply = device.Read(FrameLength + 1, ReadTimeoutMs); }
                catch (Exception error) when (VendorHid.IsIo(error)) { return null; }
                if (reply.Length == 0) continue;
                if (parse(reply) is { } got)
                {
                    diagnostics.Add($"    answer 0x{command[0]:x2} (attempt {attempt + 1}): {VendorHid.Hex(reply, 10)}");
                    return got;
                }
            }
        }
        return null;
    }

    private IHidDevice? Open(byte[] path)
    {
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    open: " + error.Message); return null; }
        try { device.SetNonBlocking(true); } catch (Exception error) when (error is not OperationCanceledException) { }
        return device;
    }

    private static void Close(IHidDevice device)
    {
        try { device.Dispose(); } catch (Exception error) when (error is not OperationCanceledException) { }
    }

    // (awake, level) for one receiver; level null when the mouse did not answer.
    private (bool? Awake, int? Level) Read(byte[] path, CancellationToken token)
    {
        if (Open(path) is not { } device) return (null, null);
        try
        {
            var awake = Ask<bool>(device, CmdDongle, ParseDongle, token);
            if (awake == false) return (false, null);
            return (awake, Ask<int>(device, CmdNotify, ParseNotify, token));
        }
        finally { Close(device); }
    }

    private int? ReadWired(byte[] path, CancellationToken token)
    {
        if (Open(path) is not { } device) return null;
        try { return Ask<int>(device, CmdWiredNotify, ParseWiredNotify, token); }
        finally { Close(device); }
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return Poll(cancellationToken); }
        finally { pollGate.Release(); }
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear();
        token.ThrowIfCancellationRequested();
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception error) when (error is not OperationCanceledException) { return []; }

        var paths = new Dictionary<ushort, HidDeviceInfo>();
        foreach (var info in infos)
        {
            if (info.VendorId != VendorId || !Products.ContainsKey(info.ProductId)) continue;
            if (info.UsagePage != UsagePage || info.Usage != Usage) continue;
            paths.TryAdd(info.ProductId, info);
        }
        if (paths.Count == 0) return [];

        // on the cable first: the mouse answers there even while the receiver says asleep
        if (paths.TryGetValue(Wired, out var cable))
        {
            diagnostics.Add($"[Waizowl] cable pid={Wired:x4} iface={cable.InterfaceNumber}");
            if (ReadWired(cable.Path, token) is { } reported)
            {
                // the cable reply says 100 % while charging, whatever the cell holds (at 29 %
                // before plugging in it said 100, and back on the receiver it read 35), so
                // the level from the cable is never shown or remembered
                var before = last;
                diagnostics.Add($"  -> {Key}: cable, charging (cable reports {reported}%, last receiver level {(before is null ? "None" : before.ToString())})");
                if (before is { } level)
                    return [new(Key, Products[Wired], level, true, true, "waizowl", $"charging (about {level}% before it was plugged in)", "mouse",
                        UiMessage: "state.charging_was", UiParams: new Dictionary<string, object?> { ["level"] = level })];
                return [new(Key, Products[Wired], null, true, true, "waizowl", "charging (level not reported while charging)", "mouse",
                    UiMessage: "state.charging_level_unknown")];
            }
            diagnostics.Add("    no answer on the cable");
        }

        string name;
        if (paths.TryGetValue(Receiver, out var receiver))
        {
            name = Products[Receiver];
            diagnostics.Add($"[Waizowl] pid={Receiver:x4} iface={receiver.InterfaceNumber}");
            var (awake, level) = Read(receiver.Path, token);
            if (level is { } value)
            {
                last = value;
                diagnostics.Add($"  -> {Key}: {value}%");
                // the receiver exchange has no charging flag: unknown, not "not charging"
                return [new(Key, name, value, false, true, "waizowl", Kind: "mouse", WakeOnInput: true, ChargingKnown: false)];
            }
            diagnostics.Add(awake != true ? "    no level (mouse asleep or off)" : "    awake but no level answer");
        }
        else name = Products[Wired];
        // greyed last level (or an empty icon) until the mouse answers again. Python also
        // marks asleep=True when the receiver said the mouse sleeps (#569); DeviceStatus
        // carries no asleep field in this tree, so that flag is set by the #569 port.
        return [new(Key, name, last, false, false, "waizowl", Kind: "mouse", WakeOnInput: true, ChargingKnown: false)];
    }
}
