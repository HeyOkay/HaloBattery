using HaloBattery.Core.Providers.Vendors;
using static HaloBattery.Tests.BhPortTransport;

namespace HaloBattery.Tests;

// Keychron states taken from OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0, facts only):
// src/drivers/keychron/mouse-4k-hid.ts (4K state byte). Not hardware-tested there; the frames below follow
// the documented layout.
public sealed class KeychronOpenMouseTests
{
    private static KeychronProvider Provider(BhPortTransport t) => new(t, t.Clock, nativeWriteErrorsAsNegative: false, monotonicSeconds: t.Clock.Monotonic);

    private static byte[] FourKStatus(int level, int state)
    { var b = new byte[64]; b[0] = 0x41; b[3] = 0x01; b[5] = (byte)state; b[6] = (byte)level; return b; }

    // 4K state byte: before, any nonzero value was charging and full never showed; the source maps 1 and 3 to
    // charging, 2 to full and everything else to on battery.
    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, true, false)]
    [InlineData(2, true, true)]
    [InlineData(3, true, false)]
    [InlineData(4, false, false)]
    [InlineData(0x80, false, false)]
    public async Task FourKStateByteFollowsTheSourceMapping(int state, bool charging, bool full)
    {
        Assert.Equal((70, charging, full), KeychronProvider.Parse4kState(FourKStatus(70, state)));
        Assert.Equal((70, charging), KeychronProvider.Parse4k(FourKStatus(70, state)));
        var t = new BhPortTransport(Info(0x3434, KeychronProvider.FourK, "4k", 0xff0a, 0x0001, 2));
        byte[] hello = new byte[64]; hello[0] = 0x01; hello[3] = 0x01; hello[6] = 0x38; hello[7] = 0xd0;
        t.Device("4k", [hello]).Then(FourKStatus(70, state));
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal((70, charging, full), (s.Level!.Value, s.Charging, s.Full));
    }
}
