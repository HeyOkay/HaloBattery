using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class HeldStatefulMouseAdapters
{
    private sealed record WireStep(string Operation,string? Data);
    private sealed record Snapshot(IReadOnlyList<WireStep> ComparisonSteps,JsonElement Outcome,JsonElement Enumerations);
    private sealed class SourceClock:IClock
    {
        public double Now=0;
        public double UnixSeconds=>Now;
        public readonly List<double> Sleeps=[];
        public ValueTask DelayAsync(TimeSpan delay,CancellationToken token=default){token.ThrowIfCancellationRequested();Sleeps.Add(delay.TotalSeconds);return ValueTask.CompletedTask;}
    }
    private sealed class Fixture(string module):IHidTransport
    {
        public readonly SourceClock Clock=new();
        public JsonElement[] Entries=[];
        public readonly List<JsonElement[]> Enumerations=[];
        public readonly List<WireStep> NativeSteps=[];
        public readonly List<byte[]> AttemptedPaths=[];
        public Queue<byte[]> Features=new();
        public bool FailOpen;
        public int Opens,Closes;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId=0,ushort productId=0)
        {
            Assert.Equal(0,productId);Assert.Equal(module=="finalmouse"?0x361d:0x3367,vendorId);
            // Source exporter262-269 captures nonempty descriptor-list RETURNS
            // once by structural equality, including helper returns.
            if(Entries.Length>0&&!Enumerations.Any(e=>JsonElement.DeepEquals(JsonSerializer.SerializeToElement(e),JsonSerializer.SerializeToElement(Entries))))Enumerations.Add(Entries.ToArray());
            // Missing source identity metadata stays absent in the raw oracle.
            // A native Enumerate(vendorId) result carries that queried VID.
            return Entries.Select(e=>{var info=RawInfo(e);return e.TryGetProperty("vendor_id",out _)?info:info with{VendorId=vendorId};}).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            Assert.Contains(Entries,e=>PathBytes(e.GetProperty("path")).AsSpan().SequenceEqual(path));AttemptedPaths.Add(path.ToArray());NativeSteps.Add(new(FailOpen?"open-error":"open",Convert.ToHexString(path)));
            if(FailOpen)throw new GoldenTransportException("OSError");
            Opens++;return new Device(this);
        }
        private sealed class Device(Fixture owner):IHidDevice
        {
            private bool disposed;
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed,this);Assert.Equal(64,report.Length);Assert.Equal(0xa1,report[0]);Assert.Contains(report[1],new byte[]{14,180});Assert.All(report[2..].ToArray(),b=>Assert.Equal(0,b));owner.NativeSteps.Add(new("feature",Convert.ToHexString(report)));return 64;
            }
            public byte[] GetFeatureReport(byte id,int length)
            {ObjectDisposedException.ThrowIf(disposed,this);Assert.Equal(0xa1,id);Assert.Equal(64,length);owner.NativeSteps.Add(new("get-feature",$"{id}:{length}"));return owner.Features.Dequeue().ToArray();}
            public void Dispose(){Assert.False(disposed);disposed=true;owner.Closes++;owner.NativeSteps.Add(new("close",null));}
            public int Write(ReadOnlySpan<byte> report)=>throw new InvalidOperationException("No source output write in these exported contexts");
            public byte[] Read(int length,int timeoutMilliseconds)=>throw new InvalidOperationException("No source interrupt read in these exported contexts");
            public HidReportLengths? GetReportLengths()=>throw new InvalidOperationException("No source report caps operation");
            public byte[]? GetReportDescriptor(int maximumLength=4096)=>throw new InvalidOperationException("No source descriptor operation");
            public void SetNonBlocking(bool value)=>throw new InvalidOperationException("No source mode operation");
        }
        public void ResetTrace(){Enumerations.Clear();NativeSteps.Clear();AttemptedPaths.Clear();Clock.Sleeps.Clear();}
    }
    private static JsonElement Entry(int pid,string path,int page,int usage,int?vid=null,int?iface=null,string?product=null)
    {
        var e=new Dictionary<string,object?>{["product_id"]=pid,["path"]=EncodedBytes(Encoding.UTF8.GetBytes(path)),["usage_page"]=page,["usage"]=usage};if(vid is int v)e["vendor_id"]=v;if(iface is int i)e["interface_number"]=i;if(product is not null)e["product_string"]=product;return JsonSerializer.SerializeToElement(e);
    }
    private static JsonElement HeldEntry(int pid=0x1970,string path="receiver",int page=0xff01,int usage=2,int vid=0x3367)=>Entry(pid,path,page,usage,vid);
    private static JsonElement WeEntry(int pid=0x1961,string path="receiver&col04",int page=0xff02,int usage=2)=>Entry(pid,path,page,usage);
    private static Snapshot ReturnSnapshot(Fixture f,object? value,IReadOnlyList<WireStep>?projection=null)=>new(projection??[],JsonSerializer.SerializeToElement(new Dictionary<string,object?>{["return"]=value}),JsonSerializer.SerializeToElement(f.Enumerations));
    private static async Task<Snapshot> Poll(Fixture f,IDeviceProvider p)
    {f.ResetTrace();var result=await p.PollAsync();Assert.Equal(f.Opens,f.Closes);Assert.Empty(f.NativeSteps);return ReturnSnapshot(f,result.Select(VendorWaveOneAdapters.Status).ToArray());}
    private static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module,string sourceTest)
    {
        if(module=="endgame_4k")return await RunHeldSourceAsync(sourceTest);
        if(module=="finalmouse")
        {
            var f=new Fixture(module);f.Entries=sourceTest.Split('.').Last() switch
            {
                "test_mouse_on_cable_is_not_polled"=>[Entry(0x0102,"cable",0xff00,1,iface:1,product:"UltralightX dongle")],
                "test_needs_the_vendor_collection"=>[Entry(0x0100,"mouse",1,2,iface:1,product:"UltralightX dongle")],
                _=>throw new InvalidDataException(sourceTest)
            };return [await Poll(f,new FinalmouseProvider(f,f.Clock,timeoutSeconds:.02))];
        }
        Assert.Equal("endgame_we",module);var we=new Fixture(module);var p=new EndgameWeProvider(we,we.Clock,()=>we.Clock.Now);var rows=new List<Snapshot>();
        switch(sourceTest.Split('.').Last())
        {
            case "test_other_collection_or_model_never_opened":
                foreach(var e in new[]{WeEntry(page:0xff01),WeEntry(usage:0),WeEntry(pid:0x1970)}){we.Entries=[e];rows.Add(await Poll(we,p));}break;
            case "test_never_sends_without_matching_receiver_input_channel":we.Entries=[WeEntry(),WeEntry(path:"other&col02",page:0xff01,usage:0)];rows.Add(await Poll(we,p));break;
            case "test_open_error_closes_handle":
                we.Entries=[WeEntry(),WeEntry(path:"receiver&col02",page:0xff01,usage:0)];we.FailOpen=true;we.ResetTrace();var result=await p.PollAsync();Assert.Empty(result);
                Assert.Equal("receiver&col02"u8.ToArray(),Assert.Single(we.AttemptedPaths));Assert.Equal(0,we.Opens);Assert.Equal(0,we.Closes);Assert.Equal("open-error",Assert.Single(we.NativeSteps).Operation);
                // Source creates both dev/reader wrapper references BEFORE open;
                // the patched lambda throws without acquiring a handle and is
                // unexported. Its finally closes both Python references. These
                // two comparison tokens are source-object projections, NEVER
                // fabricated native Dispose calls; actual native counts above
                // remain one failed attempt, zero acquired, zero disposed.
                rows.Add(ReturnSnapshot(we,Array.Empty<object>(),[new("source-unacquired-wrapper-close",null),new("source-unacquired-wrapper-close",null)]));break;
            default:throw new InvalidDataException(sourceTest);
        }
        return rows;
    }
    private static async Task<IReadOnlyList<Snapshot>> RunHeldSourceAsync(string sourceTest)
    {
        var f=new Fixture("endgame_4k"){Entries=[HeldEntry()]};var p=new Endgame4kProvider(f,f.Clock,()=>f.Clock.Now);var rows=new List<Snapshot>();
        async Task ProbeRejected()
        {f.ResetTrace();var result=await p.ProbeExperimentalAsync("receiver",acknowledged:true);Assert.Null(result);Assert.Empty(f.NativeSteps);rows.Add(ReturnSnapshot(f,null));}
        switch(sourceTest.Split('.').Last())
        {
            case "test_ambiguous_endpoints_and_wrong_collections_refuse_before_open":
                foreach(var entries in new[]{new[]{HeldEntry(),HeldEntry(path:"second")},new[]{HeldEntry(pid:0x1972)},new[]{HeldEntry(vid:0x1234)},new[]{HeldEntry(page:0xff02)},new[]{HeldEntry(usage:1)},new[]{HeldEntry(pid:0x1961)}}){f.Entries=entries;await ProbeRejected();}break;
            case "test_default_and_normal_probe_variants_never_enumerate_or_open":
                rows.Add(await Poll(f,p));rows.Add(await Poll(f,p));Assert.Empty(f.Enumerations);f.ResetTrace();await Assert.ThrowsAsync<ArgumentException>(()=>p.ProbeExperimentalAsync("receiver"));Assert.Empty(f.Enumerations);Assert.Empty(f.NativeSteps);
                rows.Add(new([],Json("{\"raises\":\"ValueError\"}"),JsonSerializer.SerializeToElement(f.Enumerations)));break;
            case "test_endgame_4k_is_not_opened_with_both_required_collections":
                f.Entries=[Entry(0x1970,"feature",0xff02,2,iface:1),Entry(0x1970,"input",0xff01,2,iface:1)];rows.Add(await Poll(f,p));Assert.Empty(f.Enumerations);break;
            case "test_single_old_battery_success_remains_explicitly_unverified":
                // Exact source prior diagnostic sample; no cache/freshness claim.
                // The Mock-backed successful outer call was not exported. Its
                // nested request/response/identity/battery helpers replay pure.
                f.Features=new(new[]{Convert.FromHexString("A101").Concat(new byte[14]).Concat(Convert.FromHexString("6733681900000110")).Concat(new byte[39]).ToArray(),Convert.FromHexString("A101").Concat(new byte[14]).Concat(new byte[]{75}).Concat(new byte[46]).ToArray()});
                var sample=await p.ProbeExperimentalAsync("receiver",acknowledged:true);Assert.NotNull(sample);Assert.Equal(new[]{75},sample.Samples);Assert.Equal("unverified",sample.Freshness);
                Assert.Equal(new[]{"open","feature","get-feature","feature","get-feature","close"},f.NativeSteps.Select(s=>s.Operation));Assert.Equal(new[]{.350,.350},f.Clock.Sleeps);Assert.Equal(f.Opens,f.Closes);
                rows.Add(await Poll(f,p));Assert.Empty(f.Enumerations);break;
            default:throw new InvalidDataException(sourceTest);
        }
        return rows;
    }
}
