using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// The 248A:5B2F 2.4 GHz receiver and the 248A:5B2E USB cable (#792): the Delux M800 Pro, the
// original Ninjutso Sora (an M800 Pro based mouse whose receiver names itself in the HID product
// string) and, per the #792 reporter, the Machenike M7 Pro on the same receiver.
// Protocol facts from BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) at commit
// 2c90c5c0b35dce82df7c3b0258453d1f63767e13, src/drivers/misc_mice.cpp, PollDeluxM800 (added in
// 004d97c6, the Sora name in f55a13e3). Clean-room: protocol reference only, no code or comments
// taken from it. Read-only: the one status request below is the only report ever sent, as a
// feature report on the FF00:0001 collection (33-byte feature report, no input or output report);
// nothing is written to or read from any other collection. 248A is shared with other vendors'
// receivers (AJAZZ cable, Darmoshark Telink, Niceboy, Machenike L7), so only 5B2F/5B2E are claimed.
public sealed class DeluxM800Provider : IDeviceProvider
{
    public const ushort VendorId = 0x248a, Receiver = 0x5b2f, Cable = 0x5b2e;
    public const ushort UsagePage = 0xff00, Usage = 0x0001;
    public const byte ReportId = 0x0c;
    /// <summary>Shortest Windows feature length the exchange is sent on, and the shortest reply the
    /// reader accepts (up to the state byte at [19]).</summary>
    public const int MinFeatureLength = 33, MinReplyLength = 20;
    public const double SettleSeconds = 0.02, AsleepKeepSeconds = 300;
    /// <summary>One icon for the receiver and its cable: the cable reading wins while it answers.</summary>
    public const string Key = "delux_m800:5b2f";
    public const string DeluxName = "Delux M800 Pro", SoraName = "Ninjutso Sora", MachenikeM7ProName = "Machenike M7 Pro";
    /// <summary>The receiver ships with more than one mouse, so an unknown code gets a name that claims no brand.</summary>
    public const string NeutralName = "Wireless mouse (248A:5B2F receiver)";
    /// <summary>M802 per BatteryHub; M263 is the code the #792 reporter's Machenike M7 Pro sends.</summary>
    public const string DeluxModelCode = "M802", MachenikeM7ProModelCode = "M263";

    /// <summary>The decoded status reply. Link is byte [6] (zero while the receiver has no mouse
    /// linked, or on its first answer after a pause), State is [19]: 0 discharging, 1 charging, 2 full.</summary>
    public readonly record struct Status(string Model, byte Sensor, byte Link, int Percent, byte State)
    {
        public bool Connected => Link != 0 || Percent > 0;
    }

    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private byte sequence;
    private (int Level, string Name, string Via, double When)? last;
    public string Name => "delux_m800";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <param name="monotonicSeconds">The asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public DeluxM800Provider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock);
        this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    /// <summary>The status query: zero-filled to the collection's feature length, 0C 01 20 00 then the
    /// sequence number, which the receiver wants to grow with every request.</summary>
    public static byte[] MakeRequest(byte seq, int length = MinFeatureLength)
    {
        var request = new byte[Math.Max(length, MinFeatureLength)];
        request[0] = ReportId; request[1] = 0x01; request[2] = 0x20; request[4] = seq;
        return request;
    }

    /// <summary>True for a status reply frame: report 0C echoing 20 at [2], long enough for [19].</summary>
    public static bool IsStatusFrame(ReadOnlySpan<byte> reply) =>
        reply.Length >= MinReplyLength && reply[0] == ReportId && reply[2] == 0x20;

    /// <summary>The fields of a status reply, or null for another frame or a percentage above 100.</summary>
    public static Status? Decode(ReadOnlySpan<byte> reply)
    {
        if (!IsStatusFrame(reply) || reply[18] > 100) return null;
        Span<char> model = stackalloc char[4];
        for (int i = 0; i < 4; i++) { byte b = reply[8 + i]; model[i] = b is >= 0x20 and < 0x7f ? (char)b : '.'; }
        return new(new string(model).Trim(), reply[15], reply[6], reply[18], reply[19]);
    }

    /// <summary>The icon name: a product string naming the Sora wins (it is an M800 Pro inside), then
    /// a known model code, else the neutral receiver name.</summary>
    public static string ModelName(string model, params string?[] products)
    {
        foreach (var product in products)
            if (product is not null && product.Contains("sora", StringComparison.OrdinalIgnoreCase)) return SoraName;
        return model switch
        {
            DeluxModelCode => DeluxName,
            MachenikeM7ProModelCode => MachenikeM7ProName,
            _ => NeutralName,
        };
    }

    private int? FeatureLength(HidDeviceInfo d) =>
        caps is null ? null : HidReportLengthLookup.For(caps).ReportLength(d.Path, HidReportField.Feature);

    /// <summary>The status collections of one id: FF00:0001 with a feature report of at least 33 bytes
    /// (a length Windows could not tell is tried).</summary>
    public IReadOnlyList<HidDeviceInfo> Pick(IReadOnlyList<HidDeviceInfo> infos, ushort pid, CancellationToken token = default) =>
        infos.Where(d => d.VendorId == VendorId && d.ProductId == pid && d.UsagePage == UsagePage && d.Usage == Usage
            && BatteryHubHid.Fits(caps, d, HidReportField.Feature, MinFeatureLength, token)).ToArray();

    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }

    // One SET_FEATURE / GET_FEATURE round with the next sequence number; null when the request was
    // refused or no status frame came back.
    private async Task<byte[]?> Ask(IHidDevice device, int length, CancellationToken token)
    {
        byte seq = unchecked(++sequence);
        token.ThrowIfCancellationRequested();
        if (BatteryHubHid.SendFeature(device, MakeRequest(seq, length), nativeWriteErrorsAsNegative) < 0)
        { diagnostics.Add($"  request seq={seq}: refused"); return null; }
        await clock.DelayAsync(TimeSpan.FromSeconds(SettleSeconds), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested(); var reply = device.GetFeatureReport(ReportId, length); token.ThrowIfCancellationRequested();
        diagnostics.Add($"  reply seq={seq}: " + (reply.Length == 0 ? "(empty)" : VendorHid.Hex(reply, MinReplyLength)));
        return IsStatusFrame(reply) ? reply : null;
    }

    private async Task<Status?> Query(HidDeviceInfo d, bool receiver, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(d.Path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            int length = FeatureLength(d) ?? MinFeatureLength;
            if (await Ask(device, length, token).ConfigureAwait(false) is not { } reply) return null;
            // the receiver's first answer after a pause can say "no link" ([6] = 0): ask once more
            if (receiver && reply[6] == 0 && await Ask(device, length, token).ConfigureAwait(false) is { } again) reply = again;
            if (Decode(reply) is not { } status) { diagnostics.Add($"  rejected: percent {reply[18]} above 100"); return null; }
            diagnostics.Add($"  model='{status.Model}' sensor=0x{status.Sensor:x2} link={status.Link} percent={status.Percent} state={status.State}");
            return status;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    // A status shown for this reply, or null when the mouse is not linked (or sent no level and is not charging).
    private DeviceStatus? Show(Status s, string name, string via)
    {
        if (s.State == 2)
        {
            last = (100, name, via, monotonic());
            return new(Key, name, 100, true, true, Name, Kind: "mouse", Via: via, Full: true);
        }
        int? level = s.Connected && s.Percent > 0 ? s.Percent : null;
        if (s.State == 1)
        {
            // #792: the Machenike M7 Pro jumps to 100 the moment its cable goes in (53 % a minute
            // before) and goes back when it is unplugged, so 100 while charging but not full (state 2)
            // is not a level; showing it would draw the green "fully charged" icon.
            if (s.Percent == 100) level = null;
            if (level is { } charging)
            {
                last = (charging, name, via, monotonic());
                return new(Key, name, charging, true, true, Name, Kind: "mouse", Via: via);
            }
            return new(Key, name, null, true, true, Name, "charging (level not reported while charging)", "mouse", via,
                UiMessage: "state.charging_level_unknown");
        }
        if (level is not { } value) return null;
        last = (value, name, via, monotonic());
        // state 0 is "discharging"; any other value is not documented, so charging stays unknown
        return new(Key, name, value, false, true, Name, Kind: "mouse", Via: via, ChargingKnown: s.State == 0);
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => Poll(cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var cables = Pick(infos, Cable, token);
        var receivers = Pick(infos, Receiver, token);
        if (cables.Count == 0 && receivers.Count == 0) { last = null; return []; }
        string? receiverProduct = receivers.FirstOrDefault()?.Product;
        // the cable first: while it answers with the mouse linked, the receiver is not asked
        foreach (var (pid, list) in new[] { (Cable, cables), (Receiver, receivers) })
            foreach (var d in list)
            {
                bool receiver = pid == Receiver;
                diagnostics.Add($"[Delux M800] pid={pid:x4} iface={d.InterfaceNumber} product='{d.Product}' feature={FeatureLength(d)?.ToString() ?? "unknown"}");
                if (await Query(d, receiver, token).ConfigureAwait(false) is not { } status) continue;
                token.ThrowIfCancellationRequested();
                string name = ModelName(status.Model, d.Product, receiverProduct);
                string via = receiver ? "2.4 GHz receiver" : "USB cable";
                if (Show(status, name, via) is { } shown) { diagnostics.Add($"  -> {Key}: {name}, {shown.Level?.ToString() ?? "no level"}{(shown.Charging ? ", charging" : "")}"); return [shown]; }
                diagnostics.Add("  mouse not linked (asleep or off)");
                break;   // this id answered: its other collections would say the same
            }
        if (last is { } old && monotonic() - old.When <= AsleepKeepSeconds)
            return [new(Key, old.Name, old.Level, false, false, Name, Kind: "mouse", Via: old.Via, WakeOnInput: true, ChargingKnown: false, Asleep: true)];
        last = null;
        return [];
    }
}
