using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Razer;

// Port of providers/hammerhead_v3x.py (#579): Razer Hammerhead V3 X HyperSpeed on
// its 2.4 GHz receiver (1532:0A64). In a Synapse 4 --logProtocol capture on
// hardware (2026-11-25), only ff82:0001 (Col04) on interface 0 handled feature
// report 0x02. The requests follow getEarbudsConnectionStatus (18 9A, arg 01) and
// getBatteryLevel (07 80) in Razer's middleware:
// https://apps.razer.com/synapse/products/2660/mw/main.68a2d0ed664661d98c57.js
// No other request is ever sent; a foreign reply only resends the identical read.
public static class HammerheadV3XProtocol
{
    public const ushort ProductId = 0x0A64;
    public const string DeviceName = "Razer Hammerhead V3 X HyperSpeed";
    public const byte ReportId = 0x02;
    public const int ReportSize = 64, ChecksumIndex = 62;
    public const int MaxSends = 3; // same query, at most three sends, resent only on valid replies to other requests
    public static readonly byte[] Link = [0x18, 0x9A];
    public static readonly byte[] Battery = [0x07, 0x80];

    // XOR of the bytes after report id, status and transaction id, up to the checksum.
    public static byte Checksum(ReadOnlySpan<byte> frame)
    {
        byte result = 0;
        for (int index = 3; index < Math.Min(ChecksumIndex, frame.Length); index++) result ^= frame[index];
        return result;
    }

    public static byte[] BuildRequest(byte tid, ReadOnlySpan<byte> command, ReadOnlySpan<byte> args)
    {
        var request = new byte[ReportSize];
        request[0] = ReportId; request[2] = tid;
        request[6] = (byte)args.Length; request[7] = command[0]; request[8] = command[1];
        args.CopyTo(request.AsSpan(9));
        request[ChecksumIndex] = Checksum(request);
        return request;
    }

    // A valid success reply to another transaction or command; busy or damaged replies are not.
    public static bool IsForeignReply(ReadOnlySpan<byte> reply, byte tid, ReadOnlySpan<byte> command) =>
        reply.Length is ReportSize or ReportSize + 1 && reply[0] == ReportId && reply[1] == 0x02 &&
        reply[ChecksumIndex] == Checksum(reply) && (reply[2] != tid || !reply.Slice(7, 2).SequenceEqual(command));

    // 64-byte SET, then GET on the same report id; only the reply matching the request counts.
    public static async Task<byte[]?> QueryAsync(IHidDevice device, IClock clock, byte tid, byte[] command, byte[] args, int replySize, CancellationToken token = default)
    {
        var request = BuildRequest(tid, command, args);
        for (int send = 0; send < MaxSends; send++)
        {
            token.ThrowIfCancellationRequested();
            // Like the existing Razer path, resend only the identical captured read on contention.
            if (device.SendFeatureReport(request) < ReportSize) return null;
            bool foreign = false;
            for (int read = 0; read < 3; read++)
            {
                // Synapse waited about 100 ms between SET and GET in the capture.
                await clock.DelayAsync(TimeSpan.FromSeconds(.11), token).ConfigureAwait(false);
                var reply = device.GetFeatureReport(ReportId, ReportSize + 1) ?? [];
                if (reply.Length is ReportSize or ReportSize + 1 && reply[0] == ReportId && reply[1] == 0x02 && reply[2] == tid &&
                    reply[6] == replySize && reply[7] == command[0] && reply[8] == command[1] && reply[ChecksumIndex] == Checksum(reply))
                    return reply.AsSpan(9, replySize).ToArray();
                foreign = foreign || IsForeignReply(reply, tid, command);
            }
            if (!foreign) return null; // no, busy or malformed replies alone are not resent
        }
        return null;
    }

    private static string Hex(ReadOnlySpan<byte> data) => string.Join(" ", data.ToArray().Select(value => value.ToString("x2")));

    // Open only the receiver collection that answered Synapse; query the link before the battery.
    public static async Task<int?> PollLevelAsync(IHidTransport transport, IClock clock, IReadOnlyList<HidDeviceInfo> ifaces, List<string> diagnostics, CancellationToken token = default)
    {
        var info = ifaces.FirstOrDefault(item => item.InterfaceNumber == 0 && item.UsagePage == 0xFF82 && item.Usage == 1);
        if (info is null) return null;
        byte[]? link, levels;
        IHidDevice? device = null;
        try
        {
            device = transport.OpenPath(info.Path);
            link = await QueryAsync(device, clock, 0x02, Link, [0x01], 3, token).ConfigureAwait(false);
            if (link is null || link[0] != 1 || link[1] is not (1 or 2 or 3))
            {
                diagnostics.Add("  Hammerhead link: " + (link is null ? "no reply" : Hex(link)));
                return null;
            }
            levels = await QueryAsync(device, clock, 0x03, Battery, [], 2, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or ArgumentException)
        {
            diagnostics.Add("  Hammerhead HID: " + error.Message);
            return null;
        }
        finally
        {
            try { device?.Dispose(); } catch (Exception error) when (error is not OperationCanceledException) { }
        }
        if (levels is null)
        {
            diagnostics.Add($"  Hammerhead battery: no reply (link={link[1]:x2})");
            return null;
        }
        // Link bits 0/1 are left/right. 0xFF means that earbud's level is unavailable.
        var active = levels.Where((level, index) => (link[1] & (1 << index)) != 0 && level != 0xFF).Select(level => (int)level).ToArray();
        if (active.Length == 0 || active.Max() > 100)
        {
            diagnostics.Add($"  Hammerhead battery: no valid level (link={link[1]:x2}, levels={Hex(levels)})");
            return null;
        }
        int result = active.Min();
        diagnostics.Add($"  Hammerhead earbuds: link={link[1]:x2}, level={result}%");
        return result;
    }
}
