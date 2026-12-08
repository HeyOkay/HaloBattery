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
    public static IReadOnlyDictionary<(ushort Vid, ushort Pid), string> Pids { get; } = new Dictionary<(ushort, ushort), string> { [(0x373b, 0x1216)] = "ATK VXE NK mouse (2.4 GHz)" };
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
    public static byte[] MakeRequest(int command)
    { var frame = new byte[64]; frame[0] = 8; frame[2] = 0x72; frame[3] = 2; frame[5] = 1; frame[6] = checked((byte)command); frame[7] = 1; int sum = 0; for (int i = 2; i < frame.Length; i++) sum += frame[i]; frame[1] = (byte)(sum & 255); return frame; }
    public static int? ParseReply(ReadOnlySpan<byte> r, int command) => r.Length < 8 || r[0] != 8 || r[1] != 0x72 || r[2] == 255 || r[5] != command || r[6] < 1 ? null : r[7];
    public static HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos) => infos.FirstOrDefault(d => d.UsagePage == 0xff05 && d.Usage == 1);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private void Write(IHidDevice dev, byte[] request, CancellationToken token)
    { token.ThrowIfCancellationRequested(); try { dev.Write(request); } catch (IOException) when (nativeWriteErrorsAsNegative) { } token.ThrowIfCancellationRequested(); }
    private static byte[] Read(IHidDevice dev, int timeout, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var r = dev.Read(64, timeout); token.ThrowIfCancellationRequested(); return r; }
    private int? Exchange(IHidDevice dev, int command, IList<string> diag, CancellationToken token)
    {
        Write(dev, MakeRequest(command), token); double deadline = monotonic() + .7;
        while (monotonic() < deadline)
        {
            var r = Read(dev, 100, token); if (r.Length == 0) continue;
            diag.Add("  reply: " + string.Join(" ", r.Take(10).Select(b => b.ToString("x2"))));
            if (ParseReply(r, command) is int value) return value;
        }
        return null;
    }
    public async Task<(int Level, bool Charging)?> ReadPowerAsync(byte[] path, IList<string>? diag = null, CancellationToken cancellationToken = default)
    {
        var result = await ReadPowerCoreAsync(path, diag, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); return result;
    }
    private async Task<(int Level, bool Charging)?> ReadPowerCoreAsync(byte[] path, IList<string>? diag = null, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false); IHidDevice? dev = null; diag ??= new List<string>();
        try
        {
            try { cancellationToken.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); cancellationToken.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diag.Add("  open: " + e.Message); return null; }
            for (int i = 0; i < 4; i++) if (Read(dev, 30, cancellationToken).Length == 0) break;
            int? level = Exchange(dev, 7, diag, cancellationToken);
            if (level is null or < 1 or > 100) { diag.Add($"  no level (got {level?.ToString() ?? "None"})"); return null; }
            bool charging = Exchange(dev, 15, diag, cancellationToken) == 1;
            cancellationToken.ThrowIfCancellationRequested(); return (level.Value, charging);
        }
        catch (Exception e) when (IsIo(e)) { diag.Add("  query error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch (Exception) { } gate.Release(); }
    }
}
