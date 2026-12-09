using HaloBattery.Core.Providers.Vendors;
using static HaloBattery.Tests.BhPortTransport;

namespace HaloBattery.Tests;

// tests/test_darkrim.py (Python #575) plus edge cases required by AGENTS.md.
public sealed class DarkrimTests
{
    private static byte[] Reply(int seq, byte value = 0x28)
    {
        byte[] frame = [0xfe, (byte)seq, 0x10, 0x00, 0x02, 0x00, 0x00, 0x03, 0x00, 0x01, 0x01, value];
        int check = DarkrimProvider.Crc16(frame);
        return [.. frame, (byte)(check >> 8), (byte)(check & 0xff)];
    }

    private static (BhPortTransport Transport, BhPortDevice Device, DarkrimProvider Provider) Setup(params byte[][] replies)
    {
        var t = new BhPortTransport(Info(0x3654, DarkrimProvider.ProductId, "rim", 0xff02, 0x0002, DarkrimProvider.Interface));
        var dev = t.Device("rim", replies);
        return (t, dev, new DarkrimProvider(t, t.Clock, t.Clock.Monotonic, nativeWriteErrorsAsNegative: false));
    }

    [Fact]
    public void RequestMatchesTheHardwareCapture()
    {
        var request = DarkrimProvider.MakeRequest(3);
        Assert.Equal("fe 03 10 00 01 00 01 02 00 01 00 9b 15", string.Join(" ", request[1..14].Select(b => b.ToString("x2"))));
        Assert.Equal(65, request.Length);
        Assert.Equal(0, request[0]);
        Assert.All(request[14..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void ResponseParsesPercentAndCharging()
    {
        Assert.Equal((40, false), DarkrimProvider.ParseReply(Reply(3, 0x28), 3));
        Assert.Equal((90, true), DarkrimProvider.ParseReply(Reply(4, 0xda), 4));
    }

    [Fact]
    public void WrongSequenceAndCrcAreRejected()
    {
        Assert.Null(DarkrimProvider.ParseReply(Reply(3), 4));
        var broken = Reply(3); broken[12] ^= 0xff;
        Assert.Null(DarkrimProvider.ParseReply(broken, 3));
    }

    [Fact]
    public async Task PollReadsTheReceiver()
    {
        var (t, dev, provider) = Setup(Reply(1));
        var found = Assert.Single(await provider.PollAsync());
        Assert.Equal(("darkrim:6901", "DARKRIM SHADOW", 40, false, "headset", "darkrim"), (found.Key, found.Name, found.Level!.Value, found.Charging, found.Kind, found.Source));
        Assert.Equal(DarkrimProvider.MakeRequest(1), Assert.Single(dev.Writes));
        Assert.True(dev.Disposed);
        Assert.Equal(new ushort[] { 0x3654 }, t.Enumerated);
    }

    [Theory]
    [InlineData(0x00, 0, false)] [InlineData(0x64, 100, false)] [InlineData(0xe4, 100, true)]
    public void LevelBoundsAndChargingBit(byte raw, int level, bool charging) =>
        Assert.Equal((level, charging), DarkrimProvider.ParseReply(Reply(2, raw), 2));

    [Theory]
    [InlineData(0x65)] [InlineData(0x7f)] [InlineData(0xff)]
    public void OutOfRangeLevelIsRefused(byte raw) => Assert.Null(DarkrimProvider.ParseReply(Reply(2, raw), 2));

    [Fact]
    public void TruncatedEmptyAndPaddedRepliesAreHandled()
    {
        var reply = Reply(5);
        Assert.Null(DarkrimProvider.ParseReply([], 5));
        Assert.Null(DarkrimProvider.ParseReply(reply[..13], 5));
        var wire = new byte[65]; reply.CopyTo(wire, 1);
        Assert.Equal((40, false), DarkrimProvider.ParseReply(wire, 5));
        var request = Reply(5); request[4] = 0x01;   // an echoed request type, not a response
        Assert.Null(DarkrimProvider.ParseReply(request, 5));
    }

    [Fact]
    public void Crc16IsCcittFalse() => Assert.Equal(0x29b1, DarkrimProvider.Crc16("123456789"u8));

    [Fact]
    public async Task SequenceRunsOneToFifteenThenWraps()
    {
        var (t, dev, provider) = Setup();
        for (int i = 0; i < 16; i++) Assert.Empty(await provider.PollAsync());
        Assert.Equal(Enumerable.Range(1, 15).Append(1), dev.Writes.Select(w => (int)w[2]));
    }

    [Fact]
    public async Task OtherCollectionsAreNeverOpened()
    {
        var t = new BhPortTransport(Info(0x3654, DarkrimProvider.ProductId, "kbd", 0x0001, 0x0006, 3), Info(0x3654, DarkrimProvider.ProductId, "vendor", 0xff02, 0x0002, 2));
        var provider = new DarkrimProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(t.Opened);
        Assert.Contains("[DARKRIM] no interface 3 FF02:0002 collection among 2; not queried", provider.Diagnostics);
    }

    [Fact]
    public async Task DeviceDisappearingMidPollGivesNoStatus()
    {
        var (t, dev, provider) = Setup();
        dev.ReadFailure = new IOException("device disconnected");
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  read: device disconnected", provider.Diagnostics);
        Assert.True(dev.Disposed);
        t.OpenFailure = new IOException("gone");
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  open: gone", provider.Diagnostics);
    }
}
