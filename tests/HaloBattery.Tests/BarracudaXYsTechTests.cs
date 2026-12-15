using System.Text;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Razer Barracuda X (2022) on its YS-Tech receivers 1532:054E / 0550 (#760), ported from BatteryHub
// (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) src/drivers/razer_headset.cpp and razer_barracuda_gate.h at
// 1f964ae1. BatteryHub has no captured frames for this receiver (its tests/razer_barracuda_x_test.cpp simulates
// one), so the reply frames here are built from BatteryHub's parser description: input report 02 <len> <stream>,
// stream frames 50 49 <group> .. <len lo> <len hi> <payload>. The collection layout is the reporter's (Diagnostics
// in #760: interface 0, 000C:0001 and FF00:0001) plus BatteryHub's 0550 layout (interface 3, FF00:0001).
public sealed class BarracudaXYsTechTests
{
    private static HidDeviceInfo Info(ushort pid, string path, ushort page, ushort usage, int iface, ushort vid = 0x1532) =>
        BhPortTransport.Info(vid, pid, path, page, usage, iface, "Razer Barracuda X");
    private static HidDeviceInfo[] Reporter054E() => [Info(0x054e, "consumer", 0x000c, 1, 0), Info(0x054e, "vendor", 0xff00, 1, 0)];

    // An independent CRC-16/XMODEM (bitwise, MSB first, polynomial 0x1021, initial value 0).
    private static ushort Crc(IEnumerable<byte> data)
    {
        ushort crc = 0;
        foreach (byte b in data)
            for (int bit = 7; bit >= 0; bit--)
            {
                bool top = ((crc >> 15) ^ (b >> bit)) % 2 == 1;
                crc = (ushort)(crc << 1);
                if (top) crc ^= 0x1021;
            }
        return crc;
    }
    private static byte[] AiFrame(byte group, params byte[] payload)
    {
        var frame = new byte[10 + payload.Length];
        frame[0] = 0x50; frame[1] = 0x49; frame[2] = group; frame[8] = (byte)payload.Length; frame[9] = (byte)(payload.Length >> 8);
        payload.CopyTo(frame, 10); return frame;
    }
    private static byte[] Report(params byte[] stream) { var r = new byte[64]; r[0] = 2; r[1] = (byte)stream.Length; stream.CopyTo(r, 2); return r; }

    /// <summary>A simulated YS-Tech receiver and headset, after BatteryHub's description: every write is
    /// answered by GetInputReport(02) with the next scripted status ('O' by default); a taken command gets
    /// its reply frame in one input report when the headset is linked.</summary>
    private sealed class YsReceiver(BhPortClock clock) : IHyperXSessionFactory
    {
        public BhPortClock Clock { get; } = clock;
        public List<string> Opened { get; } = [];
        public List<byte[]> Writes { get; } = [];
        public List<byte> StatusIds { get; } = [];
        public Queue<char> Statuses { get; } = new();
        public bool Linked = true, DropRemoteOnAck;
        public byte Level = 64, Cable;
        /// <summary>Replaces the input reports for a taken write (null = the default reply).</summary>
        public Func<byte[], byte[][]?>? Replies;
        public int Disposed;
        public IHyperXSession Open(byte[] path) { Opened.Add(Encoding.Latin1.GetString(path)); return new Session(this); }
        public static string Describe(byte[] w) => w[7] == 0x0e ? (w[11] == 1 ? "remote on" : "remote off") : w[7] == 0x08 ? $"get {w[10]:x2}" : "?";
        public IEnumerable<string> Trace => Writes.Select(Describe);
        private sealed class Session(YsReceiver owner) : IHyperXSession
        {
            private readonly Queue<byte[]> inbox = new();
            private char status = 'O';
            public int Write(ReadOnlySpan<byte> report)
            {
                var w = report.ToArray(); owner.Writes.Add(w);
                status = owner.Statuses.Count > 0 ? owner.Statuses.Dequeue() : 'O';
                if (status != 'O') return w.Length;
                if (owner.Replies?.Invoke(w) is { } custom) { foreach (var r in custom) inbox.Enqueue(r); return w.Length; }
                if (!owner.Linked) return w.Length;
                byte group = w[7], seq = w[8];
                if (group == 0x0e && !(w[11] == 1 && owner.DropRemoteOnAck)) inbox.Enqueue(Report(AiFrame(0x0e, 0x0e, (byte)(0x80 | seq), 0)));
                if (group == 0x08) inbox.Enqueue(Report(AiFrame(0x08, w[10], 1, 1, w[10] == 0x21 ? owner.Level : owner.Cable)));
                return w.Length;
            }
            public byte[] GetInputReport(byte reportId, int length) { owner.StatusIds.Add(reportId); Assert.Equal(64, length); return status switch { '?' => [], '!' => throw new IOException("lost status"), _ => [2, (byte)status] }; }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                if (inbox.Count > 0) return inbox.Dequeue();
                owner.Clock.Now += timeoutMilliseconds / 1000.0; return [];
            }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("no feature reports");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("no feature reports");
            public void SetNonBlocking(bool nonBlocking) { }
            public string Error() => "";
            public void Dispose() => owner.Disposed++;
        }
    }

    private static (BhPortTransport Transport, YsReceiver Receiver, BarracudaXYsTechProvider Provider) Setup(IGenericHidReportCaps? caps = null, params HidDeviceInfo[] infos)
    {
        var transport = new BhPortTransport(infos.Length == 0 ? Reporter054E() : infos);
        var receiver = new YsReceiver(transport.Clock);
        return (transport, receiver, new BarracudaXYsTechProvider(transport, transport.Clock, receiver, caps));
    }

    [Fact]
    public void CrcIsXmodem()
    {
        Assert.Equal(0x31c3, Crc(Encoding.ASCII.GetBytes("123456789")));
        Assert.Equal(0x31c3, BarracudaXYsTechProvider.Crc16Xmodem(Encoding.ASCII.GetBytes("123456789")));
    }

    [Fact]
    public async Task Reporter054EIsReadThroughRemoteModeOnItsVendorCollectionOnly()
    {
        var (transport, receiver, provider) = Setup();
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("barracuda-x:054e", "Razer Barracuda X (2022)", 64, false, true, true, "headset", "barracuda_x"),
            (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Online, status.Kind, status.Source));
        Assert.Equal(["vendor"], receiver.Opened);
        Assert.Empty(transport.Opened);
        Assert.Equal(1, receiver.Disposed);
        // Remote mode on, acknowledged -> level -> cable -> remote mode off, sequence 1..4.
        Assert.Equal(["remote on", "get 21", "get 2a", "remote off"], receiver.Trace);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, receiver.Writes.Select(w => w[8]));
        // The first frame byte for byte; 33 3E is the CRC-16/XMODEM of the report with those two bytes zero.
        var first = new byte[64]; new byte[] { 2, 0x80, 7, 0x33, 0x3e, 0x50, 0x41, 0x0e, 1, 2, 0xe1, 1 }.CopyTo(first, 0);
        Assert.Equal(first, receiver.Writes[0]);
        Assert.Equal(new byte[] { 2, 0x80, 8 }, receiver.Writes[1][..3]);
        Assert.Equal(new byte[] { 0x50, 0x41, 8, 2, 3, 0x21, 0, 0 }, receiver.Writes[1][5..13]);
        Assert.Equal(new byte[] { 0x50, 0x41, 0x0e, 4, 2, 0xe1, 0 }, receiver.Writes[3][5..12]);
        foreach (var w in receiver.Writes)
        {
            Assert.Equal(64, w.Length);
            var zeroed = w.ToArray(); zeroed[3] = zeroed[4] = 0;
            Assert.Equal(Crc(zeroed), (ushort)(w[3] | w[4] << 8));
        }
        Assert.Equal(Enumerable.Repeat((byte)2, 4), receiver.StatusIds);
    }

    [Fact]
    public async Task Receiver0550IsReadAndCableOneIsCharging()
    {
        var (_, receiver, provider) = Setup(null, Info(0x0550, "ff00-if3", 0xff00, 1, 3));
        receiver.Level = 63; receiver.Cable = 1;
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("barracuda-x:0550", 63, true, true), (status.Key, status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal(["ff00-if3"], receiver.Opened);
    }

    [Fact]
    public async Task UnknownCableValueLeavesChargingUnknown()
    {
        var (_, receiver, provider) = Setup();
        receiver.Replies = w => w[7] == 0x08 && w[10] == 0x2a ? [] : null; // no answer to the cable GET
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal((64, false, false), (status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal("remote off", receiver.Trace.Last());
    }

    [Fact]
    public async Task BusyStatusIsRetried50MillisecondsApartWithTheSameFrame()
    {
        var (transport, receiver, provider) = Setup();
        receiver.Statuses.Enqueue('F'); receiver.Statuses.Enqueue('O');
        Assert.Equal(64, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal(["remote on", "remote on", "get 21", "get 2a", "remote off"], receiver.Trace);
        Assert.Equal(receiver.Writes[0], receiver.Writes[1]);
        Assert.Equal([.05], transport.Clock.Delays);
    }

    [Theory]
    [InlineData('?')]
    [InlineData('!')]
    public async Task LostStatusAfterRemoteOnStillAttemptsCleanup(char status)
    {
        var (_, receiver, provider) = Setup();
        receiver.Statuses.Enqueue(status);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(["remote on", "remote off"], receiver.Trace);
        Assert.Equal(1, receiver.Disposed);
    }

    [Fact]
    public async Task FiveBusyAnswersGiveUpWithoutSwitchingRemoteModeOff()
    {
        var (transport, receiver, provider) = Setup();
        for (int i = 0; i < 5; i++) receiver.Statuses.Enqueue('F');
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(Enumerable.Repeat("remote on", 5), receiver.Trace); // the on request was never taken
        Assert.Equal([.05, .05, .05, .05], transport.Clock.Delays);
    }

    [Fact]
    public async Task RefusedStatusStopsTheRoundButRemoteModeThatWasTakenIsSwitchedOff()
    {
        var (_, receiver, provider) = Setup();
        receiver.Statuses.Enqueue('O'); receiver.Statuses.Enqueue('X'); // GET 21 refused
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(["remote on", "get 21", "remote off"], receiver.Trace);

        var (_, refusedOn, second) = Setup();
        refusedOn.Statuses.Enqueue('X'); // remote on itself refused: nothing more is sent
        Assert.Empty(await second.PollAsync());
        Assert.Equal(["remote on"], refusedOn.Trace);
    }

    [Fact]
    public async Task UnrelatedFramesAreSkippedAndAFrameSplitAcrossTwoReportsIsReassembled()
    {
        var (_, receiver, provider) = Setup();
        receiver.Replies = w =>
        {
            if (w[7] != 0x08 || w[10] != 0x21) return null;
            var level = AiFrame(0x08, 0x21, 1, 1, 57);
            byte[] noise = [0x11, 0x22];
            var unrelated = AiFrame(0x08, 0x2a, 1, 1, 1);         // another command's reply
            var ev = AiFrame(0x0e, 0x0e, 0x85, 0);                 // a remote-mode ack for another sequence
            byte[] firstPart = [.. noise, .. unrelated, .. ev, .. level[..7]];
            return [new byte[] { 1, 9, 9 }, Report(firstPart), Report(level[7..])];
        };
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal((57, false), (status.Level, status.Charging));
        Assert.Equal(["remote on", "get 21", "get 2a", "remote off"], receiver.Trace);
    }

    [Fact]
    public async Task SilentHeadsetGivesNoStatusAndRemoteModeIsStillSwitchedOff()
    {
        var (_, receiver, provider) = Setup();
        receiver.Linked = false;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(["remote on", "remote off"], receiver.Trace);
        Assert.Contains(provider.Diagnostics, line => line.Contains("not acknowledged", StringComparison.Ordinal));

        var (_, lostAck, second) = Setup();
        lostAck.DropRemoteOnAck = true; // remote on reached the receiver, its acknowledgement was lost
        Assert.Empty(await second.PollAsync());
        Assert.Equal(["remote on", "remote off"], lostAck.Trace);
    }

    [Fact]
    public async Task LevelAbove100IsRefusedAndTheCableIsNotAsked()
    {
        var (_, receiver, provider) = Setup();
        receiver.Level = 101;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(["remote on", "get 21", "remote off"], receiver.Trace);
    }

    [Fact]
    public async Task SecondPollWithinAMinuteSendsNothingAndShowsTheLastReading()
    {
        var (transport, receiver, provider) = Setup();
        var first = Assert.Single(await provider.PollAsync());
        transport.Clock.Now = 59;
        Assert.Equal(first, Assert.Single(await provider.PollAsync()));
        Assert.Equal(4, receiver.Writes.Count);
        transport.Clock.Now = 60;
        receiver.Level = 50;
        Assert.Equal(50, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal(8, receiver.Writes.Count);
    }

    [Fact]
    public async Task FailedRoundsBackOffTwoThenFourMinutesAndTheAsleepReadingEndsAfter300Seconds()
    {
        var (transport, receiver, provider) = Setup();
        Assert.Single(await provider.PollAsync()); // read at 0
        receiver.Linked = false;
        transport.Clock.Now = 61;
        var asleep = Assert.Single(await provider.PollAsync()); // fails: next round no earlier than 181
        Assert.Equal((64, false, true, false), (asleep.Level, asleep.Online, asleep.Asleep, asleep.Charging));
        int writes = receiver.Writes.Count;
        transport.Clock.Now = 180;
        Assert.True(Assert.Single(await provider.PollAsync()).Asleep);
        Assert.Equal(writes, receiver.Writes.Count);
        transport.Clock.Now = 182; // asked again, fails again: next round no earlier than 422
        Assert.True(Assert.Single(await provider.PollAsync()).Asleep);
        Assert.Equal(writes + 2, receiver.Writes.Count);
        transport.Clock.Now = 299;
        Assert.True(Assert.Single(await provider.PollAsync()).Asleep);
        transport.Clock.Now = 301; // 300 s after the reading: no status any more
        Assert.Empty(await provider.PollAsync());
        transport.Clock.Now = 421;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(writes + 2, receiver.Writes.Count);
        receiver.Linked = true; receiver.Level = 40;
        transport.Clock.Now = 423;
        Assert.Equal(40, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal(writes + 6, receiver.Writes.Count);
    }

    [Fact]
    public async Task ReceiverPluggedInWhileRunningIsLeftAloneFor15Seconds()
    {
        var transport = new BhPortTransport();
        var receiver = new YsReceiver(transport.Clock);
        var provider = new BarracudaXYsTechProvider(transport, transport.Clock, receiver);
        Assert.Empty(await provider.PollAsync());
        transport.Infos.AddRange(Reporter054E());
        transport.Clock.Now = 100;
        Assert.Empty(await provider.PollAsync());
        transport.Clock.Now = 114.9;
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(receiver.Opened);
        transport.Clock.Now = 115;
        Assert.Equal(64, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal(["vendor"], receiver.Opened);
    }

    [Fact]
    public async Task MacronixReceiverConsumerCollectionAndSiblingIdsAreNeverOpened()
    {
        var (transport, receiver, provider) = Setup(null,
            Info(0x0552, "0552-ff00-0", 0xff00, 0, 3), Info(0x0552, "0552-ff00-1", 0xff00, 1, 3),
            Info(0x054e, "054e-consumer", 0x000c, 1, 0), Info(0x054e, "054e-ff00-2", 0xff00, 2, 0),
            Info(0x0551, "0551-ff00-1", 0xff00, 1, 3), Info(0x054f, "054f-ff00-1", 0xff00, 1, 0),
            Info(0x0550, "other-vendor", 0xff00, 1, 3, vid: 0x1234));
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(receiver.Opened);
        Assert.Empty(transport.Opened);
        Assert.Equal([(ushort)0x1532], transport.Enumerated);
    }

    private sealed class Caps(int input, int output) : IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path) => new(input, output, 0);
    }

    [Fact]
    public async Task ReportsWindowsKnowsAreShorterThan64BytesAreNotWritten()
    {
        var (_, receiver, provider) = Setup(new Caps(64, 32));
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(receiver.Opened);
        var (_, fits, second) = Setup(new Caps(64, 64));
        Assert.Single(await second.PollAsync());
        Assert.Equal(["vendor"], fits.Opened);
    }

    [Fact]
    public async Task RazerProviderLeavesBothYsTechReceiversAlone()
    {
        var transport = new BhPortTransport([.. Reporter054E(), Info(0x0550, "0550", 0xff00, 1, 3)]);
        using var provider = new RazerProvider(transport, transport.Clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(transport.Opened);
    }
}
