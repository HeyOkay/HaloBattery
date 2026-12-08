using System.Text;
using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

// Literal source fixtures and original input.values are the only execution
// inputs. Expected and transport are used only after production has run.
public static partial class ReceiverPushAdapters
{
    public static readonly IReadOnlyDictionary<string,int> Counts=new Dictionary<string,int>(StringComparer.Ordinal)
    { ["eweadn"]=28,["eweadn_ydx"]=116,["ajazz"]=179 };
    private static bool Grouped(GoldenObservation r)=>Counts.ContainsKey(r.Provider)&&r.Callable.EndsWith(".poll",StringComparison.Ordinal);
    public static IGoldenScenarioAdapter[] Create()=>[new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records=observations.Where(Grouped).ToArray();var failures=new List<string>();
        foreach(var group in records.GroupBy(r=>(r.Provider,r.Test)))
        {
            try
            {
                var snapshots=await RunSourceScenarioAsync(group.Key.Provider,group.Key.Test);
                var expected=group.Select(RecordedKey).ToHashSet(StringComparer.Ordinal);var actual=snapshots.Select(SnapshotKey).ToHashSet(StringComparer.Ordinal);
                Assert.Equal(group.Count(),expected.Count);Assert.True(expected.SetEquals(actual),Difference(group.Key.Test,expected,actual));
            }
            catch(Exception e){failures.Add(group.Key.Test+": "+e.GetType().Name+": "+e.Message[..Math.Min(1600,e.Message.Length)]);}
        }
        Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));return records;
    }
    private sealed class Adapter:IGoldenScenarioAdapter
    {
        public string Name=>"receiver-push-source-helpers";
        public bool Supports(GoldenObservation r)=>Counts.ContainsKey(r.Provider)&&!Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray());
            if(context.Observation.Callable!="candidates")Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray());
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();var r=context.Observation;var i=r.Inputs;
            byte[] Input(string key)=>StrictBytes(i.GetProperty(key));object? result;
            if(r.Provider=="ajazz"&&r.Callable is "candidates" or "candidates.<locals>.rank")
            {
                var f=new Fixture("ajazz"){CaptureCandidateReturns=false};ConfigureSourceLengths(f,r.Test);var p=new AjazzProvider(f,f.Clock,f.Metadata);
                if(r.Callable=="candidates")
                {
                    var raw=i.GetProperty("ifaces").EnumerateArray().Select(e=>e.Clone()).ToArray();var infos=raw.Select(RawInfo).ToArray();
                    var selected=p.Candidates(infos).Select(item=>raw[Array.FindIndex(infos,original=>ReferenceEquals(original,item))]).ToArray();
                    Assert.Equal(SourceCandidates(raw,f).Select(e=>Convert.ToHexString(PathBytes(e.GetProperty("path")))),selected.Select(e=>Convert.ToHexString(PathBytes(e.GetProperty("path")))));
                    Assert.Equal(SourceCandidateInput(raw).Select(e=>Convert.ToHexString(PathBytes(e.GetProperty("path")))),f.MetadataPaths);
                    var projection=JsonSerializer.SerializeToElement(selected.Length==0?Array.Empty<JsonElement[]>():new[]{selected});
                    Assert.Equal(Canonical(r.Record.GetProperty("enumeration")),Canonical(projection));result=selected;
                }
                else
                {
                    var descriptor=i.GetProperty("d");result=Tuple(p.CandidateRank(RawInfo(descriptor)).Cast<object?>().ToArray());
                    Assert.Equal(new[]{Convert.ToHexString(PathBytes(descriptor.GetProperty("path")))},f.MetadataPaths);
                }
                Assert.Empty(f.Steps);Assert.Equal(0,f.Opens);Assert.Empty(f.Enumerations);
            }
            else result=(r.Provider,r.Callable) switch
            {
                ("eweadn","make_request")=>EncodedBytes(EweadnProvider.MakeRequest(i.GetProperty("cmd").GetInt32())),
                ("eweadn","parse_info")=>EweadnProvider.ParseInfo(Input("resp")) is {} info?Tuple(info.Level,info.Charging,info.DeviceId):null,
                ("eweadn_ydx","parse_status")=>EweadnYdxProvider.ParseStatus(Input("data")) is {} status?Tuple(status.Level,status.Charging,status.Online,status.ChargingKnown):null,
                ("eweadn_ydx","descriptor_role")=>EweadnYdxProvider.DescriptorRole(Input("raw")),
                ("ajazz","make_request")=>EncodedBytes(AjazzProvider.MakeRequest()),
                ("ajazz","parse_reply")=>AjazzProvider.ParseReply(Input("frame")) is {} reply?Tuple(reply.Level,reply.Kind,reply.Charging):null,
                ("ajazz","parse_series_reply")=>AjazzProvider.ParseSeriesReply(Input("frame"),i.GetProperty("report_id").GetInt32()),
                ("ajazz","parse_aj159_diagnostic")=>AjazzProvider.ParseAj159Diagnostic(Input("frame")),
                _=>throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static object Tuple(params object?[] values)=>new Dictionary<string,object?>{["tuple"]=values};
    private static object EncodedBytes(byte[] b,string pythonType="bytes")=>new{hex=string.Join(" ",b.Select(x=>x.ToString("x2"))),length=b.Length,python_type=pythonType};
    private static JsonElement Json(string source){using var d=JsonDocument.Parse(source);return d.RootElement.Clone();}
    private static byte[] StrictBytes(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Object)
        {if(value.TryGetProperty("hex",out _))return GoldenValues.DecodeBytes(value).Bytes;if(value.TryGetProperty("tuple",out var t))return StrictBytes(t);return [];}
        if(value.ValueKind!=JsonValueKind.Array)return [];
        var output=new List<byte>();foreach(var item in value.EnumerateArray())
        {if(item.ValueKind!=JsonValueKind.Number||!item.TryGetInt32(out int n)||n is <0 or >255)return [];output.Add((byte)n);}return output.ToArray();
    }
    private static byte[] PathBytes(JsonElement v)=>v.ValueKind==JsonValueKind.Object&&v.TryGetProperty("hex",out _)?StrictBytes(v):v.ValueKind==JsonValueKind.String?Encoding.UTF8.GetBytes(v.GetString()!):[];
    private static HidDeviceInfo RawInfo(JsonElement e)
    {
        int Number(string key,int fallback=0)=>e.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.Number&&v.TryGetInt32(out int n)?n:fallback;
        ushort Unsigned(string key,ushort fallback=0){int n=Number(key,-1);return n is >=0 and <=65535?(ushort)n:fallback;}
        string? Text(string key)=>e.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        return new(e.TryGetProperty("path",out var path)?PathBytes(path):[],Unsigned("vendor_id"),Unsigned("product_id"),null,0,null,Text("product_string"),Unsigned("usage_page"),Unsigned("usage",65535),Number("interface_number",-1));
    }
    private static string RecordedKey(GoldenObservation r)
    {
        var wire=new List<WireStep>();bool unacquired=false;
        foreach(var s in r.Record.GetProperty("transport").EnumerateArray())
        {
            var args=s.GetProperty("arguments").GetProperty("values");Assert.Empty(s.GetProperty("arguments").GetProperty("unsupported").EnumerateArray());string op=s.GetProperty("operation").GetString()!;
            string? error=s.TryGetProperty("raises",out var raised)?raised.GetString():null;
            JsonElement Val(params string[] names){foreach(string name in names)if(args.TryGetProperty(name,out var v))return v;throw new InvalidDataException("Missing argument for "+op);}
            int Num(params string[] names)=>Val(names).GetInt32();var result=error is null?s.GetProperty("result"):Json("null");
            int expectedArgs=op switch{"close"=>0,"open_path" or "write" or "send_feature_report" or "set_nonblocking"=>1,"read" or "get_feature_report"=>2,_=>throw new InvalidDataException(op)};Assert.Equal(expectedArgs,args.EnumerateObject().Count());
            if(op=="open_path"&&error is not null)unacquired=true;
            wire.Add(op switch
            {
                "open_path"=>new("open",Convert.ToHexString(PathBytes(Val("path"))),null,null,null,error),
                "write" or "send_feature_report"=>new(op,Convert.ToHexString(StrictBytes(Val("data"))),null,null,error is null?result:null,error),
                "read"=>new("read",error is null?Convert.ToHexString(StrictBytes(result)):null,Num("length","n"),Num("timeout_ms","timeout"),null,error),
                "get_feature_report"=>new("get-feature",error is null?Convert.ToHexString(StrictBytes(result)):null,Num("length","n"),Num("report_id"),null,error),
                "set_nonblocking"=>new("nonblocking",null,null,null,Val("value"),error),
                "close"=>new(unacquired?"source-unacquired-wrapper-close":"close",null,null,null,null,error),
                _=>throw new InvalidDataException(op)
            });
        }
        return Key(wire,r.Expected.GetProperty("return"),r.Record.GetProperty("enumeration"));
    }
    private static string SnapshotKey(Snapshot s)=>Key(s.Steps,JsonSerializer.SerializeToElement(s.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()),s.Enumerations);
    private static string Key(IEnumerable<WireStep> wire,JsonElement statuses,JsonElement enumeration)=>Canonical(enumeration)+"|"+Canonical(JsonSerializer.SerializeToElement(wire))+"|"+Canonical(statuses);
    private static string Canonical(JsonElement v)=>v.ValueKind switch
    {
        JsonValueKind.Object=>"{"+string.Join(",",v.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal).Select(p=>JsonSerializer.Serialize(p.Name)+":"+Canonical(p.Value)))+"}",
        JsonValueKind.Array=>"["+string.Join(",",v.EnumerateArray().Select(Canonical))+"]",JsonValueKind.String=>JsonSerializer.Serialize(v.GetString()),_=>v.GetRawText()
    };
    private static string Difference(string test,IReadOnlySet<string> expected,IReadOnlySet<string> actual)
    {
        string missing=expected.Except(actual).Order(StringComparer.Ordinal).FirstOrDefault()??"",extra=actual.Except(expected).Order(StringComparer.Ordinal).FirstOrDefault()??"";int n=0;
        while(n<Math.Min(missing.Length,extra.Length)&&missing[n]==extra[n])n++;
        string Slice(string text){int start=Math.Max(0,n-70);return start>=text.Length?"":text.Substring(start,Math.Min(600,text.Length-start));}
        return $"{test}: expected{expected.Count}/actual{actual.Count}; difference{n}; expected {Slice(missing)}; actual {Slice(extra)}";
    }
}
