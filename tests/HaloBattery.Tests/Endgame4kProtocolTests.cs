using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.HeldStatefulMouseWire;
using P=HaloBattery.Core.Providers.Vendors.Endgame4kProtocol;

namespace HaloBattery.Tests;

public sealed class Endgame4kProtocolTests
{
    [Theory]
    [InlineData(14)] [InlineData(180)]
    public void OnlyTheSourcedA1IdentityAndBatteryRequestsAreBuilt(int command)
    {Assert.Equal(A1Request(command),P.Request(command));}

    [Fact]
    public void EveryOtherByteCommandAndNonzeroTargetAreRejectedWithoutIo()
    {for(int cmd=0;cmd<256;cmd++)if(cmd is not(14 or 180))Assert.Throws<ArgumentException>(()=>P.Request(cmd));Assert.Throws<ArgumentException>(()=>P.Request(14,1));Assert.Throws<ArgumentException>(()=>P.Request(180,15));}

    [Theory]
    [InlineData(63)] [InlineData(64)]
    public void ExplicitA1SuccessLayoutsHaveNoChecksumOrCommandEchoGate(int length)
    {var r=A1Reply(length:length);r[2]=0xff;r[^1]=0xff;Assert.Equal(r,P.Response(r));Assert.Equal(75,P.Battery(r));}

    [Theory]
    [InlineData(0)] [InlineData(2)] [InlineData(62)] [InlineData(65)] [InlineData(128)]
    public void NoncanonicalLengthsAreRejectedRatherThanPaddedOrTruncated(int length)
    {Assert.Throws<P.ProtocolError>(()=>P.Response(A1Reply(length:length)));}

    [Theory]
    [InlineData(0)] [InlineData(3)] [InlineData(7)] [InlineData(8)] [InlineData(17)] [InlineData(255)]
    public void StatusErrorRetainsItsExplicitStatusAndNeverUsesPlausibleBatteryPayload(byte status)
    {var error=Assert.Throws<P.StatusError>(()=>P.Battery(A1Reply(95,status)));Assert.Equal(status,error.Status);}

    [Theory]
    [InlineData(0)] [InlineData(75)] [InlineData(100)]
    public void ZeroFullAndIntermediateBatteryAreNotClamped(byte level)
    {Assert.Equal((int)level,P.Battery(A1Reply(level)));}

    [Theory]
    [InlineData(101)] [InlineData(255)]
    public void InvalidBatteryCannotBecomeAReading(byte level)
    {Assert.Throws<P.ProtocolError>(()=>P.Battery(A1Reply(level)));}

    [Theory]
    [InlineData(0x1968,"01 10")] [InlineData(0x1982,"01 07")]
    public void OnlySupportedMouseIdentityFieldsAndFirmwareAreReturned(int pid,string firmware)
    {Assert.Equal((pid,firmware),P.Identity(A1Identity(pid)));}

    [Fact]
    public void ForeignVidUnsupportedPidAndWrongReportAreRefused()
    {var r=A1Identity();r[16]=0;Assert.Throws<P.ProtocolError>(()=>P.Identity(r));r=A1Identity(0x1972);Assert.Throws<P.ProtocolError>(()=>P.Identity(r));r=A1Reply();r[0]=0;Assert.Throws<P.ProtocolError>(()=>P.Response(r));}

    [Fact]
    public async Task BusyResponsesAreRereadFourTimesWithoutAnyResendAndRetainFinalDiagnostics()
    {var a=FourK();var t=new HeldStatefulMouseTransport([Open(a),Send(A1Request(14)),Feature(A1Reply(status:3)),Feature(A1Reply(status:3)),Feature(A1Reply(status:3)),Feature(A1Reply(status:3)),Close()]);using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path)){var reader=new P.Reader(session,t.Clock,()=>0);var error=await Assert.ThrowsAsync<P.StatusError>(()=>reader.ExchangeAsync(14));Assert.Equal(3,error.Status);var state=reader.SnapshotState();Assert.Equal(14,state.Command);Assert.Equal(4,state.ReplyCount);Assert.Equal(63,state.LastLength);Assert.Equal(3,state.LastStatus);}Assert.Equal(new double[]{350,200,400,600},t.Clock.Delays);t.Complete();}

    [Fact]
    public async Task BusyThenSuccessKeepsOneWriteAndTwoReadDiagnostics()
    {var a=FourK();var t=new HeldStatefulMouseTransport([Open(a),Send(A1Request(14)),Feature(A1Reply(status:3)),Feature(A1Identity()),Close()]);using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path)){var reader=new P.Reader(session,t.Clock,()=>0);Assert.Equal(A1Identity(),await reader.ExchangeAsync(14));Assert.Equal(2,reader.SnapshotState().ReplyCount);Assert.Equal(1,reader.SnapshotState().LastStatus);}Assert.Equal(new double[]{350,200},t.Clock.Delays);t.Complete();}

    [Fact]
    public async Task StatusEightDoesNotRetryOrEraseFailureDiagnostics()
    {var a=FourK();var t=new HeldStatefulMouseTransport([Open(a),Send(A1Request(180)),Feature(A1Reply(95,8)),Close()]);using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path)){var reader=new P.Reader(session,t.Clock,()=>0);await Assert.ThrowsAsync<P.StatusError>(()=>reader.ExchangeAsync(180));var state=reader.SnapshotState();Assert.Equal(180,state.Command);Assert.Equal(1,state.ReplyCount);Assert.Equal(63,state.LastLength);Assert.Equal(8,state.LastStatus);}t.Complete();}

    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(63)] [InlineData(65)]
    public async Task IncompleteFeatureWriteNeverReadsAndKeepsSourceCommandTelemetry(int sent)
    {var a=FourK();var t=new HeldStatefulMouseTransport([Open(a),Send(A1Request(14),sent),Close()]);using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path)){var reader=new P.Reader(session,t.Clock,()=>0);await Assert.ThrowsAsync<P.ProtocolError>(()=>reader.ExchangeAsync(14));Assert.Equal(14,reader.SnapshotState().Command);Assert.Equal(0,reader.SnapshotState().ReplyCount);}t.Complete();}

    [Fact]
    public async Task SixSecondBudgetIsSharedAcrossExchangesAndExpiresBeforeAnyFollowupWrite()
    {var a=FourK();var t=new HeldStatefulMouseTransport([Open(a),Send(A1Request(14)),Feature(A1Identity()),Close()]);double now=0;using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path)){var reader=new P.Reader(session,t.Clock,()=>now);await reader.ExchangeAsync(14);var before=reader.SnapshotState();now=6;await Assert.ThrowsAsync<P.ProtocolError>(()=>reader.ExchangeAsync(180));Assert.Equal(before,reader.SnapshotState());}t.Complete();}

    [Fact]
    public async Task ExpiryDuringSendPreventsDelayAndRead()
    {var a=FourK();var t=new HeldStatefulMouseTransport([Open(a),Send(A1Request(14)),Close()]);double now=0;t.AfterSend=()=>now=6;using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path)){var reader=new P.Reader(session,t.Clock,()=>now);await Assert.ThrowsAsync<P.ProtocolError>(()=>reader.ExchangeAsync(14));Assert.Equal(0,reader.SnapshotState().ReplyCount);}Assert.Empty(t.Clock.Delays);t.Complete();}

    [Fact]
    public async Task LateSuccessfulReplyAfterDeadlineIsRefusedButTelemetryIsRetained()
    {var a=FourK();var t=new HeldStatefulMouseTransport([Open(a),Send(A1Request(180)),Feature(A1Reply()),Close()]);double now=0;t.AfterRead=()=>now=6;using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path)){var reader=new P.Reader(session,t.Clock,()=>now);await Assert.ThrowsAsync<P.ProtocolError>(()=>reader.ExchangeAsync(180));Assert.Equal(1,reader.SnapshotState().ReplyCount);Assert.Equal(1,reader.SnapshotState().LastStatus);}t.Complete();}

    [Fact]
    public async Task LateCancellationRestoresReaderStateAndBorrowedSessionRemainsCallerOwned()
    {var a=FourK();var t=new HeldStatefulMouseTransport([Open(a),Send(A1Request(14)),Feature(A1Identity()),Close()]);using var c=new CancellationTokenSource();using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path)){var reader=new P.Reader(session,t.Clock,()=>0);var before=reader.SnapshotState();t.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>reader.ExchangeAsync(14,c.Token));Assert.Equal(before,reader.SnapshotState());}t.Complete();}
    [Fact]
    public async Task SuccessfulIdentityReturnedToBatteryCommandHasNoInventedEchoCorrelation()
    {var a=FourK();var t=new HeldStatefulMouseTransport([Open(a),Send(A1Request(180)),Feature(A1Identity()),Close()]);using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path)){var reader=new P.Reader(session,t.Clock,()=>0);var reply=await reader.ExchangeAsync(180);Assert.Equal(A1Identity(),reply);Assert.Throws<P.ProtocolError>(()=>P.Battery(reply));}t.Complete();}

    [Fact]
    public async Task MandatoryWaitCannotExactlyConsumeRemainingTransactionBudget()
    {var a=FourK();var t=new HeldStatefulMouseTransport([Open(a),Send(A1Request(14)),Close()]);double now=0;using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path)){var reader=new P.Reader(session,t.Clock,()=>now);now=5.65;await Assert.ThrowsAsync<P.ProtocolError>(()=>reader.ExchangeAsync(14));Assert.Equal(0,reader.SnapshotState().ReplyCount);}Assert.Empty(t.Clock.Delays);t.Complete();}
}