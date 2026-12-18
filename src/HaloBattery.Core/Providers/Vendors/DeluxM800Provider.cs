using System.Text;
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
    /// <summary>One icon for the receiver and its cable: the cable reading wins while it answers. With two or more
    /// receivers present, one of them keeps this key and every other gets its device instance appended.</summary>
    public const string Key = "delux_m800:5b2f";
    /// <summary>The cable's own key while two or more receivers are present (it can't be tied to either of them), or
    /// while the cable names a mouse the sole receiver's product string contradicts (<see cref="Contradicts"/>).</summary>
    public const string CableKey = "delux_m800:5b2e";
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
    // The last shown reading per status key, for the asleep hold.
    private Dictionary<string, (int Level, string Name, string Via, double When)> held = new(StringComparer.Ordinal);
    // Which receiver (device instance) holds the plain key, and every receiver that has been given a suffixed key.
    private string? plainReceiver;
    private HashSet<string> suffixed = new(StringComparer.Ordinal);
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

    private static bool NamesSora(string? product) => product is not null && product.Contains("sora", StringComparison.OrdinalIgnoreCase);

    /// <summary>The name of the endpoint that answered, from its OWN product string and model code: a product
    /// string naming the Sora wins (it is an M800 Pro inside), then a known model code, else the neutral name.
    /// Another receiver's product string is never used here (review on #838).</summary>
    public static string ModelName(string model, string? product)
    {
        if (NamesSora(product)) return SoraName;
        return model switch
        {
            DeluxModelCode => DeluxName,
            MachenikeM7ProModelCode => MachenikeM7ProName,
            _ => NeutralName,
        };
    }

    /// <summary>The cable's name: its own product string or model code first. A receiver's Sora name carries over
    /// only with ownership evidence: exactly one receiver is present (<paramref name="soleReceiverProduct"/> is null
    /// otherwise), it names the Sora, and the cable did not name another mouse itself (its code is <c>M802</c>, the
    /// M800 Pro the Sora is built on, or unknown). So a wired M7 Pro answering <c>M263</c> next to a Sora receiver
    /// stays a Machenike M7 Pro.</summary>
    public static string CableName(string model, string? cableProduct, string? soleReceiverProduct)
    {
        string own = ModelName(model, cableProduct);
        return own is DeluxName or NeutralName && NamesSora(soleReceiverProduct) ? SoraName : own;
    }

    /// <summary>True when the cable's own name (<see cref="ModelName"/> of its reply and product string) and the sole
    /// receiver's product string can't describe the same mouse: the receiver names the Sora and the cable answered as
    /// another known mouse (the Sora is an M800 Pro inside, so <c>M802</c>, a Sora product string or an unknown code
    /// is no contradiction). The cable then gets its own icon and the receiver is still asked (review on #838).</summary>
    public static bool Contradicts(string cableOwnName, string? soleReceiverProduct) =>
        NamesSora(soleReceiverProduct) && cableOwnName is not (SoraName or DeluxName or NeutralName);

    /// <summary>Which physical receiver a collection belongs to: in a Windows HID path
    /// (<c>\\?\hid#vid_..&amp;pid_..&amp;mi_..&amp;col..#&lt;instance&gt;&amp;&lt;collection&gt;#{guid}</c>) the instance without its last
    /// field, which every collection of one USB interface shares. A path of another shape stands for itself.</summary>
    public static string ReceiverInstance(byte[] path)
    {
        string text = Encoding.Latin1.GetString(path).ToLowerInvariant(); var parts = text.Split('#');
        if (parts.Length < 3) return text;
        int cut = parts[2].LastIndexOf('&'); return cut > 0 ? parts[2][..cut] : parts[2];
    }

    // Keys follow the receiver, not its place in the list: one receiver holds the plain key (so a single receiver's
    // key, settings and history are the same as before), every other receiver gets its instance appended and keeps
    // that key while the app runs, also after the holder is unplugged. The plain key moves to another receiver only
    // while no receiver has been suffixed (a lone receiver moved to another USB port gets a new instance).
    private void AssignKeys(IReadOnlyList<string> present)
    {
        if (plainReceiver is null || (suffixed.Count == 0 && !present.Contains(plainReceiver)))
            plainReceiver = present.FirstOrDefault(r => !suffixed.Contains(r)) ?? plainReceiver;
        foreach (var r in present) if (r != plainReceiver) suffixed.Add(r);
    }

    private string KeyOf(string receiver) => receiver == plainReceiver ? Key : $"{Key}:{receiver}";

    private int? FeatureLength(HidDeviceInfo d) =>
        caps is null ? null : HidReportLengthLookup.For(caps).ReportLength(d.Path, HidReportField.Feature);

    /// <summary>The status collections of one id: FF00:0001 with a feature report of at least 33 bytes
    /// (a length Windows could not tell is tried).</summary>
    public IReadOnlyList<HidDeviceInfo> Pick(IReadOnlyList<HidDeviceInfo> infos, ushort pid, CancellationToken token = default) =>
        infos.Where(d => d.VendorId == VendorId && d.ProductId == pid && d.UsagePage == UsagePage && d.Usage == Usage
            && BatteryHubHid.Fits(caps, d, HidReportField.Feature, MinFeatureLength, token)).ToArray();

    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        var before = (new Dictionary<string, (int, string, string, double)>(held, StringComparer.Ordinal), plainReceiver, new HashSet<string>(suffixed, StringComparer.Ordinal));
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { (held, plainReceiver, suffixed) = before; throw; } finally { gate.Release(); }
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
    private DeviceStatus? Show(string key, Status s, string name, string via)
    {
        if (s.State == 2)
        {
            held[key] = (100, name, via, monotonic());
            return new(key, name, 100, true, true, Name, Kind: "mouse", Via: via, Full: true);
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
                held[key] = (charging, name, via, monotonic());
                return new(key, name, charging, true, true, Name, Kind: "mouse", Via: via);
            }
            return new(key, name, null, true, true, Name, "charging (level not reported while charging)", "mouse", via,
                UiMessage: "state.charging_level_unknown");
        }
        if (level is not { } value) return null;
        held[key] = (value, name, via, monotonic());
        // state 0 is "discharging"; any other value is not documented, so charging stays unknown
        return new(key, name, value, false, true, Name, Kind: "mouse", Via: via, ChargingKnown: s.State == 0);
    }

    // The first collection of one endpoint that returns a status reply (its other collections would say the same).
    private async Task<(HidDeviceInfo Info, Status Status)?> FirstAnswer(IReadOnlyList<HidDeviceInfo> list, bool receiver, CancellationToken token)
    {
        foreach (var d in list)
        {
            diagnostics.Add($"[Delux M800] pid={d.ProductId:x4} iface={d.InterfaceNumber} product='{d.Product}' feature={FeatureLength(d)?.ToString() ?? "unknown"}");
            if (await Query(d, receiver, token).ConfigureAwait(false) is not { } status) continue;
            token.ThrowIfCancellationRequested();
            return (d, status);
        }
        return null;
    }

    private DeviceStatus? Reading(string key, Status s, string name, bool receiver)
    {
        var shown = Show(key, s, name, receiver ? "2.4 GHz receiver" : "USB cable");
        diagnostics.Add(shown is null ? "  mouse not linked (asleep or off)"
            : $"  -> {key}: {name}, {shown.Level?.ToString() ?? "no level"}{(shown.Charging ? ", charging" : "")}");
        return shown;
    }

    // A receiver's reading, named only from its own product string and model code.
    private async Task<DeviceStatus?> ReceiverReading(string key, IReadOnlyList<HidDeviceInfo> list, CancellationToken token) =>
        await FirstAnswer(list, true, token).ConfigureAwait(false) is { } answer
            ? Reading(key, answer.Status, ModelName(answer.Status.Model, answer.Info.Product), true) : null;

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => Poll(cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var cables = Pick(infos, Cable, token);
        // one entry per physical receiver (device instance from the HID path), never per collection
        var receivers = Pick(infos, Receiver, token).GroupBy(d => ReceiverInstance(d.Path), StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal).ToArray();
        if (cables.Count == 0 && receivers.Length == 0) { held.Clear(); return []; }
        AssignKeys(receivers.Select(g => g.Key).ToArray());
        // Ownership evidence for carrying a receiver's name over to the cable: exactly one receiver enumerated, counted
        // by device instance over every vendor collection of the id (also one too short to be asked).
        var present = infos.Where(d => d.VendorId == VendorId && d.ProductId == Receiver && d.UsagePage == UsagePage && d.Usage == Usage)
            .GroupBy(d => ReceiverInstance(d.Path), StringComparer.Ordinal).ToArray();
        string? soleReceiverProduct = present.Length == 1 ? present[0].First().Product : null;
        var output = new List<DeviceStatus>(); var keys = new List<string>();
        void Emit(string key, DeviceStatus? shown)
        {
            keys.Add(key);
            if (shown is not null) output.Add(shown);
            else if (held.TryGetValue(key, out var old) && monotonic() - old.When <= AsleepKeepSeconds)
                output.Add(new(key, old.Name, old.Level, false, false, Name, Kind: "mouse", Via: old.Via, WakeOnInput: true, ChargingKnown: false, Asleep: true));
            else held.Remove(key);
        }
        if (receivers.Length <= 1)
        {
            // With at most one receiver, the cable and the receiver share one icon and the cable is asked first: while it
            // answers with the mouse linked, the receiver is not asked. Unless the cable names a mouse the sole receiver's
            // product string contradicts (a wired M7 Pro next to a Sora receiver): then the cable gets its own icon and the
            // receiver is still asked, so neither mouse hides the other or writes into its history.
            string shared = receivers.Length == 1 ? KeyOf(receivers[0].Key) : Key;
            HidDeviceInfo[] receiverList = receivers.Length == 1 ? receivers[0].ToArray() : [];
            DeviceStatus? cableShown = null; bool split = false;
            if (await FirstAnswer(cables, false, token).ConfigureAwait(false) is { } cable)
            {
                string own = ModelName(cable.Status.Model, cable.Info.Product);
                split = Contradicts(own, soleReceiverProduct);
                cableShown = Reading(split ? CableKey : shared, cable.Status, CableName(cable.Status.Model, cable.Info.Product, soleReceiverProduct), false);
            }
            // a cable that answered nothing to show this time keeps its own icon (greyed, asleep hold) while its last
            // reading still contradicts the receiver; the hold is dropped as soon as the cable is not enumerated
            if (cableShown is null)
                split = cables.Count > 0 && held.TryGetValue(CableKey, out var last) && Contradicts(last.Name, soleReceiverProduct);
            if (split)
            {
                diagnostics.Add($"[Delux M800] the cable's mouse is not the receiver's Sora: the cable on {CableKey}, the receiver on {shared}");
                Emit(CableKey, cableShown);
                Emit(shared, await ReceiverReading(shared, receiverList, token).ConfigureAwait(false));
            }
            else Emit(shared, cableShown ?? await ReceiverReading(shared, receiverList, token).ConfigureAwait(false));
        }
        else
        {
            // two or more receivers: an icon each, and the cable its own key, since nothing ties it to either receiver
            diagnostics.Add($"[Delux M800] {receivers.Length} receivers: one icon each" + (cables.Count > 0 ? $", the cable on {CableKey}" : ""));
            if (cables.Count > 0)
                Emit(CableKey, await FirstAnswer(cables, false, token).ConfigureAwait(false) is { } cable
                    ? Reading(CableKey, cable.Status, CableName(cable.Status.Model, cable.Info.Product, soleReceiverProduct), false) : null);
            foreach (var g in receivers) Emit(KeyOf(g.Key), await ReceiverReading(KeyOf(g.Key), g.ToArray(), token).ConfigureAwait(false));
        }
        // a key whose receiver or cable is no longer enumerated forgets its held reading
        foreach (var gone in held.Keys.Where(k => !keys.Contains(k)).ToArray()) held.Remove(gone);
        return output;
    }
}
