using System.Runtime.CompilerServices;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors.Controllers;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class ControllerWaveOneTests(ITestOutputHelper output)
{
    [Fact]
    public async Task AllControllerGoldenObservationsReplayThroughCore()
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory,"golden"),Root());
        var selected = corpus.Observations.Where(o => new[] {"xinput","wgi","beitong","eightbitdo_ultimate2","flydigi","gamesir","raikiri"}.Contains(o.Provider)).ToArray();
        var groups = await ControllerWaveOneAdapters.ReplayGroupsAsync(selected);
        var coverage = await new GoldenReplayRunner(new GoldenAdapterRegistry(ControllerWaveOneAdapters.Create())).ReplayAsync(selected.Except(groups));
        output.WriteLine($"Controller observations={selected.Length}; per-record={coverage.Replayed}; group={groups.Count}; pending={coverage.Pending}; listed pending={coverage.Listed}");
        Assert.Equal(0,coverage.Pending); Assert.Equal(selected.Length,coverage.Replayed+coverage.Listed+groups.Count);
    }
    private static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!,"../.."));
    private static HidDeviceInfo Info(ushort vid,ushort pid,ushort page,ushort usage,int iface=1,string path="pad",string? product=null) => new(System.Text.Encoding.ASCII.GetBytes(path),vid,pid,null,0,null,product,page,usage,iface);
    private static HidReplayStep Enumerate(ushort vid,params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId=vid,Devices=infos };
    private static HidReplayStep Open(string path="pad") => new(HidReplayOperation.OpenPath) { Request=System.Text.Encoding.ASCII.GetBytes(path) };
    private static HidReplayStep Write(byte[] data,int? result=null) => new(HidReplayOperation.Write) { Request=data,Result=result??data.Length };
    private static HidReplayStep Read(byte[] data,int size=64,int timeout=25) => new(HidReplayOperation.Read) { Length=size,TimeoutMilliseconds=timeout,Response=data };
    private static HidReplayStep Close() => new(HidReplayOperation.Close);
    private static byte[] State(int level,int charge=0) { var bytes=new byte[64]; bytes[0]=0x12; bytes[35]=(byte)charge; bytes[36]=(byte)level; return bytes; }
    private static byte[] Beitong(int level,int charge=0x50) { var bytes=Convert.FromHexString("02155800500100f00f01"+new string('0',108)); bytes[2]=(byte)level; bytes[4]=(byte)charge; return bytes; }
    private static byte[] Flydigi(int state=0,int step=3,bool numbered=true)
    {
        var bytes=new byte[32]; int offset=numbered?1:0; if(numbered)bytes[0]=3; bytes[offset]=0x5A;bytes[offset+1]=0xA5;bytes[offset+2]=1;bytes[offset+5]=130;bytes[offset+6]=1;bytes[offset+11]=(byte)(state<<4|step);bytes[offset+15]=0x41;bytes[offset+16]=0x71;return bytes;
    }
    private static byte[] Ultimate(int level) { var bytes=new byte[64]; EightbitdoUltimate2BatteryReader.AnswerPad.CopyTo(bytes,0);bytes[18]=(byte)level;bytes[19]=110;bytes[23]=3;return bytes; }
    private static byte[] UltimateInfo(int pid=0x6013) { var bytes=new byte[64];EightbitdoUltimate2BatteryReader.AnswerInfo.CopyTo(bytes,0);bytes[22]=(byte)pid;bytes[23]=(byte)(pid>>8);return bytes; }
    private sealed class Clock : IClock { public double Now=1000; public double UnixSeconds=>Now; }
    private sealed class Source : IControllerSnapshotSource { public ControllerSnapshot Snapshot=new([],[]); public Task<ControllerSnapshot> ReadAsync(CancellationToken token)=>Task.FromResult(Snapshot); }
    // test_device_520_8bitdo_ultimate2.World's silent cable fixture, with time
    // advanced by the requested HID wait rather than sleeping or running hardware.
    private sealed class SilentUltimate(Clock clock) : IHidTransport, IHidDevice
    {
        public readonly List<byte[]> Writes=[];
        public readonly List<int> Timeouts=[];
        public bool Closed;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId=0,ushort productId=0) => vendorId is 0 or 0x2DC8 ? [Info(0x2DC8,0x310B,0xFF7A,1)] : [];
        public IHidDevice OpenPath(byte[] path) { Assert.Equal("pad"u8.ToArray(),path);return this; }
        public int Write(ReadOnlySpan<byte> report) { Writes.Add(report.ToArray());return report.Length; }
        public byte[] Read(int length,int timeoutMilliseconds) { Assert.Equal(64,length);Timeouts.Add(timeoutMilliseconds);clock.Now+=timeoutMilliseconds/1000.0;return []; }
        public void Dispose()=>Closed=true;
        public int SendFeatureReport(ReadOnlySpan<byte> report)=>throw new InvalidOperationException();
        public byte[] GetFeatureReport(byte reportId,int length)=>throw new InvalidOperationException();
        public void SetNonBlocking(bool value)=>throw new InvalidOperationException();
        public byte[]? GetReportDescriptor(int maximumLength=4096)=>throw new InvalidOperationException();
        public HidReportLengths? GetReportLengths()=>throw new InvalidOperationException();
    }

    [Theory]
    [InlineData(0,0x50,false)] [InlineData(88,0x50,false)] [InlineData(96,0x51,true)] [InlineData(100,0x51,true)]
    public void BeitongCapturedOffsetsAndOnlyStatusRequest(int level,int state,bool charging)
    {
        var transport=new MockHidTransport([Enumerate(0x20BC,Info(0x20BC,0x515C,0xFF,3)),Open(),Read([],timeout:2),Write(Convert.FromHexString("0215"+new string('0',124)),65),Read(Beitong(level,state)),Close()]);
        var got=new BeitongBatteryReader(transport).ReadConnected([]);
        Assert.Equal(new ControllerBatteryReading(level,charging,"","BEITONG KP40D"),got);transport.AssertComplete();
    }
    [Fact]
    public void CleanupFailureDoesNotReplaceValidatedAnswer()
    {
        var transport=new MockHidTransport([Enumerate(0x20BC,Info(0x20BC,0x515C,0xFF,3)),Open(),Read([],timeout:2),Write(BeitongBatteryReader.StatusRequest),Read(Beitong(88)),new(HidReplayOperation.Close){Failure=new IOException("removed during close")}]);
        Assert.Equal(88,new BeitongBatteryReader(transport).ReadConnected([])!.Level);transport.AssertComplete();
    }
    [Theory]
    [InlineData(0,0,0,false,"")] [InlineData(1,2,40,true,"charging")] [InlineData(2,0,100,true,"fully charged")]
    public void FlydigiArchBeforeInfoAndBothReportLayouts(int state,int step,int level,bool charging,string approx)
    {
        foreach(bool numbered in new[]{true,false})
        {
            var transport=new MockHidTransport([Open(),Read([],32,2),Write([0,0x5A,0xA5,7,0,0],33),Write([0,0x5A,0xA5,1,2,0],33),Read(Flydigi(state,step,numbered),32),Close()]);
            var got=new FlydigiBatteryReader(transport).ReadBattery("pad"u8.ToArray(),[],"FlyDigi Vader 5 Pro");
            Assert.Equal(new ControllerBatteryReading(level,charging,approx,"FlyDigi Vader 5 Pro"),got);transport.AssertComplete();
        }
    }
    [Theory]
    [InlineData(1)] [InlineData(83)] [InlineData(100)]
    public void UltimatePlainPercentAndUnknownChargeNeverOpensXinputCollection(int level)
    {
        var transport=new MockHidTransport([Enumerate(0x2DC8,Info(0x2DC8,0x310B,1,5,0,"xinput"),Info(0x2DC8,0x310B,0xFF7A,1)),Open(),Read([],timeout:2),Write(EightbitdoUltimate2BatteryReader.Frame([0x81,4,0,1])),Read(UltimateInfo()),Read([],timeout:2),Write(EightbitdoUltimate2BatteryReader.Frame([0x81,4,0x21,1,0,0,6])),Read(Ultimate(level)),Close()]);
        var got=new EightbitdoUltimate2BatteryReader(transport,new Clock()).ReadConnected([]);
        Assert.Equal(new ControllerBatteryReading(level,false,"","8BitDo Ultimate 2",false),got);transport.AssertComplete();
    }
    [Theory]
    [InlineData(0)] [InlineData(101)] [InlineData(128)] [InlineData(192)] [InlineData(255)]
    public void UltimateInvalidPercentNeverMaskedIntoAReading(int level)=>Assert.Null(EightbitdoUltimate2BatteryReader.ParsePadAnswer(Ultimate(level)));
    [Fact]
    public void UltimateDrainsStaleFramesAndSkipsNoise()
    {
        var transport=new MockHidTransport([Open(),Read(Ultimate(12),timeout:2),Read([],timeout:2),Write(EightbitdoUltimate2BatteryReader.Frame([0x81,4,0,1])),Read(UltimateInfo()),Read(Ultimate(10),timeout:2),Read([],timeout:2),Write(EightbitdoUltimate2BatteryReader.Frame([0x81,4,0x21,1,0,0,6])),Read(new byte[64]),Read(Ultimate(83)),Close()]);
        Assert.Equal(83,new EightbitdoUltimate2BatteryReader(transport,new Clock()).Query("pad"u8.ToArray(),[])!.Level);transport.AssertComplete();
    }
    [Theory]
    [InlineData("Charging")] [InlineData("Idle")] [InlineData("Discharging")]
    public async Task SilentUltimateCableHasBoundedWaitAndNeverPublishesWindowsPlaceholder(string state)
    {
        var clock=new Clock();var hid=new SilentUltimate(clock);
        var source=new Source{Snapshot=new([new(0,true,1,0)],[new(0x2DC8,0x310B,"Xbox 360 Controller for Windows",false,state,1000,1000)])};
        var got=Assert.Single(await new ControllerProvider(source,hid,clock).PollAsync());
        Assert.Null(got.Level);Assert.False(got.Charging);Assert.False(got.ChargingKnown);Assert.Equal("8BitDo Ultimate 2",got.Name);Assert.Equal("state.unreported",got.UiMessage);
        Assert.True(hid.Closed);Assert.All(hid.Timeouts,t=>Assert.InRange(t,1,25));Assert.InRange(clock.Now-1000,0.49,0.51);
        Assert.Equal(2,hid.Writes.Count);Assert.Equal(EightbitdoUltimate2BatteryReader.Frame([0x81,4,0,1]),hid.Writes[0]);Assert.Equal(EightbitdoUltimate2BatteryReader.Frame([0x81,4,0x21,1,0,0,6]),hid.Writes[1]);
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(255)]
    public void GamesirChargeEqualsOneAndZeroStateDoesNotFreezeLevel(int charge)
    {
        var transport=new MockHidTransport([Enumerate(0x3537,Info(0x3537,0x10C6,0xFFF0,0x40)),Open(),Write([0x0F,0x0B],64),Read(State(0)),Read(State(96,charge)),Close()]);
        var got=new GamesirBatteryReader(transport).ReadConnected([]);
        Assert.Equal(new ControllerBatteryReading(96,charge==1,"","GameSir G7 Pro 8K Aimlabs"),got);transport.AssertComplete();
    }
    [Fact]
    public void GamesirCycloneGeneric1053FallbackUsesCycloneIdentity()
    {
        var steps=new List<HidReplayStep>{Enumerate(0x3537,Info(0x3537,0x0575,0xFFF0,0x40,product:"GameSir-Cyclone 2"),Info(0x3537,0x1053,0xFFF0,0x40,path:"xbox")),Open(),Write([0x0F,0x0B]),Read(State(0))};
        steps.AddRange(Enumerable.Range(0,39).Select(_=>Read([])));steps.Add(Close());steps.Add(Open("xbox"));steps.Add(Write([0x0F,0x0B]));steps.Add(Read(State(91,1)));steps.Add(Close());
        var transport=new MockHidTransport(steps);var got=new GamesirBatteryReader(transport).ReadConnected([]);
        Assert.Equal(new ControllerBatteryReading(91,true,"","GameSir Cyclone 2"),got);transport.AssertComplete();
    }
    [Theory]
    [InlineData(0,false)] [InlineData(1,true)] [InlineData(2,true)]
    public void RaikiriUsesBytesFiveAndTen(int state,bool charging)
    {
        var bytes=new byte[64];bytes[0]=0xB0;bytes[1]=0x12;bytes[2]=4;bytes[5]=69;bytes[10]=(byte)state;
        var transport=new MockHidTransport([Enumerate(0x0B05,Info(0x0B05,0x1C92,0xFF03,1,4)),Open(),Write(Convert.FromHexString("b01204"+new string('0',122))),Read(bytes,64,250),Close()]);
        Assert.Equal(new ControllerBatteryReading(69,charging,"","ROG Raikiri II"),new RaikiriBatteryReader(transport).ReadConnected([]));transport.AssertComplete();
    }
    [Fact]
    public async Task SourceCachesWgiEightSecondsAndDisconnectSignatureInvalidatesIt()
    {
        var clock=new Clock();bool present=true;int calls=0;
        var source=new ControllerNativeSource(clock,s=>new(s,s==0&&present,3,1),_=>{calls++;return Task.FromResult(new WgiSnapshot([],[]));});
        await source.ReadAsync(default);clock.Now+=7.9;await source.ReadAsync(default);Assert.Equal(1,calls);
        clock.Now+=0.1;await source.ReadAsync(default);Assert.Equal(2,calls);
        present=false;Assert.Empty(await source.ConnectedSlotsAsync(default));present=true;await source.ConnectedSlotsAsync(default);await source.ReadAsync(default);Assert.Equal(3,calls);
    }
    [Fact]
    public async Task UnknownReadingPendingWindowExpiresAndDisconnectResetsIt()
    {
        var clock=new Clock();var source=new Source{Snapshot=new([new(0,true,0,0)],[])};var provider=new ControllerProvider(source,clock:clock);
        Assert.Equal("state.pending",Assert.Single(await provider.PollAsync()).UiMessage);Assert.True(provider.Pending);
        clock.Now+=120;await provider.PollAsync();Assert.False(provider.Pending);
        source.Snapshot=new([],[]);await provider.PollAsync();source.Snapshot=new([new(0,true,0,0)],[]);await provider.PollAsync();Assert.True(provider.Pending);
    }
    [Fact]
    public async Task OwnBeitongIdentityQueriesVendorAndAmbiguousSlotsNeverDo()
    {
        var source=new Source{Snapshot=new([new(0,true,1,0)],[new(0x20BC,0x515C,"",true,"Discharging",1000,1000)])};
        var transport=new MockHidTransport([Enumerate(0x3537),Enumerate(0x045E),Enumerate(0x20BC,Info(0x20BC,0x515C,0xFF,3)),Open(),Read([],timeout:2),Write(BeitongBatteryReader.StatusRequest),Read(Beitong(88)),Close(),Enumerate(0)]);
        var got=Assert.Single(await new ControllerProvider(source,transport).PollAsync());Assert.Equal(88,got.Level);Assert.Equal("BEITONG KP40D",got.Name);transport.AssertComplete();
        source.Snapshot=source.Snapshot with{Slots=[new(0,true,3,1),new(1,true,1,0)]};
        var ambiguous=new MockHidTransport([Enumerate(0x3537),Enumerate(0x045E),Enumerate(0)]);
        var readings=await new ControllerProvider(source,ambiguous).PollAsync();Assert.Equal(20,readings[0].Level);Assert.Null(readings[1].Level);Assert.False(readings[1].ChargingKnown);ambiguous.AssertComplete();
    }
}
