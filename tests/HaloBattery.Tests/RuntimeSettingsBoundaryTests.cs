using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Shell;
namespace HaloBattery.Tests;

public sealed class RuntimeSettingsBoundaryTests
{
    [Fact]
    public async Task DisappearingCatalogTargetIsRejectedAfterAcquisitionWithoutMutatingSelection()
    {
        var cfg=new JsonObject { ["custom_icons"]=new JsonObject { ["d"]=new string('a',64) }, ["sentinel"]="user input" };
        var devices=new List<DeviceStatus>{new("d","Device",50)};
        var acquired=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<JsonObject> CompleteApply()
        {
            await acquired.Task;
            return DevicePreferenceEditor.CustomIcon(cfg,devices,"d",new string('b',64));
        }
        var pending=CompleteApply();devices.Clear();acquired.SetResult();
        await Assert.ThrowsAsync<InvalidDataException>(()=>pending);
        Assert.Equal(new string('a',64),cfg["custom_icons"]!["d"]!.GetValue<string>());
        Assert.Equal("user input",cfg["sentinel"]!.GetValue<string>());
    }

    [Fact]
    public void HiddenOfflineCatalogTargetRemainsValidForApplyAndRestore()
    {
        var cfg=new JsonObject { ["hidden"]=new JsonObject { ["d"]="Saved device" } };
        DeviceStatus[] known=[new("d","Saved device",Online:false)];
        var applied=DevicePreferenceEditor.CustomIcon(cfg,known,"d",new string('a',64));
        Assert.Equal(new string('a',64),applied["custom_icons"]!["d"]!.GetValue<string>());
        Assert.Equal("Saved device",applied["hidden"]!["d"]!.GetValue<string>());
        var restored=DevicePreferenceEditor.CustomIcon(applied,known,"d",null);
        Assert.False(restored["custom_icons"]!.AsObject().ContainsKey("d"));
        Assert.False(cfg.ContainsKey("custom_icons"));
    }

    [Fact]
    public async Task PollingFlagDoesNotReadConfigWhileActorClearsAndRefillsIt()
    {
        var cfg=new JsonObject { ["quiet_fullscreen"]=false };
        var snapshot=new PollingSettingsSnapshot();snapshot.Configure(cfg);
        cfg.Clear();
        Assert.False(await Task.Run(()=>snapshot.QuietFullscreen));
        cfg["quiet_fullscreen"]=true;
        Assert.False(await Task.Run(()=>snapshot.QuietFullscreen)); // unpublished writer state
        snapshot.Configure(cfg);
        Assert.True(await Task.Run(()=>snapshot.QuietFullscreen));
    }

    [Fact]
    public void RejectedDurableSettingDoesNotPublishWorkerFlag()
    {
        var cfg=new JsonObject { ["quiet_fullscreen"]=true };
        var snapshot=new PollingSettingsSnapshot();snapshot.Configure(cfg);
        var candidate=(JsonObject)cfg.DeepClone();candidate["quiet_fullscreen"]=false;
        if(SettingsConfigTransaction.TryCommit(cfg,candidate,_=>false))snapshot.Configure(cfg);
        Assert.True(snapshot.QuietFullscreen);
        if(SettingsConfigTransaction.TryCommit(cfg,candidate,_=>true))snapshot.Configure(cfg);
        Assert.False(snapshot.QuietFullscreen);
    }

    [Theory]
    [InlineData(0,true)]
    [InlineData(9,true)]
    [InlineData(100,true)]
    [InlineData(-1,false)]
    [InlineData(101,false)]
    [InlineData(null,false)]
    public void CachedPhoneRingUsesOnlinePresentationOnlyForKnownValidLevels(int? level,bool projectedOnline)
    {
        var status=new DeviceStatus("phone","Phone",level,Online:false,Source:"phone_link",Kind:"phone",UiMessage:"state.phone_link_last_reported");
        var options=new TrayPreferences(new JsonObject()).RenderOptions(status,16,false,.5);
        Assert.Equal(projectedOnline,options.Online);
        Assert.False(status.Online);Assert.False(options.ForceActive);
        Assert.Equal(0,options.AnimationPhase);
    }

    [Theory]
    [InlineData("phone_link","state.phone_link_last_reported",true)]
    [InlineData("bluetooth","state.phone_link_last_reported",false)]
    [InlineData("phone_link","",false)]
    public void CachedPhoneProjectionDoesNotApplyToUnrelatedOfflineDevices(string source,string message,bool expected)
    {
        var status=new DeviceStatus("d","Device",9,Online:false,Source:source,UiMessage:message);
        Assert.Equal(expected,new TrayPreferences(new JsonObject()).RenderOptions(status,16,false,0).Online);
    }

    [Fact]
    public void ProjectedCachedPhoneDoesNotBecomeOnlineForNotificationsOrSound()
    {
        var status=new DeviceStatus("phone","Phone",0,Online:false,Source:"phone_link",Kind:"phone",UiMessage:"state.phone_link_last_reported");
        Assert.True(new TrayPreferences(new JsonObject()).RenderOptions(status,16,false,0).Online);
        var alerts=new List<BatteryNotification>();var sounds=new List<string>();
        new BatteryNotificationManager(new IdleState(),alerts.Add).Process(status,new());
        new LowBatterySoundScheduler(sounds.Add).Process(status,20,true,0);
        Assert.Empty(alerts);Assert.Empty(sounds);Assert.False(status.Online);
    }
    private sealed class IdleState:IUserNotificationState { public bool FullscreenAppRunning()=>false; }
}
