using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// AULA HERO 68 Air on 372E:106C: BatteryHub 1.1.4 src/drivers/aula.cpp (1f964ae1), from a USB
// capture of AULA Hub. BatteryHub's tests carry no HERO frames, so the fake keyboard below follows
// its documented framing: it acknowledges each host frame (bytes 2..4, type cleared, byte 5 = sum
// of 1..4), then answers with four data frames 87 00 00 01 00 02 <level> <flags> .. and a trailer.
public sealed class AulaHeroTests
{
    private sealed class FakeHero(BhFakeClock clock, int level, int flags, bool asleep = false, bool dropFirst = false, bool pushFirst = false) : IHidDevice
    {
        private readonly Queue<byte[]> pending = new();
        public List<byte[]> Sent { get; } = [];
        public List<byte[]> AcksFromHost { get; } = [];
        private int hostFrames, keyboardCounter = 1;
        private bool dropped;

        private byte[] KeyboardFrame(int index, byte type, ReadOnlySpan<byte> payload)
        {
            var f = AulaHeroProvider.Header(keyboardCounter, index, type); keyboardCounter = (keyboardCounter + 1) & 7;
            payload.CopyTo(f.AsSpan(5)); if (type == AulaHeroProvider.TypeData) f[19] = AulaHeroProvider.Sum(f.AsSpan(1, 18));
            return f;
        }

        public int Write(ReadOnlySpan<byte> report)
        {
            var f = report.ToArray(); Sent.Add(f);
            int type = f[4] & 0x7f;
            if (type == AulaHeroProvider.TypeAck) { AcksFromHost.Add(f); return f.Length; }
            if (asleep) return f.Length;
            if (dropFirst && !dropped) { dropped = true; return f.Length; }   // lost: the host resends after 150 ms
            hostFrames++;
            if (hostFrames == 1 && pushFirst) pending.Enqueue(KeyboardFrame(1, AulaHeroProvider.TypeData, [0xfe, 0x05, 40, 0x00]));
            pending.Enqueue(AulaHeroProvider.Ack(f));
            if (type == AulaHeroProvider.TypeHostTrailer)
            {
                pending.Enqueue(KeyboardFrame(1, AulaHeroProvider.TypeData, [0x87, 0, 0, 1, 0, 2, (byte)level, (byte)flags]));
                for (int i = 2; i <= 4; i++) pending.Enqueue(KeyboardFrame(i, AulaHeroProvider.TypeData, []));
                pending.Enqueue(KeyboardFrame(5, AulaHeroProvider.TypeKeyboardTrailer, []));
            }
            return f.Length;
        }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            if (pending.Count != 0) return pending.Dequeue();
            clock.UnixSeconds += timeoutMilliseconds / 1000.0; return [];
        }
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("no feature reports");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("no feature reports");
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() { }
    }

    private static HidDeviceInfo[] Layout(string hero = "hero") =>
    [
        Info(0x372e, 0x106c, hero + "-kbd", 0x0001, 0x0006, 0, "8K Wireless Receiver"),
        Info(0x372e, 0x106c, hero + "-mouse", 0x0001, 0x0002, 1, "8K Wireless Receiver"),
        Info(0x372e, 0x106c, hero, 0xff60, 0x0061, 2, "8K Wireless Receiver"),
    ];

    [Fact]
    public async Task BatteryRequestIsFourAcknowledgedDataFramesAndATrailer()
    {
        var clock = new BhFakeClock(); var kb = new FakeHero(clock, 73, 0x10);
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["hero"] = kb });
        var s = Assert.Single(await new AulaHeroProvider(hid, clock).PollAsync());
        Assert.Equal(("aula:372e:106c", "AULA HERO 68 Air", 73, true, "keyboard", "2.4 GHz receiver", "aula"), (s.Key, s.Name, s.Level, s.Charging, s.Kind, s.Via, s.Source));
        Assert.Equal(["hero"], hid.Opened);
        var host = kb.Sent.Where(f => (f[4] & 0x7f) != 0).ToArray();
        Assert.Equal(5, host.Length);
        // First data frame: counter 1, index 1, type 0E; message 09 87 00 00 01 00; checksum.
        Assert.Equal(Bytes(0x09, 0x66, 0x05, 0x01, 0x8e, 0x09, 0x87, 0x00, 0x00, 0x01), host[0][..10]);
        Assert.Equal(AulaHeroProvider.Sum(host[0].AsSpan(1, 18)), host[0][19]);
        // Trailer: counter 5 (101b), index 5, type 08; FF - sum(message) = FF - 91 = 6E.
        Assert.Equal(Bytes(0x09, 0x66, 0x85, 0x05, 0x88), host[4][..5]);
        Assert.Equal(0x6e, host[4][12]);
        Assert.Equal(AulaHeroProvider.Sum(host[4].AsSpan(1, 12)), host[4][13]);
        Assert.Equal(5, kb.AcksFromHost.Count);   // the keyboard's four data frames and its trailer
    }

    [Fact]
    public async Task LostFrameIsResentAndAPushDoesNotEndTheWait()
    {
        var clock = new BhFakeClock(); var kb = new FakeHero(clock, 64, 0x00, dropFirst: true, pushFirst: true);
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["hero"] = kb });
        var s = Assert.Single(await new AulaHeroProvider(hid, clock).PollAsync());
        Assert.Equal((64, false), (s.Level, s.Charging));   // the reply wins over the pushed 40 %
        Assert.Equal(6, kb.Sent.Count(f => (f[4] & 0x7f) != 0));
    }

    [Fact]
    public async Task AsleepKeyboardKeepsTheLastLevelGreyedForThirtyMinutes()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["hero"] = new FakeHero(clock, 55, 0) });
        var provider = new AulaHeroProvider(hid, clock);
        Assert.Single(await provider.PollAsync());
        var sleeping = new FakeHero(clock, 55, 0, asleep: true);
        hid.Devices = new Dictionary<string, IHidDevice> { ["hero"] = sleeping };
        double before = clock.UnixSeconds;
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal((55, false, true), (kept.Level, kept.Online, kept.Asleep));
        Assert.True(clock.UnixSeconds - before <= AulaHeroProvider.DeadlineMs / 1000.0 + 0.2);   // one bounded deadline
        Assert.All(sleeping.Sent, f => Assert.Equal(0x8e, f[4]));   // only the first frame, resent
        clock.UnixSeconds += AulaHeroProvider.AsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
    }

    // Receiver A reports 55 %, then is replaced between polls by receiver B at another HID path,
    // whose keyboard stays silent: B must not show A's level as asleep.
    [Fact]
    public async Task ReceiverReplacedBySilentOneAtAnotherPathDoesNotShowTheOldLevel()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout("hero-a"), new Dictionary<string, IHidDevice> { ["hero-a"] = new FakeHero(clock, 55, 0) });
        var provider = new AulaHeroProvider(hid, clock);
        Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level);
        var b = new FakeHero(clock, 0, 0, asleep: true);
        hid.Infos = Layout("hero-b"); hid.Devices = new Dictionary<string, IHidDevice> { ["hero-b"] = b };
        Assert.Empty(await provider.PollAsync());
        Assert.NotEmpty(b.Sent);   // B was asked and stayed silent
    }

    [Fact]
    public async Task SameReceiverAtTheSamePathKeepsItsGreyedLevelWhileSilent()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout("hero-a"), new Dictionary<string, IHidDevice> { ["hero-a"] = new FakeHero(clock, 55, 0) });
        var provider = new AulaHeroProvider(hid, clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        for (int i = 0; i < 2; i++)
        {
            hid.Devices = new Dictionary<string, IHidDevice> { ["hero-a"] = new FakeHero(clock, 0, 0, asleep: true) };
            var kept = Assert.Single(await provider.PollAsync());
            Assert.Equal((55, false, true), (kept.Level, kept.Online, kept.Asleep));
        }
    }

    [Fact]
    public async Task OtherProductsAndCollectionsAreNotOpened()
    {
        var clock = new BhFakeClock();
        HidDeviceInfo[] layout = [Info(0x372e, 0x106d, "other", 0xff60, 0x0061, 2), Info(0x372e, 0x106c, "kbd", 0x0001, 0x0006, 0)];
        var hid = new BhPathTransport(layout, new Dictionary<string, IHidDevice>());
        Assert.Empty(await new AulaHeroProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    // Status byte per OpenMouse keyboard-protocol src/aula/index.ts @53c81135 (facts only): any high-nibble bit is
    // charging, any low-nibble bit full. Before, only 0x10 counted: 0x20 and a lone 0x01 read as on battery and
    // full was never shown.
    [Theory]
    [InlineData(0x00, false, false)]
    [InlineData(0x10, true, false)]
    [InlineData(0x20, true, false)]
    [InlineData(0x80, true, false)]
    [InlineData(0x01, true, true)]
    [InlineData(0x11, true, true)]
    [InlineData(0x08, true, true)]
    public async Task ReceiverStatusNibblesGiveChargingAndFull(int flags, bool charging, bool full)
    {
        var clock = new BhFakeClock(); var kb = new FakeHero(clock, 82, flags);
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["hero"] = kb });
        var s = Assert.Single(await new AulaHeroProvider(hid, clock).PollAsync());
        Assert.Equal((82, charging, full), (s.Level, s.Charging, s.Full));
    }

    // HERO 68 XS on its USB cable (372E:103E): one unfragmented 64-byte V3 report each way, last byte
    // FF - sum of bytes 0..62 (OpenMouse keyboard-protocol docs/aula-support.md, src/aula/transport.ts @53c81135).
    private static byte[] CableFrame(params int[] body)
    {
        var f = new byte[64]; f[0] = 0x09;
        for (int i = 0; i < body.Length; i++) f[1 + i] = (byte)body[i];
        f[63] = (byte)(0xff - AulaHeroProvider.Sum(f.AsSpan(0, 63)));
        return f;
    }

    private static HidDeviceInfo[] CableLayout() =>
    [
        Info(0x372e, 0x103e, "cable-kbd", 0x0001, 0x0006, 0, "HERO 68 XS"),
        Info(0x372e, 0x103e, "cable-cfg", 0xff00, 0x0001, 1, "HERO 68 XS"),
        Info(0x372e, 0x103e, "cable", 0xff60, 0x0061, 2, "HERO 68 XS"),
    ];

    [Fact]
    public async Task CableSendsOneChecksummedReportAndKeepsItsOwnIcon()
    {
        var clock = new BhFakeClock();
        var cable = new BhScriptHid(clock, [CableFrame(0x87, 0, 0, 1, 0, 2, 91, 0x10)]);
        var hid = new BhPathTransport(CableLayout(), new Dictionary<string, IHidDevice> { ["cable"] = cable });
        var s = Assert.Single(await new AulaHeroProvider(hid, clock).PollAsync());
        Assert.Equal(("aula:372e:103e", "AULA HERO 68 XS", 91, true, false, "keyboard", "USB cable"), (s.Key, s.Name, s.Level, s.Charging, s.Full, s.Kind, s.Via));
        Assert.Equal(["cable"], hid.Opened);
        var request = Assert.Single(cable.Sent);
        Assert.Equal(64, request.Length);
        Assert.Equal(Bytes(0x09, 0x87, 0x00, 0x00, 0x01, 0x00, 0x00), request[..7]);
        Assert.All(request[7..63], b => Assert.Equal(0, b));
        Assert.Equal(0x6e, request[63]);   // FF - (09 + 87 + 01)
    }

    [Fact]
    public async Task CableIgnoresBadChecksumsAndPrefersTheReplyOverAPush()
    {
        var clock = new BhFakeClock();
        var damaged = CableFrame(0x87, 0, 0, 1, 0, 2, 12, 0x00); damaged[63] ^= 1;
        var cable = new BhScriptHid(clock, [damaged, CableFrame(0xfe, 0x05, 40, 0x00), CableFrame(0x87, 0, 0, 1, 0, 2, 66, 0x01)]);
        var hid = new BhPathTransport(CableLayout(), new Dictionary<string, IHidDevice> { ["cable"] = cable });
        var s = Assert.Single(await new AulaHeroProvider(hid, clock).PollAsync());
        Assert.Equal((66, true, true), (s.Level, s.Charging, s.Full));
    }

    [Fact]
    public async Task CablePushIsUsedOnlyWhenNoReplyArrives()
    {
        var clock = new BhFakeClock();
        var cable = new BhScriptHid(clock, [CableFrame(0xfe, 0x05, 40, 0x20)]);
        var hid = new BhPathTransport(CableLayout(), new Dictionary<string, IHidDevice> { ["cable"] = cable });
        double before = clock.UnixSeconds;
        var s = Assert.Single(await new AulaHeroProvider(hid, clock).PollAsync());
        Assert.Equal((40, true, false), (s.Level, s.Charging, s.Full));
        Assert.True(clock.UnixSeconds - before <= AulaHeroProvider.DeadlineMs / 1000.0 + 0.01);
        var silent = new BhPathTransport(CableLayout(), new Dictionary<string, IHidDevice> { ["cable"] = new BhScriptHid(clock) });
        Assert.Empty(await new AulaHeroProvider(silent, clock).PollAsync());
    }

    [Fact]
    public async Task ReceiverAndCableAreBothAskedAndKeepSeparateIcons()
    {
        var clock = new BhFakeClock(); var kb = new FakeHero(clock, 55, 0);
        var cable = new BhScriptHid(clock, [CableFrame(0x87, 0, 0, 1, 0, 2, 57, 0x10)]);
        var hid = new BhPathTransport([.. Layout(), .. CableLayout()], new Dictionary<string, IHidDevice> { ["hero"] = kb, ["cable"] = cable });
        var found = await new AulaHeroProvider(hid, clock).PollAsync();
        Assert.Equal(new[] { ("aula:372e:106c", 55, false), ("aula:372e:103e", 57, true) }, found.Select(s => (s.Key, s.Level ?? -1, s.Charging)));
        Assert.Equal(["hero", "cable"], hid.Opened);
    }

    [Fact]
    public async Task CableOtherCollectionsAndProductsAreNotOpened()
    {
        var clock = new BhFakeClock();
        HidDeviceInfo[] layout = [Info(0x372e, 0x103e, "cfg", 0xff00, 0x0001, 1), Info(0x372e, 0x103e, "kbd", 0x0001, 0x0006, 0), Info(0x372e, 0x103f, "other", 0xff60, 0x0061, 2)];
        var hid = new BhPathTransport(layout, new Dictionary<string, IHidDevice>());
        Assert.Empty(await new AulaHeroProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }
}
