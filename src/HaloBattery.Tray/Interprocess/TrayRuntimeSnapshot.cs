using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.History;
using HaloBattery.Core.Rendering;
using HaloBattery.Core.Updates;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tray.Interprocess;

// Data only. UI sync getters read this cache; no synchronous RPC on a dispatcher.
public sealed class TrayRuntimeSnapshot
{
    public long Revision { get; set; }
    public JsonObject Config { get; set; } = new();
    public AppPaths Paths { get; set; } = new("", "", "", false, false, false);
    public DeviceStatus[] Devices { get; set; } = [];
    public DeviceStatus[] SettingsDevices { get; set; } = [];
    public DeviceStatus[] TrayDevices { get; set; } = [];
    public Dictionary<string,RuntimeDeviceSnapshot> DeviceDetails { get; set; } = new(StringComparer.Ordinal);
    public bool LightTaskbar { get; set; }
    public bool Demo { get; set; }
    public bool AutostartEnabled { get; set; }
    public int ActualIconPixels { get; set; }
    public ApplicationUpdateSnapshot UpdateSnapshot { get; set; } = new("", null, false, "idle", "", null, "");
    public int RetainedTrayHIcons { get; set; }
    public QaTimingSnapshot[] ProviderPollHeadTimings { get; set; } = [];
    public long FullscreenQueryCount { get; set; }
    public uint FullscreenQueryThreadId { get; set; }
    public long UiEnqueueOwnerCount { get; set; }
    public uint UiEnqueueOwnerThreadId { get; set; }
}
public sealed class RuntimeDeviceSnapshot
{
    public string Name { get; set; } = "";
    public string EstimatedTime { get; set; } = "";
    public string SettingsDescription { get; set; } = "";
    public CustomIconSelection? CustomSelection { get; set; }
    public IconRenderOptions Preview { get; set; } = new(null, Size:80);
    public string? PreviewAssetId { get; set; }
    public BatteryDayData? Day { get; set; }
    public TrayAnchor? Anchor { get; set; }
    public JsonObject CustomDiagnostics { get; set; } = new();
}

[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase, MaxDepth=32)]
[JsonSerializable(typeof(TrayRuntimeSnapshot))]
[JsonSerializable(typeof(WhatsNewStartupPlan))]
[JsonSerializable(typeof(TrayAnchor))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(uint))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(decimal))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(object[]))]
[JsonSerializable(typeof(Dictionary<string,object?>))]
public partial class TrayRuntimeJson : JsonSerializerContext;

public static class RuntimeWire
{
    public static JsonObject ToNode(TrayRuntimeSnapshot snapshot) =>
        JsonSerializer.SerializeToNode(snapshot, TrayRuntimeJson.Default.TrayRuntimeSnapshot)!.AsObject();
    public static TrayRuntimeSnapshot ReadSnapshot(JsonNode node)
    {
        var result=node.Deserialize(TrayRuntimeJson.Default.TrayRuntimeSnapshot) ?? throw new InvalidDataException("Missing runtime snapshot.");
        // Object-valued protocol parameters must retain Python/C# truthiness and
        // formatting semantics after crossing JSON (false is not a boxed element).
        DeviceStatus Normalize(DeviceStatus value)=>value with
        {UiParams=value.UiParams.ToDictionary(pair=>pair.Key,pair=>Scalar(pair.Value),StringComparer.Ordinal)};
        result.Devices=result.Devices.Select(Normalize).ToArray();
        result.SettingsDevices=result.SettingsDevices.Select(Normalize).ToArray();
        result.TrayDevices=result.TrayDevices.Select(Normalize).ToArray();
        return result;
    }
    private static object? Scalar(object? value)=>value is not JsonElement e?value:e.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined=>null,
        JsonValueKind.True=>true,JsonValueKind.False=>false,JsonValueKind.String=>e.GetString(),
        JsonValueKind.Number when e.TryGetInt32(out int integer)=>integer,
        JsonValueKind.Number when e.TryGetInt64(out long integer)=>integer,
        JsonValueKind.Number=>e.GetDouble(),
        JsonValueKind.Array=>e.EnumerateArray().Select(item=>Scalar(item)).ToArray(),
        JsonValueKind.Object=>e.EnumerateObject().ToDictionary(pair=>pair.Name,pair=>Scalar(pair.Value),StringComparer.Ordinal),
        _=>throw new InvalidDataException("Invalid UI parameter.")
    };
    public static JsonObject Anchor(TrayAnchor a) => new() {["left"]=a.Left,["top"]=a.Top,["right"]=a.Right,["bottom"]=a.Bottom};
}

public static class RuntimeSnapshotBuilder
{
    private sealed class Counter { public long Revision; }
    private static readonly ConditionalWeakTable<TrayApplication,Counter> counters = new();
    public static TrayRuntimeSnapshot Capture(TrayApplication runtime)
    {
        var settings = runtime.SettingsDevices.ToArray();
        var devices = runtime.Devices.ToArray();
        var result = new TrayRuntimeSnapshot
        {
            Revision=Interlocked.Increment(ref counters.GetValue(runtime,static _=>new Counter()).Revision),
            Config=runtime.Config, Paths=runtime.Paths, Devices=devices, SettingsDevices=settings,
            TrayDevices=settings.Select(d=>runtime.FindTrayDevice(d.Key)).Where(d=>d is not null).Select(d=>d!).ToArray(),
            Demo=runtime.Demo, LightTaskbar=runtime.LightTaskbar, AutostartEnabled=runtime.AutostartEnabled,
            ActualIconPixels=runtime.ActualIconPixels, UpdateSnapshot=runtime.UpdateSnapshot,
            RetainedTrayHIcons=runtime.RetainedTrayHIcons, ProviderPollHeadTimings=runtime.ProviderPollHeadTimings,
            FullscreenQueryCount=runtime.FullscreenQueryCount, FullscreenQueryThreadId=runtime.FullscreenQueryThreadId,
            UiEnqueueOwnerCount=runtime.UiEnqueueOwnerCount, UiEnqueueOwnerThreadId=runtime.UiEnqueueOwnerThreadId,
        };
        foreach (var device in settings)
        {
            var preview=runtime.SettingsPreviewOptions(device.Key,out var asset);
            result.DeviceDetails.Add(device.Key,new()
            {
                Name=runtime.DeviceName(device), EstimatedTime=runtime.EstimatedTime(device),
                SettingsDescription=runtime.SettingsDescription(device), CustomSelection=runtime.CustomSelection(device.Key),
                Preview=preview, PreviewAssetId=asset, Day=runtime.DayCard(device.Key,false),
                Anchor=runtime.AnchorFor(device.Key), CustomDiagnostics=runtime.CustomIconDiagnostics(device.Key)
            });
        }
        return result;
    }
    public static JsonObject CaptureJson(TrayApplication runtime) => RuntimeWire.ToNode(Capture(runtime));
}
