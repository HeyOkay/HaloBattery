using HaloBattery.Core.Providers.Vendors.Shared;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class PulsarProvider
{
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
