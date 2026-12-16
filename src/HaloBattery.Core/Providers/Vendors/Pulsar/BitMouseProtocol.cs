using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Pulsar;

// providers/atk_bitmouse.py; OpenMouse src/bitmouse/index.ts at5a4f643 and
// noosxe/atk-tool PR15 hardware capture. Only commands7/15 used by ReadPower.
// Sequence byte3 and bytes beyond payload length are NOT charge or voltage.
public sealed class BitMouseProtocol
{
    // #671: 373b:11dc "NK mouse 8K NANO dongle" sits next to 1216 in ATK HUB 3.2.35's
    // BITMOUSE receiver filters (usage page 0xff05, usage 1); #575: ATK Zero ids
    // (BatteryHub port). Order is providers/atk_bitmouse.py PIDS.
    public static IReadOnlyDictionary<(ushort Vid, ushort Pid), string> Pids { get; } = new Dictionary<(ushort, ushort), string>
    {
        [(0x373b, 0x1216)] = "ATK VXE NK mouse (2.4 GHz)",
        [(0x373b, 0x11dc)] = "ATK VXE NK mouse (8K receiver)",
        [(0x373b, 0x1154)] = "ATK Zero (wired)",
        [(0x373b, 0x124f)] = "ATK Zero (8K receiver)",
        [(0x373b, 0x1155)] = "ATK Zero (2.4 GHz receiver)",
        // BatteryHub 1.1.4 src/drivers/atk_bitmouse.cpp kNkCable @ 1f964ae1 (krisgfx9/Wireless-
        // Device-Battery-Monitor, GPL-3.0; clean-room port; BatteryHub PR #100): the VXE R1 NK on
        // its USB-C cable answers the same NearLink frames (target 01) on FF05:0001. It reports
        // under the NANO dongle's key (PulsarProvider.ReceiverOf).
        [(0x373b, 0x124c)] = "VXE R1 NK (wired)",
        // OpenMouse-Project/mouse-protocol src/bitmouse/index.ts BITMOUSE_PRODUCTS @fbb6b751 (AGPL-3.0,
        // facts only; ATK HUB's BITMOUSE filter list): the same 63-byte report-8 frames on FF05:0001,
        // command 07 level, command 0F charging (1 = charging). Untested here; the source tested the
        // ATK ZERO, the VXE R1 NK (124C cable + 1216 receiver) and the A9 Plus 2.0+ (1263 cable).
        // Generic receivers, shared by several mice, so the names stay neutral (target 1, like 1216):
        [(0x373b, 0x1290)] = "ATK VXE mouse (8K receiver)",
        [(0x373b, 0x1291)] = "ATK VXE mouse (8K NANO receiver)",
        [(0x373b, 0x12af)] = "ATK VXE mouse (8K NANO receiver)",
        [(0x373b, 0x12cd)] = "ATK VXE mouse (8K NANO receiver)",
        [(0x373b, 0x12d1)] = "ATK VXE mouse (8K TOWER receiver)",
        [(0x373b, 0x12ea)] = "ATK VXE mouse (8K receiver)",
        [(0x373b, 0x1302)] = "ATK VXE mouse (8K receiver)",
        [(0x373b, 0x1315)] = "ATK VXE mouse (8K NANO receiver)",
        [(0x373b, 0x1332)] = "ATK VXE mouse (8K receiver)",
        [(0x373b, 0x133e)] = "ATK VXE mouse (8K NANO receiver)",
        [(0x373b, 0x133f)] = "ATK VXE NK mouse (NANO receiver)",
        [(0x373b, 0x1346)] = "ATK VXE mouse (8K receiver)",
        [(0x373b, 0x1347)] = "ATK VXE mouse (8K NANO receiver)",
        [(0x373b, 0x1348)] = "ATK VXE mouse (8K NANO receiver)",
        [(0x373b, 0x134b)] = "ATK VXE mouse (8K receiver)",
        [(0x373b, 0x1375)] = "ATK VXE mouse (8K receiver)",
        // The mice on their own USB cable (CableTargetZero: asked on target 0):
        [(0x373b, 0x11db)] = "ATK A9 Pro Max 2.0 NK (wired)",
        [(0x373b, 0x1211)] = "ATK A9 Ultimate 3.0 (wired)",
        [(0x373b, 0x1213)] = "VXE V3 NK (wired)",
        [(0x373b, 0x1214)] = "VXE V3 PRO NK (wired)",
        [(0x373b, 0x1215)] = "VXE V3 Plus (wired)",
        [(0x373b, 0x1222)] = "ATK A9 SE NK (wired)",
        [(0x373b, 0x1223)] = "ATK A9 2.0 NK (wired)",
        [(0x373b, 0x1224)] = "ATK A9 Plus NK (wired)",
        [(0x373b, 0x123a)] = "ATK Ghost Ultimate (wired)",
        [(0x373b, 0x124d)] = "VXE R1 S NK (wired)",
        [(0x373b, 0x1251)] = "ATK A9 Mini + (wired)",
        [(0x373b, 0x1263)] = "ATK A9 Plus 2.0+ (wired)",
        [(0x373b, 0x1264)] = "ATK A9 Pro Max 2.0 NK (wired)",
        [(0x373b, 0x1268)] = "ATK A9 Mini (wired)",
        [(0x373b, 0x127b)] = "VXE V3 PRO Max (wired)",
        [(0x373b, 0x1287)] = "ATK A9 Ultimate + (wired)",
        [(0x373b, 0x1288)] = "ATK A9 Air + (wired)",
        [(0x373b, 0x128f)] = "ATK A9 ULTRA MAX 2.0 + (wired)",
        [(0x373b, 0x1299)] = "ATK X1 SE Nearlink (wired)",
        [(0x373b, 0x129a)] = "VXE R1 PRO MAX 2.0 NK (wired)",
        [(0x373b, 0x129e)] = "ATK ZERO + (wired)",
        [(0x373b, 0x12a3)] = "ATK mouse (wired)",
        [(0x373b, 0x12b1)] = "VXE R2 SE NK (wired)",
        [(0x373b, 0x12ce)] = "ATK PHANTOM ULTIMATE (wired)",
        [(0x373b, 0x12d0)] = "ATK A9 NB ULTRA (wired)",
        [(0x373b, 0x12d2)] = "VXE V3 NK (wired)",
        [(0x373b, 0x12d8)] = "ATK mouse (wired)",
        [(0x373b, 0x12d9)] = "ATK X1 ULTIMATE 2.0+ (wired)",
        [(0x373b, 0x12dc)] = "VXE R1 SE+ (wired)",
        [(0x373b, 0x12de)] = "ATK X1 Ultra Max 2.0 + Tri-Mode (wired)",
        [(0x373b, 0x12e1)] = "ATK mouse (wired)",
        [(0x373b, 0x12e3)] = "ATK U2 Plus NK (wired)",
        [(0x373b, 0x12ec)] = "ATK X1 Air+ (wired)",
        [(0x373b, 0x12f1)] = "ATK A9 Ultimate + (wired)",
        [(0x373b, 0x1300)] = "ATK A9 Plus NK (wired)",
        [(0x373b, 0x1301)] = "ATK A9 Pro Max 2.0 NK (wired)",
        [(0x373b, 0x1304)] = "ATK F1 V3 ULTIMATE+ (wired)",
        [(0x373b, 0x1305)] = "ATK A9 3.0 NK (wired)",
        [(0x373b, 0x1306)] = "VXE V3 PRO NK (wired)",
        [(0x373b, 0x1307)] = "ATK F1 V3 ULTRA MAX (wired)",
        [(0x373b, 0x1308)] = "ATK F1 V3 ULTIMATE+ (wired)",
        [(0x373b, 0x130b)] = "ATK mouse (wired)",
        [(0x373b, 0x130e)] = "ATK X1 SE NK (wired)",
        [(0x373b, 0x130f)] = "ATK A9 SE 3.0 NK (wired)",
        [(0x373b, 0x1310)] = "VXE R1 S NK (wired)",
        [(0x373b, 0x1311)] = "VXE R1 NK (wired)",
        [(0x373b, 0x1312)] = "ATK PHANTOM ULTIMATE (wired)",
        [(0x373b, 0x1314)] = "ATK A9 Ultimate (wired)",
        [(0x373b, 0x1324)] = "ATK mouse (wired)",
        [(0x373b, 0x1325)] = "ATK mouse (wired)",
        [(0x373b, 0x1326)] = "ATK mouse (wired)",
        [(0x373b, 0x1331)] = "ATK ZERO + GENGAR EDITION (wired)",
        [(0x373b, 0x1337)] = "ATK A9 Plus 3.0 NK (wired)",
        [(0x373b, 0x1338)] = "ATK A9 Pro Max 3.0 NK (wired)",
        [(0x373b, 0x133c)] = "ATK mouse (wired)",
        [(0x373b, 0x133d)] = "ATK mouse (wired)",
        [(0x373b, 0x1343)] = "ATK A9 Air (wired)",
        [(0x373b, 0x1344)] = "ATK F1 V3 ULTIMATE (wired)",
        [(0x373b, 0x1345)] = "ATK F1 V3 ULTIMATE+ (wired)",
        [(0x373b, 0x134c)] = "ATK mouse (wired)",
        [(0x373b, 0x134d)] = "ATK A9 SE 3.0 NK (wired)",
        [(0x373b, 0x134e)] = "ATK A9 3.0 NK (wired)",
        [(0x373b, 0x134f)] = "ATK A9 Plus 3.0 NK (wired)",
        [(0x373b, 0x1350)] = "ATK A9 Pro Max 3.0 NK (wired)",
        [(0x373b, 0x1357)] = "ATK mouse (wired)",
        [(0x373b, 0x135a)] = "ATK mouse (wired)",
        [(0x373b, 0x135b)] = "VXE R1 S NK (wired)",
        [(0x373b, 0x135c)] = "VXE R1 NK (wired)",
        [(0x373b, 0x135d)] = "VXE V3 NK (wired)",
        [(0x373b, 0x135e)] = "ATK mouse (wired)",
        [(0x373b, 0x1366)] = "VXE V3 Silent NK (wired)",
        [(0x373b, 0x1367)] = "VXE V3 Pro Silent NK (wired)",
        [(0x373b, 0x1368)] = "VXE R1 SE+ (wired)",
        [(0x373b, 0x1369)] = "ATK mouse (wired)",
        [(0x373b, 0x1371)] = "ATK mouse (wired)",
        [(0x373b, 0x1372)] = "ATK mouse (wired)",
        [(0x373b, 0x1374)] = "ATK mouse (wired)",
        [(0x373b, 0x1376)] = "ATK X1 V3 SE NK (wired)",
        [(0x373b, 0x137e)] = "ATK PHANTOM ULTIMATE (wired)",
        [(0x373b, 0x1385)] = "ATK mouse (wired)",
    };
    /// <summary>OpenMouse src/drivers/atk/bitmouse-hid.ts (target getter) and docs/vxe-r1-nk-testing.md
    /// @fbb6b751: a mouse on its own cable is addressed on target 0 (captured on the VXE R1 NK cable:
    /// level 88, charging 01), a mouse behind a receiver on target 1. Only the cables added from that
    /// source; 124C keeps BatteryHub's target 1 (docs/protocols.md names the disagreement).</summary>
    public static IReadOnlySet<ushort> CableTargetZero { get; } = new HashSet<ushort>
    {
        0x11db, 0x1211, 0x1213, 0x1214, 0x1215, 0x1222, 0x1223, 0x1224, 0x123a, 0x124d, 0x1251, 0x1263,
        0x1264, 0x1268, 0x127b, 0x1287, 0x1288, 0x128f, 0x1299, 0x129a, 0x129e, 0x12a3, 0x12b1, 0x12ce,
        0x12d0, 0x12d2, 0x12d8, 0x12d9, 0x12dc, 0x12de, 0x12e1, 0x12e3, 0x12ec, 0x12f1, 0x1300, 0x1301,
        0x1304, 0x1305, 0x1306, 0x1307, 0x1308, 0x130b, 0x130e, 0x130f, 0x1310, 0x1311, 0x1312, 0x1314,
        0x1324, 0x1325, 0x1326, 0x1331, 0x1337, 0x1338, 0x133c, 0x133d, 0x1343, 0x1344, 0x1345, 0x134c,
        0x134d, 0x134e, 0x134f, 0x1350, 0x1357, 0x135a, 0x135b, 0x135c, 0x135d, 0x135e, 0x1366, 0x1367,
        0x1368, 0x1369, 0x1371, 0x1372, 0x1374, 0x1376, 0x137e, 0x1385,
    };
    /// <summary>The BITMOUSE target for a non-Zero id: 0 for a <see cref="CableTargetZero"/> cable, else 1.
    /// No vendor check: every id in <see cref="Pids"/> is a 373B id, and only those reach this read.</summary>
    public static int Target(ushort pid) => CableTargetZero.Contains(pid) ? 0 : 1;
    /// <summary>providers/atk_bitmouse.py ZERO_PIDS and ZERO_CABLE (#575).</summary>
    public static IReadOnlySet<ushort> ZeroPids { get; } = new HashSet<ushort> { 0x1154, 0x124f, 0x1155 };
    public const ushort ZeroCable = 0x1154;
    /// <summary>providers/atk_bitmouse.py _zero_exchange: the ATK Zero's fixed checksum byte.</summary>
    public const byte ZeroChecksum = 0x7d;
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    public BitMouseProtocol(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null, Func<double>? monotonic = null)
    {
        this.transport = transport; this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        // Real production uses a monotonic clock. Tests can inject a delegate;
        // an explicitly injected non-SystemClock is also their fixture clock.
        this.monotonic = monotonic ?? (clock is not null && clock is not SystemClock ? () => clock.UnixSeconds : () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    }
    public static byte[] MakeRequest(int command) => MakeRequest(command, 1, null);
    /// <summary>providers/atk_bitmouse.py make_request(command, target, checksum): the ATK Zero
    /// sends target 0 (cable) or 1 (receiver) with the fixed checksum 0x7d (#575).</summary>
    public static byte[] MakeRequest(int command, int target, int? checksum)
    {
        var frame = new byte[64]; frame[0] = 8; frame[2] = 0x72; frame[3] = 2; frame[5] = checked((byte)target); frame[6] = checked((byte)command); frame[7] = 1;
        int sum = 0; for (int i = 2; i < frame.Length; i++) sum += frame[i];
        frame[1] = checksum is int fixedSum ? checked((byte)fixedSum) : (byte)(sum & 255); return frame;
    }
    public static int? ParseReply(ReadOnlySpan<byte> r, int command) => r.Length < 8 || r[0] != 8 || r[1] != 0x72 || r[2] == 255 || r[5] != command || r[6] < 1 ? null : r[7];
    /// <summary>providers/atk_bitmouse.py parse_zero_reply: target 0 or 1, and only status 00 is fresh.</summary>
    public static int? ParseZeroReply(ReadOnlySpan<byte> r, int command) => r.Length < 8 || r[0] != 8 || r[1] != 0x72 || r[2] != 0 || r[5] != command || r[6] != 1 ? null : r[7];
    public static HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos) => infos.FirstOrDefault(d => d.UsagePage == 0xff05 && d.Usage == 1);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private void Write(IHidDevice dev, byte[] request, CancellationToken token)
    { token.ThrowIfCancellationRequested(); try { dev.Write(request); } catch (IOException) when (nativeWriteErrorsAsNegative) { } token.ThrowIfCancellationRequested(); }
    private static byte[] Read(IHidDevice dev, int timeout, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var r = dev.Read(64, timeout); token.ThrowIfCancellationRequested(); return r; }
    private int? Exchange(IHidDevice dev, int command, IList<string> diag, CancellationToken token, bool zero = false, int target = 1)
    {
        // providers/atk_bitmouse.py _exchange / _zero_exchange; target 1 gives MakeRequest(command).
        Write(dev, zero ? MakeRequest(command, target, ZeroChecksum) : MakeRequest(command, target, null), token); double deadline = monotonic() + .7;
        while (monotonic() < deadline)
        {
            var r = Read(dev, 100, token); if (r.Length == 0) continue;
            diag.Add("  reply: " + string.Join(" ", r.Take(10).Select(b => b.ToString("x2"))));
            if ((zero ? ParseZeroReply(r, command) : ParseReply(r, command)) is int value) return value;
        }
        return null;
    }
    public Task<(int Level, bool Charging)?> ReadPowerAsync(byte[] path, IList<string>? diag = null, CancellationToken cancellationToken = default)
        => ReadPowerAsync(path, 1, diag, cancellationToken);
    /// <summary>Level (command 07) and charging (command 0F, 1 = charging) on <paramref name="target"/>:
    /// 1 for a receiver or the 124C cable, 0 for a <see cref="CableTargetZero"/> cable.</summary>
    public async Task<(int Level, bool Charging)?> ReadPowerAsync(byte[] path, int target, IList<string>? diag = null, CancellationToken cancellationToken = default)
    {
        var result = await ReadPowerCoreAsync(path, diag, null, target, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); return result;
    }
    /// <summary>providers/atk_bitmouse.py read_zero_power (#575): the ATK Zero over its cable
    /// (target 0, charging asked; 0x02 is charging) or a Zero receiver (target 1, level only).</summary>
    public async Task<(int Level, bool Charging)?> ReadZeroPowerAsync(byte[] path, bool wired, IList<string>? diag = null, CancellationToken cancellationToken = default)
    {
        var result = await ReadPowerCoreAsync(path, diag, wired, wired ? 0 : 1, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); return result;
    }
    private async Task<(int Level, bool Charging)?> ReadPowerCoreAsync(byte[] path, IList<string>? diag, bool? zeroWired, int target, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false); IHidDevice? dev = null; diag ??= new List<string>();
        try
        {
            try { cancellationToken.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); cancellationToken.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diag.Add("  open: " + e.Message); return null; }
            for (int i = 0; i < 4; i++) if (Read(dev, 30, cancellationToken).Length == 0) break;
            bool zero = zeroWired is not null;
            if (!zero && target != 1) diag.Add($"  target {target} (the mouse on its own cable)");
            int? level = Exchange(dev, 7, diag, cancellationToken, zero, target);
            if (level is null or < 1 or > 100) { diag.Add($"  no level (got {level?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "None"})"); return null; }
            bool charging = zeroWired switch
            {
                null => Exchange(dev, 15, diag, cancellationToken, false, target) == 1,
                true => Exchange(dev, 15, diag, cancellationToken, true, target) == 0x02,
                false => false,   // a Zero receiver is not asked for charging
            };
            cancellationToken.ThrowIfCancellationRequested(); return (level.Value, charging);
        }
        catch (Exception e) when (IsIo(e)) { diag.Add("  query error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch (Exception) { } gate.Release(); }
    }
}
