using HaloBattery.Core.Providers.Vendors.Shared;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class PulsarProvider
{
    // #604, dongkid/g49-web-control at da76cef7822741421a7612f1db4bbdb18d199dfd:
    // js/protocol.js lines 48-79, 581-603 and js/mouse-api.js lines 164-185.
    // Same report-8 command 04 and checksum. WebHID filters FF04, but on Windows
    // only FF02:0002 carries report 8 (17-byte input/output); FF04 is feature-only.
    public static IReadOnlySet<ushort> Redragon4kPids { get; } = new HashSet<ushort> { 0xf54c, 0xf54f, 0xf55f, 0xf54e };
    public const double RedragonRefresh = 15.0;   // seconds; receiver power-cycle refresh
    private static bool IsRedragon4k(ushort vid, ushort pid) => vid == 0x3554 && Redragon4kPids.Contains(pid);
    public static byte[] MakeModelRequest()
    { var frame = new byte[17]; frame[0] = 8; frame[1] = 0x10; frame[16] = (byte)CompXProtocol.Checksum(frame.AsSpan(0, 16)); return frame; }
    public static (int Cid, int Mid)? ParseModel(ReadOnlySpan<byte> r)
    {
        if (r.Length < 17 || r[0] != 8 || r[1] != 0x10 || r[16] != CompXProtocol.Checksum(r[..16]) || r[2] != 0 || r[5] < 2) return null;
        return (r[6], r[7]);
    }
    public static byte[] MakeSonixRequest()
    {
        var report = new byte[65]; report[2] = 8; report[3] = 0x81; report[4] = 1;
        int sum = 0; for (int i = 1; i < 63; i++) sum += report[i];
        report[63] = (byte)(sum & 255); report[64] = (byte)(sum >> 8); return report;
    }
    public static int? ParseSonixPower(ReadOnlySpan<byte> r) => r.Length <= 7 || r[2] != 8 || r[3] != 0x81 || r[4] != 1 || r[7] > 100 ? null : r[7];
}
