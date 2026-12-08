using System.Text;
using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

// Source fixtures and original input.values supply execution inputs. Expected
// and transcript fields remain comparison-only, including explicit type edges.
public static partial class HeldStatefulMouseAdapters
{
    public static readonly IReadOnlyDictionary<string,int> Counts=new Dictionary<string,int>(StringComparer.Ordinal)
    { ["endgame4k_protocol"]=459,["endgame_4k"]=36,["endgame_we"]=647,["finalmouse"]=105 };
    private static bool Grouped(GoldenObservation r)=>Counts.ContainsKey(r.Provider)&&r.Callable.Contains('.');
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
            catch(Exception e){failures.Add(group.Key.Test+": "+e.GetType().Name+": "+e.Message[..Math.Min(1400,e.Message.Length)]);}
        }
        Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));return records;
    }
    private sealed class Adapter:IGoldenScenarioAdapter
    {
        public string Name=>"held-stateful-mouse-source-helpers";
        public bool Supports(GoldenObservation r)=>Counts.ContainsKey(r.Provider)&&!Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context,CancellationToken token)
        {token.ThrowIfCancellationRequested();Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray());Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray());return ValueTask.CompletedTask;}
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();var r=context.Observation;var i=r.Inputs;
            byte[] Input(string key)=>Bytes(i.GetProperty(key));int Number(string key)=>i.GetProperty(key).GetInt32();
            try
            {
                object? result;
                if(r.Provider=="endgame_4k"&&r.Callable=="select_endpoint")
                {
                    var raw=i.GetProperty("inventory").EnumerateArray().Select(e=>e.Clone()).ToArray();var infos=raw.Select(RawInfo).ToArray();
                    var selected=Endgame4kProvider.SelectEndpoint(infos,i.GetProperty("transport").GetString()!);
                    result=raw[Array.FindIndex(infos,item=>ReferenceEquals(item,selected))];
                }
                else result=(r.Provider,r.Callable) switch
                {
                    // A typed command cannot represent Python bool/float. Use
                    // a disallowed integer sentinel, then execute real request
                    // validation. Never coerce 14.0 or False to allowed values.
                    ("endgame4k_protocol","request")=>EncodedBytes(Endgame4kProtocol.Request(StrictInt(i.GetProperty("command")),StrictInt(i.GetProperty("target")))),
                    ("endgame4k_protocol","response")=>EncodedBytes(Endgame4kProtocol.Response(Input("data"))),
                    ("endgame4k_protocol","identity")=>Identity(Endgame4kProtocol.Identity(Input("data"))),
                    ("endgame4k_protocol","battery")=>Endgame4kProtocol.Battery(Input("data")),
                    ("endgame_we","receiver_path")=>EncodedBytes(EndgameWeProvider.ReceiverPath(Input("path"))),
                    ("endgame_we","query_frame")=>EncodedBytes(EndgameWeProvider.QueryFrame(Number("opcode")),"list"),
                    ("endgame_we","reply_payload")=>EndgameWeProvider.ReplyPayload(ListBytes(i.GetProperty("data")),Number("opcode")) is {} payload?EncodedBytes(payload,"list"):null,
                    ("finalmouse","request")=>EncodedBytes(FinalmouseProvider.Request(Number("cmd"),i.GetProperty("payload").ValueKind==JsonValueKind.Null?null:Input("payload")),"list"),
                    ("finalmouse","parse_frame")=>FinalmouseProvider.ParseFrame(Input("r")) is {} frame?Tuple(frame.Command,EncodedBytes(frame.Payload,"list")):null,
                    ("finalmouse","volts_to_percent")=>FinalmouseProvider.VoltsToPercent(Number("mv")),
                    ("finalmouse","parse_battery_status")=>FinalmouseProvider.ParseBatteryStatus(Input("payload")),
                    ("finalmouse","parse_vbat")=>FinalmouseProvider.ParseVbat(Input("payload")),
                    _=>throw new InvalidDataException(r.Identity)
                };
                return ValueTask.FromResult(GoldenResult.Returned(result));
            }
            catch(Endgame4kProtocol.StatusError){return ValueTask.FromResult(GoldenResult.Raised("StatusError"));}
            catch(Endgame4kProtocol.ProtocolError){return ValueTask.FromResult(GoldenResult.Raised("ProtocolError"));}
            catch(ArgumentException){return ValueTask.FromResult(GoldenResult.Raised("ValueError"));}
        }
    }
    private static object Identity((int Pid,string Firmware) identity)=>Tuple(identity.Pid,identity.Firmware);
    private static object Tuple(params object?[] values)=>new Dictionary<string,object?>{["tuple"]=values};
    private static int StrictInt(JsonElement v)=>v.ValueKind==JsonValueKind.Number&&v.TryGetInt32(out int n)?n:-1;
    // reply_payload compares its source slice with a Python list; raw bytes
    // and tuples therefore reject even when native byte contents are valid.
    private static byte[] ListBytes(JsonElement v)=>v.ValueKind==JsonValueKind.Array||(v.ValueKind==JsonValueKind.Object&&v.TryGetProperty("python_type",out var t)&&t.GetString()=="list")?Bytes(v):[];
    private static byte[] Bytes(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Object)
        {if(value.TryGetProperty("hex",out _))return GoldenValues.DecodeBytes(value).Bytes;if(value.TryGetProperty("tuple",out var t))return Bytes(t);return [];}
        // Strict parsers reject Python strings/scalars as containers; paths use
        // a separate encoder and never receive this parser-only projection.
        if(value.ValueKind!=JsonValueKind.Array)return [];
        var bytes=new List<byte>();foreach(var v in value.EnumerateArray())
        {if(v.ValueKind!=JsonValueKind.Number||!v.TryGetInt32(out int n)||n is <0 or >255)return [];bytes.Add((byte)n);}return bytes.ToArray();
    }
    private static byte[] PathBytes(JsonElement v)
    {
        if(v.ValueKind==JsonValueKind.Object&&v.TryGetProperty("hex",out _)&&v.GetProperty("python_type").GetString()=="bytes")return Bytes(v);
        if(v.ValueKind!=JsonValueKind.String)return [];
        try{return new UTF8Encoding(false,true).GetBytes(v.GetString()!);}catch(Exception e)when(e is ArgumentException or InvalidOperationException){return [];}
    }
    private static object EncodedBytes(byte[] b,string pythonType="bytes")=>new{hex=string.Join(" ",b.Select(x=>x.ToString("x2"))),length=b.Length,python_type=pythonType};
    private static JsonElement Json(string s){using var d=JsonDocument.Parse(s);return d.RootElement.Clone();}
    private static HidDeviceInfo RawInfo(JsonElement e)
    {
        int Number(string key,int fallback=0)=>e.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.Number&&v.TryGetInt32(out int n)?n:fallback;
        ushort Unsigned(string key,ushort fallback=0){int n=Number(key,-1);return n is >=0 and <=65535?(ushort)n:fallback;}
        string? Text(string key)=>e.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        return new(e.TryGetProperty("path",out var path)?PathBytes(path):[],Unsigned("vendor_id"),Unsigned("product_id"),null,0,null,Text("product_string"),Unsigned("usage_page"),Unsigned("usage",65535),Number("interface_number",-1));
    }
    private static bool UnacquiredWrapperSource(GoldenObservation r)=>r.Provider=="endgame_we"&&r.Test=="test_endgame_we.EndgameTests.test_open_error_closes_handle";
    private static string RecordedKey(GoldenObservation r)
    {
        var wire=new List<WireStep>();bool wrapper=UnacquiredWrapperSource(r);
        foreach(var s in r.Record.GetProperty("transport").EnumerateArray())
        {
            // Exactly two closes of precreated Python wrapper references; the
            // lambda open is unexported and acquired no native handle. Compare
            // every wrapper-close event separately; native attempts/ownership
            // are asserted independently by the source fixture.
            Assert.Equal("close",s.GetProperty("operation").GetString());Assert.Empty(s.GetProperty("arguments").GetProperty("values").EnumerateObject());Assert.Equal(JsonValueKind.Null,s.GetProperty("result").ValueKind);
            wire.Add(new(wrapper?"source-unacquired-wrapper-close":"close",null));
        }
        if(wrapper)Assert.Equal(2,wire.Count);else Assert.Empty(wire);
        return Key(wire,r.Expected,r.Record.GetProperty("enumeration"));
    }
    private static string SnapshotKey(Snapshot s)=>Key(s.ComparisonSteps,s.Outcome,s.Enumerations);
    private static string Key(IEnumerable<WireStep> wire,JsonElement outcome,JsonElement enumeration)=>Canonical(enumeration)+"|"+Canonical(JsonSerializer.SerializeToElement(wire))+"|"+Canonical(outcome);
    private static string Canonical(JsonElement v)=>v.ValueKind switch
    {
        JsonValueKind.Object=>"{"+string.Join(",",v.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal).Select(p=>JsonSerializer.Serialize(p.Name)+":"+Canonical(p.Value)))+"}",
        JsonValueKind.Array=>"["+string.Join(",",v.EnumerateArray().Select(Canonical))+"]",JsonValueKind.String=>JsonSerializer.Serialize(v.GetString()),_=>v.GetRawText()
    };
    private static string Difference(string test,IReadOnlySet<string> expected,IReadOnlySet<string> actual)
    {
        string missing=expected.Except(actual).Order(StringComparer.Ordinal).FirstOrDefault()??"",extra=actual.Except(expected).Order(StringComparer.Ordinal).FirstOrDefault()??"";int n=0;
        while(n<Math.Min(missing.Length,extra.Length)&&missing[n]==extra[n])n++;
        string Slice(string text){int start=Math.Max(0,n-70);return start>=text.Length?"":text.Substring(start,Math.Min(400,text.Length-start));}
        return $"{test}: expected{expected.Count}/actual{actual.Count}; difference{n}; expected {Slice(missing)}; actual {Slice(extra)}";
    }
}
