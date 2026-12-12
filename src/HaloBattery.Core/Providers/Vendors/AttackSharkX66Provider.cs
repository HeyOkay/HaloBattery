using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/attackshark_x66.py + test_device_446_attackshark_x66.py.
// YellowHearth1/ajazz-ak980-v2-linux docs/PROTOCOL.md/device.rs: Sonix20/01.
// One request per collection/poll, never resend for wake; checksum NOT a reply gate.
public sealed class AttackSharkX66Provider : IDeviceProvider
{
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? last;
    public string Name => "attackshark_x66";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AttackSharkX66Provider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public (int Level, double When)? SnapshotLast() => last;
    public static byte[] MakeRequest() { var r = new byte[33]; r[1] = 0x20; r[2] = 1; r[32] = 0x21; return r; }
    public static byte[] StripId(ReadOnlySpan<byte> data) => data.Length == 33 && data[0] == 0 ? data[1..].ToArray() : data.ToArray();
    public static int? ParseReply(ReadOnlySpan<byte> r)
    { if (r.Length == 33 && r[0] == 0) r = r[1..]; return r.Length < 5 || r[0] != 0x20 || r[1] != 1 || r[2] != 0 || r[3] > 100 ? null : r[3]; }
    public static IReadOnlyList<HidDeviceInfo> Pick(IReadOnlyList<HidDeviceInfo> infos) => infos.Where(d => d.ProductId == 0xfefe && (d.Product ?? "").Contains("x66", StringComparison.OrdinalIgnoreCase) && d.UsagePage == 0xff60 && d.Usage == 0x61).ToArray();
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }
    public Task<int?> AskAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Ask(path, cancellationToken), cancellationToken);
    public Task<int?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => AskAsync(path, cancellationToken);
    private int? Ask(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("    open: " + e.Message); return null; }
            token.ThrowIfCancellationRequested(); int sent;
            try { sent = dev.Write(MakeRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { sent = -1; }
            token.ThrowIfCancellationRequested(); diagnostics.Add($"    write -> {sent}"); if (sent < 0) return null;
            for (int i = 0; i < 8; i++)
            {
                byte[] reply;
                try { token.ThrowIfCancellationRequested(); reply = dev.Read(33, 300); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read: " + e.Message); continue; }
                if (ParseReply(reply) is { } result) return result;
            }
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("    error: " + e.Message); }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
        return null;
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x0c45); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var mine = Pick(infos); if (mine.Count == 0) return [];
        foreach (var d in mine)
        {
            var level = Ask(d.Path, token); token.ThrowIfCancellationRequested(); if (level is null) continue;
            double when = clock.UnixSeconds; token.ThrowIfCancellationRequested(); last = (level.Value, when);
            return [new("attackshark:x66", "ATTACKSHARK X66", level, false, true, "attackshark", Kind: "keyboard", WakeOnInput: true, ChargingKnown: false)];
        }
        double now = clock.UnixSeconds; token.ThrowIfCancellationRequested(); bool keep = last is { } old && now - old.When < 300;
        return [new("attackshark:x66", "ATTACKSHARK X66", keep ? last!.Value.Level : null, false, false, "attackshark", Kind: "keyboard", WakeOnInput: keep, ChargingKnown: false)];
    }
}
