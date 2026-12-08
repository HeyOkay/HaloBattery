using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using HaloBattery.Core.Metadata;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class WhatsNewEmbeddedChannelTests
{
    [Fact]
    public void NoArgumentStartupUsesTheCompiledBuildChannelAndLeavesInputUntouched()
    {
        var config=new JsonObject
        {
            ["last_version"]="1.18.0",["last_channel"]="stable",["whats_new"]=true,
            ["future"]=new JsonObject{["preserve"]=42}
        };
        string before=config.ToJsonString();
        TrayApplication app=PlannerReceiver(config);

        // This is the actual public no-argument call, not a call to the core
        // planner with a manually supplied channel. Stable builds catch the old
        // hardcoded pre-release default here.
        var plan=app.PrepareWhatsNewStartup();

        Assert.True(plan.ShouldSave);Assert.True(plan.ShouldShow);
        Assert.Equal(ApplicationVersion.Channel,plan.Settings["last_channel"]!.GetValue<string>());
        Assert.Equal(ApplicationVersion.Current,plan.Settings["last_version"]!.GetValue<string>());
        Assert.Equal(before,config.ToJsonString());
        var method=typeof(TrayApplication).GetMethod(nameof(TrayApplication.PrepareWhatsNewStartup))!;
        var argument=Assert.Single(method.GetParameters());
        Assert.True(argument.IsOptional);
        Assert.Equal(ApplicationVersion.Channel,argument.DefaultValue);
    }

    [Theory]
    [InlineData("stable",true)]
    [InlineData("pre-release",false)]
    public void ExplicitQaChannelOverrideRetainsPreviewToStableSemantics(string channel,bool show)
    {
        var config=new JsonObject{["last_version"]=ApplicationVersion.Current,["last_channel"]="pre-release",["whats_new"]=true};
        string before=config.ToJsonString();
        var plan=PlannerReceiver(config).PrepareWhatsNewStartup(channel);
        Assert.Equal(show,plan.ShouldShow);
        Assert.Equal(show,plan.ShouldSave);
        Assert.Equal(channel,plan.Settings["last_channel"]!.GetValue<string>());
        Assert.Equal(before,config.ToJsonString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    public void InvalidExplicitChannelStillFailsBeforeChangingAnyStartupMarker(string channel)
    {
        var config=new JsonObject{["last_version"]="1.18.0",["last_channel"]="stable"};
        string before=config.ToJsonString();
        Assert.Throws<ArgumentException>(()=>PlannerReceiver(config).PrepareWhatsNewStartup(channel));
        Assert.Equal(before,config.ToJsonString());
    }

    private static TrayApplication PlannerReceiver(JsonObject config)
    {
        // Test-only receiver: never run the tray constructor, create HWND/HICON,
        // initialize fonts, acquire a mutex or discover real devices. The three
        // injected fields are the only state this planner method reads. Demo
        // suppresses persistence; no UI/runtime loop is started or disposed.
        var app=(TrayApplication)RuntimeHelpers.GetUninitializedObject(typeof(TrayApplication));
        Set("config",config);Set("profileConfigExisted",true);Set("options",new TrayOptions(Demo:true));
        return app;

        void Set(string name,object value)
        {
            var field=typeof(TrayApplication).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)
                ??throw new InvalidOperationException("Planner test field not found: "+name);
            field.SetValue(app,value);
        }
    }
}
