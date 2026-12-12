using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

public sealed class CompXProtocolTests
{
    [Fact]
    public void PowerRequestMatchesIndependentSeventeenByteSourceFrame()
    {
        Assert.Equal(PowerRequest(), CompXProtocol.MakeRequest()); Assert.Equal(0x55, CompXProtocol.MakeRequest().Sum(b => b) & 255);
        Assert.Equal(0x49, CompXProtocol.Checksum(new byte[] { 8, 4 }));
        Assert.Equal(0x55, CompXProtocol.Checksum([]));
    }
    [Theory]
    [InlineData(-1, 0x56)] [InlineData(0, 0x55)] [InlineData(256, 0x55)]
    [InlineData(0x1234, 0x21)] [InlineData(int.MaxValue, 0x56)] [InlineData(int.MinValue, 0x55)]
    public void ChecksumIsModuloTwoHundredFiftySixForSourceIntegerInputs(int value, int expected) => Assert.Equal(expected, CompXProtocol.ChecksumValues([value]));
    [Theory]
    [InlineData(0, 0, 0, false)] [InlineData(100, 1, 100, true)] [InlineData(40, 255, 40, true)]
    [InlineData(101, 0, null, false)] [InlineData(255, 1, null, false)]
    public void PowerChecksOnlySourceLevelRangeAndNonzeroCableFlag(byte raw, byte flag, int? level, bool charging)
    {
        var r = CompXProtocol.ParsePower(Power(raw, flag));
        if (level is int value) Assert.Equal((value, charging), r); else Assert.Null(r);
    }
    [Fact]
    public void WrongHeaderCommandChecksumAndTruncationAreRefusedButTrailingBytesAreIgnored()
    {
        var valid = Power(80); Assert.Equal((80, false), CompXProtocol.ParsePower([.. valid, 0xff, 0xff]));
        foreach (int i in new[] { 0, 1, 6, 16 }) { var corrupt = valid.ToArray(); corrupt[i] ^= 0x40; Assert.Null(CompXProtocol.ParsePower(corrupt)); }
        for (int length = 0; length < 17; length++) Assert.Null(CompXProtocol.ParsePower(valid[..length]));
        // Unlike a model reply, the source power parser has no status gate.
        valid[2] = 0xff; valid[16] = (byte)((0x55 - valid[..16].Sum(b => b)) & 255); Assert.Equal((80, false), CompXProtocol.ParsePower(valid));
    }
    [Theory]
    [InlineData(0x0000, 0)] [InlineData(0x0fad, 4013)] [InlineData(0x1129, 4393)] [InlineData(0xffff, 65535)]
    public void VoltageIsIndependentBigEndianFieldWithoutHeaderOrChecksumValidation(int raw, int expected)
    {
        var r = new byte[10]; r[8] = (byte)(raw >> 8); r[9] = (byte)raw;
        Assert.Equal(expected, CompXProtocol.VoltageMv(r)); Assert.Null(CompXProtocol.VoltageMv(r[..9]));
    }
    [Theory]
    [InlineData(null)] [InlineData(0)] [InlineData(17)] [InlineData(65)]
    public void CachedReadOnlyOutputLengthIncludesUnknownAndIgnoresLaterMetadataChanges(int? output)
    {
        var path = "fixture"u8.ToArray(); var caps = new PulsarTestCaps(); caps.Answers[Convert.ToHexString(path)] = output; var protocol = new CompXProtocol(caps);
        Assert.Equal(output, protocol.OutputLength(path)); caps.Answers[Convert.ToHexString(path)] = 999;
        Assert.Equal(output, protocol.OutputLength(path.ToArray())); Assert.Single(caps.Calls);
        Assert.Equal(output, protocol.SnapshotCaps()[Convert.ToHexString(path)]);
        Assert.Equal(999, protocol.QueryOutputLength(path)); Assert.Equal(2, caps.Calls.Count);
    }
    [Fact]
    public void CapsKeysAreExactBytesAndRestorationPreservesCachedUnknown()
    {
        var caps = new PulsarTestCaps(); var p = new CompXProtocol(caps); p.OutputLength("a"u8.ToArray()); var before = p.SnapshotCaps();
        caps.Answers[Convert.ToHexString("A"u8)] = 17; Assert.Equal(17, p.OutputLength("A"u8.ToArray()));
        p.RestoreCaps(before); Assert.Single(p.SnapshotCaps()); Assert.Null(p.OutputLength("a"u8.ToArray())); Assert.Equal(2, caps.Calls.Count);
    }
    [Fact]
    public void MetadataFailureIsCachedUnknownAndCancellationNeverAddsLateCaps()
    {
        var caps = new PulsarTestCaps { Failure = new IOException("metadata unavailable") }; var p = new CompXProtocol(caps);
        Assert.Null(p.OutputLength("a"u8.ToArray())); Assert.Null(p.OutputLength("a"u8.ToArray())); Assert.Single(caps.Calls);
        using var cancel = new CancellationTokenSource(); caps.Failure = null; caps.AfterGet = cancel.Cancel; var before = p.SnapshotCaps();
        Assert.ThrowsAny<OperationCanceledException>(() => p.OutputLength("b"u8.ToArray(), cancel.Token));
        Assert.Equal(before, p.SnapshotCaps());
    }
}
