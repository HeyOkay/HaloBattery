using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/keychron.py + test_keychron.py. Protocol: csutcliff/
// keychron-battery-dkms; captured Link-KM270/Ultra-Link8K373 B3/06 status.
// Output retry ONLY FFC1:0001. No VIA/keyboard/unrelated collection fallback.
// Python #575 adds the BatteryHub 1.1.1 src/drivers/keychron.cpp families (GPL-3.0-or-later;
// protocol reference only), all read-only: D038 4K Link FF0A:0001 41 00 81 01 (level byte 6,
// state byte 5); D030/D031 1K Link page 008C feature 51/06 (level byte 11, charge byte 12);
// D029 Link-KM mouse on the B3 06 path; 0A50 K5 Max FF60:0061 B2 slots then A4 (level byte 1,
// state byte 4); 1260 Q6 Ultra 8K FF60:0061 B2 slots then A7 31 (level byte 2, charge byte 3).
public sealed class KeychronProvider : IDeviceProvider
{
    // D049-D056 and D060: the other mice of Keychron's 8K line on their USB cable, read with the
    // same output B3 06 -> B4 06 exchange on FFC1:0001 as the M5 (D048). Ids and names from
    // qu1ncky/BatteryTray src/providers/devices/mice_platforms.rs @0d0cb99 (MIT), which takes
    // them from the Keychron Launcher's 8K list (D060 from OpenMouse). Unverified there and in Halo.
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string>
    { [0xd028] = "Keychron Ultra-Link 8K", [0xd048] = "Keychron M5", [0xd026] = "Keychron Nape Pro",
      [0xd029] = "Keychron Link-KM mouse",
      [0xd049] = "Keychron M6 8K", [0xd050] = "Keychron M3 8K", [0xd051] = "Keychron M3 Mini 8K",
      [0xd052] = "Keychron M2 8K", [0xd053] = "Keychron M4 8K", [0xd054] = "Keychron M1 8K",
      [0xd055] = "Keychron M2 Mini 8K", [0xd056] = "Keychron M7 8K", [0xd060] = "Keychron M6" };
    public const ushort FourK = 0xd038, LinkKmMouse = 0xd029, RawUsagePage = 0xff60, RawUsage = 0x0061;
    public static IReadOnlyList<ushort> LegacyPids { get; } = [0xd030, 0xd031];
    public static IReadOnlyList<ushort> KeyboardPids { get; } = [0x0a50, 0x1260];
    // More receivers whose mice take the same B3 06 status as Pids (level in bits 0-6 of r[20], bit 7 charging).
    // Ids and names from the "Bridge" receivers of Keychron Launcher's product list as recorded by
    // OpenMouse-Project/mouse-protocol src/keychron/index.ts @fbb6b751 (AGPL-3.0, facts only), whose 8K driver
    // (src/drivers/keychron/mouse-8k-hid.ts) reads any 3434 FFC1:0001 collection that way. That these three
    // publish FFC1:0001 is inferred there, not tested; Halo has not tested them either. So they are asked on
    // FFC1:0001 only (BridgePicks): the legacy Picks() fallback to any vendor page on interface 4 stays with the
    // ids in Pids, since nothing documents B3 06 on another collection of these receivers.
    public static IReadOnlyDictionary<ushort, string> BridgeReceiverPids { get; } = new Dictionary<ushort, string>
    { [0xd05a] = "Keychron TurboLink 8K", [0xd027] = "Keychron Receiver", [0xd024] = "CANDYSIGN Link" };
    // Launcher's "8k_nordic" family (nRF54L): Ultra-Link 8K receivers D05B / D078 and the G3 Air / LM7 Air on
    // their cable, all on FF0A:0001 with the 4K framing. OpenMouse mouse-protocol src/keychron/index.ts and
    // src/drivers/keychron/mouse-8k-nordic-hid.ts @fbb6b751 (AGPL-3.0, facts only), decoded from Launcher and
    // not confirmed on hardware there or in Halo.
    public static IReadOnlyList<ushort> NordicReceiverPids { get; } = [0xd05b, 0xd078];
    public static IReadOnlyDictionary<ushort, string> NordicMice { get; } = new Dictionary<ushort, string>
    { [0xd077] = "Keychron G3 Air", [0x2801] = "Keychron LM7 Air" };
    public const double NordicSendWindowSeconds = 0.5;
    public const int NordicRoutedSends = 4;
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, string> aliases = new(StringComparer.Ordinal);
    public string Name => "keychron";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public IReadOnlyDictionary<string, string> LegacyKeyAliases => new Dictionary<string, string>(aliases, StringComparer.Ordinal);
    public KeychronProvider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null, Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        monotonic = monotonicSeconds ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    }
    public static byte[] MakeRequest() { var r = new byte[64]; r[0] = 0xb3; r[1] = 6; return r; }
    public static (int Level, bool Charging)? ParseLevel(ReadOnlySpan<byte> r)
    { if (r.Length <= 20 || r[0] != 0xb4 || r[1] != 6 || (r[20] & 127) > 100) return null; return (r[20] & 127, (r[20] & 128) != 0); }
    public static string Identity(HidDeviceInfo info)
    { var input = new byte[5 + info.Path.Length]; "path:"u8.CopyTo(input); info.Path.CopyTo(input, 5); return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant(); }
    public static bool IsBatteryCollection(HidDeviceInfo d) => OutputFallbackAllowed(d) || d.InterfaceNumber == 4 && d.UsagePage >= 0xff00 && d.UsagePage != 0xff60;
    public static bool OutputFallbackAllowed(HidDeviceInfo d) => d.UsagePage == 0xffc1 && d.Usage == 1;
    public IReadOnlyList<HidDeviceInfo> Picks(IReadOnlyList<HidDeviceInfo> infos)
    {
        var vendor4 = infos.Where(d => d.InterfaceNumber == 4 && IsBatteryCollection(d)).ToArray();
        if (vendor4.Length > 0) return vendor4;
        var battery = infos.Where(IsBatteryCollection).ToArray();
        if (battery.Length > 0) diagnostics.Add($"  no interface 4 vendor collection; using iface={battery[0].InterfaceNumber} {battery[0].UsagePage:x4}:{battery[0].Usage:x4}");
        return battery;
    }
    /// <summary>Collections of a BridgeReceiverPids receiver that get B3 06: FFC1:0001 only, on any interface.</summary>
    public static IReadOnlyList<HidDeviceInfo> BridgePicks(IReadOnlyList<HidDeviceInfo> infos) => infos.Where(OutputFallbackAllowed).ToArray();
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private int Send(IHidDevice dev, bool feature, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int result;
        try { result = feature ? dev.SendFeatureReport(MakeRequest()) : dev.Write(MakeRequest()); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { result = -1; }
        token.ThrowIfCancellationRequested(); return result;
    }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = LegacyKeyAliases;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { aliases.Clear(); foreach (var item in before) aliases[item.Key] = item.Value; throw; }
        finally { gate.Release(); }
    }
    public Task<(int Level, bool Charging)?> QueryAsync(HidDeviceInfo info, CancellationToken cancellationToken = default) => Guarded(() => Query(info, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<(int Level, bool Charging)?> Query(HidDeviceInfo d, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
            bool outputOk = OutputFallbackAllowed(d);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt != 0) { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.1), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
                int sent = -1;
                try { sent = Send(dev, true, token); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  attempt {attempt + 1} feature send: {e.Message}"); }
                bool featureOk = sent >= 0; byte[]? reply = null;
                if (!featureOk) diagnostics.Add($"  attempt {attempt + 1} feature refused ({sent})" + (outputOk ? "; trying output" : ""));
                if (featureOk)
                {
                    try { token.ThrowIfCancellationRequested(); reply = dev.Read(64, 500); token.ThrowIfCancellationRequested(); }
                    catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  attempt {attempt + 1} feature read: {e.Message}"); return null; }
                }
                if (featureOk && reply is { Length: 0 } && outputOk)
                { diagnostics.Add($"  attempt {attempt + 1}: feature accepted, no reply; trying output"); featureOk = false; }
                if (!featureOk)
                {
                    if (!outputOk) continue;
                    try { sent = Send(dev, false, token); }
                    catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  attempt {attempt + 1} output send: {e.Message}"); continue; }
                    if (sent < 0) { diagnostics.Add($"  attempt {attempt + 1} output refused ({sent})"); continue; }
                    try { token.ThrowIfCancellationRequested(); reply = dev.Read(64, 500); token.ThrowIfCancellationRequested(); }
                    catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  attempt {attempt + 1} output read: {e.Message}"); return null; }
                }
                if (reply is null || reply.Length == 0) { diagnostics.Add($"  attempt {attempt + 1}: no reply"); continue; }
                diagnostics.Add($"  attempt {attempt + 1} reply: " + Convert.ToHexString(reply));
                if (ParseLevel(reply) is { } parsed) return parsed;
            }
            diagnostics.Add("  no usable level in the replies"); return null;
        }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    // --- Keychron models added from BatteryHub 1.1.1's keychron.cpp (Python #575) ---------
    public static byte[] StripId(ReadOnlySpan<byte> report) => (report.Length == 65 && report[0] == 0x00 ? report[1..] : report).ToArray();
    public static byte[] Make4kRequest(byte command, byte sub = 0x01)
    {
        var wire = new byte[1 + 64]; wire[1] = command; wire[3] = 0x81; wire[4] = sub;
        int sum = 0; for (int i = 1; i < 64; i++) sum += wire[i];
        wire[64] = (byte)((0xa1 - sum) & 0xff); return wire;
    }
    public static (int Level, bool Charging)? Parse4k(ReadOnlySpan<byte> reply) => Parse4kState(reply) is { } s ? (s.Level, s.Charging) : null;
    // State byte 5 as OpenMouse mouse-protocol src/drivers/keychron/mouse-4k-hid.ts @fbb6b751 (AGPL-3.0, facts
    // only) maps it: 1 or 3 = charging, 2 = full (on power), anything else = on battery.
    public static (int Level, bool Charging, bool Full)? Parse4kState(ReadOnlySpan<byte> reply)
    {
        var b = StripId(reply);
        if (b.Length < 13 || b[0] != 0x41 || b[3] != 0x01) return null;
        if (b[6] is < 1 or > 100) return null;
        return (b[6], b[5] is 1 or 2 or 3, b[5] == 2);
    }
    /// <summary>8K Nordic status 01/81/01: byte 10 = state (1 charging, 2 full, 3 or anything else none),
    /// byte 11 = percent. Through a receiver the reply echoes 41 (routed), on the cable 01.</summary>
    public static (int Level, bool Charging, bool Full)? ParseNordic(ReadOnlySpan<byte> reply, bool routed)
    {
        var b = StripId(reply);
        if (b.Length < 12 || b[0] != (routed ? 0x41 : 0x01) || b[3] != 0x01) return null;
        if (b[11] is < 1 or > 100) return null;
        return (b[11], b[10] is 1 or 2, b[10] == 2);
    }
    /// <summary>(mouse pid, percent, charging) from the D030/D031 feature reply.</summary>
    public static (int MousePid, int Level, bool Charging)? ParseLegacy(ReadOnlySpan<byte> reply)
    {
        var b = StripId(reply);
        if (b.Length < 13 || b[0] != 0x51 || b[1] != 0x06 || b[2] != 0x01) return null;
        if ((b[4] | (b[5] << 8)) != 0x3434 || b[11] > 100) return null;
        return (b[6] | (b[7] << 8), b[11], b[12] == 0x01);
    }
    public static (int Level, bool Charging)? ParseRawKeyboard(ReadOnlySpan<byte> reply, int pid)
    {
        var b = reply.Length > 0 && reply[0] == 0x00 ? reply[1..] : reply;
        if (pid == 0x1260)
        {
            if (b.Length < 4 || b[0] != 0xa7 || b[1] != 0x31 || b[2] > 100) return null;
            return (b[2], b[3] != 0);
        }
        if (b.Length < 5) return null;
        if (b[0] != 0xa4 || b[1] > 100) return null;
        return (b[1], b[4] == 1);
    }
    public static string KeyboardName(int pid) => pid == 0x1260 ? "Keychron Q6 Ultra 8K" : "Keychron K5 Max";
    public static string LegacyName(int pid) => pid switch
    {
        0xd032 or 0xd033 => "Keychron M3", 0xd035 => "Keychron M1", 0xd036 or 0xd03e => "Keychron M3 mini",
        0xd03b => "Keychron M2", 0xd03d => "Keychron M2 mini", 0xd03f => "Keychron M6", 0xd044 => "Keychron M7",
        _ => "Keychron mouse",
    };
    public static int? SlotPid(ReadOnlySpan<byte> reply, IReadOnlySet<int> wanted)
    {
        var b = reply.Length > 0 && reply[0] == 0x00 ? reply[1..] : reply;
        if (b.Length < 2 || b[0] != 0xb2) return null;
        int slots = Math.Min((int)b[1], 5);
        for (int i = 0; i < slots; i++)
        {
            int off = 2 + 5 * i;
            if (off + 4 >= b.Length) break;
            int vid = b[off] | (b[off + 1] << 8), pid = b[off + 2] | (b[off + 3] << 8);
            if (vid == 0x3434 && wanted.Contains(pid) && b[off + 4] == 1) return pid;
        }
        return null;
    }
    // Python: set(range(0x0A50, 0x0A59)) | {0x1260}
    private static readonly IReadOnlySet<int> ReceiverKeyboardPids = Enumerable.Range(0x0a50, 9).Append(0x1260).ToHashSet();
    private void WriteIgnoringNativeError(IHidDevice dev, byte[] report)
    { try { dev.Write(report); } catch (IOException) when (nativeWriteErrorsAsNegative) { } }
    private byte[]? RawQuery(IHidDevice dev, byte[] command, double timeout, CancellationToken token)
    {
        for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (dev.Read(33, 30).Length == 0) break; }
        var request = new byte[1 + 32]; command.CopyTo(request, 1);
        token.ThrowIfCancellationRequested(); WriteIgnoringNativeError(dev, request);
        int reads = Math.Max(2, (int)(timeout / 0.1));
        for (int i = 0; i < reads; i++)
        {
            token.ThrowIfCancellationRequested(); var b = dev.Read(33, 100); token.ThrowIfCancellationRequested();
            if (b.Length == 0) continue;
            if (b.AsSpan().StartsWith(command) || (b.Length > command.Length && b.AsSpan(1).StartsWith(command))) return b;
        }
        return null;
    }
    private (int Level, bool Charging, bool Full, string Name)? Read4k(HidDeviceInfo d, CancellationToken token)
    {
        IHidDevice dev;
        try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  [4K] open: " + e.Message); return null; }
        try
        {
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (dev.Read(64, 30).Length == 0) break; }
            token.ThrowIfCancellationRequested(); WriteIgnoringNativeError(dev, Make4kRequest(0x01));
            byte[] first = []; double deadline = monotonic() + 0.6;
            while (monotonic() < deadline) { token.ThrowIfCancellationRequested(); first = dev.Read(64, 100); if (first.Length != 0) break; }
            var b = StripId(first);
            if (b.Length < 8 || b[0] != 0x01 || b[3] != 0x01) { diagnostics.Add("  [4K] no 01 reply"); return null; }
            int tag = b[6] | (b[7] << 8);
            if (tag is 0x3434 or 0x362d) { diagnostics.Add("  [4K] receiver answered as 8K; not the 4K layout"); return null; }
            token.ThrowIfCancellationRequested(); WriteIgnoringNativeError(dev, Make4kRequest(0x41));
            deadline = monotonic() + 0.6;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); var reply = dev.Read(64, 100);
                if (reply.Length != 0 && Parse4kState(reply) is { } parsed) return (parsed.Level, parsed.Charging, parsed.Full, "Keychron 4K mouse");
            }
            diagnostics.Add("  [4K] no 41 battery reply"); return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  [4K] query: " + e.Message); return null; }
        finally { try { dev.Dispose(); } catch { } }
    }
    // 8K Nordic: a receiver answers the unrouted 01 handshake itself, with VID 3434 or 362D (Lemokey) in bytes 6-7
    // and the paired mouse's pid in 8-9; the battery is then the routed 41 status, sent again up to three times
    // while unanswered (Launcher's receiver queue, per the source). A mouse on its cable answers 01 once.
    private (int Level, bool Charging, bool Full, string Name)? ReadNordic(HidDeviceInfo d, bool receiver, CancellationToken token)
    {
        IHidDevice dev;
        try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  [8K Nordic] open: " + e.Message); return null; }
        try
        {
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (dev.Read(64, 30).Length == 0) break; }
            string name = NordicMice.GetValueOrDefault(d.ProductId, "Keychron 8K mouse");
            if (receiver)
            {
                token.ThrowIfCancellationRequested(); WriteIgnoringNativeError(dev, Make4kRequest(0x01));
                byte[]? hello = null; double until = monotonic() + NordicSendWindowSeconds;
                while (hello is null && monotonic() < until)
                {
                    token.ThrowIfCancellationRequested(); var b = StripId(dev.Read(64, 100));
                    if (b.Length >= 10 && b[0] == 0x01 && b[3] == 0x01) hello = b;
                }
                if (hello is null) { diagnostics.Add("  [8K Nordic] no 01 reply"); return null; }
                int tag = hello[6] | (hello[7] << 8), mouse = hello[8] | (hello[9] << 8);
                if (tag is not (0x3434 or 0x362d)) { diagnostics.Add($"  [8K Nordic] receiver reports no paired 8K Nordic mouse (tag {tag:x4})"); return null; }
                name = NordicMice.GetValueOrDefault((ushort)mouse, "Keychron 8K mouse");
                diagnostics.Add($"  [8K Nordic] paired mouse {tag:x4}:{mouse:x4}");
            }
            byte command = receiver ? (byte)0x41 : (byte)0x01;
            int sends = receiver ? NordicRoutedSends : 1;
            for (int send = 0; send < sends; send++)
            {
                token.ThrowIfCancellationRequested(); WriteIgnoringNativeError(dev, Make4kRequest(command));
                double until = monotonic() + NordicSendWindowSeconds;
                while (monotonic() < until)
                {
                    token.ThrowIfCancellationRequested(); var reply = dev.Read(64, 100);
                    if (reply.Length == 0) continue;
                    if (ParseNordic(reply, receiver) is { } parsed)
                    {
                        diagnostics.Add($"  [8K Nordic] status: {Convert.ToHexString(StripId(reply).AsSpan(0, 12))}");
                        return (parsed.Level, parsed.Charging, parsed.Full, name);
                    }
                }
            }
            diagnostics.Add($"  [8K Nordic] no {command:x2} status reply after {sends} send(s)"); return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  [8K Nordic] query: " + e.Message); return null; }
        finally { try { dev.Dispose(); } catch { } }
    }
    private static readonly int[] LegacyFeatureLengths = [1001, 65];
    private async Task<(int MousePid, int Level, bool Charging)?> ReadLegacy(HidDeviceInfo d, CancellationToken token)
    {
        IHidDevice dev;
        try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  [1K] open: " + e.Message); return null; }
        try
        {
            try { dev.SendFeatureReport([0x51, 0x06]); }
            catch (IOException) when (nativeWriteErrorsAsNegative) { }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  [1K] feature send: " + e.Message); return null; }
            byte[] reply = [];
            for (int attempt = 0; attempt < 5; attempt++)
            {
                token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(0.04), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                foreach (int length in LegacyFeatureLengths)
                {
                    try { reply = dev.GetFeatureReport(0x51, length); }
                    catch (Exception e) when (IsIo(e)) { reply = []; continue; }
                    if (reply.Length != 0) break;
                }
                if (reply.Length != 0) break;
            }
            var parsed = reply.Length != 0 ? ParseLegacy(reply) : null;
            if (parsed is null) { diagnostics.Add("  [1K] no 51/06 reply"); return null; }
            return parsed;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  [1K] query: " + e.Message); return null; }
        finally { try { dev.Dispose(); } catch { } }
    }
    private (int KeyboardPid, int Level, bool Charging)? ReadKeyboard(HidDeviceInfo d, int? pid, bool viaReceiver, CancellationToken token)
    {
        IHidDevice dev;
        try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  [keyboard] open: " + e.Message); return null; }
        try
        {
            int? keyboardPid = pid;
            if (viaReceiver)
            {
                var slots = RawQuery(dev, [0xb2], 0.3, token);
                keyboardPid = slots is not null ? SlotPid(slots, ReceiverKeyboardPids) : null;
                if (keyboardPid is null) { diagnostics.Add("  [keyboard] no keyboard in the receiver slots"); return null; }
            }
            if (keyboardPid is not int kb) return null;
            byte[] command = kb == 0x1260 ? [0xa7, 0x31] : [0xa4];
            var reply = RawQuery(dev, command, 0.4, token);
            if (reply is null && kb != 0x1260) reply = RawQuery(dev, command, 0.4, token);   // first one wakes the link
            var parsed = reply is { Length: > 0 } ? ParseRawKeyboard(reply, kb) : null;
            if (parsed is not { } value) { diagnostics.Add($"  [keyboard] no reply for {kb:x4}"); return null; }
            return (kb, value.Level, value.Charging);
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  [keyboard] query: " + e.Message); return null; }
        finally { try { dev.Dispose(); } catch { } }
    }
    private async Task<List<DeviceStatus>> Special(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var output = new List<DeviceStatus>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddKeyboard((int KeyboardPid, int Level, bool Charging)? got)
        {
            if (got is not { } k) return;
            string key = $"keychron-kb:{k.KeyboardPid:x4}";
            if (seen.Add(key)) output.Add(new(key, KeyboardName(k.KeyboardPid), k.Level, k.Charging, true, Name, Kind: "keyboard"));
        }
        // 4K Link receiver
        if (infos.FirstOrDefault(x => x.ProductId == FourK && x.UsagePage == 0xff0a && x.Usage == 0x0001) is { } fourK
            && Read4k(fourK, token) is { } mouse)
            output.Add(new($"keychron:{FourK:x4}:{Identity(fourK)}", mouse.Name, mouse.Level, mouse.Charging, true, Name, Kind: "mouse", Full: mouse.Full));
        // 8K Nordic receivers and mice on their cable, each collection under its own key
        foreach (var nordic in infos.Where(x => (NordicReceiverPids.Contains(x.ProductId) || NordicMice.ContainsKey(x.ProductId)) && x.UsagePage == 0xff0a && x.Usage == 0x0001))
        {
            bool receiver = NordicReceiverPids.Contains(nordic.ProductId);
            if (ReadNordic(nordic, receiver, token) is { } got)
                output.Add(new($"keychron:{nordic.ProductId:x4}:{Identity(nordic)}", got.Name, got.Level, got.Charging, true, Name, Kind: "mouse",
                    Via: receiver ? "" : "USB cable", Full: got.Full));
        }
        // 1K receivers: mouse via feature 51/06 and K5 Max via raw A4
        foreach (var pid in LegacyPids)
        {
            if (infos.FirstOrDefault(x => x.ProductId == pid && x.UsagePage == 0x008c) is { } legacy
                && await ReadLegacy(legacy, token).ConfigureAwait(false) is { } got)
                output.Add(new($"keychron:{pid:x4}:{got.MousePid:x4}", LegacyName(got.MousePid), got.Level, got.Charging, true, Name, Kind: "mouse"));
            if (infos.FirstOrDefault(x => x.ProductId == pid && x.UsagePage == RawUsagePage && x.Usage == RawUsage) is { } raw)
                AddKeyboard(ReadKeyboard(raw, null, true, token));
        }
        // Q6 Ultra 8K behind the Ultra-Link 8K receiver
        if (infos.FirstOrDefault(x => x.ProductId == 0xd028 && x.UsagePage == RawUsagePage && x.Usage == RawUsage
                && (x.Product ?? "").ToLowerInvariant().Contains("keychron", StringComparison.Ordinal)) is { } ultra)
            AddKeyboard(ReadKeyboard(ultra, null, true, token));
        // Keyboards on their USB cable
        foreach (var pid in KeyboardPids)
            if (infos.FirstOrDefault(x => x.ProductId == pid && x.UsagePage == RawUsagePage && x.Usage == RawUsage) is { } cable)
                AddKeyboard(ReadKeyboard(cable, pid, false, token));
        return output;
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); aliases.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x3434); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>();
        output.AddRange(await Special(infos, token).ConfigureAwait(false));
        foreach (var item in Pids.Concat(BridgeReceiverPids))
        {
            var mine = infos.Where(d => d.ProductId == item.Key).ToArray(); if (mine.Length == 0) continue;
            bool bridge = BridgeReceiverPids.ContainsKey(item.Key);
            var candidates = bridge ? BridgePicks(mine) : Picks(mine); int found = 0;
            if (candidates.Count == 0) diagnostics.Add($"[Keychron] pid={item.Key:x4} '{item.Value}': no battery collection ("
                + (bridge ? "ffc1:0001" : "ffc1:0001, or a vendor page on interface 4") + $") among {mine.Length}; nothing opened");
            foreach (var d in candidates)
            {
                diagnostics.Add($"[Keychron] pid={item.Key:x4} '{item.Value}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
                (int Level, bool Charging)? got;
                try { got = await Query(d, token).ConfigureAwait(false); }
                catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add($"  iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}: {e.Message}"); continue; }
                token.ThrowIfCancellationRequested(); if (got is not { } reading) continue; found++;
                output.Add(new($"keychron:{item.Key:x4}:{Identity(d)}", item.Value, reading.Level, reading.Charging, true, Name));
            }
            if (candidates.Count == 1 && found == 1) aliases[$"keychron:{item.Key:x4}"] = output[^1].Key;
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
