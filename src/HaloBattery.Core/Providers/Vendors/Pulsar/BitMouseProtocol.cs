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
    };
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
        // providers/atk_bitmouse.py _exchange / _zero_exchange.
        Write(dev, zero ? MakeRequest(command, target, ZeroChecksum) : MakeRequest(command), token); double deadline = monotonic() + .7;
        while (monotonic() < deadline)
        {
            var r = Read(dev, 100, token); if (r.Length == 0) continue;
            diag.Add("  reply: " + string.Join(" ", r.Take(10).Select(b => b.ToString("x2"))));
            if ((zero ? ParseZeroReply(r, command) : ParseReply(r, command)) is int value) return value;
        }
        return null;
    }
    public async Task<(int Level, bool Charging)?> ReadPowerAsync(byte[] path, IList<string>? diag = null, CancellationToken cancellationToken = default)
    {
        var result = await ReadPowerCoreAsync(path, diag, null, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); return result;
    }
    /// <summary>providers/atk_bitmouse.py read_zero_power (#575): the ATK Zero over its cable
    /// (target 0, charging asked; 0x02 is charging) or a Zero receiver (target 1, level only).</summary>
    public async Task<(int Level, bool Charging)?> ReadZeroPowerAsync(byte[] path, bool wired, IList<string>? diag = null, CancellationToken cancellationToken = default)
    {
        var result = await ReadPowerCoreAsync(path, diag, wired, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); return result;
    }
    private async Task<(int Level, bool Charging)?> ReadPowerCoreAsync(byte[] path, IList<string>? diag, bool? zeroWired, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false); IHidDevice? dev = null; diag ??= new List<string>();
        try
        {
            try { cancellationToken.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); cancellationToken.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diag.Add("  open: " + e.Message); return null; }
            for (int i = 0; i < 4; i++) if (Read(dev, 30, cancellationToken).Length == 0) break;
            bool zero = zeroWired is not null; int target = zeroWired == true ? 0 : 1;
            int? level = Exchange(dev, 7, diag, cancellationToken, zero, target);
            if (level is null or < 1 or > 100) { diag.Add($"  no level (got {level?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "None"})"); return null; }
            bool charging = zeroWired switch
            {
                null => Exchange(dev, 15, diag, cancellationToken) == 1,
                true => Exchange(dev, 15, diag, cancellationToken, true, target) == 0x02,
                false => false,   // a Zero receiver is not asked for charging
            };
            cancellationToken.ThrowIfCancellationRequested(); return (level.Value, charging);
        }
        catch (Exception e) when (IsIo(e)) { diag.Add("  query error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch (Exception) { } gate.Release(); }
    }
}
