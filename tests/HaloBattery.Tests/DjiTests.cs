using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.ControllerStreamWire;

namespace HaloBattery.Tests;

public sealed class DjiTests
{
    // Bit-at-a-time independent CRC oracle for modified passive captured frames.
    internal static byte[] WithGauge(int gauge,bool charging=false)
    {
        var r=DjiStatus();r[59]=(byte)((gauge<<2)|(charging?2:0));Seal(r);return r;
    }
    internal static void Seal(byte[] r)
    {
        int crc=0x3692;
        foreach(byte b in r[..^2]){crc^=b;for(int n=0;n<8;n++)crc=(crc&1)!=0?(crc>>1)^0x8408:crc>>1;}
        r[^2]=(byte)crc;r[^1]=(byte)(crc>>8);
    }
    [Fact]
    public void DocumentedExternalCommandAndRealCapturedFramesValidateBothSeedsWithoutTrustingBuilder()
    {
        var documented=Convert.FromHexString("551604fc025a40b6405b0102ffff000037000100dde2");Assert.Equal(0,DjiProtocol.Crc16(documented,0x3692));Assert.True(DjiProtocol.CrcOk(documented));Assert.True(DjiProtocol.CrcOk(DjiStatus()));Assert.True(DjiProtocol.CrcOk(DjiIdentity()));var bad=DjiStatus();bad[60]^=1;Assert.False(DjiProtocol.CrcOk(bad));
    }
    [Fact]
    public void SplitSkipsNoiseRetainsPartialIdentityAndReassemblesAcrossReads()
    {
        var status=DjiStatus();var identity=DjiIdentity();var a=DjiProtocol.SplitFrames([0,0x55,1,..status,..identity[..40]]);Assert.Equal(status,Assert.Single(a.Frames));Assert.Equal(identity[..40],a.Rest);var b=DjiProtocol.SplitFrames([..a.Rest,..identity[40..]]);Assert.Equal(identity,Assert.Single(b.Frames));Assert.Empty(b.Rest);
    }
    [Fact]
    public void SplitDoesNotConfuseShortFalseHeadersWithPartialValidFrame()
    {var r=DjiProtocol.SplitFrames([0x55,13,4,0,9,0x55,86,4,0]);Assert.Empty(r.Frames);Assert.Equal(new byte[]{0x55,86,4,0},r.Rest);}
    [Fact]
    public void DialectAndPhysicalUnitNumberAreIndependentOfSlotPosition()
    {
        Assert.Equal("v2",DjiProtocol.Dialect(DjiStatus()));Assert.Equal("?",DjiProtocol.Dialect([0x55,14,4]));var r=DjiStatus();r[53]=2;r[85]=1;var tx=DjiProtocol.DecodeStatus(r);Assert.NotNull(tx);Assert.Equal(2,tx["tx2"].Unit);Assert.Equal(1,tx["tx1"].Gauge);Assert.Null(DjiProtocol.DecodeStatus(DjiIdentity()));
    }
    [Fact]
    public void IdentityIsSeparateFromAudioTagsAndRetainsFirmwareSerialProduct()
    {
        var got=DjiProtocol.IdentityRecords(DjiIdentity());Assert.Equal("8PCTP6F015M7AU",got["rx"]["serial"]);Assert.Equal("2.3.17.0",got["rx"]["firmware"]);Assert.Equal("DJI Mic Mini 2",got["tx1"]["product"]);Assert.Equal("B3MTP6J014889X",got["tx1"]["serial"]);Assert.Equal("B3MTP6J014R7XH",got["tx2"]["serial"]);Assert.Contains(1,DjiProtocol.RecordTags(DjiIdentity()));Assert.Contains(6,DjiProtocol.RecordTags(DjiIdentity()));
    }
    [Fact]
    public void ThreeMissingBitPushesDropOnlySecondTransmitterAndReappearingSlotClearsGone()
    {
        var c=new DjiReceiverCache(new KeyboardTransactionsClock());c.Absorb(DjiIdentity());c.Absorb(DjiStatus());c.Absorb(DjiTx2Off());Assert.Equal(1,c.SnapshotState().State["tx2"].Misses);Assert.Null(c.SnapshotState().State["tx2"].Gone);c.Absorb(DjiTx2Off());Assert.Null(c.SnapshotState().State["tx2"].Gone);c.Absorb(DjiTx2Off());Assert.NotNull(c.SnapshotState().State["tx2"].Gone);Assert.Equal(1,c.SnapshotState().Bitmask);c.Absorb(DjiStatus());Assert.Null(c.SnapshotState().State["tx2"].Gone);Assert.Equal(0,c.SnapshotState().State["tx2"].Misses);Assert.Equal(3,c.SnapshotState().Bitmask);
    }
    [Fact]
    public void InvalidCrcCannotMoveBatteryOrErasePreviouslyReadIdentity()
    {
        var c=new DjiReceiverCache(new KeyboardTransactionsClock());c.Absorb(DjiIdentity());c.Absorb(DjiStatus());var bad=WithGauge(7,true);bad[60]^=1;c.Absorb(bad);var snapshot=c.SnapshotState();Assert.Equal(1,snapshot.State["tx1"].Gauge);Assert.False(snapshot.State["tx1"].Charging);Assert.Equal(1,snapshot.Counts["bad-crc"]);Assert.Equal("DJI Mic Mini 2",snapshot.Info["tx1"]["product"]);Assert.Equal(1,snapshot.Counts["status"]);
    }
    [Fact]
    public void ConnectedBitWithoutNewSlotPreservesLastSeenRatherThanInventingFreshness()
    {
        var clock=new KeyboardTransactionsClock();var c=new DjiReceiverCache(clock);c.Absorb(DjiStatus());double seen=c.SnapshotState().State["tx2"].Seen;clock.Milliseconds=5000;var r=DjiTx2Off();r[44]=3;Seal(r);c.Absorb(r);var tx=c.SnapshotState().State["tx2"];Assert.Equal(seen,tx.Seen);Assert.Equal(0,tx.Misses);Assert.Null(tx.Gone);
    }
    [Fact]
    public void SlotWhoseBitIsClearCountsOneMissInTheSameStatusPush()
    {
        var c=new DjiReceiverCache(new KeyboardTransactionsClock());var r=DjiStatus();r[44]=1;Seal(r);c.Absorb(r);Assert.Equal(1,c.SnapshotState().State["tx2"].Misses);Assert.Equal(0,c.SnapshotState().State["tx1"].Misses);
    }
    [Fact]
    public void SnapshotAndRestorePreserveIndependentNestedIdentityAndCounters()
    {
        var c=new DjiReceiverCache(new KeyboardTransactionsClock());c.Absorb(DjiIdentity());c.Absorb(DjiStatus());var before=c.SnapshotState();c.Absorb(DjiTx2Off());Assert.Equal(2,c.SnapshotState().Counts["status"]);c.RestoreState(before);Assert.Equal(1,c.SnapshotState().Counts["status"]);Assert.Equal(3,c.SnapshotState().Bitmask);Assert.Equal(0,before.State["tx2"].Misses);
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    public void PassiveGaugeAndChargingBitsHaveNoInventedPercentageInDecoder(int gauge)
    {var c=new DjiReceiverCache(new KeyboardTransactionsClock());c.Absorb(WithGauge(gauge,true));var tx=c.SnapshotState().State["tx1"];Assert.Equal(gauge,tx.Gauge);Assert.True(tx.Charging);}
    [Fact]
    public void PreCancelledAbsorbCannotAddIdentityOrStatus()
    {using var token=new CancellationTokenSource();token.Cancel();var c=new DjiReceiverCache(new KeyboardTransactionsClock());Assert.ThrowsAny<OperationCanceledException>(()=>c.Absorb(DjiStatus(),token.Token));Assert.Empty(c.SnapshotState().State);Assert.Empty(c.SnapshotState().Counts);}
    [Fact]
    public void IdentityAsciiReplacementIsPerInvalidByteAndTrimsOnlyNulAndSpace()
    {
        byte[] frame=[..new byte[14],6,1,0,0,0,7,0,32,0xff,0xfe,65,9,0,0,0];var info=DjiProtocol.IdentityRecords(frame);Assert.Equal("\ufffd\ufffdA\t",info["tx1"]["product"]);
    }
    [Fact]
    public void UnrelatedTagStillKeepsKnownEmptyUnitButTruncatedRecordNeverAddsIt()
    {
        byte[] frame=[..new byte[14],5,2,0,0,0,0,0,0];Assert.Empty(DjiProtocol.IdentityRecords(frame)["tx2"]);Assert.Contains(5,DjiProtocol.RecordTags(frame));frame[19]=10;Assert.Empty(DjiProtocol.IdentityRecords(frame));Assert.Empty(DjiProtocol.RecordTags(frame));
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void ShortTailIsRetainedExactlyWithoutSpeculativeFraming(int length)
    {var raw=new byte[]{0x55,86,4}.Take(length).ToArray();var r=DjiProtocol.SplitFrames(raw);Assert.Empty(r.Frames);Assert.Equal(raw,r.Rest);}    [Fact]
    public void FirstStatusSignalsOnlyAfterCompleteSnapshotAndIdentityAloneDoesNotSettle()
    {
        var c=new DjiReceiverCache(new KeyboardTransactionsClock());c.Absorb(DjiIdentity());Assert.False(c.IsSettled);int callbacks=0;c.Settled+=()=>{var s=c.SnapshotState();Assert.Equal(2,s.State.Count);Assert.Equal(3,s.Bitmask);callbacks++;};c.Absorb(DjiStatus());Assert.True(c.IsSettled);Assert.Equal(1,callbacks);
    }
    [Fact]
    public void CancellationDuringClockObservationRollsBackFrameCounterAndBatteryBeforeSettled()
    {
        var clock=new KeyboardTransactionsClock();var c=new DjiReceiverCache(clock);using var token=new CancellationTokenSource();clock.OnTimeRead=token.Cancel;Assert.ThrowsAny<OperationCanceledException>(()=>c.Absorb(DjiStatus(),token.Token));Assert.Empty(c.SnapshotState().Counts);Assert.Empty(c.SnapshotState().State);Assert.False(c.IsSettled);
    }}
