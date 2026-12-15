using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// 8BitDo Retro 87 Mechanical Keyboard X on its 2.4 GHz receiver 2DC8:202E ("8BitDo Retro 87 Adapter
// X") or USB cable 2DC8:2028 ("8BitDo Retro 87 Keyboard X"). Clean-room port (protocol reference
// only, no code copied) of BatteryHub 1.1.4 src/drivers/eightbitdo.cpp (keyboard part) and
// docs/8bitdo_retro87.md at commit 1f964ae1 (GPL-3.0); BatteryHub took the requests from a USB
// capture of 8BitDo Ultimate Software V2 and tested both ids on hardware. Halo has not tested it.
// The receiver id is also the 8BitDo Ultimate 3-mode controller's, so a product is only read when it
// has a keyboard collection (0001:0006) and no gamepad/joystick collection.
//   collection  FFA0:0001, 64-byte input and output reports
//   request     81 04 0B  -> 02 04 03 0B .. [10] = 1 while the keyboard is linked to the receiver
//   request     81 04 0A  -> 02 04 03 0A .. [10] = battery percent
//   02 04 C0 = "not available" (keyboard on its cable); 02 04 03 09 .. pushes are ignored.
// The cable powers the keyboard, so it is shown charging (full at 100). Both share one key.
// A silent keyboard keeps its last level greyed as asleep, tied to the collection it was read from: a
// successful enumeration without that path (receiver or cable gone, or another one in its place) drops
// it, so a cable level is not carried over to the receiver.
public sealed class EightBitDoRetro87Provider : IDeviceProvider
{
    public const ushort VendorId = 0x2dc8, ReceiverPid = 0x202e, CablePid = 0x2028;
    public const int ReportLength = 64, ReplyTimeoutMs = 300;
    public const double AsleepKeepSeconds = 1800;
    public const string Key = "8bitdo:retro87", ModelName = "8BitDo Retro 87 Keyboard";
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When, byte[] Path)? last;
    public string Name => "8bitdo";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public EightBitDoRetro87Provider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] MakeRequest(byte command) { var r = new byte[ReportLength]; r[0] = 0x81; r[1] = 0x04; r[2] = command; return r; }

    public enum Answer { Silent, NotAvailable, Value }

    /// <summary>Classifies one input report for <paramref name="command"/>; value = byte 10.</summary>
    public static (Answer Kind, int Value)? Classify(ReadOnlySpan<byte> r, byte command)
    {
        if (r.Length < 3 || r[0] != 0x02 || r[1] != 0x04) return null;
        if (r[2] == 0xc0) return (Answer.NotAvailable, 0);
        return r.Length >= 11 && r[2] == 0x03 && r[3] == command ? (Answer.Value, r[10]) : null;
    }

    /// <summary>A keyboard product: a keyboard collection and no gamepad or joystick collection.</summary>
    public static bool IsKeyboardProduct(IReadOnlyList<HidDeviceInfo> product) =>
        product.Any(d => d.UsagePage == 0x0001 && d.Usage == 0x0006) && !product.Any(d => d.UsagePage == 0x0001 && d.Usage is 0x0004 or 0x0005);

    private bool IsVendorCollection(HidDeviceInfo d, CancellationToken token) =>
        d.UsagePage == 0xffa0 && d.Usage == 0x0001
        && BatteryHubHid.Fits(caps, d, HidReportField.Output, ReportLength, token) && BatteryHubHid.Fits(caps, d, HidReportField.Input, 11, token);

    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; }
        finally { gate.Release(); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);

    private (Answer Kind, int Value) Ask(IHidDevice device, byte command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (BatteryHubHid.Write(device, MakeRequest(command), nativeWriteErrorsAsNegative) < 0) return (Answer.Silent, 0);
        double deadline = monotonic() + ReplyTimeoutMs / 1000.0;
        for (int reads = 0; reads < 32; reads++)
        {
            int left = (int)Math.Ceiling((deadline - monotonic()) * 1000);
            if (left <= 0) break;
            token.ThrowIfCancellationRequested(); var reply = device.Read(ReportLength, left); token.ThrowIfCancellationRequested();
            if (reply.Length != 0 && Classify(reply, command) is { } answer) return answer;
        }
        return (Answer.Silent, 0);
    }

    // Level 0..100, or -1 = the receiver says the keyboard is not linked, or null = no answer.
    private int? Query(byte[] path, bool cable, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            if (!cable)
            {
                var link = Ask(device, 0x0b, token);
                diagnostics.Add($"  link: {link.Kind} {link.Value}");
                if (link.Kind == Answer.NotAvailable || link is { Kind: Answer.Value, Value: 0 }) return -1;
            }
            var level = Ask(device, 0x0a, token);
            diagnostics.Add($"  level: {level.Kind} {level.Value}");
            return level.Kind == Answer.Value && level.Value <= 100 ? level.Value : null;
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
        if (last is { } held && !infos.Any(d => d.ProductId is CablePid or ReceiverPid && held.Path.AsSpan().SequenceEqual(d.Path)))
        {
            last = null; diagnostics.Add("[8BitDo Retro 87] the collection of the held level is gone or moved: dropped");
        }
        bool present = false, unlinked = false;
        foreach (ushort pid in new[] { CablePid, ReceiverPid })
        {
            var product = infos.Where(d => d.VendorId == VendorId && d.ProductId == pid).ToArray();
            if (product.Length == 0 || !IsKeyboardProduct(product)) continue;
            bool cable = pid == CablePid;
            foreach (var d in product)
            {
                if (!IsVendorCollection(d, token)) continue;
                present = true; diagnostics.Add($"[8BitDo Retro 87] {pid:x4} iface={d.InterfaceNumber}");
                int? level = Query(d.Path, cable, token); token.ThrowIfCancellationRequested();
                if (level == -1) { unlinked = true; break; }
                if (level is not { } value) continue;
                last = (value, monotonic(), d.Path.ToArray());
                return [new(Key, ModelName, value, cable, true, Name, Kind: "keyboard", Via: cable ? "USB cable" : "2.4 GHz receiver", Full: cable && value == 100)];
            }
        }
        // Receiver says not linked: the keyboard is off or on a cable this PC does not see.
        if (!present || unlinked) { last = null; return []; }
        if (last is { } old && monotonic() - old.When <= AsleepKeepSeconds)
            return [new(Key, ModelName, old.Level, false, false, Name, Kind: "keyboard", Via: "2.4 GHz receiver", WakeOnInput: true, ChargingKnown: false, Asleep: true)];
        last = null;
        return [];
    }
}
