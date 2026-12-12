using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/barracuda.py; Synapse USBPcap of the real 1532:053a receiver,
// HaloBattery issue #10. PA is at byte 3 and the reply command at byte 13.
// Do not substitute BlackShark frames, infer commands, or widen the PID gate.
public sealed class BarracudaProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public const ushort VendorId = 0x1532, ProductId = 0x053a, VendorPage = 0xff00;
    public string Name => "barracuda";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static byte[] FrameQuery(byte command, byte commandType = 3)
    {
        var frame = new byte[64];
        ((byte[])[1, 0x80, 8, 0x50, 0x41, 8, 8, commandType, command]).CopyTo(frame, 0);
        return frame;
    }
    public static byte[] FrameRemote(bool on)
    {
        var frame = new byte[64];
        ((byte[])[1, 0x80, 7, 0x50, 0x41, 0x0e, 8, 2, 0xe1, on ? (byte)1 : (byte)0]).CopyTo(frame, 0);
        return frame;
    }
    public static bool IsCandidate(HidDeviceInfo info) => info.UsagePage == VendorPage;
    public static bool IsReply(ReadOnlySpan<byte> data)
    {
        foreach (var offset in (int[])[0, -1])
        {
            if (offset == -1 && data.Length != 0 && data[0] == 1) continue;
            var marker = 3 + offset;
            if (data.Length > marker + 1 && data[marker] == 0x50 && data[marker + 1] == 0x49) return true;
        }
        return false;
    }
    public static byte[]? ParseReply(ReadOnlySpan<byte> data, byte command)
    {
        foreach (var offset in (int[])[0, -1])
        {
            if (offset == -1 && data.Length != 0 && data[0] == 1) continue;
            var index = 13 + offset;
            if (data.Length > index + 3 && data[index] == command && data[index + 1] is 1 or 2)
            {
                var length = data[index + 2];
                // Python slices a short payload rather than rejecting it. The
                // level parser still refuses empty/out-of-range battery data.
                if (length is > 0 and <= 32) return data.Slice(index + 3, Math.Min(length, data.Length - index - 3)).ToArray();
            }
        }
        return null;
    }
    public static int? ParseLevel(ReadOnlySpan<byte> payload) => payload.Length > 0 && payload[0] <= 100 ? payload[0] : null;

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  enumerate: " + error.Message); return []; }
            var mine = infos.Where(info => info.ProductId == ProductId).ToArray();
            if (mine.Length == 0) return [];
            var candidate = mine.FirstOrDefault(IsCandidate);
            if (candidate is null) { diagnostics.Add("  no ff00 vendor collection on the receiver"); return []; }
            var result = await ReadBatteryAsync(candidate.Path, cancellationToken).ConfigureAwait(false);
            var ok = result.State == "ok" && result.Level is not null;
            return [new("barracuda:053a", "Razer Barracuda Pro (2.4 GHz)", ok ? result.Level : null, ok && result.Charging, ok, Name, Kind: "headset")];
        }
        finally { pollGate.Release(); }
    }

    public async Task<(string State, int? Level, bool Charging)> ReadBatteryAsync(byte[] path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("    open: " + error.Message); return ("fail", null, false); }
        var restore = false;
        try
        {
            var woke = false;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                Drain(device, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                // A throwing write may have reached the receiver. A native
                // negative result is an explicit refusal, as in Python.
                var previousRestore = restore;
                restore = true;
                if (Write(device, FrameRemote(true), out var ambiguous)) { woke = true; break; }
                restore = previousRestore || ambiguous;
                await clock.DelayAsync(TimeSpan.FromSeconds(.15 * (attempt + 1)), cancellationToken).ConfigureAwait(false);
            }
            if (!woke) { diagnostics.Add("    receiver does not accept commands"); return ("offline", null, false); }
            await clock.DelayAsync(TimeSpan.FromSeconds(.05), cancellationToken).ConfigureAwait(false);
            var battery = Query(device, 0x21, cancellationToken);
            if (battery is null) { diagnostics.Add("    no battery reply"); return ("offline", null, false); }
            var charging = Query(device, 0x2a, cancellationToken);
            var level = ParseLevel(battery);
            if (level is null) { diagnostics.Add("    battery reply out of range"); return ("fail", null, false); }
            return ("ok", level, charging is { Length: > 0 } && charging[0] != 0);
        }
        finally
        {
            if (restore)
            {
                // Only the existing sourced remote-off frame; no new retries.
                // Cancellation must not prevent restoration or handle closure.
                try { Drain(device, CancellationToken.None); if (!Write(device, FrameRemote(false), out _)) diagnostics.Add("    remote mode restoration unconfirmed"); }
                catch (Exception error) { diagnostics.Add("    remote mode restoration failed: " + error.Message); }
            }
            try { device.Dispose(); } catch (Exception error) { diagnostics.Add("    close: " + error.Message); }
        }
    }
    private bool Write(IHidDevice device, byte[] frame, out bool ambiguous)
    {
        ambiguous = false;
        try
        {
            var sent = device.Write(frame);
            if (sent >= 0) return true; // IHidDevice cannot represent Python None; every nonnegative native result is accepted.
            diagnostics.Add($"    write -> {sent}");
        }
        catch (Exception error) when (error is not OperationCanceledException) { ambiguous = true; diagnostics.Add("    write: " + error.Message); }
        return false;
    }
    private static byte[] Read(IHidDevice device, int timeout)
    {
        var data = device.Read(64, timeout);
        if (data.Length > 64) throw new IOException("HID reply exceeds requested 64-byte buffer");
        return data;
    }
    private static void Drain(IHidDevice device, CancellationToken token)
    {
        for (var index = 0; index < 8; index++)
        {
            token.ThrowIfCancellationRequested();
            try { if (Read(device, 20).Length == 0) return; }
            catch (IOException) { return; }
        }
    }
    private byte[]? Query(IHidDevice device, byte command, CancellationToken token)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            Drain(device, token);
            token.ThrowIfCancellationRequested();
            if (!Write(device, FrameQuery(command), out _)) return null;
            for (var index = 0; index < 6; index++)
            {
                token.ThrowIfCancellationRequested();
                byte[] data;
                try { data = Read(device, 150); }
                catch (Exception error) when (error is IOException or ArgumentException) { diagnostics.Add("    read: " + error.Message); continue; }
                if (data.Length == 0) continue;
                var payload = ParseReply(data, command);
                if (payload is not null) return payload;
            }
            diagnostics.Add($"    cmd {command:x2} attempt {attempt + 1}: no reply");
        }
        return null;
    }
}
