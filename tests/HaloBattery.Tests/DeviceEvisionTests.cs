using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// tests/test_device_evision.py: Evision-family receivers. Wire shapes: BatteryHub 1.1.2
// src/drivers/redragon_evision.cpp (Redragon K1NG M999, USB capture), ajazz_ak992.cpp and
// akko.cpp (checksum variant).
public sealed class DeviceEvisionTests
{
    private static byte[] SeqReply(int sequence, int level = 97, int state = 0)
    {
        var r = new byte[64]; r[0] = 0x04; r[1] = (byte)(sequence & 0xFF); r[2] = (byte)((sequence >> 8) & 0xFF); r[3] = 0x1A;
        r[4] = 0x02; r[8] = (byte)level; r[9] = (byte)state; return r;
    }
    private static byte[] SumReply(int level = 74, int state = 1)
    { var r = new byte[64]; r[0] = 0x04; r[3] = 0x1A; r[8] = (byte)level; r[9] = (byte)state; return r; }
    private static HidDeviceInfo Entry(ushort vid, ushort pid, int iface = 1, ushort page = 0xFF1C, ushort usage = 0x0092) =>
        ScriptedHidTransport.Info($"path-{vid:x4}-{pid:x4}", vid, pid, page, usage, iface, "receiver");
    private static (EvisionProvider Provider, ScriptedHidTransport Hid) Reader(ReceiverClock clock, params HidDeviceInfo[] infos)
    { var hid = new ScriptedHidTransport(infos) { Clock = clock }; return (new EvisionProvider(hid, clock), hid); }

    [Fact]
    public void TheM999RequestIsTheCapturedFrame()
    {
        Assert.Equal(new byte[] { 0x04, 0x01, 0x00, 0x1A, 0x02, 0x00 }, EvisionProvider.SeqRequest(1, 0x02, 32)[..6]);
        Assert.Equal(32, EvisionProvider.SeqRequest(1, 0x02, 32).Length);
    }

    [Fact]
    public void TheAkkoRequestCarriesItsChecksum()
    {
        var frame = EvisionProvider.SumRequest(64);
        Assert.Equal(((byte)0x04, (byte)0x1A, (byte)0x03, (byte)0x55), (frame[0], frame[3], frame[4], frame[7]));
        Assert.Equal(frame[3..].Sum(b => b) & 0xFFFF, frame[1] | frame[2] << 8);
    }

    [Fact]
    public void TheSeqReplyMustEchoTheRequestAndTheZeroBytes()
    {
        Assert.Equal((97, true), EvisionProvider.ParseSeq(SeqReply(7, 97, 1), 7));
        Assert.Equal((50, true), EvisionProvider.ParseSeq(SeqReply(7, 50, 2), 7));
        Assert.Equal((50, false), EvisionProvider.ParseSeq(SeqReply(7, 50, 0), 7));
        Assert.Null(EvisionProvider.ParseSeq(SeqReply(8, 50, 0), 7));
        foreach (int index in new[] { 5, 6 }) { var bad = SeqReply(7, 50, 0); bad[index] = 1; Assert.Null(EvisionProvider.ParseSeq(bad, 7)); }
        Assert.Null(EvisionProvider.ParseSeq(SeqReply(7, 101, 0), 7));
        Assert.Null(EvisionProvider.ParseSeq(SeqReply(7, 50, 3), 7));
    }

    [Fact]
    public void TheSumReplyNeedsTheStatusTypeAndALevel()
    {
        Assert.Equal((74, true), EvisionProvider.ParseSum(SumReply(74, 1)));
        Assert.Equal((74, false), EvisionProvider.ParseSum(SumReply(74, 0)));
        Assert.Null(EvisionProvider.ParseSum(SumReply(101, 0)));
        var bad = SumReply(); bad[3] = 0x1B; Assert.Null(EvisionProvider.ParseSum(bad));
    }

    [Fact]
    public async Task TheRedragonReceiverIsNamedAsAMouse()
    {
        var (provider, hid) = Reader(new ReceiverClock(), Entry(0x320F, 0x226F, iface: 0));
        var dev = new ScriptedHidDevice(SeqReply(1, 97, 0)); hid.Next.Enqueue(dev);
        var res = await provider.PollAsync();
        Assert.Equal(new[] { ("evision:320f:226f", "Redragon wireless mouse", (int?)97, false, "mouse") }, res.Select(s => (s.Key, s.Name, s.Level, s.Charging, s.Kind)));
        Assert.Equal(new byte[] { 0x04, 0x01, 0x00, 0x1A, 0x02 }, dev.Writes[0][..5]);
        Assert.Equal(32, dev.Writes[0].Length);
        Assert.All(dev.ReadCalls, call => Assert.Equal((32, 100), call));
    }

    [Fact]
    public async Task TheAk992IsAKeyboardAndUsesFlagZero()
    {
        var (provider, hid) = Reader(new ReceiverClock(), Entry(0x320F, 0x50C3, iface: 1));
        var dev = new ScriptedHidDevice(SeqReply(1, 80, 1)); hid.Next.Enqueue(dev);
        var res = await provider.PollAsync();
        Assert.Equal(new[] { ("AJAZZ AK992", (int?)80, true, "keyboard") }, res.Select(s => (s.Name, s.Level, s.Charging, s.Kind)));
        Assert.Equal(0x00, dev.Writes[0][4]);
    }

    [Theory]
    [InlineData(0x000C, "Akko V9 Dash Pro")] [InlineData(0x000F, "Akko Dash V9 Ultra")]
    public async Task TheAkkoReceiversUseTheChecksumFrame(int pid, string name)
    {
        var (provider, hid) = Reader(new ReceiverClock(), Entry(0x38EE, (ushort)pid));
        var dev = new ScriptedHidDevice(SumReply(66, 0)); hid.Next.Enqueue(dev);
        var res = await provider.PollAsync();
        Assert.Equal(new[] { ($"akko:38ee:{pid:x4}", name, (int?)66, "mouse") }, res.Select(s => (s.Key, s.Name, s.Level, s.Kind)));
        Assert.Equal(new byte[] { 0x1A, 0x03, 0x00, 0x00, 0x55 }, dev.Writes[0][3..8]);
    }

    // ENDORFY Celeris 1800 (BatteryHub 1.1.4 endorfy.cpp @ 1f964ae1): seq frame with flag 00 on its
    // 64-byte FF1C:0092 receiver collection; the reply is built from BatteryHub's parser (bytes 4..7
    // zero, level at 8, charge state at 9), as BatteryHub has no Celeris frame in its tests.
    [Fact]
    public async Task TheCeleris1800ReceiverIsAKeyboardAndUsesFlagZero()
    {
        var (provider, hid) = Reader(new ReceiverClock(), Entry(0x3738, 0x00BB, iface: 2));
        var reply = SeqReply(1, 63, 1); reply[4] = 0x00;
        var dev = new ScriptedHidDevice(reply); hid.Next.Enqueue(dev);
        var res = await provider.PollAsync();
        Assert.Equal(new[] { ("evision:3738:00bb", "ENDORFY Celeris 1800", (int?)63, true, "keyboard") }, res.Select(s => (s.Key, s.Name, s.Level, s.Charging, s.Kind)));
        Assert.Equal(new byte[] { 0x04, 0x01, 0x00, 0x1A, 0x00 }, dev.Writes[0][..5]);
        Assert.Equal(64, dev.Writes[0].Length);
        Assert.Equal(["path-3738-00bb"], hid.Opened);
    }

    [Fact]
    public async Task TheEndorfyViroHeadsetIdIsNotOpenedByTheEvisionReader()
    {
        var (provider, hid) = Reader(new ReceiverClock(), Entry(0x3738, 0x0072, iface: 3));
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task AnotherCollectionIsNotOpened()
    {
        var (provider, hid) = Reader(new ReceiverClock(), Entry(0x320F, 0x226F, page: 0xFF00));
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task TheAk992NeedsItsInterface()
    {
        var (provider, hid) = Reader(new ReceiverClock(), Entry(0x320F, 0x50C3, iface: 0));
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task SilenceKeepsTheLastLevelGreyedThenDropsIt()
    {
        var clock = new ReceiverClock();
        var (provider, hid) = Reader(clock, Entry(0x320F, 0x226F, iface: 0));
        hid.Next.Enqueue(new ScriptedHidDevice(SeqReply(1, 55, 0)));
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)55, true), (first.Level, first.Online));
        var late = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)55, false), (late.Level, late.Online));
        clock.Now += EvisionProvider.AsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task AReplyWithoutTheEchoedIdIsRefused()
    {
        var clock = new ReceiverClock();
        var (provider, hid) = Reader(clock, Entry(0x320F, 0x226F, iface: 0));
        hid.Next.Enqueue(new ScriptedHidDevice(SeqReply(2, 55, 0)));
        Assert.Empty(await provider.PollAsync());
        Assert.Contains(provider.Diagnostics, line => line.StartsWith("  unrelated report:", StringComparison.Ordinal));
    }
}
