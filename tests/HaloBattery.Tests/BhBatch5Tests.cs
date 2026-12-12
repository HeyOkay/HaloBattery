using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;
using static HaloBattery.Tests.BhBatch456Hid;

namespace HaloBattery.Tests;

/// <summary>tests/test_bh_batch5.py: MCHOSE V9 Pro 2 and VGN OMNISOUND (Python #582, 995a106e).</summary>
public sealed class BhBatch5Tests
{
    // ---- MCHOSE V9 Pro 2 ---------------------------------------------------------------------

    private static byte[] MchoseReply(byte[] body, bool notify = false)
    {
        var f = new List<int> { 0xaa, 0x01, 0x01, 1 + body.Length, 0x00, notify ? 0x04 : 0x01, notify ? 0x22 : 0x0b };
        f.AddRange(body.Select(value => (int)value));
        int check = f[2] ^ f[3] ^ f[4] ^ f[5];
        for (int i = 0; i < f[3]; i++) check ^= f[6 + i];
        var b = new List<int> { 0x55 };
        b.AddRange(f); b.Add(check);
        var result = new byte[64];
        for (int i = 0; i < b.Count; i++) result[i] = (byte)b[i];
        return result;
    }

    private static HidDeviceInfo MchoseInfo() => Info(MchoseV9Pro2Provider.Vid, MchoseV9Pro2Provider.Pid, 0xff07, 0x0222, path: "m");

    [Fact]
    public void MchoseLevelAndCharging()
    {
        Assert.Equal((true, 77, true), MchoseV9Pro2Provider.ParseReply(MchoseReply([1, 0x80 | 77, 0])));
        Assert.Equal((true, 42, false), MchoseV9Pro2Provider.ParseReply(MchoseReply([1, 42, 0])));
    }

    [Fact]
    public void MchoseOffAndChecksum()
    {
        Assert.Equal((false, 0, false), MchoseV9Pro2Provider.ParseReply(MchoseReply([0, 0, 0])));
        var bad = MchoseReply([1, 50, 0]);
        bad[10] ^= 0xff;
        Assert.Null(MchoseV9Pro2Provider.ParseReply(bad));
    }

    [Fact]
    public void MchoseNotification()
    {
        Assert.Equal((true, 33, true), MchoseV9Pro2Provider.ParseReply(MchoseReply([1, 0x80 | 33, 0], notify: true)));
    }

    [Fact]
    public void MchoseChecksumOffAndBounds()
    {
        // flags 0: no checksum, the checksum slot must be zero
        var plain = MchoseReply([1, 60, 0]);
        plain[3] = 0x00;
        plain[11] = 0x00;
        Assert.Equal((true, 60, false), MchoseV9Pro2Provider.ParseReply(plain));
        plain[11] = 0x01;
        Assert.Null(MchoseV9Pro2Provider.ParseReply(plain));
        Assert.Null(MchoseV9Pro2Provider.ParseReply(MchoseReply([1, 101, 0])));
        Assert.Null(MchoseV9Pro2Provider.ParseReply(MchoseReply([1, 50, 0])[..11]));
        Assert.Null(MchoseV9Pro2Provider.ParseReply([]));
        Assert.Null(MchoseV9Pro2Provider.ParseReply([0x55, 0xaa, 0x01, 0x01, 0xff, 0x00, 0x01, 0x0b, .. new byte[56]]));
    }

    [Fact]
    public async Task MchosePoll()
    {
        var fake = new BhBatch456Hid([MchoseInfo()], replies: [[], MchoseReply([1, 0x80 | 88, 0])]);
        var found = await new MchoseV9Pro2Provider(fake).PollAsync();
        Assert.Equal((88, true), (found[0].Level!.Value, found[0].Charging));
        Assert.Equal(("mchose:v9pro2", "MCHOSE V9 Pro 2", "mchose", "headset"), (found[0].Key, found[0].Name, found[0].Source, found[0].Kind));
        Assert.Equal(new byte[] { 0x55, 0xaa, 0x01, 0x00, 0x01, 0x00, 0x01, 0x0b, 0x00 }, Assert.Single(fake.Sent)[..9]);
        Assert.Equal(64, fake.Sent[0].Length);
    }

    [Fact]
    public async Task MchosePollOffAndRefusedWrite()
    {
        var fake = new BhBatch456Hid([MchoseInfo()], replies: [[], MchoseReply([0, 0, 0])]);
        var found = await new MchoseV9Pro2Provider(fake).PollAsync();
        Assert.Equal(((int?)null, false), (found[0].Level, found[0].Online));
        Assert.True(found[0].ChargingKnown);
        var refused = new BhBatch456Hid([MchoseInfo()], replies: [[], MchoseReply([1, 50, 0])], writeResult: -1);
        var provider = new MchoseV9Pro2Provider(refused);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains(provider.Diagnostics, line => line.Contains("write refused", StringComparison.Ordinal));
        Assert.Single(refused.Replies);   // no reads after a refused write
    }

    [Fact]
    public async Task MchoseOnlyTheV9Pro2DongleIsClaimed()
    {
        var fake = new BhBatch456Hid([Info(0x3837, 0x6012, 0xff07, 0x0222), Info(0x3837, 0x6011, 0xff00, 0x0222), Info(0x291d, 0x6011, 0xff07, 0x0222)]);
        Assert.Empty(await new MchoseV9Pro2Provider(fake).PollAsync());
        Assert.Equal(0, fake.Opens);
    }

    // ---- VGN OMNISOUND ---------------------------------------------------------------------

    private static HidDeviceInfo VgnInfo(int pid = VgnProvider.Pid, int page = 0x000c) => Info(VgnProvider.Vid, pid, page, 0x0001, path: "v");

    [Fact]
    public void VgnParseNumberedAndUnnumbered()
    {
        Assert.Equal(76, VgnProvider.ParseReply([0x55, 0x65, 76]));
        Assert.Equal(76, VgnProvider.ParseReply([0x65, 76]));
        Assert.Null(VgnProvider.ParseReply([0x55, 0x65, 101]));
    }

    [Fact]
    public async Task VgnPoll()
    {
        var fake = new BhBatch456Hid([VgnInfo()], replies: [[], [0x55, 0x65, 64]]);
        var found = await new VgnProvider(fake, new BhBatch456Caps(new(32, 64, 16))).PollAsync();
        Assert.Equal((64, false), (found[0].Level!.Value, found[0].ChargingKnown));
        Assert.False(found[0].Charging);
        Assert.Equal(("vgn:10bb", "VGN OMNISOUND", "vgn", "headset"), (found[0].Key, found[0].Name, found[0].Source, found[0].Kind));
        Assert.Equal(new byte[] { 0x55, 0x65, 0x01 }, Assert.Single(fake.Sent)[..3]);
        Assert.Equal(64, fake.Sent[0].Length);
    }

    [Fact]
    public async Task VgnGarbageAndRefusedWrite()
    {
        Assert.Null(VgnProvider.ParseReply([0x55, 0x66, 50]));
        Assert.Null(VgnProvider.ParseReply([0x55, 0x65]));
        Assert.Null(VgnProvider.ParseReply([]));
        Assert.Empty(await new VgnProvider(new BhBatch456Hid([VgnInfo()], replies: [[], [0x55, 0x65, 64]], writeResult: -1)).PollAsync());
        Assert.Empty(await new VgnProvider(new BhBatch456Hid([VgnInfo()], replies: [[0x55, 0x66, 9]])).PollAsync());
        var other = new BhBatch456Hid([VgnInfo(pid: 0x10bc), VgnInfo(page: 0xff00)], replies: [[], [0x55, 0x65, 64]]);
        Assert.Empty(await new VgnProvider(other).PollAsync());
        Assert.Equal(0, other.Opens);
    }

    [Fact]
    public async Task VgnShortKnownOutputReportIsNotOpened()
    {
        var fake = new BhBatch456Hid([VgnInfo()], replies: [[], [0x55, 0x65, 64]]);
        Assert.Empty(await new VgnProvider(fake, new BhBatch456Caps(new(32, 32, 16))).PollAsync());
        Assert.Equal(0, fake.Opens);
    }
}
