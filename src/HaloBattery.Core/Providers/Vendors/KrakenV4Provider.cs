using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/kraken_v4.py: OpenRGB MR 3042 (frame/capture), openrazer issue
// 2298 and Sebax95/Razer-Kraken-V4-Pro-Battery-Detector-Linux (2a mapping).
// The data-valid byte is not charging. Send only documented 21/2a GETs.
public sealed class KrakenV4Provider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private readonly RazerMtkChannel channel = new(transport, clock ?? new SystemClock(), true);
    public string Name => "kraken_v4";
    public IReadOnlyList<string> Diagnostics => channel.Diagnostics;
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => channel.PollAsync(cancellationToken);
    public static byte[] MakeFrame(int sequence, int domain, int command) => RazerMtkChannel.MakeFrame(sequence, domain, command);
    public static bool ReplyChecksumOk(ReadOnlySpan<byte> payload) => RazerMtkChannel.ReplyChecksumOk(payload);
    public static int? ParseReply(ReadOnlySpan<byte> frame, int sequence, int domain, int command) => RazerMtkChannel.ParseReply(frame, sequence, domain, command);
    public static HidDeviceInfo? Pick(IEnumerable<HidDeviceInfo> infos) => RazerMtkChannel.Pick(infos);
}
