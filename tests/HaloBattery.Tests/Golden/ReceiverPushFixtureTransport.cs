using HaloBattery.Core.Providers.Vendors;
using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class ReceiverPushAdapters
{
    private sealed record WireStep(string Operation,string? Data,int? Length,int? Timeout,object? Result,string? Error);
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps,IReadOnlyList<DeviceStatus> Statuses,JsonElement Enumerations);
    private sealed class SourceClock:IClock
    {
        public double Now=1000;
        public double UnixSeconds=>Now;
        public readonly List<double> Sleeps=[];
        public ValueTask DelayAsync(TimeSpan delay,CancellationToken token=default){token.ThrowIfCancellationRequested();Sleeps.Add(delay.TotalSeconds);return ValueTask.CompletedTask;}
    }
    private sealed class Collection(IEnumerable<byte[]>?replies=null,bool accepted=true,byte[]?feature=null)
    {
        public Queue<byte[]> Replies=new(replies??[]);public bool Accepted=accepted;public byte[]?Feature=feature;
        public int Opens,Reads,Writes;
    }
    private sealed class SourceCaps(Fixture owner):IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path)
        {
            Assert.Equal("ajazz",owner.Module);owner.MetadataPaths.Add(Convert.ToHexString(path));
            // Source candidates() returns a descriptor list: exporter262-269
            // adds its result once, independently of physical enumerations.
            if(owner.CaptureCandidateReturns)
            {
                var raw=owner.CurrentEntries.Where(e=>e.GetProperty("product_id").GetInt32() is 0x5c2f or 0x5d2e).ToArray();
                var input=SourceCandidateInput(raw);Assert.InRange(owner.CurrentMetadataCalls,0,input.Length-1);
                Assert.Equal(PathBytes(input[owner.CurrentMetadataCalls++].GetProperty("path")),path);
                owner.AddEnumeration(SourceCandidates(raw,owner));
            }
            return owner.Lengths.TryGetValue(Convert.ToHexString(path),out int length)?new(0,length,0):null;
        }
    }
    private sealed class Fixture(string module):IHidTransport
    {
        public string Module=>module;
        public readonly SourceClock Clock=new();public SourceCaps Metadata=>new(this);
        public JsonElement[] Entries=[],WiredEntries=[],CurrentEntries=[];
        public readonly List<JsonElement[]> Enumerations=[];public readonly List<WireStep> Steps=[];
        public readonly List<string> MetadataPaths=[],NativeReads=[],NativeCalls=[];
        public readonly List<ushort> EnumerationCalls=[];public int CurrentMetadataCalls;
        public readonly Dictionary<string,int> Lengths=new(StringComparer.Ordinal);
        public readonly Dictionary<string,Collection> Collections=new(StringComparer.Ordinal);
        public readonly Dictionary<string,HidReportLengths> YdxCaps=new(StringComparer.Ordinal);
        public readonly Dictionary<string,byte[]> Descriptors=new(StringComparer.Ordinal);
        public readonly HashSet<string> Queried=new(StringComparer.Ordinal);
        public Queue<byte[]> Stale=new(),Replies=new(new[]{YdxReport()});
        public bool AltOnly,CaptureCandidateReturns=true,Legacy,FailEnumeration,UnexportedRead;
        public string? Fail;public int Opens,Closes,FailedOpens,CapsCalls,DescriptorCalls;
        public double MonoNow,MonoStep=.01,OpenLatency,ReadLatency;
        public double Monotonic(){MonoNow+=MonoStep;return MonoNow;}
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId=0,ushort productId=0)
        {
            Assert.Equal(0,productId);
            Assert.Contains(vendorId,module=="eweadn"?new ushort[]{0x089d,0x088d}:module=="eweadn_ydx"?new ushort[]{0x04f3}:new ushort[]{0x249a,0x248a,0x3151});
            CheckMetadataComplete();CurrentMetadataCalls=0;EnumerationCalls.Add(vendorId);
            if(FailEnumeration)throw new GoldenTransportException("OSError");
            CurrentEntries=module=="ajazz"?(AltOnly?(vendorId==0x3151?Entries:[]):vendorId==0x248a?WiredEntries:Entries):Entries;
            AddEnumeration(CurrentEntries);
            // ajazz.py _poll_alt: every enabled 3151 target (AJ159 402D and, since fa5ca055 #615, 5031)
            // returns its `mine` list and, when it has one, its ffff:0002 `control` list.
            if(module=="ajazz"&&vendorId==0x3151)
                foreach(int pid in new[]{0x402d,0x5031})
                {
                    var mine=CurrentEntries.Where(e=>e.TryGetProperty("product_id",out var p)&&p.GetInt32()==pid).ToArray();AddEnumeration(mine);
                    if(mine.Length>0)AddEnumeration(mine.Where(e=>e.TryGetProperty("usage_page",out var page)&&page.ValueKind==JsonValueKind.Number&&page.GetInt32()==0xffff&&e.TryGetProperty("usage",out var usage)&&usage.ValueKind==JsonValueKind.Number&&usage.GetInt32()==2).ToArray());
                }
            // Source AJAZZ fake returns descriptors without vendor_id; the
            // native Enumerate(vid) contract supplies only that queried VID.
            // Keep the original raw descriptor snapshot unchanged.
            return CurrentEntries.Select(e=>{var info=RawInfo(e);return e.TryGetProperty("vendor_id",out _)?info:info with{VendorId=vendorId};}).ToArray();
        }
        public void AddEnumeration(JsonElement[] entries)
        {if(entries.Length>0&&!Enumerations.Any(e=>JsonElement.DeepEquals(JsonSerializer.SerializeToElement(e),JsonSerializer.SerializeToElement(entries))))Enumerations.Add(entries.ToArray());}
        public IHidDevice OpenPath(byte[] path)
        {
            Assert.Contains(Entries.Concat(WiredEntries),e=>PathBytes(e.GetProperty("path")).AsSpan().SequenceEqual(path));NativeCalls.Add("open:"+Convert.ToHexString(path));
            MonoNow+=OpenLatency;Steps.Add(new("open",Convert.ToHexString(path),null,null,null,Fail=="open"?"OSError":null));
            if(Fail=="open")
            {
                FailedOpens++;
                // Python creates a wrapper before open and closes that wrapper
                // in finally. OpenPath throws before returning any native owner;
                // this explicit comparison token is NOT native Dispose.
                Steps.Add(new("source-unacquired-wrapper-close",null,null,null,null,null));throw new GoldenTransportException("OSError");
            }
            Opens++;if(module=="ajazz")Collections[Convert.ToHexString(path)].Opens++;return new Device(this,path);
        }
        private sealed class Device(Fixture owner,byte[]path):IHidDevice
        {
            private bool disposed,nonblocking;
            private void Check()=>ObjectDisposedException.ThrowIf(disposed,this);
            public int Write(ReadOnlySpan<byte> report)
            {
                Check();Assert.Equal("ajazz",owner.Module);var packet=report.ToArray();Assert.Equal(AjazzRequest,packet);
                var col=owner.Collections[Convert.ToHexString(path)];col.Writes++;int result=col.Accepted?packet.Length:-1;
                owner.Steps.Add(new("write",Convert.ToHexString(packet),null,null,result,null));return result;
            }
            public byte[] Read(int length,int timeoutMilliseconds)
            {
                Check();owner.NativeReads.Add($"{Convert.ToHexString(path)}:{length}:{timeoutMilliseconds}");byte[] result;
                if(owner.Module=="ajazz")
                {Assert.Equal(33,length);Assert.Equal(250,timeoutMilliseconds);var col=owner.Collections[Convert.ToHexString(path)];col.Reads++;result=col.Replies.TryDequeue(out var reply)?reply:[];}
                else
                {
                    Assert.Equal("eweadn_ydx",owner.Module);Assert.Equal(32,length);Assert.InRange(timeoutMilliseconds,0,100);
                    if(owner.Fail=="read"){owner.Steps.Add(new("read",null,length,timeoutMilliseconds,null,"OSError"));throw new GoldenTransportException("OSError");}
                    if(nonblocking){Assert.Equal(0,timeoutMilliseconds);result=owner.Stale.TryDequeue(out var stale)?stale:[];}
                    else
                    {
                        Assert.Contains(Convert.ToHexString(EndgameReceiverPath(path)),owner.Queried);
                        owner.MonoNow+=owner.ReadLatency;result=owner.Replies.TryDequeue(out var reply)?reply:[];
                    }
                }
                // Only test_late_status replaces NativeDevice.read with a
                // local unexported Python function. Assert BOTH actual calls
                // separately; its source transcript records neither function.
                if(!owner.UnexportedRead)owner.Steps.Add(new("read",Convert.ToHexString(result),length,timeoutMilliseconds,null,null));
                return result.ToArray();
            }
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                Check();Assert.Equal("ajazz",owner.Module);Assert.Contains(report.Length,new[]{33,65,67});Assert.Equal(0,report[0]);Assert.Equal(0xf7,report[1]);Assert.All(report[2..].ToArray(),b=>Assert.Equal(0,b));
                owner.Steps.Add(new("send_feature_report",Convert.ToHexString(report),null,null,report.Length,null));return report.Length;
            }
            public byte[] GetFeatureReport(byte id,int length)
            {
                Check();Assert.Equal(5,id);byte[] result;
                if(owner.Module=="ajazz")
                {
                    Assert.Contains(length,new[]{33,65,67});var feature=owner.Collections[Convert.ToHexString(path)].Feature;
                    result=feature is null?[]:feature.Concat(new byte[Math.Max(0,length-feature.Length)]).ToArray();
                }
                else
                {
                    Assert.Equal("eweadn_ydx",owner.Module);Assert.Equal(32,length);
                    if(owner.Fail=="get"){owner.Steps.Add(new("get-feature",null,length,id,null,"OSError"));throw new GoldenTransportException("OSError");}
                    owner.Queried.Add(Convert.ToHexString(EndgameReceiverPath(path)));result=new byte[32];result[0]=5;
                }
                owner.Steps.Add(new("get-feature",Convert.ToHexString(result),length,id,null,null));return result;
            }
            public void SetNonBlocking(bool value)
            {Check();Assert.Equal("eweadn_ydx",owner.Module);nonblocking=value;owner.Steps.Add(new("nonblocking",null,null,null,value,null));}
            public HidReportLengths? GetReportLengths()
            {Check();Assert.Equal("eweadn_ydx",owner.Module);Assert.False(owner.Legacy);owner.CapsCalls++;return owner.YdxCaps[Convert.ToHexString(path)];}
            public byte[]? GetReportDescriptor(int maximumLength=4096)
            {Check();Assert.Equal("eweadn_ydx",owner.Module);Assert.True(owner.Legacy);Assert.Equal(4096,maximumLength);owner.DescriptorCalls++;return owner.Descriptors[Convert.ToHexString(path)];}
            public void Dispose(){Assert.False(disposed);disposed=true;owner.Closes++;owner.Steps.Add(new("close",null,null,null,null,null));}
        }
        public void CheckMetadataComplete()
        {if(CurrentMetadataCalls>0)Assert.Equal(SourceCandidateInput(CurrentEntries.Where(e=>e.GetProperty("product_id").GetInt32() is 0x5c2f or 0x5d2e)).Length,CurrentMetadataCalls);}
        public void ResetTrace(){CheckMetadataComplete();CurrentMetadataCalls=0;EnumerationCalls.Clear();Steps.Clear();Enumerations.Clear();NativeReads.Clear();NativeCalls.Clear();MetadataPaths.Clear();Clock.Sleeps.Clear();CapsCalls=DescriptorCalls=0;}
    }
    private static async Task<Snapshot> Poll(Fixture f,IDeviceProvider p,bool experimentalAlt=false)
    {
        f.ResetTrace();var result=experimentalAlt?await ((AjazzProvider)p).PollExperimentalAltAsync(new HashSet<(ushort VendorId,ushort ProductId)>{(0x3151,0x402d),(0x3151,0x5031)},acknowledged:true):await p.PollAsync();Assert.Equal(f.Opens,f.Closes);f.CheckMetadataComplete();
        return new(f.Steps.ToArray(),result.ToArray(),JsonSerializer.SerializeToElement(f.Enumerations));
    }
    private static JsonElement Entry(int pid,string path,int page,int usage,int iface,string?product=null,int?vid=null)
    {
        var e=new Dictionary<string,object?>{["product_id"]=pid,["path"]=EncodedBytes(Encoding.UTF8.GetBytes(path)),["usage_page"]=page,["usage"]=usage,["interface_number"]=iface};
        if(product is not null)e["product_string"]=product;if(vid is int v)e["vendor_id"]=v;return JsonSerializer.SerializeToElement(e);
    }
    private static JsonElement Change(JsonElement entry,string key,object?value)
    {var raw=entry.EnumerateObject().ToDictionary(p=>p.Name,p=>(object?)p.Value.Clone(),StringComparer.Ordinal);raw[key]=value;return JsonSerializer.SerializeToElement(raw);}
    private static JsonElement[] SourceCandidateInput(IEnumerable<JsonElement> raw)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);return raw.Where(e=>!(e.GetProperty("usage_page").GetInt32()==1&&e.GetProperty("usage").GetInt32()==2)&&seen.Add(Convert.ToHexString(PathBytes(e.GetProperty("path"))))).ToArray();
    }
    private static JsonElement[] SourceCandidates(IEnumerable<JsonElement> raw,Fixture f)=>SourceCandidateInput(raw).OrderBy(e=>
    {
        var path=Convert.ToHexString(PathBytes(e.GetProperty("path")));return f.Lengths.TryGetValue(path,out int length)?length==33?0:3:e.GetProperty("usage_page").GetInt32()>=0xff00?1:2;
    }).ToArray();
    private static void ConfigureSourceLengths(Fixture f,string test)
    {
        if(!test.EndsWith("test_the_output_length_probe_puts_the_answering_channel_first",StringComparison.Ordinal))return;
        f.Lengths[Convert.ToHexString("rx-2-0000-00"u8)]=33;f.Lengths[Convert.ToHexString("rx-1-000c-01"u8)]=0;
    }
    // Independent source receiver_path identity for fixture ownership checks.
    // Actual receiver_path observations are already replayed by frozen4A; no
    // count is added here and source fixtures use only these ASCII captures.
    private static byte[] EndgameReceiverPath(byte[]path)
    {
        string text=Encoding.ASCII.GetString(path).ToLowerInvariant();text=System.Text.RegularExpressions.Regex.Replace(text,@"&col[0-9a-f]{2}(?=#)","");
        text=System.Text.RegularExpressions.Regex.Replace(text,@"&0&[0-9a-f]{4}(?=#)","&0");return Encoding.ASCII.GetBytes(text);
    }
    private static readonly byte[] AjazzRequest=new byte[]{0,0x10}.Concat(new byte[31]).ToArray();
    private static byte[] AjazzInfo(int level=75,int flag=1)
    {var b=Convert.FromHexString("1000010B4E3632350000110100").Concat(new[]{(byte)level,(byte)flag}).Concat(new byte[16]).ToList();b.Add((byte)(b.Skip(4).Take(27).Sum(v=>v)&255));return b.ToArray();}
    private static byte[] Announce(int level=75)=>new byte[]{0xc0,1,(byte)level}.Concat(new byte[29]).ToArray();
    private static byte[] YdxReport(int level=70,int charge=0,int online=1)
    {var b=new byte[32];b[0]=4;b[1]=(byte)online;b[3]=1;b[4]=(byte)level;b[5]=(byte)charge;b[8]=1;b[9]=0x11;return b;}
}
