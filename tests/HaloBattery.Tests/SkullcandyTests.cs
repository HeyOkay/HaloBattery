using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.AudioDialectTestWire;
using static HaloBattery.Tests.SkullTestWire;

namespace HaloBattery.Tests;

public sealed class SkullcandyTests
{
    private static SkullcandyProvider Provider(SkullTestTransport f) => new(f,f.Clock,f,() => f.Clock.Milliseconds/1000d);
    [Theory]
    [InlineData(0)] [InlineData(70)] [InlineData(100)] [InlineData(101)]
    public void AckThenIndicationInsideDeclaredHeadsetStreamDecodesOnlyAgentStatusZero(byte level)
    {
        var r=SkullReply(level); Assert.Equal(level<=100 ? (int?)level:null,SkullcandyProvider.BatteryPercent(r)); Assert.Equal(SkullRequest(),SkullcandyProvider.PaddedAsk); var wrongRecipient=r.ToArray();wrongRecipient[2]=0;Assert.Null(SkullcandyProvider.BatteryPercent(wrongRecipient)); var wrongRole=r.ToArray();wrongRole[17]=1;Assert.Null(SkullcandyProvider.BatteryPercent(wrongRole)); var badStatus=r.ToArray();badStatus[16]=1;Assert.Null(SkullcandyProvider.BatteryPercent(badStatus)); var shortStream=r.ToArray();shortStream[1]=7;Assert.Null(SkullcandyProvider.BatteryPercent(shortStream)); Assert.Null(SkullcandyProvider.BatteryPercent(r[..8]));
    }
    [Fact]
    public async Task IdenticalNewInterruptIsFreshEvenWhenControlSnapshotHasSameLevel()
    {
        var a=Skull();var old=SkullReply(65);var f=new SkullTestTransport([Open(a),Input(old),Read(),Write(),Read(old),Close()]);Assert.Equal(65,await Provider(f).ReadAsync(a.Path));Assert.Equal(new double[]{60},f.Clock.Delays);f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UnchangedControlSnapshotWithoutFreshInterruptNeverProducesLevel(bool legacy)
    {
        var a=Skull();var old=SkullReply(65);var s=new List<SkullTestStep>{Open(a,!legacy),Input(old)};if(!legacy)s.Add(Read());s.Add(Write());for(int n=0;n<12;n++){if(!legacy)s.Add(Read());s.Add(Input(old));}s.Add(Close());var f=new SkullTestTransport(s);Assert.Null(await Provider(f).ReadAsync(a.Path));Assert.Equal(12,f.Clock.Delays.Count);f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task KnownChangedControlSnapshotIsFreshAndEmptyBaselineStillCountsAsKnown(bool emptyBefore)
    {
        var a=Skull();var f=new SkullTestTransport([Open(a,false),Input(emptyBefore?[]:SkullReply(65)),Write(),Input(SkullReply(70)),Close()]);Assert.Equal(70,await Provider(f).ReadAsync(a.Path));f.Complete();
    }
    [Fact]
    public async Task FailedBaselineCannotAuthorizeGetReportButFreshInterruptStillWorks()
    {
        var a=Skull();var f=new SkullTestTransport([Open(a),Input() with {Failure=new IOException("no baseline")},Read(),Write(),Read(SkullReply(70)),Close()]);Assert.Equal(70,await Provider(f).ReadAsync(a.Path));f.Complete();
    }
    [Fact]
    public async Task NoBaselineAndNoInterruptNeverProbesControlSnapshotsAfterQuery()
    {
        var a=Skull();var f=new SkullTestTransport([Open(a,false),Input() with {Failure=new IOException("no baseline")},Write(),Close()]);Assert.Null(await Provider(f).ReadAsync(a.Path));Assert.Equal(12,f.Clock.Delays.Count);f.Complete();
    }
    [Fact]
    public async Task ContinuousPrequeryBacklogDefersAfterSixteenReadsWithoutWriting()
    {
        var a=Skull();var s=new List<SkullTestStep>{Open(a),Input(SkullReply(65))};for(int n=0;n<16;n++)s.Add(Read(SkullReply(65)));s.Add(Close());var f=new SkullTestTransport(s);Assert.Null(await Provider(f).ReadAsync(a.Path));Assert.Empty(f.Clock.Delays);f.Complete();
    }
    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(61)] [InlineData(63)]
    public async Task AnyNonExactWriteRejectsEvenAnAvailableFreshReply(int count)
    {var a=Skull();var f=new SkullTestTransport([Open(a),Input(SkullReply(65)),Read(),Write(count),Close()]);Assert.Null(await Provider(f).ReadAsync(a.Path));Assert.Empty(f.Clock.Delays);f.Complete();}
    [Fact]
    public async Task DrainReadErrorDisablesInterruptButChangedKnownSnapshotStillWorks()
    {
        var a=Skull();var f=new SkullTestTransport([Open(a),Input(SkullReply(65)),Read() with {Failure=new IOException("IRQ unsupported")},Write(),Input(SkullReply(70)),Close()]);Assert.Equal(70,await Provider(f).ReadAsync(a.Path));f.Complete();
    }
    [Fact]
    public async Task PollKeepsUnknownOnlineStatusForKnownSilentHeadsetAndDoesNotClaimHeldSlyr()
    {
        var a=Skull();var f=new SkullTestTransport([Enum(Skull("held",0x2220),a),Open(a,false),Input() with {Failure=new IOException("no baseline")},Write(),Close()]);var r=Assert.Single(await Provider(f).PollAsync());Assert.Equal("skullcandy:3210",r.Key);Assert.Null(r.Level);Assert.True(r.Online);Assert.False(r.Charging);f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterFreshReadOrCloseRejectsLateLevelAndDisposes(bool close)
    {
        var a=Skull();using var c=new CancellationTokenSource();var f=new SkullTestTransport([Open(a),Input(SkullReply(65)),Read(),Write(),Read(SkullReply(70)) with {After=close?null:c.Cancel},Close() with {After=close?c.Cancel:null}]);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Provider(f).ReadAsync(a.Path,c.Token));f.Complete();
    }
}
