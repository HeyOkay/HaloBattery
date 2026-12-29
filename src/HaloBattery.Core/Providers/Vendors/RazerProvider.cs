using System.Collections.ObjectModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Razer;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Exact routing/state port of providers/razer.py. The 90-byte frames and PID/TID
// table come from OpenRazer razer_attr_read_charge_level (mouse driver commit
// 6820f9da16, SE 477f4d6d3ab7, PRs #2975/#2751) and keyboard driver's
// razer_get_report_params/razer_attr_read_charge_level. Pro Type Ultra 9f:
// HaloBattery #196 retest. Foreign-buffer bounded resend: issues #3/#108.
// PA/2020/V3 have their own sourced helpers; a product name NEVER grants PA.
public class RazerProvider : IDeviceProvider, IDisposable
{
    protected readonly record struct Group(ushort Pid, string Serial);
    protected sealed record Candidate(byte[] Path, byte Tid);
    public readonly record struct Reading(int? Status, int? Level, bool? Charging);
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly BlacksharkProtocol pa;
    private readonly Blackshark2020Protocol old;
    protected readonly List<string> diagnostics = [];
    protected readonly Dictionary<Group, Candidate> cache = [];
    protected readonly Dictionary<Group, Candidate> good = [];
    protected readonly Dictionary<Group, Candidate> paCache = [];
    protected readonly Dictionary<string, double> dead = [];
    protected readonly Dictionary<string, (int Level, bool? Charging, double When)> last = [];
    private readonly Dictionary<string, string> failing = [];
    private readonly Dictionary<string, BlacksharkV3Protocol.Session> v3 = [];
    internal Dictionary<string, byte[]> ChargePaths { get; } = new(StringComparer.Ordinal);
    internal Stream? OpenChargeStream(byte[] path) => transport.OpenInputStream(path);
    private int disposed;
    public const ushort VendorId = 0x1532;
    public const int StatusOk = 2, StatusBusy = 1, StatusTimeout = 4, StatusForeign = 0x100;
    public const double AsleepKeepSeconds = 300;
    public const ushort NariProductId = 0x051c;
    public const int NariInterface = 5;
    // How many times one request is sent while only foreign packets come back, and how soon
    // it is read back: each foreign packet means another app's request replaced ours in the
    // device's single reply buffer, so ask again at once and read back before the next
    // lighting frame replaces it (Synapse sends one every few tens of ms, #703, a55613a1).
    public const int Sends = 10;
    public const double ForeignGapSeconds = 0.015;
    private static readonly byte[] TransactionIds = [0x1f, 0x3f, 0xff, 0x9f, 8];
    private static readonly string[] WirelessWords = ["hyperspeed", "wireless", "receiver", "dongle", "dock", "blackshark", "barracuda", "nari"];
    private static readonly IReadOnlyDictionary<ushort, (string Name, byte Tid)> known = new ReadOnlyDictionary<ushort, (string Name, byte Tid)>(new Dictionary<ushort, (string Name, byte Tid)>
    {
        [0x0528] = ("Razer BlackShark V2 Pro (2020)", 0x3f),
        [0x0555] = ("Razer BlackShark V2 Pro (2023)", 0x3f),
        [0x0556] = ("Razer BlackShark V2 Pro (2023)", 0x3f),
        [0x0557] = ("Razer BlackShark V2 Pro (2023)", 0x3f),
        [0x057a] = ("Razer BlackShark V3", 0x3f),
        [0x0577] = ("Razer BlackShark V3 Pro", 0x3f),
        [BlacksharkV3Protocol.XboxReceiver] = ("Razer BlackShark V3 Pro Xbox", 0x3f),
        [BlacksharkV3Protocol.XboxCable] = ("Razer BlackShark V3 Pro Xbox", 0x3f),
        // BatteryHub ports (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0, src/drivers/razer_headset.cpp
        // at 1f964ae1; protocol reference only, none tested by Halo): the V3 / V3 Pro on their USB cables
        // (0579 / 0576) take the receivers' V3 exchange; the V2 Pro for Xbox receiver (0A49) takes the PA
        // exchange of 0555; the Nari (051C) takes the 2020 Avnera feature report on interface 5; the
        // Barracuda X Chroma (0574) has its own reader (BarracudaChromaProtocol).
        [0x0579] = ("Razer BlackShark V3", 0x3f),
        [0x0576] = ("Razer BlackShark V3 Pro", 0x3f),
        [0x0a49] = ("Razer BlackShark V2 Pro (Xbox)", 0x3f),
        [0x051c] = ("Razer Nari", 0x3f),
        [0x0574] = ("Razer Barracuda X Chroma", 0x3f),
        [0x00a4] = ("Razer Mouse Dock Pro", 0x1f),
        [0x0290] = ("Razer DeathStalker V2 Pro", 0x9f),
        [0x0292] = ("Razer DeathStalker V2 Pro", 0x1f),
        [0x0296] = ("Razer DeathStalker V2 Pro TKL", 0x9f),
        [0x0298] = ("Razer DeathStalker V2 Pro TKL", 0x1f),
        [0x0271] = ("Razer BlackWidow V3 Mini HyperSpeed", 0x9f),
        [0x0258] = ("Razer BlackWidow V3 Mini HyperSpeed", 0x1f),
        [0x02ba] = ("Razer BlackWidow V4 Mini HyperSpeed", 0x9f),
        [0x02b9] = ("Razer BlackWidow V4 Mini HyperSpeed", 0x1f),
        [0x02d5] = ("Razer BlackWidow V4 Tenkeyless HyperSpeed", 0x9f),
        [0x02d7] = ("Razer BlackWidow V4 Tenkeyless HyperSpeed", 0x1f),
        [0x001f] = ("Razer Naga Epic", 0xff),
        [0x0024] = ("Razer Mamba (2012)", 0xff),
        [0x0025] = ("Razer Mamba (2012)", 0xff),
        [0x0032] = ("Razer Ouroboros", 0xff),
        [0x003e] = ("Razer Naga Epic Chroma", 0xff),
        [0x003f] = ("Razer Naga Epic Chroma", 0xff),
        [0x0044] = ("Razer Mamba", 0xff),
        [0x0045] = ("Razer Mamba", 0xff),
        [0x0059] = ("Razer Lancehead", 0x3f),
        [0x005a] = ("Razer Lancehead", 0x3f),
        [0x0062] = ("Razer Atheris", 0x1f),
        [0x006f] = ("Razer Lancehead Wireless", 0x1f),
        [0x0070] = ("Razer Lancehead Wireless", 0x1f),
        [0x0072] = ("Razer Mamba Wireless", 0x3f),
        [0x0073] = ("Razer Mamba Wireless", 0x3f),
        [0x0077] = ("Razer Pro Click", 0x1f),
        [0x0080] = ("Razer Pro Click", 0x1f),
        [0x007a] = ("Razer Viper Ultimate", 0xff),
        [0x007b] = ("Razer Viper Ultimate", 0xff),
        [0x007c] = ("Razer DeathAdder V2 Pro", 0x3f),
        [0x007d] = ("Razer DeathAdder V2 Pro", 0x3f),
        [0x0083] = ("Razer Basilisk X HyperSpeed", 0xff),
        [0x0086] = ("Razer Basilisk Ultimate", 0x1f),
        [0x0088] = ("Razer Basilisk Ultimate", 0x1f),
        [0x008f] = ("Razer Naga Pro", 0x1f),
        [0x0090] = ("Razer Naga Pro", 0x1f),
        [0x0094] = ("Razer Orochi V2", 0x1f),
        [0x009a] = ("Razer Pro Click Mini", 0x1f),
        [0x009c] = ("Razer DeathAdder V2 X HyperSpeed", 0x1f),
        [0x009e] = ("Razer Viper Mini SE", 0x1f),
        [0x009f] = ("Razer Viper Mini SE", 0x1f),
        [0x00a5] = ("Razer Viper V2 Pro", 0x1f),
        [0x00a6] = ("Razer Viper V2 Pro", 0x1f),
        [0x00a7] = ("Razer Naga V2 Pro", 0x1f),
        [0x00a8] = ("Razer Naga V2 Pro", 0x1f),
        [0x00aa] = ("Razer Basilisk V3 Pro", 0x1f),
        [0x00ab] = ("Razer Basilisk V3 Pro", 0x1f),
        [0x00af] = ("Razer Cobra Pro", 0x1f),
        [0x00b0] = ("Razer Cobra Pro", 0x1f),
        [0x00b3] = ("Razer HyperPolling Dongle", 0x1f),
        [0x00b4] = ("Razer Naga V2 HyperSpeed", 0x1f),
        [0x00b6] = ("Razer DeathAdder V3 Pro", 0x1f),
        [0x00b7] = ("Razer DeathAdder V3 Pro", 0x1f),
        [0x00b8] = ("Razer Viper V3 HyperSpeed", 0x1f),
        [0x00b9] = ("Razer Basilisk V3 X HyperSpeed", 0x1f),
        [0x00be] = ("Razer DeathAdder V4 Pro", 0x1f),
        [0x00bf] = ("Razer DeathAdder V4 Pro", 0x1f),
        [0x00c0] = ("Razer Viper V3 Pro", 0x1f),
        [0x00c1] = ("Razer Viper V3 Pro", 0x1f),
        [0x00de] = ("Razer Viper V3 Pro SE", 0x1f),
        [0x00df] = ("Razer Viper V3 Pro SE", 0x1f),
        [0x00e5] = ("Razer Viper V4 Pro", 0x1f),
        [0x00e6] = ("Razer Viper V4 Pro", 0x1f),
        [0x00e2] = ("Razer Basilisk V4 Pro", 0x1f),
        [0x00e3] = ("Razer Basilisk V4 Pro", 0x1f),
        [0x00c2] = ("Razer DeathAdder V3 Pro", 0x1f),
        [0x00c3] = ("Razer DeathAdder V3 Pro", 0x1f),
        [0x00c4] = ("Razer DeathAdder V3 HyperSpeed", 0x1f),
        [0x00c5] = ("Razer DeathAdder V3 HyperSpeed", 0x1f),
        [0x00c7] = ("Razer Pro Click V2 Vertical Edition", 0x1f),
        [0x00c8] = ("Razer Pro Click V2 Vertical Edition", 0x1f),
        [0x00cc] = ("Razer Basilisk V3 Pro 35K", 0x1f),
        [0x00cd] = ("Razer Basilisk V3 Pro 35K", 0x1f),
        [0x00d0] = ("Razer Pro Click V2", 0x1f),
        [0x00d1] = ("Razer Pro Click V2", 0x1f),
        [0x00d3] = ("Razer Basilisk Mobile", 0x1f),
        [0x00d4] = ("Razer Basilisk Mobile", 0x1f),
        [0x00d6] = ("Razer Basilisk V3 Pro 35K Phantom Green", 0x1f),
        [0x00d7] = ("Razer Basilisk V3 Pro 35K Phantom Green", 0x1f),
        // qu1ncky/BatteryTray src/providers/razer_peripheral.rs @0d0cb99 (MIT), MODELS: ids OpenRazer has no
        // release for yet, with the transaction ids their owners' pull requests use. Untested there and here.
        // The Naga V3 Pro receiver (00E8) and the Basilisk V4 HyperSpeed pair (00EA/00EB) answer on interface 3;
        // the walk over every collection finds it, and "busy" is waited out within the 1 s deadline.
        [0x0095] = ("Razer Orochi V2", 0x1f),
        [0x00e0] = ("Razer Orochi V2", 0x1f),
        [0x00da] = ("Razer Cobra HyperSpeed", 0x1f),
        [0x00db] = ("Razer Cobra HyperSpeed", 0x1f),
        [0x00e7] = ("Razer Naga V3 Pro", 0x1f),
        [0x00e8] = ("Razer Naga V3 Pro", 0x1f),
        [0x00ea] = ("Razer Basilisk V4 HyperSpeed", 0x1f),
        [0x00eb] = ("Razer Basilisk V4 HyperSpeed", 0x1f),
        [0x00ef] = ("Razer DeathAdder V4 Pro", 0x1f),
        [0x00f0] = ("Razer DeathAdder V4 Pro", 0x1f),
        [0x025a] = ("Razer BlackWidow V3 Pro", 0x3f),
        [0x025c] = ("Razer BlackWidow V3 Pro", 0x9f),
        [0x027b] = ("Razer Pro Type Ultra", 0x9f),
        // BlackWidow V4 Low-profile HyperSpeed (#703, a55613a1): OpenRazer PR #2700 gives the
        // receiver 0x9f on report index 2 and the cable 0x1f on report index 3, as the V4
        // Tenkeyless pair. The reporter's receiver answered 0x1f with 04 while awake.
        [0x02c9] = ("Razer BlackWidow V4 Low-profile HyperSpeed", 0x9f),
        [0x02cc] = ("Razer BlackWidow V4 Low-profile HyperSpeed", 0x1f),
        // BatteryTray razer_peripheral.rs @0d0cb99 (MIT): receiver 0x9F on interface 2, cable 0x1F on
        // interface 3, as the V4 Tenkeyless pair; the Joro answers 0x1F on interface 3. The Pro Type Ultra's
        // cable 0277 stays out (held since the Python reader, pinned by the golden corpus).
        [0x02c2] = ("Razer Pro Type Ergo", 0x9f),
        [0x02c4] = ("Razer Pro Type Ergo", 0x1f),
        [0x02cd] = ("Razer Joro", 0x1f),
        [0x02d2] = ("Razer BlackWidow V4 Low-profile TKL HyperSpeed", 0x9f),
        [0x02d4] = ("Razer BlackWidow V4 Low-profile TKL HyperSpeed", 0x1f),
    });
    private static readonly IReadOnlyDictionary<ushort, int> keyboardInterfaces = new ReadOnlyDictionary<ushort, int>(new Dictionary<ushort, int>
    {
        [0x0290] = 2, [0x0296] = 2, [0x02d5] = 2,
        [0x0292] = 3, [0x0298] = 3, [0x02d7] = 3,
        [0x0271] = 3, [0x0258] = 3, [0x02ba] = 3, [0x02b9] = 3,
        [0x02c9] = 2, [0x02cc] = 3,
        [0x02c2] = 2, [0x02c4] = 3, [0x02cd] = 3, [0x02d2] = 2, [0x02d4] = 3
    });
    public static IReadOnlyDictionary<ushort, (string Name, byte Tid)> Known => known;
    public static IReadOnlyDictionary<ushort, int> KeyboardInterfaces => keyboardInterfaces;
    public string Name => "razer";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    // Transport may be the host's shared HidEnumerationCache. Construction
    // performs no enumeration/open. Production V3/2020 timers are monotonic.
    public RazerProvider(IHidTransport transport, IClock? clock = null, BlacksharkProtocol? pa = null, Blackshark2020Protocol? old = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock();
        this.pa = pa ?? new BlacksharkProtocol(transport, this.clock);
        this.old = old ?? new Blackshark2020Protocol(transport, clock);
    }
    // BLACKSHARK_V3X_PIDS: blackshark_v3x.py's own ids, plus the Xbox edition 0A5B (22e18f40) and
    // its USB cable 0A54, which has no ff82 collection, so nothing is sent to it (80728c32).
    public static bool MaybeWireless(ushort pid, string name) => pid is not (0x057c or 0x057d or 0x0a5b or 0x0a54) &&
        (known.ContainsKey(pid) || BlacksharkProtocol.IsPrimaryPid(pid) || WirelessWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)));
    public static byte[] BuildRequest(byte transaction, byte commandClass, byte command, byte size = 2)
    {
        var frame = new byte[90]; frame[1] = transaction; frame[5] = size; frame[6] = commandClass; frame[7] = command;
        byte checksum = 0; foreach (var value in frame.AsSpan(2, 86)) checksum ^= value; frame[88] = checksum; return frame;
    }
    public static byte[]? NormalizeReply(ReadOnlySpan<byte> response) => response.Length >= 91 ? response.Slice(1, 90).ToArray() : response.Length < 90 ? null : response.ToArray();
    public static (int Status, int? Value) ParseReply(ReadOnlySpan<byte> data, byte commandClass, byte command) =>
        (data[0], data[6] == commandClass && data[7] == command ? data[9] : null);
    public static (int Preferred, int Page, int Interface) Rank(ushort pid, HidDeviceInfo info)
    {
        int iface = info.InterfaceNumber < 0 ? 99 : info.InterfaceNumber;
        return (keyboardInterfaces.TryGetValue(pid, out var wanted) && iface == wanted ? 0 : 1, info.UsagePage is 1 or 0xff00 ? 0 : 1, iface);
    }
    private static string PathKey(byte[] path) => Convert.ToHexString(path);
    private static bool Same(byte[] left, byte[] right) => left.AsSpan().SequenceEqual(right);
    private bool Send(IHidDevice device, byte[] request, byte tid)
    {
        try { var frame = new byte[91]; request.CopyTo(frame, 1); device.SendFeatureReport(frame); return true; }
        catch (Exception error) when (error is IOException or ArgumentException) { diagnostics.Add($"    send tid={tid:x2}: {error.Message}"); return false; }
    }
    public async Task<(int? Status, int? Value)> QueryAsync(IHidDevice device, byte tid, byte commandClass, byte command, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var request = BuildRequest(tid, commandClass, command);
        if (!Send(device, request, tid)) return (null, null);
        int sends = 1, foreign = 0; double deadline = clock.UnixSeconds + 1;
        await clock.DelayAsync(TimeSpan.FromSeconds(.06), token).ConfigureAwait(false);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            byte[] response;
            try { response = device.GetFeatureReport(0, 91); }
            catch (Exception error) when (error is IOException or ArgumentException) { diagnostics.Add($"    get tid={tid:x2}: {error.Message}"); return (null, null); }
            if (NormalizeReply(response) is not { } data) { diagnostics.Add("    short reply: " + Convert.ToHexString(response)); return (null, null); }
            var (status, value) = ParseReply(data, commandClass, command);
            diagnostics.Add($"    tid={tid:x2} cmd={commandClass:x2}:{command:x2} -> status={status:x2} tid'={data[1]:x2} raw={Convert.ToHexString(data.AsSpan(0, 12)).ToLowerInvariant()}");
            bool isForeign = status == StatusOk && value is null;
            if (clock.UnixSeconds < deadline && (status == StatusBusy || isForeign))
            {
                if (isForeign)
                {
                    foreign++;
                    // The other app's request replaced ours: ask again at once and read back
                    // quickly, while the buffer still holds our answer (a55613a1).
                    if (sends < Sends)
                    {
                        if (!Send(device, request, tid)) return (null, null);
                        sends++; diagnostics.Add($"    sent tid={tid:x2} again ({sends} of {Sends})");
                        await clock.DelayAsync(TimeSpan.FromSeconds(ForeignGapSeconds), token).ConfigureAwait(false); continue;
                    }
                }
                await clock.DelayAsync(TimeSpan.FromSeconds(.08), token).ConfigureAwait(false); continue;
            }
            if (isForeign) { diagnostics.Add("    every reply was for another command: another app (Synapse, Chroma or other RGB software) is using this collection; close it to read the battery"); return (StatusForeign, null); }
            if (foreign > 0 && status == StatusOk) diagnostics.Add($"    answered after {foreign} packet(s) for another app");
            return (status, value);
        }
    }
    private async Task<Reading> ReadAsync(byte[] path, byte tid, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (error is IOException or ArgumentException) { diagnostics.Add("    open: " + error.Message); return new(null, null, null); }
        try
        {
            var (status, raw) = await QueryAsync(device, tid, 7, 0x80, token).ConfigureAwait(false);
            if (status != StatusOk || raw is null) return new(status, null, null);
            int level = (int)Math.Round(raw.Value / 255.0 * 100, MidpointRounding.ToEven);
            var (chargeStatus, chargeRaw) = await QueryAsync(device, tid, 7, 0x84, token).ConfigureAwait(false);
            // Charging only from a state the charging command returned: with another app on
            // the collection the level can get through while this reply is overwritten, and
            // that is "unknown", not "not charging" (e83f41d7, PR #716 review).
            bool? charging = chargeStatus == StatusOk && chargeRaw is not null ? chargeRaw != 0 : null;
            if (charging is null) diagnostics.Add("    charging: no state came back; shown as unknown");
            return new(status, level, charging);
        }
        finally { try { device.Dispose(); } catch (Exception error) when (error is not OperationCanceledException) { } }
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        var token = linked.Token;
        try { await pollGate.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            // A pre-cancelled call must retire a collection retained by an
            // earlier poll too. Never dispose it concurrently with a live poll.
            await pollGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try { CloseV3(); } finally { pollGate.Release(); }
            throw;
        }
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            var statuses = await PollDevicesAsync(token).ConfigureAwait(false);
            var live = statuses.Where(status => status.Online && known.Values.Any(model => model.Name == status.Name))
                .GroupBy(status => status.Name).ToDictionary(group => group.Key, group => group.Select(status => status.Key.Split(':')[1]).ToHashSet(StringComparer.Ordinal));
            return statuses.Where(status => status.Online || !live.TryGetValue(status.Name, out var pids) || !pids.Any(pid => pid != status.Key.Split(':')[1])).ToArray();
        }
        catch (OperationCanceledException) { CloseV3(); throw; }
        finally { pollGate.Release(); }
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollDevicesAsync(CancellationToken token)
    {
        diagnostics.Clear();
        ChargePaths.Clear();
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("hid.enumerate(razer): " + error.Message); return []; }
        var groups = new Dictionary<Group, List<HidDeviceInfo>>();
        foreach (var info in infos)
        {
            var group = new Group(info.ProductId, info.SerialNumber ?? "");
            if (!groups.TryGetValue(group, out var values)) groups[group] = values = [];
            values.Add(info);
        }
        foreach (var group in groups.Keys.ToArray())
        {
            if (group.Serial.Length != 0) continue;
            var named = groups.Keys.Where(key => key.Pid == group.Pid && key.Serial.Length != 0).ToArray();
            if (named.Length == 1) { groups[named[0]].AddRange(groups[group]); groups.Remove(group); }
        }
        var present = infos.Select(info => PathKey(info.Path)).ToHashSet(StringComparer.Ordinal);
        foreach (var path in v3.Keys.Where(path => !present.Contains(path)).ToArray()) { v3.Remove(path, out var session); session!.Dispose(); }
        var output = new List<DeviceStatus>();
        foreach (var (group, ifaces) in groups.OrderBy(entry => entry.Key.Pid == BlacksharkV3Protocol.XboxCable ? 0 : 1))
        {
            token.ThrowIfCancellationRequested();
            var pid = group.Pid; bool recognized = known.TryGetValue(pid, out var model);
            string name = recognized ? model.Name : (ifaces[0].Product is { Length: > 0 } product ? product : $"Razer {pid:x4}").Trim();
            string key = $"razer:{BlacksharkV3Protocol.KeyPid(pid):x4}:{group.Serial}", kind = keyboardInterfaces.ContainsKey(pid) ? "keyboard" : "";
            diagnostics.Add($"[Razer] {name} pid={pid:x4}, interfaces: {ifaces.Count}");
            if (output.Any(status => status.Key == key))
            {
                // A kept receiver session would show the pre-cable level once the cable is unplugged.
                diagnostics.Add("  skipped: read on its USB cable"); CloseV3(ifaces); continue;
            }
            if (pid == HammerheadV3XProtocol.ProductId)
            {
                // The Hammerhead receiver is read with its own verified HID format (#579).
                // Like Synapse's formatEarbudsBatteryData, connected earbuds count as on battery.
                if (await HammerheadV3XProtocol.PollLevelAsync(transport, clock, ifaces, diagnostics, token).ConfigureAwait(false) is { } earbuds)
                    output.Add(new(key, HammerheadV3XProtocol.DeviceName, earbuds, false, true, "razer", Kind: "headset"));
                continue;
            }
            if (pid == 0x052e) { diagnostics.Add("  skipped: 2020 charging cable; battery is read from receiver 0528"); continue; }
            if (pid is 0x0565 or 0x056e) { diagnostics.Add("  skipped: read by the blackshark_mtk provider (MediaTek report 2)"); continue; }
            // Battery Hub #326 and the local 1532:0536 capture documented in docs/protocols.md.
            if (pid == 0x0535) { diagnostics.Add("  skipped: USB charging cable; battery is read from receiver 0536"); continue; }
            if (pid == 0x0536)
            {
                if (!ifaces.Any(i => i.InterfaceNumber == 3 && i.UsagePage == 0xffc0 && i.Usage == 1))
                {
                    diagnostics.Add("  skipped: no FFC0:0001 collection on interface 3"); continue;
                }
                var receiver = ifaces.Where(i => i.InterfaceNumber == 3 && Blackshark2020Protocol.IsCandidate(i)).ToArray();
                if (receiver.Length != 1)
                {
                    diagnostics.Add($"  skipped: {receiver.Length} FF00:0001 collections on interface 3, expected 1"); continue;
                }
                if (await old.ReadBarracudaAsync(receiver[0].Path, diagnostics, token).ConfigureAwait(false) is not { State: "ok" } battery) continue;
                if (battery.Level is null)
                {
                    // Charging (state 09): the voltage estimate would read high, so show charging with no level.
                    output.Add(new(key, "Razer Barracuda X", null, true, true, "razer", "charging (level not reported while charging)", "headset",
                        UiMessage: "state.charging_level_unknown"));
                    continue;
                }
                // Like the Nari branch: UiMessage/UiParams let other languages translate the estimate.
                output.Add(new(key, "Razer Barracuda X", battery.Level, battery.Charging == true, true, "razer", Approx: $"about {battery.Level}%",
                    Kind: "headset", ChargingKnown: battery.Charging is not null,
                    UiMessage: "state.approx", UiParams: new Dictionary<string, object?> { ["level"] = battery.Level }));
                continue;
            }
            if (pid == 0x0550) { diagnostics.Add("  held: read by the barracuda_x provider (YS-Tech receiver)"); paCache.Remove(group); continue; }
            // The other YS-Tech receiver of the Barracuda X (2022) (#760): never sent Razer reports here.
            if (pid == 0x054e) { diagnostics.Add("  skipped: read by the barracuda_x provider (YS-Tech receiver)"); continue; }
            if (!MaybeWireless(pid, name)) { diagnostics.Add("  skipped: not a known wireless device"); continue; }
            if (pid == 0x0552) { diagnostics.Add("  skipped: read by the barracuda_x provider (Airoha RACE)"); continue; }
            if (pid == 0x053a) { diagnostics.Add("  skipped: read by the barracuda provider (own PA protocol)"); continue; }
            bool headset = BlacksharkProtocol.IsPrimaryPid(pid) || pid == NariProductId || name.Contains("blackshark", StringComparison.OrdinalIgnoreCase) || name.Contains("barracuda", StringComparison.OrdinalIgnoreCase);
            Reading? reading;
            if (pid == 0x0528) reading = await Poll2020Async(ifaces, token).ConfigureAwait(false);
            // Nari: BatteryHub asks the 2020 status request on interface 5 only (Modzeleczek/RazerNariBatteryLevel,
            // BrimDeck RazerHeadsets.cs); the level comes in coarse steps, so it is shown as approximate.
            else if (pid == NariProductId) reading = await Poll2020Async(ifaces.Where(info => info.InterfaceNumber == NariInterface).ToArray(), token).ConfigureAwait(false);
            else if (pid == BarracudaChromaProtocol.ProductId) reading = PollChroma(ifaces, token);
            else if (BlacksharkV3Protocol.IsPid(pid)) reading = await PollV3Async(ifaces, token).ConfigureAwait(false);
            else if (BlacksharkProtocol.IsPrimaryPid(pid))
                reading = await PollPaAsync(pid, group.Serial, ifaces, token).ConfigureAwait(false) ?? await PollGroupAsync(pid, group.Serial, ifaces, recognized ? model.Tid : null, token).ConfigureAwait(false);
            else
            {
                reading = await PollGroupAsync(pid, group.Serial, ifaces, recognized ? model.Tid : null, token).ConfigureAwait(false);
                if (pid == 0x0557 && (reading is null || reading.Value.Status != StatusOk))
                {
                    var fallback = await PollPaAsync(pid, group.Serial, ifaces, token).ConfigureAwait(false);
                    if (fallback is not null && (reading is null || fallback.Value.Status == StatusOk)) reading = fallback;
                }
            }
            if (reading is not { Status: StatusOk } value)
            {
                string reason = reading is null ? "no reply" : reading.Value.Status == StatusForeign ? "only replies for another app" : $"status {reading.Value.Status:x2}";
                failing[key] = reason;
                if (!headset && last.TryGetValue(key, out var previous) && clock.UnixSeconds - previous.When < AsleepKeepSeconds)
                    output.Add(new(key, name, previous.Level, previous.Charging == true, false, "razer", Kind: kind, ChargingKnown: previous.Charging is not null));
                continue;
            }
            failing.Remove(key);
            // The kept reading carries charging as read: null stays unknown (e83f41d7, 632cf486).
            if (value.Level is { } level) last[key] = (level, value.Charging, clock.UnixSeconds);
            string approx = "";
            if (pid == 0x0528 && value.Level is null) approx = "battery level unknown" + (value.Charging == true ? ", charging" : "");
            if (pid == 0x0528 && value.Charging is null) approx = (approx.Length > 0 ? approx : $"{value.Level}%") + ", charging state unknown";
            if (pid == NariProductId && value.Level is { } coarse)
            {
                output.Add(new(key, name, coarse, value.Charging == true, true, "razer", $"about {coarse}%", kind, ChargingKnown: value.Charging is not null,
                    UiMessage: "state.approx", UiParams: new Dictionary<string, object?> { ["level"] = coarse }));
                continue;
            }
            output.Add(new(key, name, value.Level, value.Charging == true, true, "razer", approx, kind, ChargingKnown: value.Charging is not null));
        }
        return output;
    }
    protected virtual async Task<Reading?> PollGroupAsync(ushort pid, string serial, IReadOnlyList<HidDeviceInfo> ifaces, byte? preferred, CancellationToken token)
    {
        var group = new Group(pid, serial);
        if (cache.TryGetValue(group, out var cached))
        {
            var value = await ReadAsync(cached.Path, cached.Tid, token).ConfigureAwait(false);
            if (value.Status == StatusOk) good[group] = cached;
            // A timeout is kept only from the collection and id that answered before. One cached
            // because another app's packets came back on it may be the wrong id: the #703
            // receiver answered 0x1f with 04 once the other app went quiet, and the cache then
            // showed an awake keyboard as asleep until a restart (a55613a1).
            bool provenCache = good.TryGetValue(group, out var answered) && Same(answered.Path, cached.Path) && answered.Tid == cached.Tid;
            if (value.Status is StatusOk or StatusForeign || value.Status == StatusTimeout && provenCache) return value;
            cache.Remove(group);
        }
        var tids = new List<byte>(); if (preferred is { } pref) tids.Add(pref); tids.AddRange(TransactionIds.Where(tid => !tids.Contains(tid)));
        double now = clock.UnixSeconds; good.TryGetValue(group, out var provenCandidate);
        Reading? timeout = null;
        foreach (var info in ifaces.OrderBy(info => Rank(pid, info)))
        {
            bool proven = provenCandidate is not null && Same(info.Path, provenCandidate.Path);
            if (!proven && dead.GetValueOrDefault(PathKey(info.Path)) > now) continue;
            diagnostics.Add($"  iface={info.InterfaceNumber} usage={info.UsagePage:x4}:{info.Usage:x4}");
            bool answered = false;
            foreach (var tid in tids)
            {
                var value = await ReadAsync(info.Path, tid, token).ConfigureAwait(false);
                if (value.Status is null) break;
                answered = true;
                if (value.Status == StatusOk) { good[group] = cache[group] = new(info.Path.ToArray(), tid); return value; }
                if (value.Status == StatusTimeout)
                {
                    timeout = new(StatusTimeout, null, null);
                    if (proven) { cache[group] = provenCandidate!; return timeout; }
                    continue;
                }
                if (value.Status == StatusForeign) { cache[group] = new(info.Path.ToArray(), tid); return new(StatusForeign, null, null); }
            }
            if (!answered && !proven) dead[PathKey(info.Path)] = now + 300;
        }
        return timeout;
    }
    public virtual async Task<Reading?> PollPaAsync(ushort? pid, string serial, IReadOnlyList<HidDeviceInfo> ifaces, CancellationToken token = default)
    {
        if (pid is not { } identity || !BlacksharkProtocol.IsPrimaryPid(identity) && identity != 0x0557) return null;
        var group = new Group(identity, serial); paCache.TryGetValue(group, out var cached);
        var candidates = ifaces.Where(info => BlacksharkProtocol.IsCandidate(info) && info.VendorId == VendorId && info.ProductId == identity);
        if (cached is not null) candidates = candidates.OrderBy(info => Same(info.Path, cached.Path) ? 0 : 1);
        Reading? offline = null, asleep = null;
        foreach (var info in candidates)
        {
            token.ThrowIfCancellationRequested();
            diagnostics.Add($"  [PA] iface={info.InterfaceNumber} usage={info.UsagePage:x4}:{info.Usage:x4}");
            var (state, level, charging) = await pa.ReadBatteryAsync(info.Path, diagnostics, token).ConfigureAwait(false);
            if (state == "ok")
            {
                paCache[group] = new(info.Path.ToArray(), 0);
                // Only the collection that actually answered PA, never a sibling with the same VID.
                if (identity == 0x0555 && info is { InterfaceNumber: 3, UsagePage: 0xff00, Usage: 1 } &&
                    charging.HasValue && ifaces.Count(i => i is { InterfaceNumber: 3, UsagePage: 0xff00, Usage: 1 }) == 1)
                    ChargePaths["razer:0555:" + serial] = info.Path.ToArray();
                return new(StatusOk, level, charging);
            }
            if (state == "offline") { paCache[group] = new(info.Path.ToArray(), 0); offline = new(StatusTimeout, null, null); break; }
            if (state == "nowake") asleep ??= new(StatusTimeout, null, null);
        }
        return offline ?? asleep;
    }
    protected virtual async Task<Reading?> Poll2020Async(IReadOnlyList<HidDeviceInfo> ifaces, CancellationToken token)
    {
        Reading? offline = null;
        foreach (var info in ifaces.Where(Blackshark2020Protocol.IsCandidate))
        {
            diagnostics.Add($"  [2020] iface={info.InterfaceNumber} usage=ff00:0001");
            var (state, level, charging) = await old.ReadBatteryAsync(info.Path, diagnostics, token).ConfigureAwait(false);
            if (state == "ok") return new(StatusOk, level, charging);
            if (state == "offline") offline = new(StatusTimeout, null, null);
        }
        return offline;
    }
    private Reading? PollChroma(IReadOnlyList<HidDeviceInfo> ifaces, CancellationToken token)
    {
        var candidates = ifaces.Where(BarracudaChromaProtocol.IsCandidate).ToArray();
        if (candidates.Length == 0) { diagnostics.Add($"  no interface-3 ff14:0001 collection among {ifaces.Count}"); return null; }
        var now = ProviderMonotonic.Resolve(null, clock);
        foreach (var info in candidates)
        {
            diagnostics.Add($"  [Chroma] iface={info.InterfaceNumber} usage={info.UsagePage:x4}:{info.Usage:x4}");
            if (BarracudaChromaProtocol.Read(transport, now, info.Path, diagnostics, token) is { } value) return new(StatusOk, value.Level, value.Charging);
        }
        return new(StatusTimeout, null, null);
    }
    private async Task<Reading?> PollV3Async(IReadOnlyList<HidDeviceInfo> ifaces, CancellationToken token)
    {
        var info = ifaces.FirstOrDefault(BlacksharkV3Protocol.IsCandidate);
        if (info is null) { diagnostics.Add($"  no ff14:0001 collection among {ifaces.Count}"); return null; }
        var path = PathKey(info.Path);
        diagnostics.Add($"  [V3] iface={info.InterfaceNumber} usage={info.UsagePage:x4}:{info.Usage:x4}");
        try
        {
            if (!v3.TryGetValue(path, out var session)) v3[path] = session = new(transport.OpenPath(info.Path), clock);
            var (level, charging) = await session.PollAsync(diagnostics, token).ConfigureAwait(false);
            return level is null ? new(StatusTimeout, null, null) : new(StatusOk, level, charging);
        }
        catch (Exception error) when (error is IOException or ArgumentException)
        {
            diagnostics.Add("    HID: " + error.Message);
            if (v3.Remove(path, out var stale)) stale.Dispose(); return null;
        }
    }
    // The coordinator owns the ordinary lease. Reuse the exact proven PA path;
    // no enumeration or fallback to another collection on a missed confirmation.
    internal async Task<IReadOnlyList<DeviceStatus>> ConfirmChargeAsync(BlacksharkChargeReader reader,
        bool expected, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        var token = linked.Token;
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!ChargePaths.TryGetValue(reader.Key, out var path) || !Same(path, reader.Path)) return [];
            var (state, level, charging) = await pa.ReadBatteryAsync(path, [], token).ConfigureAwait(false);
            if (state != "ok" || level is not (>= 0 and <= 100) || charging != expected) return [];
            token.ThrowIfCancellationRequested();
            last[reader.Key] = (level.Value, expected, clock.UnixSeconds);
            return [new(reader.Key, known[0x0555].Name, level, expected, true, "razer", Kind: "headset")];
        }
        finally { pollGate.Release(); }
    }

    private void CloseV3() { foreach (var session in v3.Values) session.Dispose(); v3.Clear(); }
    private void CloseV3(IEnumerable<HidDeviceInfo> ifaces) { foreach (var info in ifaces) if (v3.Remove(PathKey(info.Path), out var session)) session.Dispose(); }
    // No thread writes/no finalizer device commands. The host currently ends
    // this provider with the process; OS closes handles at Exit. Explicit owners
    // can dispose it; unplug/read error/cancel close persistent collections too.
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        pollGate.Wait();
        try { CloseV3(); } finally { pollGate.Release(); }
    }
}
