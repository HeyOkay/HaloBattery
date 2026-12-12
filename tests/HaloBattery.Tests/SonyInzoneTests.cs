using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.AudioDialectTestWire;

namespace HaloBattery.Tests;

public sealed class SonyInzoneTests
{
    private static SonyInzoneProvider Provider(SonySerialTestRig f)=>new(f,f.Clock,f,()=>f.Clock.Milliseconds/1000d);
    [Theory]
    [InlineData(0,0,true)] [InlineData(100,1,true)] [InlineData(101,1,false)] [InlineData(73,2,false)]
    public void SerialSignatureScansNoiseWithoutInventingChecksumAndRejectsBadFields(byte level,byte status,bool valid)
    {
        var r=SerialFrame(level,status);Assert.Equal(valid?r:null,SonyInzoneProvider.FindFrame([0xaa,0xbb,..r,0xcc]));Assert.Null(SonyInzoneProvider.FindFrame(r[..13]));Assert.Equal(H9Query(),SonyInzoneProvider.MakeQuery(1));Assert.Equal(H5Request(),SonyInzoneProvider.MakeHidReport(0x0102));
    }
    [Fact]
    public async Task SerialAppliesSourceConfigDtrRtsPurgeDelaysAndReassemblesFragmentedResponse()
    {
        var s=new List<SonySerialTestStep>{SonySerialTestWire.Ports(new("COM8",0x1234,0x0e53),new("COMheld",0x054c,0x0fa8),new("COM7",0x054c,0x0e53))};SonySerialTestWire.Begin(s);s.Add(SonySerialTestWire.Waiting(5));s.Add(SonySerialTestWire.Read(5,"noise"u8.ToArray()));var frame=SerialFrame(88,0);s.Add(SonySerialTestWire.Waiting(7));s.Add(SonySerialTestWire.Read(7,frame[..7]));s.Add(SonySerialTestWire.Waiting(7));s.Add(SonySerialTestWire.Read(7,frame[7..]));s.Add(SonySerialTestWire.Step(SonySerialTestOp.Close));s.Add(SonySerialTestWire.Hid());var f=new SonySerialTestRig(s);var r=Assert.Single(await Provider(f).PollAsync());Assert.Equal("sony_inzone_h9",r.Key);Assert.Equal(88,r.Level);Assert.False(r.Charging);Assert.Equal(new double[]{500,250,250,250},f.Clock.Delays);Assert.Equal(1250,f.Clock.Milliseconds);f.Complete();
    }
    [Fact]
    public async Task SilentSerialUsesOneQueryAndEightHundredMillisecondReadWindowThenCloses()
    {
        var s=new List<SonySerialTestStep>{SonySerialTestWire.Ports(new SonyInzonePort("COM7",0x054c,0x0e53))};SonySerialTestWire.Begin(s);for(int n=0;n<4;n++){s.Add(SonySerialTestWire.Waiting(0));s.Add(SonySerialTestWire.Read(1));}s.Add(SonySerialTestWire.Step(SonySerialTestOp.Close));s.Add(SonySerialTestWire.Hid());var f=new SonySerialTestRig(s);Assert.Empty(await Provider(f).PollAsync());Assert.Equal(2050,f.Clock.Milliseconds);f.Complete();
    }
    [Fact]
    public async Task HeldH9iiAndForeignSerialPortsNeverOpenEvenIfListedAlongsideHidTargets()
    {
        var f=new SonySerialTestRig([SonySerialTestWire.Ports(new("COMheld",0x054c,0x0fa8),new("COMforeign",0x1234,0x0e53),new("COMunknown",0x054c,0x9999)),SonySerialTestWire.Hid()]);Assert.Empty(await Provider(f).PollAsync());f.Complete();
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task CancelAfterDtrAfterFirstWriteOrAfterCloseAlwaysReleasesAcquiredPort(int where)
    {
        using var c=new CancellationTokenSource();var s=new List<SonySerialTestStep>{SonySerialTestWire.Ports(new SonyInzonePort("COM7",0x054c,0x0e53))};SonySerialTestWire.Begin(s);
        if(where==0){s.RemoveRange(3,s.Count-3);s[2]=s[2] with{After=c.Cancel};}else if(where==1){s.RemoveRange(7,s.Count-7);s[6]=s[6] with{After=c.Cancel};}else{s.Add(SonySerialTestWire.Waiting(14));s.Add(SonySerialTestWire.Read(14,SerialFrame()));}
        s.Add(SonySerialTestWire.Step(SonySerialTestOp.Close) with{After=where==2?c.Cancel:null});var f=new SonySerialTestRig(s);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Provider(f).PollAsync(c.Token));f.Complete();
    }
    [Fact]
    public async Task CancelDuringInitialHalfSecondDelayClosesBeforePurgingOrWriting()
    {
        var f=new SonySerialTestRig([SonySerialTestWire.Ports(new SonyInzonePort("COM7",0x054c,0x0e53)),SonySerialTestWire.Open(),SonySerialTestWire.Step(SonySerialTestOp.Dtr),SonySerialTestWire.Step(SonySerialTestOp.Rts),SonySerialTestWire.Step(SonySerialTestOp.Close)]);using var c=new CancellationTokenSource();f.Clock.AfterDelay=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Provider(f).PollAsync(c.Token));Assert.Equal(new double[]{500},f.Clock.Delays);f.Complete();
    }
    [Theory]
    [InlineData(0,0,0,false,true)] [InlineData(100,1,100,true,true)] [InlineData(40,7,40,false,false)] [InlineData(255,1,null,false,false)]
    public async Task H5HidIsSeparateAndOffOrUnknownChargeHaveTypedStates(byte raw,byte state,int? level,bool charging,bool known)
    {
        var a=H5() with{Usage=99,InterfaceNumber=9};var t=new KeyboardTransactionsTransport([KeyboardTransactionsWire.Enum(0x054c,a),KeyboardTransactionsWire.Open(a),KeyboardTransactionsWire.Write(H5Request()),KeyboardTransactionsWire.Read(64,250,H5Reply(raw,state)),KeyboardTransactionsWire.Close()]);var serial=Substitute.For<ISonyInzoneSerialTransport>();serial.Available.Returns(false);var r=Assert.Single(await new SonyInzoneProvider(t,t.Clock,serial).PollAsync());Assert.Equal(level,r.Level);Assert.Equal(charging,r.Charging);Assert.Equal(known,r.ChargingKnown);Assert.Equal(level is not null,r.Online);serial.DidNotReceive().Ports();t.Complete();
    }
    [Fact]
    public async Task H5SkipsWrongTransactionAndChecksumsWithEightReadBudgetAndNoExtraWrite()
    {
        var a=H5();var wrong=H5Reply();wrong[15]^=1;var s=new List<HidReplayStep>{KeyboardTransactionsWire.Open(a),KeyboardTransactionsWire.Write(H5Request()),KeyboardTransactionsWire.Read(64,250,H5Reply(tid:3)),KeyboardTransactionsWire.Read(64,250,wrong)};for(int n=2;n<8;n++)s.Add(KeyboardTransactionsWire.Read(64,250));s.Add(KeyboardTransactionsWire.Close());var t=new KeyboardTransactionsTransport(s);Assert.Null(await new SonyInzoneProvider(t,t.Clock).QueryHidAsync(a.Path));t.Complete();
    }
    [Fact]
    public async Task AcceptedOffReplyStopsLaterSamePidCollectionsWhileWrongPidOrPageNeverOpens()
    {
        var a=H5();var b=H5("b");var t=new KeyboardTransactionsTransport([KeyboardTransactionsWire.Enum(0x054c,a with{ProductId=0x0fa8},a with{UsagePage=0xff13},a,b),KeyboardTransactionsWire.Open(a),KeyboardTransactionsWire.Write(H5Request()),KeyboardTransactionsWire.Read(64,250,H5Reply(255)),KeyboardTransactionsWire.Close()]);var serial=Substitute.For<ISonyInzoneSerialTransport>();serial.Available.Returns(false);var r=Assert.Single(await new SonyInzoneProvider(t,t.Clock,serial).PollAsync());Assert.False(r.Online);Assert.Null(r.Level);t.Complete();
    }
    [Fact]
    public async Task SerialCloseIOExceptionDiscardsThatFrameAndTriesNextMatchingPortLikeSourceWithBlock()
    {
        var steps=new List<SonySerialTestStep>{SonySerialTestWire.Ports(new("COM7",0x054c,0x0e53),new("COM8",0x054c,0x0e53))};SonySerialTestWire.Begin(steps);steps.Add(SonySerialTestWire.Waiting(14));steps.Add(SonySerialTestWire.Read(14,SerialFrame(73)));steps.Add(SonySerialTestWire.Step(SonySerialTestOp.Close) with{Failure=new IOException("close failed")});SonySerialTestWire.Begin(steps,"COM8");steps.Add(SonySerialTestWire.Waiting(14));steps.Add(SonySerialTestWire.Read(14,SerialFrame(88,0)));steps.Add(SonySerialTestWire.Step(SonySerialTestOp.Close));steps.Add(SonySerialTestWire.Hid());var f=new SonySerialTestRig(steps);var r=Assert.Single(await Provider(f).PollAsync());Assert.Equal(88,r.Level);Assert.False(r.Charging);f.Complete();
    }
}
