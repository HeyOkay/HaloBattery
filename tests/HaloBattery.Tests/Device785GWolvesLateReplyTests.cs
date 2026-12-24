using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

// #785: a G-Wolves WARG on its 8K receiver (33E4:3854, "G-Wolves Receiver RS") stayed greyed for
// minutes while in use; its Diagnostics showed no frame at all inside the single 250 ms wait.
// The receiver now gets up to five more 250 ms waits for the first frame; other ids keep one.
public sealed class Device785GWolvesLateReplyTests
{
    private sealed class Bus : IHidTransport, IGenericHidReportCaps, IClock
    {
        public readonly List<HidDeviceInfo> Infos = [];
        public byte[]? Answer;
        public byte[]? First;                       // a frame that arrives at once, before the answer
        public int LateReads;
        public int ReadsAfterWrite;
        public double Mono = 100, Now = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public HidReportLengths? Get(byte[] path) => new(17, 17, 0);
        public PulsarProvider Provider() => new(this, this, this, false, () => Mono, () => 5000);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Infos.Where(d => d.VendorId == vendorId).ToArray();
        public IHidDevice OpenPath(byte[] path) => new Device(this);
        private sealed class Device(Bus bus) : IHidDevice
        {
            private bool written;
            private int late;
            private byte[]? pending, first;
            public int Write(ReadOnlySpan<byte> report)
            {
                written = true; late = bus.LateReads; pending = bus.Answer; first = bus.First; return report.Length;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                if (written) bus.ReadsAfterWrite++;
                if (first is not null) { var frame = first; first = null; return frame; }
                if (pending is not null && late-- <= 0) { var reply = pending; pending = null; return reply; }
                bus.Mono += timeoutMilliseconds / 1000.0; return [];
            }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException();
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException();
            public void Dispose() { }
        }
    }

    private static HidDeviceInfo Info(int vid, int pid) =>
        new(Encoding.ASCII.GetBytes($@"\\?\hid#vid_{vid:x4}&pid_{pid:x4}#col05"), (ushort)vid, (ushort)pid, null, 0, null, null, 0xff02, 2, 1);

    private static byte[] Power(int level, bool charging = false, int mv = 3800)
    {
        var frame = new byte[17]; frame[0] = 8; frame[1] = 4; frame[5] = 2; frame[6] = (byte)level; frame[7] = (byte)(charging ? 1 : 0);
        frame[8] = (byte)(mv >> 8); frame[9] = (byte)(mv & 255);
        frame[16] = (byte)((0x55 - frame[..16].Sum(b => b)) & 255); return frame;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task TheWargReceiverWaitsForALateFirstFrame(int late)
    {
        var bus = new Bus { Answer = Power(62), LateReads = late }; bus.Infos.Add(Info(0x33e4, 0x3854));
        var provider = bus.Provider();
        var s = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:33e43854", 62, true), (s.Key, s.Level, s.Online));
        Assert.Contains($"  first frame after {late} extra wait(s) of 250 ms", provider.Diagnostics);
        Assert.Equal(late + 1, bus.ReadsAfterWrite);
    }

    [Fact]
    public async Task TheWargReceiverGivesUpAfterOneAndAHalfSeconds()
    {
        var bus = new Bus { Answer = Power(62), LateReads = 6 }; bus.Infos.Add(Info(0x33e4, 0x3854));
        var provider = bus.Provider();
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(6, bus.ReadsAfterWrite);
        Assert.Contains("  nothing within 1500 ms", provider.Diagnostics);
        Assert.Contains("    no reply (asleep, or the mouse is idle)", provider.Diagnostics);
    }

    [Fact]
    public async Task AnOnTimeReplyNeedsNoExtraWaitAndNoExtraLine()
    {
        var bus = new Bus { Answer = Power(62) }; bus.Infos.Add(Info(0x33e4, 0x3854));
        var provider = bus.Provider();
        Assert.Equal(62, Assert.Single(await provider.PollAsync()).Level);
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("extra wait", StringComparison.Ordinal) || line.Contains("nothing within", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnlyTheFirstFrameGetsTheExtraWaits()
    {
        // an event frame came at once, then silence: that is an answer from the receiver, so the
        // read ends at the next empty wait as before instead of waiting another 1.25 s
        var bus = new Bus { First = [8, 0x0b, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] }; bus.Infos.Add(Info(0x33e4, 0x3854));
        var provider = bus.Provider();
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(2, bus.ReadsAfterWrite);
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("extra wait", StringComparison.Ordinal) || line.Contains("nothing within", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OtherCompXReceiversKeepTheirSingleWait()
    {
        var bus = new Bus { Answer = Power(62), LateReads = 1 }; bus.Infos.Add(Info(0x14a5, 0xc018));
        var provider = bus.Provider();
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(1, bus.ReadsAfterWrite);
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("nothing within", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyTheWargReceiverIsPatient() =>
        Assert.Equal(new[] { ((ushort)0x33e4, (ushort)0x3854) }, PulsarProvider.PatientPowerPids.Keys.ToArray());
}
