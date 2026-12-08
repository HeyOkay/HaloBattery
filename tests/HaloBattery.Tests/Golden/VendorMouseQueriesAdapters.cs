using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

// Stage 3C. Production receives original source inputs or named source fixtures.
// Expected and transcripts are comparison-only, never fixture construction data.
public static partial class VendorMouseQueriesAdapters
{
    public static readonly IReadOnlyDictionary<string,int> Counts = new Dictionary<string,int>(StringComparer.Ordinal)
    { ["wraith"] = 8, ["zowie"] = 7, ["msi"] = 43, ["moondrop"] = 10 };
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && r.Callable.EndsWith(".poll",StringComparison.Ordinal);
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray(); var failures = new List<string>();
        foreach (var group in records.GroupBy(r => (r.Provider,r.Test)))
        {
            try
            {
                var snapshots = await RunSourceScenarioAsync(group.Key.Provider,group.Key.Test);
                var expected = group.Select(RecordedKey).ToHashSet(StringComparer.Ordinal); var actual = snapshots.Select(SnapshotKey).ToHashSet(StringComparer.Ordinal);
                Assert.Equal(group.Count(),expected.Count); Assert.True(expected.SetEquals(actual),Difference(group.Key.Test,expected,actual));
            }
            catch (Exception e) { failures.Add(group.Key.Test+": "+e.GetType().Name+": "+e.Message[..Math.Min(1400,e.Message.Length)]); }
        }
        Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures)); return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "vendor-mouse-queries-source-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context,CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray()); return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context,CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r=context.Observation; var i=r.Inputs;
            byte[] Input(string key) => Bytes(i.GetProperty(key));
            object? result = (r.Provider,r.Callable) switch
            {
                ("wraith","model_name") => WraithProvider.ModelName(i.GetProperty("model").GetInt32()),
                ("wraith","parse_status") => Pair(WraithProvider.ParseStatus(Input("r"))),
                ("zowie","percent_for") => ZowieProvider.PercentFor(i.GetProperty("mv").GetInt32()),
                ("msi","parse_query") => Pair(MsiProvider.ParseQuery(Input("r"))),
                ("msi","parse_passive") => Pair(MsiProvider.ParsePassive(Input("r"))),
                ("msi","parse_pro_reply") => Pair(MsiProvider.ParseProReply(Input("r"))),
                ("msi","gm41_percent") => MsiProvider.Gm41Percent(i.GetProperty("raw").GetInt32()),
                ("moondrop","parse_battery") => MoondropProvider.ParseBattery(Input("r")) is { } battery ? Tuple(battery.Link,battery.Level) : null,
                ("moondrop","parse_link") => MoondropProvider.ParseLink(Input("r")),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static object? Pair((int Level,bool Charging)? value) => value is { } r ? Tuple(r.Level,r.Charging) : null;
    private static object Tuple(params object?[] values) => new Dictionary<string,object?> { ["tuple"] = values };
    private static byte[] Bytes(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Object)
        {
            if(value.TryGetProperty("hex",out _)) return GoldenValues.DecodeBytes(value).Bytes;
            if(value.TryGetProperty("tuple",out var tuple)) return Bytes(tuple);
            return [];
        }
        if(value.ValueKind!=JsonValueKind.Array) return [];
        var result=new List<byte>(); foreach(var item in value.EnumerateArray())
        { if(item.ValueKind!=JsonValueKind.Number || !item.TryGetInt32(out int n) || n is <0 or >255) return []; result.Add((byte)n); } return result.ToArray();
    }
    private static JsonElement Json(string source) { using var d=JsonDocument.Parse(source); return d.RootElement.Clone(); }
    private static object EncodedBytes(byte[] bytes) => new { hex=string.Join(" ",bytes.Select(b=>b.ToString("x2"))),length=bytes.Length,python_type="bytes" };
    private static string RecordedKey(GoldenObservation r)
    {
        var wire=new List<WireStep>();
        foreach(var s in r.Record.GetProperty("transport").EnumerateArray())
        {
            var args=s.GetProperty("arguments").GetProperty("values"); string op=s.GetProperty("operation").GetString()!;
            string? error=s.TryGetProperty("raises",out var raised)?raised.GetString():null; var result=error is null?s.GetProperty("result"):Json("null");
            wire.Add(op switch
            {
                "open_path" => new("open",Convert.ToHexString(Bytes(args.GetProperty("path"))),null,null,null,error),
                "write" => new("write",Convert.ToHexString(Bytes(args.GetProperty("data"))),null,null,error is null?result:null,error),
                "read" => new("read",error is null?Convert.ToHexString(Bytes(result)):null,args.GetProperty("length").GetInt32(),args.GetProperty("timeout").GetInt32(),null,error),
                "close" => new("close",null,null,null,null,error),
                _ => throw new InvalidDataException("Unexpected source event "+op)
            });
        }
        return Key(wire,r.Expected.GetProperty("return"),r.Record.GetProperty("enumeration"));
    }
    private static string SnapshotKey(Snapshot s) => Key(s.Steps,JsonSerializer.SerializeToElement(s.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()),s.Enumerations);
    private static string Key(IEnumerable<WireStep> steps,JsonElement statuses,JsonElement enumeration) => Canonical(enumeration)+"|"+Canonical(JsonSerializer.SerializeToElement(steps))+"|"+Canonical(statuses);
    private static string Canonical(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Object=>"{"+string.Join(",",v.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal).Select(p=>JsonSerializer.Serialize(p.Name)+":"+Canonical(p.Value)))+"}",
        JsonValueKind.Array=>"["+string.Join(",",v.EnumerateArray().Select(Canonical))+"]",JsonValueKind.String=>JsonSerializer.Serialize(v.GetString()),_=>v.GetRawText()
    };
    private static string Difference(string test,IReadOnlySet<string> expected,IReadOnlySet<string> actual)
    {
        string missing=expected.Except(actual).Order(StringComparer.Ordinal).FirstOrDefault()??"",extra=actual.Except(expected).Order(StringComparer.Ordinal).FirstOrDefault()??""; int n=0;
        while(n<Math.Min(missing.Length,extra.Length)&&missing[n]==extra[n]) n++;
        string Slice(string text) { int start=Math.Max(0,n-70); return start>=text.Length?"":text.Substring(start,Math.Min(400,text.Length-start)); }
        return $"{test}: expected{expected.Count}/actual{actual.Count}; first difference{n}; expected {Slice(missing)}; actual {Slice(extra)}";
    }
}
