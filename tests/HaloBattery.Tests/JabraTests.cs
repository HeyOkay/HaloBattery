using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.AudioLinkTestWire;

namespace HaloBattery.Tests;

public sealed class JabraTests
{
    [Theory]
    [InlineData(0, 0, true)] [InlineData(100, 5, true)] [InlineData(101, 1, false)] [InlineData(21, 4, true)]
    public void BatteryUsesFlagBitZeroAndRangeWhileNakHasPriorityOverLengthAndOp(byte level, byte flags, bool valid)
    {
        var r = JabraProvider.ParseBattery([flags, level]); if (valid) Assert.Equal(((int)level, (flags & 1) != 0), r); else Assert.Null(r); Assert.Empty(JabraProvider.ReplyPayload(JabraNak(), 0x20, 0x12, 2)!); Assert.Null(JabraProvider.ReplyPayload(JabraBattery(), 0x21, 0x12, 2)); Assert.Equal(JabraRequest(0x20), JabraProvider.MakeRequest(0x20, 0x12, 2));
    }
    [Fact]
    public void MalformedReplyLengthHeaderAndNameDoNotInventPayloads()
    {
        var frame = JabraBattery(); frame[4] = 0xff; Assert.Equal(57, JabraProvider.ReplyPayload(frame, 0x20, 0x12, 2)!.Length); Assert.Null(JabraProvider.ReplyPayload(frame[..10], 0x20, 0x12, 2)); frame[4] = 0xc5; Assert.Null(JabraProvider.ReplyPayload(frame, 0x20, 0x12, 2)); Assert.Equal("A", JabraProvider.ParseName([3, 0x1c, 65, 0x1f])); Assert.Null(JabraProvider.ParseName([0])); Assert.Null(JabraProvider.ParseName([3, 65])); Assert.Equal("A�", JabraProvider.ParseName([2, 65, 255]));
    }
    [Fact]
    public async Task BatteryComesBeforeNameAndSuccessfulNameIsAskedOnlyOnce()
    {
        var a = Jabra(); var t = new KeyboardTransactionsTransport([Open(a), Write(JabraRequest(0x20)), Read(64, 300, JabraBattery()), Write(JabraRequest(0x21, 2, 0)), Read(64, 300, JabraName()), Close(), Open(a), Write(JabraRequest(0x22)), Read(64, 300, JabraBattery(0x22, 22, 5)), Close()]); var p = new JabraProvider(t, t.Clock);
        var first = await p.ReadAsync(a.Path); Assert.Equal("Jabra Evolve2 65", first?.Name); var next = await p.ReadAsync(a.Path); Assert.Equal(("Jabra Evolve2 65", 22, true), next); t.Complete();
    }
    [Fact]
    public async Task NormalNakRemovesNameButRawIoFailurePreservesIt()
    {
        var a = Jabra(); var s = new List<HidReplayStep> { Open(a), Write(JabraRequest(0x20)), Read(64, 300, JabraBattery()), Write(JabraRequest(0x21, 2, 0)), Read(64, 300, JabraName()), Close(), Open(a), Write(JabraRequest(0x22)), Read(64, 300) with { Failure = new IOException("link error") }, Close(), Open(a), Write(JabraRequest(0x23)), Read(64, 300, JabraNak(0x23)), Close() }; var t = new KeyboardTransactionsTransport(s); var p = new JabraProvider(t, t.Clock); await p.ReadAsync(a.Path); Assert.Null(await p.ReadAsync(a.Path)); Assert.Single(p.SnapshotState().Names); Assert.Null(await p.ReadAsync(a.Path)); Assert.Empty(p.SnapshotState().Names); t.Complete();
    }
    [Fact]
    public async Task SixReadLimitSkipsEventsAndSilenceWithoutRetryingTheRequest()
    {
        var a = Jabra(); var s = new List<HidReplayStep> { Open(a), Write(JabraRequest(0x20)) }; for (int n = 0; n < 6; n++) s.Add(Read(64, 300, n == 0 ? JabraBattery(0xff) : null)); s.Add(Close()); var t = new KeyboardTransactionsTransport(s); Assert.Null(await new JabraProvider(t, t.Clock).ReadAsync(a.Path)); Assert.Equal(1800, t.Clock.Milliseconds); t.Complete();
    }
    [Fact]
    public void SequenceStartsAtTwentyAndWrapsThroughZero()
    { var p = new JabraProvider(new KeyboardTransactionsTransport([])); for (int n = 0; n < 257; n++) Assert.Equal((0x20 + n) & 255, p.NextSequence()); }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterNameReadOrDisposeRestoresSequenceAndNamesSoNextRequestIsTwenty(bool close)
    {
        var a = Jabra(); var t = new KeyboardTransactionsTransport([Open(a), Write(JabraRequest(0x20)), Read(64, 300, JabraBattery()), Write(JabraRequest(0x21, 2, 0)), Read(64, 300, JabraName()), Close()]); var p = new JabraProvider(t, t.Clock); using var c = new CancellationTokenSource(); int reads = 0; if (close) t.AfterClose = c.Cancel; else t.AfterRead = () => { if (++reads == 2) c.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.ReadAsync(a.Path, c.Token)); Assert.Equal(0x20, p.SnapshotState().Sequence); Assert.Empty(p.SnapshotState().Names); t.Complete();
    }
    [Theory]
    [InlineData(0x0e40, 0xff00, 1)] [InlineData(0x24c7, 0xb, 5)] [InlineData(0x24c7, 0xff00, 2)]
    public async Task ForeignPidAndStandardOrOtherVendorCollectionNeverOpens(int pid, int page, int usage)
    { var a = Jabra(pid: pid) with { UsagePage = (ushort)page, Usage = (ushort)usage }; var t = new KeyboardTransactionsTransport([Enum(0x0b0e, a)]); Assert.Empty(await new JabraProvider(t, t.Clock).PollAsync()); t.Complete(); }
}
