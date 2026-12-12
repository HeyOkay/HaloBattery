using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.History;
using HaloBattery.Core.Rendering;
using HaloBattery.Tray.Interprocess;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class SplitRuntimeWireTests
{
    [Fact]
    public void RuntimeSnapshotRoundTripPreservesAllDevicePresentationAndProfileData()
    {
        var device=new DeviceStatus("test:device","Device",37,Charging:true,Kind:"headset",UiMessage:"state.test",
            UiParams:new Dictionary<string,object?> { ["name"]="Wireless",["count"]=3,["ratio"]=1.5,["enabled"]=true,["none"]=null });
        var input=new TrayRuntimeSnapshot
        {
            Revision=42, Paths=new("D:\\app","D:\\profile","D:\\roaming",true,true,true),
            Config=new(){["language"]="ru",["low"]=20},Devices=[device],SettingsDevices=[device],TrayDevices=[device],
            ActualIconPixels=20,Demo=true,LightTaskbar=true,RetainedTrayHIcons=3,
            DeviceDetails=new() {[device.Key]=new()
            {
                Name="Custom name",EstimatedTime="2 days",SettingsDescription="Charging",Preview=new(37,true,Size:80,Kind:"headset",AnimationPhase:.25),
                PreviewAssetId=new string('a',64),CustomSelection=new(new string('a',64),"lucide:headphones",true),
                Anchor=new(10,20,30,40),CustomDiagnostics=new(){["ConfiguredAssetId"]=new string('a',64)},
                Day=new(device.Key,"Custom name","headset",37,false,"2 days","Charging","Today","12:00",["Battery","Charge","Estimate"],"Info","Body","No history",false,[],.5)
                    {TimeTicks=[new(.5,"12:00")]}
            }}
        };
        var wire=RuntimeWire.ToNode(input);var output=RuntimeWire.ReadSnapshot(wire);
        Assert.Equal(42,output.Revision);Assert.Equal(input.Paths,output.Paths);Assert.Equal("ru",output.Config["language"]!.GetValue<string>());
        var result=Assert.Single(output.Devices);Assert.Equal(device.Key,result.Key);Assert.Equal(device.Level,result.Level);
        Assert.True(result.Charging);Assert.Equal("Wireless",Assert.IsType<string>(result.UiParams["name"]));
        Assert.Equal(3,Assert.IsType<int>(result.UiParams["count"]));Assert.True(Assert.IsType<bool>(result.UiParams["enabled"]));
        var detail=output.DeviceDetails[device.Key];Assert.Equal(input.DeviceDetails[device.Key].Preview,detail.Preview);
        Assert.Equal(new TrayAnchor(10,20,30,40),detail.Anchor);Assert.Equal("lucide:headphones",detail.CustomSelection!.IconId);
        Assert.Equal("12:00",Assert.Single(detail.Day!.TimeTicks).Label);Assert.Equal("Info",detail.Day.InfoTitle);
        Assert.Equal(wire.ToJsonString(),RuntimeWire.ToNode(output).ToJsonString());
    }
    [Fact]
    public void SnapshotWithNoDevicesIsValidAndDoesNotInventUiOrProviderState()
    {
        var result=RuntimeWire.ReadSnapshot(RuntimeWire.ToNode(new()));
        Assert.Empty(result.Devices);Assert.Empty(result.DeviceDetails);Assert.Empty(result.TrayDevices);
        Assert.Equal("idle",result.UpdateSnapshot.Status);
    }
    [Fact]
    public void RuntimeSnapshotUsesSourceGeneratedMetadataAndDoesNotSerializeRuntimeDelegates()
    {
        var node=RuntimeWire.ToNode(new());
        Assert.Null(node["runtime"]);Assert.Null(node["invoke"]);Assert.Null(node["request"]);
        Assert.NotNull(TrayRuntimeJson.Default.TrayRuntimeSnapshot);
    }
    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void ScalarUiFlagsKeepTheirLocalizedMeaningAfterTheWire(string language)
    {
        var source=new DeviceStatus("test","Test",50,Approx:"Battery medium",UiMessage:"state.level",
            UiParams:new Dictionary<string,object?>{["level"]=50,["charging"]=false,["bluetooth"]=0,["last_known"]=""});
        var snapshot=RuntimeWire.ReadSnapshot(RuntimeWire.ToNode(new(){Devices=[source],SettingsDevices=[source],TrayDevices=[source]}));
        var text=new HaloBattery.Core.Localization.Localizer();
        Assert.Equal(text.DeviceState(source,language:language),text.DeviceState(Assert.Single(snapshot.Devices),language:language));
        Assert.False(Assert.IsType<bool>(snapshot.Devices[0].UiParams["charging"]));
    }
}
