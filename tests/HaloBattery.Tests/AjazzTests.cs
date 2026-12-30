using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.ReceiverPushWire;

namespace HaloBattery.Tests;

public sealed class AjazzTests
{
    // qu1ncky/BatteryTray mice_platforms.rs @0d0cb99 (MIT): AJ179 cables 248A:5C2E / 5E2E take the same 0x10 read.
    [Theory]
    [InlineData(0x5c2e)] [InlineData(0x5e2e)]
    public async Task ExtraCableAloneIsReadUnderItsOwnKey(int pid)
    {var c=Info(0x248a,pid,"cable");var s=new List<HidReplayStep>{Enum(0x249a),Enum(0x248a,c)};AjAsk(s,c,AjInfo(64,0),"c");s.Add(Enum(0x3151));var t=new ReceiverPushTransport(s);var r=Assert.Single(await new AjazzProvider(t,t.Clock,t.Caps).PollAsync());
     Assert.Equal(($"ajazz:{pid:x4}","AJAZZ AJ179",64,true,true,"USB cable","mouse",true),(r.Key,r.Name,r.Level!.Value,r.Charging,r.Online,r.Via,r.Kind,r.ChargingKnown));t.Complete();}

    [Fact]
    public async Task SilentReceiverAndAnsweringExtraCableAreTwoIconsNeverFolded()
    {var a=Aj();var c=Info(0x248a,0x5e2e,"cable");var s=new List<HidReplayStep>{Enum(0x249a,a)};AjAsk(s,a,null);s.Add(Enum(0x248a,c));AjAsk(s,c,AjInfo(70,1),"c");var t=new ReceiverPushTransport(s);var r=await new AjazzProvider(t,t.Clock,t.Caps).PollAsync();
     Assert.Equal(2,r.Count);Assert.Equal(("ajazz:5c2f",(int?)null,false),(r[0].Key,r[0].Level,r[0].Online));Assert.Equal(("ajazz:5e2e",(int?)70,false,true),(r[1].Key,r[1].Level,r[1].Charging,r[1].Online));t.Complete();}

    [Fact]
    public async Task AnsweringReceiverIsNotJoinedByTheExtraCableAndSilentCableShowsNothing()
    {var a=Aj();var c=Info(0x248a,0x5c2e,"cable");var s=new List<HidReplayStep>{Enum(0x249a,a)};AjAsk(s,a,AjInfo(80));s.Add(Enum(0x249a));s.Add(Enum(0x248a,c));AjAsk(s,c,null,"c");s.Add(Enum(0x3151));var t=new ReceiverPushTransport(s);var p=new AjazzProvider(t,t.Clock,t.Caps);
     Assert.Equal("ajazz:5c2f",Assert.Single(await p.PollAsync()).Key);Assert.Empty(await p.PollAsync());t.Complete();}

    [Fact]
    public void StartupReadIsExactlyTheSourcedZeroReportTenCommand()
    {Assert.Equal(AjRequest(),AjazzProvider.MakeRequest());}

    [Theory]
    [InlineData(1,0,true)] [InlineData(100,1,false)] [InlineData(75,255,false)]
    public void InfoLevelAndInvertedChargeFlagAreSourceExact(byte level,byte flag,bool expected)
    {var r=AjInfo(level,flag);Assert.Equal(((int)level,"info",(bool?)expected),AjazzProvider.ParseReply(r));Assert.Equal(((int)level,"info",(bool?)expected),AjazzProvider.ParseReply([0,..r]));}

    [Theory]
    [InlineData(0)] [InlineData(101)] [InlineData(255)]
    public void ZeroAndOutOfRangeAreRefusedInInfoAndAnnouncements(byte level)
    {Assert.Null(AjazzProvider.ParseReply(AjInfo(level)));Assert.Null(AjazzProvider.ParseReply(Announce(level)));}

    [Fact]
    public void InfoRequiresChecksumAndAllHeaderFieldsWhileAnnouncementHasNoChargingFlag()
    {Assert.Equal((75,"announcement",(bool?)null),AjazzProvider.ParseReply(Announce()));Assert.Null(AjazzProvider.ParseReply(Announce(live:0)));foreach(int index in new[]{0,1,2,3,13,31}){var r=AjInfo();r[index]^=0xff;Assert.Null(AjazzProvider.ParseReply(r));}Assert.Null(AjazzProvider.ParseReply(AjInfo()[..31]));Assert.Null(AjazzProvider.ParseReply([0,..AjInfo(),0]));}

    [Theory]
    [InlineData(1,1)] [InlineData(100,100)] [InlineData(0,null)] [InlineData(101,null)] [InlineData(255,null)]
    public void SeriesAndDiagnosticOnlyAcceptDocumentedNumberedWindowsHeader(byte raw,int? expected)
    {Assert.Equal(expected,AjazzProvider.ParseSeriesReply(SeriesReply(raw)));Assert.Equal(expected,AjazzProvider.ParseAj159Diagnostic(SeriesReply(raw)));Assert.Null(AjazzProvider.ParseSeriesReply(SeriesReply(raw),0xf7));}

    [Fact]
    public void SeriesRejectsUnknownReportAndPaddingWithoutInventingOtherPayloadGates()
    {Assert.Null(AjazzProvider.ParseSeriesReply([0x99,0,0,70]));Assert.Null(AjazzProvider.ParseSeriesReply([5,1,0,70]));Assert.Null(AjazzProvider.ParseSeriesReply([5,0,1,70]));Assert.Null(AjazzProvider.ParseSeriesReply([0,5,0,0,70]));Assert.Equal(70,AjazzProvider.ParseSeriesReply([5,0,0,70,0xff]));}

    [Theory]
    [InlineData(new byte[] { 5, 1, 0, 0x26, 1, 0, 1, 2, 0, 0, 1, 0x20 }, 38)]   // AJ179 PRO (3151:402D) awake, canRead=1
    [InlineData(new byte[] { 5, 1, 0, 1, 1, 0, 1, 2 }, 1)]                       // lower boundary
    [InlineData(new byte[] { 5, 1, 0, 100, 1, 0, 0, 2 }, 100)]                   // upper boundary, canSend=0
    [InlineData(new byte[] { 5, 1, 0, 38, 0, 0, 1, 2 }, 38)]                     // mouse-only with unused kbOffline=0
    [InlineData(new byte[] { 5, 1, 0, 38, 1, 0, 1, 3 }, 38)]                     // combo with kb offline and kb=0
    [InlineData(new byte[] { 5, 1, 80, 70, 0, 0, 1, 3 }, 70)]                    // online keyboard beside mouse
    [InlineData(new byte[] { 5, 1, 0, 0x2e, 1, 1, 1, 2, 0, 0, 1, 0x20 }, null)] // AJ179 PRO (3151:402D) asleep (link=1)
    [InlineData(new byte[] { 5, 1, 0, 0, 1, 0, 1, 2 }, null)]                    // 0% refused
    [InlineData(new byte[] { 5, 1, 0, 101, 1, 0, 1, 2 }, null)]                  // >100% refused
    [InlineData(new byte[] { 5, 1, 0, 255, 1, 0, 1, 2 }, null)]                  // 255 refused
    [InlineData(new byte[] { 5, 1, 0, 38, 1, 0, 1 }, null)]                      // truncated (<8 bytes)
    [InlineData(new byte[] { 5, 2, 0, 38, 1, 0, 1, 2 }, null)]                   // non-boolean canRead
    [InlineData(new byte[] { 5, 0xad, 0, 38, 1, 0, 1, 2 }, null)]                // reconnect garbage
    [InlineData(new byte[] { 5, 1, 0, 38, 2, 0, 1, 2 }, null)]                   // non-boolean kbOffline
    [InlineData(new byte[] { 5, 1, 0, 38, 1, 0, 2, 2 }, null)]                   // non-boolean canSend
    [InlineData(new byte[] { 5, 1, 0, 38, 1, 0, 1, 1 }, null)]                   // keyboard-only type
    [InlineData(new byte[] { 5, 1, 0, 38, 1, 0, 1, 0 }, null)]                   // zero type
    [InlineData(new byte[] { 5, 1, 0, 38, 1, 0, 1, 4 }, null)]                   // out-of-range type
    [InlineData(new byte[] { 5, 1, 80, 70, 0, 0, 1, 2 }, null)]                  // non-zero kb byte on mouse-only type
    [InlineData(new byte[] { 5, 1, 80, 70, 1, 0, 1, 3 }, null)]                  // unexplained kb byte while kb offline
    [InlineData(new byte[] { 0, 1, 0, 38, 1, 0, 1, 2 }, null)]                   // wrong report id
    public void SeriesAcceptsRongyuanReplyReadyFlagOnlyForValidOnlineMouseFrames(byte[] frame, int? expected)
    {Assert.Equal(expected,AjazzProvider.ParseSeriesReply(frame));Assert.Equal(expected,AjazzProvider.ParseAj159Diagnostic(frame));Assert.Null(AjazzProvider.ParseSeriesReply(frame,0xf7));}

    [Fact]
    public async Task DiagnosticAcceptsAwakeCanReadOneAndRefusesAsleepCanReadOne()
    {
        var a=Alt();
        byte[] awake=[5,1,0,0x26,1,0,1,2,0,0,1,0x20];
        byte[] asleep=[5,1,0,0x2e,1,1,1,2,0,0,1,0x20];
        var t=new ReceiverPushTransport([Open(a),Lengths(feature:65),Send(SeriesRequest(65)),Feature(5,65,awake),Close(),Open(a),Lengths(feature:65),Send(SeriesRequest(65)),Feature(5,65,asleep),Close()]);
        var p=new AjazzProvider(t,t.Clock,t.Caps);
        Assert.Equal(((int?)38,true),await p.DiagnoseAj159Async(a));
        Assert.Equal(((int?)null,true),await p.DiagnoseAj159Async(a));
        t.Complete();
    }

    [Fact]
    public async Task AJ159CanReadOneReadsWhileAwakeGreysOutWhileAsleepAndDisappearsWhenUnplugged()
    {
        var a=Alt();
        byte[] awake=[5,1,0,0x26,1,0,1,2,0,0,1,0x20];
        byte[] asleep=[5,1,0,0x2e,1,1,1,2,0,0,1,0x20];
        var s=new List<HidReplayStep>{Enum(0x249a),Enum(0x248a),Enum(0x3151,a)};SeriesAsk(s,a,awake);
        s.AddRange([Enum(0x249a),Enum(0x248a),Enum(0x3151,a),Open(a)]);
        foreach(int len in new[]{33,65,67}){s.Add(Send(SeriesRequest(len)));foreach(int rlen in new[]{len,65,33})s.Add(Feature(5,rlen,asleep));}
        s.Add(Close());
        s.AddRange([Enum(0x249a),Enum(0x248a),Enum(0x3151,a),Open(a)]);
        foreach(int len in new[]{33,65,67}){s.Add(Send(SeriesRequest(len)));foreach(int rlen in new[]{len,65,33})s.Add(Feature(5,rlen,asleep));}
        s.Add(Close());
        s.AddRange([Enum(0x249a),Enum(0x248a),Enum(0x3151)]);
        var t=new ReceiverPushTransport(s);var p=new AjazzProvider(t,t.Clock,t.Caps);
        var live=Assert.Single(await p.PollAsync());Assert.Equal(("ajazz:402d",(int?)38,true,false,false),(live.Key,live.Level,live.Online,live.Charging,live.ChargingKnown));
        t.Clock.Milliseconds=299999;var held=Assert.Single(await p.PollAsync());Assert.Equal(("ajazz:402d",(int?)38,false,false,false),(held.Key,held.Level,held.Online,held.Charging,held.ChargingKnown));
        t.Clock.Milliseconds=300000;var expired=Assert.Single(await p.PollAsync());Assert.Equal(("ajazz:402d",(int?)null,false,false,false),(expired.Key,expired.Level,expired.Online,expired.Charging,expired.ChargingKnown));
        Assert.Empty(await p.PollAsync());t.Complete();
    }

    [Fact]
    public void CandidatePreferenceIsNotAFilterAndNeverIncludesPointerCollectionOrDuplicatePath()
    {var mouse=Aj("mouse",page:1,usage:2);var consumer=Aj("consumer",page:0xc,usage:1);var bad=Aj("bad",page:0xffff);var vendor=Aj("vendor",page:0xff00);var fit=Aj("fit",page:0);var t=new ReceiverPushTransport([]);t.Caps.Set(bad,output:64);t.Caps.Set(fit,output:33);var p=new AjazzProvider(t,t.Clock,t.Caps);Assert.Equal(new[]{fit,vendor,consumer,bad},p.Candidates([mouse,consumer,bad,vendor,fit,fit]));Assert.Equal(4,t.Caps.Calls.Count);t.Complete();}

    [Fact]
    public async Task InfoBehindAnnouncementWinsImmediatelyAndStopsOtherReads()
    {var a=Aj();var t=new ReceiverPushTransport([Open(a),Write(AjRequest()),Read(33,250,Announce(74)),Read(33,250,AjInfo(75)),Close()]);var r=await new AjazzProvider(t,t.Clock,t.Caps).AskAsync(a);Assert.True(r.Accepted);Assert.Equal((75,"info",(bool?)false),r.Reading);t.Complete();}

    [Fact]
    public async Task NewestAnnouncementIsFallbackOnlyAfterAllFiveReads()
    {var a=Aj();var t=new ReceiverPushTransport([Open(a),Write(AjRequest()),Read(33,250,Announce(75)),Read(33,250,Announce(74)),Read(33,250),Read(33,250),Read(33,250),Close()]);var r=await new AjazzProvider(t,t.Clock,t.Caps).AskAsync(a);Assert.True(r.Accepted);Assert.Equal((74,"announcement",(bool?)null),r.Reading);t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(32)] [InlineData(33)]
    public async Task OrdinaryNonnegativeShortWritesAreAcceptedRatherThanStrictDiagnosticWrites(int sent)
    {var a=Aj();var t=new ReceiverPushTransport([Open(a),Write(AjRequest(),sent),Read(33,250,AjInfo()),Close()]);var r=await new AjazzProvider(t,t.Clock,t.Caps).AskAsync(a);Assert.True(r.Accepted);Assert.Equal(75,r.Reading?.Level);t.Complete();}

    [Fact]
    public async Task ReadErrorAfterAnnouncementDiscardsFallbackAndAcceptedPath()
    {var a=Aj();var t=new ReceiverPushTransport([Open(a),Write(AjRequest()),Read(33,250,Announce()),Read(33,250) with{Failure=new IOException("gone")},Close()]);var r=await new AjazzProvider(t,t.Clock,t.Caps).AskAsync(a);Assert.Null(r.Reading);Assert.False(r.Accepted);t.Complete();}

    [Fact]
    public async Task SeriesTriesThirtyThreeSixtyFiveSixtySevenAndKeepsDuplicateNestedGetLengths()
    {var a=Alt();var s=new List<HidReplayStep>();SeriesAsk(s,a,null);var t=new ReceiverPushTransport(s);var r=await new AjazzProvider(t,t.Clock,t.Caps).AskSeriesAsync(a);Assert.True(r.Accepted);Assert.Null(r.Reading);Assert.Equal(new double[]{50,50,50},t.Clock.Delays);t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(32)]
    public async Task SeriesAcceptsEveryNonnegativeWriteAndReadsOnlyReportFive(int sent)
    {var a=Alt();var t=new ReceiverPushTransport([Open(a),Send(SeriesRequest(33),sent),Feature(5,33,SeriesReply()),Close()]);var r=await new AjazzProvider(t,t.Clock,t.Caps).AskSeriesAsync(a);Assert.True(r.Accepted);Assert.Equal((70,"status",(bool?)null),r.Reading);Assert.Equal(new double[]{50},t.Clock.Delays);t.Complete();}

    [Fact]
    public async Task AJ159EnabledOrdinaryPollUsesFfffTwoEvenWithNonstandardInterface()
    {var a=Alt(iface:9);var s=new List<HidReplayStep>{Enum(0x249a),Enum(0x248a),Enum(0x3151,a)};SeriesAsk(s,a,SeriesReply());var t=new ReceiverPushTransport(s);var r=Assert.Single(await new AjazzProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(("ajazz:402d",70,true,false),(r.Key,r.Level,r.Online,r.ChargingKnown));t.Complete();}

    [Fact]
    public async Task PrimarySuccessPreventsCableAndAlternateEnumeration()
    {var a=Aj();var s=new List<HidReplayStep>{Enum(0x249a,a)};AjAsk(s,a,AjInfo());var t=new ReceiverPushTransport(s);Assert.Single(await new AjazzProvider(t,t.Clock,t.Caps).PollAsync());t.Complete();}

    [Fact]
    public async Task AcceptedPrimaryPathIsRememberedAndTriedBeforeOtherCandidates()
    {var a=Aj("refused",page:0xc);var b=Aj("accepted",page:1);var s=new List<HidReplayStep>{Enum(0x249a,a,b),Open(a),Write(AjRequest(),-1),Close()};AjAsk(s,b,AjInfo());s.Add(Enum(0x249a,a,b));AjAsk(s,b,AjInfo(80));var t=new ReceiverPushTransport(s);var p=new AjazzProvider(t,t.Clock,t.Caps);await p.PollAsync();Assert.Equal(b.Path,p.SnapshotState().Chosen);Assert.Equal(80,Assert.Single(await p.PollAsync()).Level);t.Complete();}

    [Fact]
    // A cable that appears after the receiver is unplugged has sent no info reply of its own, so
    // nothing shows it is the receiver's mouse: its announcement no longer takes the receiver's
    // charging state (it used to, as in Python's provider-wide state). A cable announcement still
    // keeps the charging state of that same cable's own info reply (OpenMouseOemModelTests).
    public async Task WirelessAnnouncementCannotReusePreviousChargingNorCanAnUnconfirmedCable()
    {var a=Aj();var w=Aj("wire",true);var s=new List<HidReplayStep>{Enum(0x249a,a)};AjAsk(s,a,AjInfo(56,0));s.Add(Enum(0x249a,a));s.Add(Open(a));s.Add(Write(AjRequest()));s.Add(Read(33,250,Announce(74)));for(int n=0;n<4;n++)s.Add(Read(33,250));s.Add(Close());s.Add(Enum(0x249a));s.Add(Enum(0x248a,w));s.Add(Open(w));s.Add(Write(AjRequest()));s.Add(Read(33,250,Announce(75)));for(int n=0;n<4;n++)s.Add(Read(33,250));s.Add(Close());var t=new ReceiverPushTransport(s);var p=new AjazzProvider(t,t.Clock,t.Caps);Assert.True(Assert.Single(await p.PollAsync()).Charging);Assert.False(Assert.Single(await p.PollAsync()).Charging);Assert.True(p.SnapshotState().Charging);Assert.False(Assert.Single(await p.PollAsync()).Charging);Assert.False(p.SnapshotState().Charging);Assert.Equal(w.Path,p.SnapshotState().WiredChosen);t.Complete();}

    [Theory]
    [InlineData(299999,true)] [InlineData(300000,false)]
    public async Task PrimarySilentCacheUsesStrictSourceBoundaryAndStillShowsNoLinkAfterExpiry(long age,bool retained)
    {var a=Aj();var s=new List<HidReplayStep>{Enum(0x249a,a)};AjAsk(s,a,AjInfo());s.Add(Enum(0x249a,a));AjAsk(s,a,null);s.Add(Enum(0x248a));var t=new ReceiverPushTransport(s);t.AdvanceReadTime=false;var p=new AjazzProvider(t,t.Clock,t.Caps);await p.PollAsync();t.Clock.Milliseconds=age;var r=Assert.Single(await p.PollAsync());Assert.Equal(retained?(int?)75:null,r.Level);Assert.False(r.Online);t.Complete();}

    [Theory]
    [InlineData(299999,true)] [InlineData(300000,false)]
    public async Task AlternateSilentCacheHasIndependentChosenPathAndStrictBoundary(long age,bool retained)
    {var a=Alt();var s=new List<HidReplayStep>{Enum(0x249a),Enum(0x248a),Enum(0x3151,a)};SeriesAsk(s,a,SeriesReply());s.Add(Enum(0x249a));s.Add(Enum(0x248a));s.Add(Enum(0x3151,a));SeriesAsk(s,a,null);var t=new ReceiverPushTransport(s);var p=new AjazzProvider(t,t.Clock,t.Caps);await p.PollAsync();t.Clock.Milliseconds=age;var r=Assert.Single(await p.PollAsync());Assert.Equal(retained?(int?)70:null,r.Level);Assert.False(r.Online);Assert.False(r.ChargingKnown);Assert.Equal(a.Path,p.SnapshotState().Alt[0x402d].Chosen);t.Complete();}

    [Theory]
    [InlineData(4)] [InlineData(65)] [InlineData(32768)]
    public async Task DiagnosticUsesOpenedFeatureCapacityExactWriteAndThirtyMsDelay(int length)
    {var a=Alt();var t=new ReceiverPushTransport([Open(a),Lengths(feature:length),Send(SeriesRequest(length)),Feature(5,length,SeriesReply()[..4]),Close()]);var r=await new AjazzProvider(t,t.Clock,t.Caps).DiagnoseAj159Async(a);Assert.Equal(((int?)70,true),r);Assert.Equal(new double[]{30},t.Clock.Delays);Assert.Empty(t.Caps.Calls);t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(3)] [InlineData(32769)]
    public async Task DiagnosticRejectsInvalidCapsBeforeAnyRequest(int length)
    {var a=Alt();var t=new ReceiverPushTransport([Open(a),Lengths(feature:length),Close()]);Assert.Equal(((int?)null,false),await new AjazzProvider(t,t.Clock,t.Caps).DiagnoseAj159Async(a));t.Complete();}

    [Fact]
    public async Task DiagnosticRejectsInjectedNullMetadataEvenWhenSupplementalCapsWouldBeValid()
    {var a=Alt();var t=new ReceiverPushTransport([Open(a),new(HidReplayOperation.GetReportLengths){DeviceId="a",ReportLengths=null},Close()]);t.Caps.Set(a,feature:65);Assert.Equal(((int?)null,false),await new AjazzProvider(t,t.Clock,t.Caps).DiagnoseAj159Async(a));Assert.Empty(t.Caps.Calls);t.Complete();}

    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(64)] [InlineData(66)]
    public async Task DiagnosticRejectsNonexactWritesWithoutGet(int count)
    {var a=Alt();var t=new ReceiverPushTransport([Open(a),Lengths(feature:65),Send(SeriesRequest(65),count),Close()]);Assert.Equal(((int?)null,false),await new AjazzProvider(t,t.Clock,t.Caps).DiagnoseAj159Async(a));t.Complete();}

    [Fact]
    public async Task DiagnosticStrictInterfaceGateDoesNotLeakIntoOrdinaryAlternatePolling()
    {var a=Alt(iface:9);var t=new ReceiverPushTransport([]);Assert.Equal(((int?)null,false),await new AjazzProvider(t,t.Clock,t.Caps).DiagnoseAj159Async(a));t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LatePrimaryReadOrFinalCloseCancellationRestoresAllSnapshotFields(bool close)
    {var a=Aj();var s=new List<HidReplayStep>{Enum(0x249a,a)};AjAsk(s,a,AjInfo());s.Add(Enum(0x249a,a));AjAsk(s,a,AjInfo(99));var t=new ReceiverPushTransport(s);var p=new AjazzProvider(t,t.Clock,t.Caps);await p.PollAsync();var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else t.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));AssertSameState(before,p.SnapshotState());t.Complete();}

    [Theory]
    [InlineData(0,false)] [InlineData(0,true)] [InlineData(1,false)] [InlineData(1,true)] [InlineData(2,false)] [InlineData(2,true)]
    public async Task WiredAlternateAndDiagnosticLateIoOrCloseRestoreEverySeededCacheAndPath(int route,bool close)
    {
        var a=route==0?Aj("wire",true):Alt();var s=new List<HidReplayStep>();
        if(route==0){s.Add(Enum(0x249a));s.Add(Enum(0x248a,a));AjAsk(s,a,AjInfo(99));}
        else if(route==1){s.Add(Enum(0x249a));s.Add(Enum(0x248a));s.Add(Enum(0x3151,a));SeriesAsk(s,a,SeriesReply(99));}
        else{s.Add(Open(a));s.Add(Lengths(feature:65));s.Add(Send(SeriesRequest(65)));s.Add(Feature(5,65,SeriesReply(99)));s.Add(Close());}
        var t=new ReceiverPushTransport(s);var p=new AjazzProvider(t,t.Clock,t.Caps);
        p.RestoreState(new((52,900),true,[1,2],[3,4],new Dictionary<ushort,AjazzAltState>{{0x402d,new([5,6],(53,901),true)},{0x5031,new([7,8],(54,902),false)}}));
        var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else t.AfterRead=c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>{if(route==2)await p.DiagnoseAj159Async(a,c.Token);else await p.PollAsync(c.Token);});
        AssertSameState(before,p.SnapshotState());t.Complete();
    }

    [Fact]
    public async Task AcknowledgedAlternateDiagnosticStillReturnsPrimaryBeforeAnyCableOrAltEnumeration()
    {var a=Aj();var s=new List<HidReplayStep>{Enum(0x249a,a)};AjAsk(s,a,AjInfo());var t=new ReceiverPushTransport(s);var p=new AjazzProvider(t,t.Clock,t.Caps);var r=Assert.Single(await p.PollExperimentalAltAsync(new HashSet<(ushort,ushort)>{(0x3151,0x5031)},true));Assert.Equal("ajazz:5c2f",r.Key);Assert.Empty(p.SnapshotState().Alt);t.Complete();}

    private static void AssertSameState(AjazzSnapshot expected,AjazzSnapshot actual)
    {Assert.Equal(expected.Last,actual.Last);Assert.Equal(expected.Charging,actual.Charging);Assert.Equal(expected.Chosen,actual.Chosen);Assert.Equal(expected.WiredChosen,actual.WiredChosen);Assert.Equal(expected.Alt.Keys.OrderBy(x=>x),actual.Alt.Keys.OrderBy(x=>x));foreach(var item in expected.Alt){Assert.Equal(item.Value.Last,actual.Alt[item.Key].Last);Assert.Equal(item.Value.Charging,actual.Alt[item.Key].Charging);Assert.Equal(item.Value.Chosen,actual.Alt[item.Key].Chosen);}}
}