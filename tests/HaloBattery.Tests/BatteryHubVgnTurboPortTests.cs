using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

// VGN Dragonfly Turbo receivers (391D) from BatteryHub 1.1.4 src/drivers/ajazz_aula_receivers.cpp
// PollVgnTurbo (krisgfx9/Wireless-Device-Battery-Monitor @ 1f964ae1, GPL-3.0; protocol reference
// only; untested there). Layout: vendor collection FFC1:0001 with 64-byte input and output reports.
// Replies are built from BatteryHub's parser: [B4][06] .. byte 20 = battery % in bits 0-6.
public sealed class BatteryHubVgnTurboPortTests
{
    private static byte[] Reply(byte level) { var r = new byte[64]; r[0] = 0xb4; r[1] = 6; r[20] = level; return r; }

    [Theory]
    [InlineData(0x1a20, "VGN Dragonfly 3 Turbo")]
    [InlineData(0x1a23, "VGN Dragonfly F1 V5 Turbo+")]
    [InlineData(0x1a36, "VGN Dragonfly 3 MINI Turbo+")]
    [InlineData(0x1a3c, "VGN Dragonfly F1 V5 Air Turbo+")]
    [InlineData(0x1a3e, "VGN Dragonfly 3 RT+")]
    public async Task TurboReceiverIsAskedOnItsVendorCollectionOnly(int pid, string name)
    {
        var hid = new Hid((ushort)pid); hid.Replies.Enqueue(Reply(0x80 | 63));
        var r = Assert.Single(await new VgnProvider(hid, hid, hid).PollAsync());
        Assert.Equal(($"vgn:{pid:x4}", name, (int?)63, false, false, true, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.ChargingKnown, r.Online, r.Kind));
        Assert.Equal(["vendor"], hid.Opened);
        var sent = Assert.Single(hid.Sent); Assert.Equal(64, sent.Length); Assert.Equal(new byte[] { 0xb3, 6, 0 }, sent[..3]);
    }

    [Fact]
    public async Task GarbageAndOutOfRangeRepliesAreSkippedUntilTheDeadline()
    {
        var hid = new Hid(0x1a20); var shortReply = Reply(50)[..20]; var wrong = Reply(50); wrong[1] = 7;
        hid.Replies.Enqueue(shortReply); hid.Replies.Enqueue(wrong); hid.Replies.Enqueue(Reply(101));
        var p = new VgnProvider(hid, hid, hid); Assert.Empty(await p.PollAsync());
        Assert.Contains("  no info reply", p.Diagnostics);
    }

    [Fact]
    public async Task AsleepMouseKeepsItsLastLevelGreyForAtMostThreeHundredSecondsAndUnplugDropsIt()
    {
        var hid = new Hid(0x1a20); var p = new VgnProvider(hid, hid, hid);
        hid.Replies.Enqueue(Reply(70)); Assert.Equal(70, Assert.Single(await p.PollAsync()).Level);
        hid.Replies.Enqueue(Reply(0));
        var grey = Assert.Single(await p.PollAsync()); Assert.Equal((70, false, true), (grey.Level.GetValueOrDefault(), grey.Online, grey.Asleep));
        Assert.Contains("  the mouse is asleep", p.Diagnostics);
        hid.Now += 300; hid.Replies.Enqueue(Reply(0)); Assert.Empty(await p.PollAsync());
        hid.Replies.Enqueue(Reply(70)); Assert.Single(await p.PollAsync());
        hid.Present = false; Assert.Empty(await p.PollAsync());
        hid.Present = true; hid.Replies.Enqueue(Reply(0)); Assert.Empty(await p.PollAsync());
    }

    [Theory]
    [InlineData(0x1a24, 64, 64, true)]  // sibling id outside the table
    [InlineData(0x1a20, 32, 64, true)]  // known input length is not 64
    [InlineData(0x1a20, 64, 64, false)] // no FFC1:0001 collection
    public async Task OtherIdsLengthsOrCollectionsAreNeverOpened(int pid, int input, int output, bool vendorPage)
    {
        var hid = new Hid((ushort)pid, vendorPage ? 0xffc1 : 0xff00) { Lengths = new(input, output, 0) }; hid.Replies.Enqueue(Reply(50));
        Assert.Empty(await new VgnProvider(hid, hid, hid).PollAsync()); Assert.Empty(hid.Opened);
    }

    private sealed class Hid(ushort pid, int page = 0xffc1) : IHidTransport, IGenericHidReportCaps, IClock
    {
        public double Now { get; set; } = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
        public bool Present { get; set; } = true;
        public HidReportLengths Lengths { get; set; } = new(64, 64, 0);
        public Queue<byte[]> Replies { get; } = new();
        public List<string> Opened { get; } = [];
        public List<byte[]> Sent { get; } = [];
        public HidReportLengths? Get(byte[] path) => Encoding.ASCII.GetString(path) == "vendor" ? Lengths : new(8, 0, 0);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => vendorId != 0x391d || !Present ? [] :
            [new("mouse"u8.ToArray(), 0x391d, pid, null, 0, null, "", 0x0001, 2, 0), new("vendor"u8.ToArray(), 0x391d, pid, null, 0, null, "", (ushort)page, 1, 1)];
        public IHidDevice OpenPath(byte[] path) { Opened.Add(Encoding.ASCII.GetString(path)); return new Device(this); }
        private sealed class Device(Hid owner) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) { owner.Sent.Add(report.ToArray()); return report.Length; }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("output reports only");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("output reports only");
            public byte[] Read(int length, int timeoutMilliseconds) { if (owner.Replies.TryDequeue(out var r)) return r; owner.Now += timeoutMilliseconds / 1000d; return []; }
            public void SetNonBlocking(bool nonBlocking) { }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
            public HidReportLengths? GetReportLengths() => owner.Lengths;
            public void Dispose() { }
        }
    }
}
