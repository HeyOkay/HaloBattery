using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class VendorMouseQueriesAdapters
{
    private sealed record WireStep(string Operation,string? Data,int? Length,int? Timeout,object? Result,string? Error);
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps,IReadOnlyList<DeviceStatus> Statuses,JsonElement Enumerations);
    private sealed class SourceClock : IClock
    {
        public double Now=1000;
        public double UnixSeconds=>Now;
        public ValueTask DelayAsync(TimeSpan delay,CancellationToken token=default) { token.ThrowIfCancellationRequested(); throw new InvalidOperationException("No source delay in exported Stage3C poll contexts"); }
    }
    private sealed class SourceCaps(Fixture owner) : IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path)
        {
            owner.MetadataCalls++;
            var entry=Assert.Single(owner.Entries,e=>Bytes(e.GetProperty("path")).AsSpan().SequenceEqual(path));
            int Read(string key)=>entry.TryGetProperty(key,out var v)?v.GetInt32():0;
            return new(Read("input_report_byte_length"),Read("output_report_byte_length"),0);
        }
    }
    // The answer a source test's mock.patch.object(hidlist, "_query_caps", ...) installs.
    private sealed class WindowsCaps(HidReportLengths? answer) : IGenericHidReportCaps
    {
        public int Calls;
        public HidReportLengths? Get(byte[] path) { Calls++; return answer; }
    }
    private sealed class Fixture(string module) : IHidTransport
    {
        public readonly SourceClock Clock=new();
        public SourceCaps Metadata=>new(this);
        public JsonElement[] Entries=[];
        public readonly List<WireStep> Steps=[];
        public readonly List<JsonElement[]> Enumerations=[];
        public Queue<byte[]> Replies=new();
        public JsonElement? SentOverride;
        public bool WriteError;
        public double MonotonicStep;
        public int Opens,Closes,MetadataCalls;
        public double Monotonic() { Clock.Now+=MonotonicStep; return Clock.Now; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId=0,ushort productId=0)
        {
            Assert.Equal(0,productId); Assert.Equal(module switch { "zowie"=>0x04a5, "moondrop"=>0x35d8, _=>0x0db0 },vendorId);
            var rows=Entries.Select(Identity).ToArray();
            // export_golden_vectors.py262-269 records nonempty descriptor-list
            // RETURNS once by structural equality, including helper returns.
            if(rows.Length>0&&!Enumerations.Any(previous=>JsonElement.DeepEquals(JsonSerializer.SerializeToElement(previous),JsonSerializer.SerializeToElement(rows)))) Enumerations.Add(rows);
            return Entries.Select(RawInfo).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            Assert.Equal("msi",module); Assert.Contains(Entries,e=>Bytes(e.GetProperty("path")).AsSpan().SequenceEqual(path));
            Steps.Add(new("open",Convert.ToHexString(path),null,null,null,null)); Opens++; return new Device(this);
        }
        private sealed class Device(Fixture owner) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed,this); Assert.Equal(ProRequest,report.ToArray());
                if(owner.WriteError) { owner.Steps.Add(new("write",Convert.ToHexString(report),null,null,null,"OSError")); throw new GoldenTransportException("OSError"); }
                var raw=owner.SentOverride??Json("65"); owner.Steps.Add(new("write",Convert.ToHexString(report),null,null,raw,null));
                // Source None cannot be returned by native IHidDevice. It is an
                // unavailable/failed integer write; retain source None solely
                // in the comparison transcript, without inventing a read.
                return raw.ValueKind==JsonValueKind.Number&&raw.TryGetInt32(out int n)?n:-1;
            }
            public byte[] Read(int length,int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed,this); Assert.Equal(65,length); Assert.Equal(250,timeoutMilliseconds);
                byte[] result=owner.Replies.TryDequeue(out var reply)?reply:[];
                owner.Steps.Add(new("read",Convert.ToHexString(result),length,timeoutMilliseconds,null,null)); return result.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed=true; owner.Closes++; owner.Steps.Add(new("close",null,null,null,null,null)); }
            public int SendFeatureReport(ReadOnlySpan<byte> report)=>throw new InvalidOperationException("No source feature write");
            public byte[] GetFeatureReport(byte reportId,int length)=>throw new InvalidOperationException("No source feature read");
            public HidReportLengths? GetReportLengths()=>throw new InvalidOperationException("Source PRO query needs no report metadata");
            public byte[]? GetReportDescriptor(int maximumLength=4096)=>throw new InvalidOperationException("No source descriptor call");
            public void SetNonBlocking(bool value)=>throw new InvalidOperationException("No source mode operation");
        }
        public void ResetTrace() { Steps.Clear(); Enumerations.Clear(); MetadataCalls=0; }
    }
    private static readonly HashSet<string> IdentityFields=new(StringComparer.Ordinal) {"vendor_id","product_id","usage_page","usage","interface_number","path","serial_number","manufacturer_string","product_string"};
    private static JsonElement Identity(JsonElement entry)=>Json("{"+string.Join(",",entry.EnumerateObject().Where(p=>IdentityFields.Contains(p.Name)).Select(p=>JsonSerializer.Serialize(p.Name)+":"+p.Value.GetRawText()))+"}");
    private static HidDeviceInfo RawInfo(JsonElement entry)
    {
        int Read(string key,int fallback=0)=>entry.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.Number&&v.TryGetInt32(out int n)?n:fallback;
        ushort Unsigned(string key) { int n=Read(key,-1); return n is >=0 and <=65535?(ushort)n:(ushort)0; }
        string? Text(string key)=>entry.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        return new(Bytes(entry.GetProperty("path")),Unsigned("vendor_id"),Unsigned("product_id"),null,0,null,Text("product_string"),Unsigned("usage_page"),Unsigned("usage"),Read("interface_number",-1));
    }
    private static JsonElement Entry(int vid,int pid,string path,int page,int usage,int? iface,string product)
    {
        var e=new Dictionary<string,object?> { ["vendor_id"]=vid,["product_id"]=pid,["path"]=EncodedBytes(Encoding.UTF8.GetBytes(path)),["usage_page"]=page,["usage"]=usage,["product_string"]=product,["input_report_byte_length"]=65,["output_report_byte_length"]=65 };
        if(iface is int i)e["interface_number"]=i; return JsonSerializer.SerializeToElement(e);
    }
    private static readonly byte[] ProRequest=Convert.FromHexString("000DB00100000005").Concat(new byte[57]).ToArray();
    private static byte[] ProReply(int level,int charging=2) { var r=new byte[65]; r[7]=5; r[9]=(byte)level; r[10]=(byte)charging; return r; }
    private static async Task<Snapshot> Poll(Fixture f,IDeviceProvider provider)
    {
        f.ResetTrace(); var result=await provider.PollAsync(); Assert.Equal(f.Opens,f.Closes); Assert.Equal(0,f.MetadataCalls);
        return new(f.Steps.ToArray(),result.ToArray(),JsonSerializer.SerializeToElement(f.Enumerations));
    }
    private static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module,string sourceTest)
    {
        if(module=="zowie")
        {
            Assert.EndsWith("test_unknown_pid_is_ignored",sourceTest); var z=new Fixture("zowie") { Entries=[Entry(0x04a5,0x1234,"zowie-1234",0xff00,1,null,"ZOWIE")] };
            var row=await Poll(z,new ZowieProvider(z,z.Clock,z.Metadata)); Assert.Empty(z.Steps); return [row];
        }
        if(module=="moondrop")
        {
            // tests/test_hidapi_report_lengths.py moondrop_entry(): a hidapi 0.15-shaped entry with no
            // report lengths; the test patches hidlist._query_caps to answer (8, 2, 0) - too short.
            Assert.EndsWith("test_moondrop_uses_the_windows_lengths_when_available",sourceTest);
            var entry=JsonSerializer.SerializeToElement(new Dictionary<string,object?> { ["vendor_id"]=0x35d8,["product_id"]=0x0133,["interface_number"]=3,["usage_page"]=0x0c,
                ["path"]=EncodedBytes(Encoding.ASCII.GetBytes(@"\\?\hid#vid_35d8&col01#moondrop")) });
            var m=new Fixture("moondrop") { Entries=[entry] }; var caps=new WindowsCaps(new(8,2,0));
            var row=await Poll(m,new MoondropProvider(m,m.Clock,caps)); Assert.Empty(m.Steps); Assert.Equal(1,caps.Calls); return [row];
        }
        Assert.Equal("msi",module); var e=Entry(0x0db0,0x1fc6,"msi-pro-1fc6",0x00ff,1,1,"MSI");
        var f=new Fixture("msi") { Entries=[e] }; var p=new MsiProvider(f,f.Clock,f.Metadata,f.Monotonic); var rows=new List<Snapshot>();
        switch(sourceTest.Split('.').Last())
        {
            case "test_pro_query_handles_write_exception": f.WriteError=true; rows.Add(await Poll(f,p)); Assert.DoesNotContain(f.Steps,s=>s.Operation=="read"); break;
            case "test_pro_query_rejects_negative_write_result": f.SentOverride=Json("-1"); rows.Add(await Poll(f,p)); Assert.DoesNotContain(f.Steps,s=>s.Operation=="read"); break;
            case "test_pro_query_rejects_none_write_result": f.SentOverride=Json("null"); rows.Add(await Poll(f,p)); Assert.DoesNotContain(f.Steps,s=>s.Operation=="read"); break;
            case "test_pro_query_timeout_closes_device_without_caching":
                // Exact fake_monotonic in source test: every invocation advances
                // 0.3s, while fake reads are instant. No real-time recording.
                f.MonotonicStep=.3; rows.Add(await Poll(f,p)); Assert.Equal(3,f.Steps.Count(s=>s.Operation=="read")); Assert.Empty(p.SnapshotState()); break;
            case "test_pro_cache_cleared_when_receiver_disappears":
                // Real-monotonic outer success calls were omitted by exporter.
                // Execute them as SOURCE warm/follow-up context, not fabricated
                // golden records; their retained parser observations replay pure.
                f.Replies=new(new[]{ProReply(86)}); var first=await Poll(f,p); Assert.Equal(86,Assert.Single(first.Statuses).Level); Assert.Single(p.SnapshotState());
                f.Entries=[]; rows.Add(await Poll(f,p)); Assert.Empty(p.SnapshotState()); Assert.Empty(f.Steps);
                f.Entries=[e]; f.Replies=new(new[]{ProReply(70)}); var next=await Poll(f,p); Assert.Equal(70,Assert.Single(next.Statuses).Level); Assert.Single(f.Steps,s=>s.Operation=="write"); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return rows;
    }
}
