using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Scheduling;

namespace HaloBattery.Tests;

public sealed class PollIntervalDefaultsTests : IDisposable
{
    private readonly string root=Path.Combine(Path.GetTempPath(),"halo-poll-default-"+Guid.NewGuid().ToString("N"));
    private string ConfigPath=>Path.Combine(root,"config.json");
    public PollIntervalDefaultsTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NewOrMissingIntervalDefaultsToFifteenAndPersists(bool existingFile)
    {
        if(existingFile)File.WriteAllText(ConfigPath,"{\"language\":\"en\",\"user_sentinel\":\"keep\"}");
        var store=new ConfigStore(ConfigPath);
        var config=store.Load();
        Assert.Equal(15,config["interval"]!.GetValue<int>());
        Assert.True(store.Save(config));
        Assert.Equal(15,store.Load()["interval"]!.GetValue<int>());
        if(existingFile)Assert.Equal("keep",store.Load()["user_sentinel"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(5)]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(60)]
    [InlineData(120)]
    [InlineData(300)]
    [InlineData(3600)]
    public void ExplicitUserIntervalSurvivesLoadingAndSaving(int seconds)
    {
        File.WriteAllText(ConfigPath,new JsonObject{["interval"]=seconds,["user_sentinel"]="keep"}.ToJsonString());
        var store=new ConfigStore(ConfigPath);var config=store.Load();
        Assert.Equal(seconds,config["interval"]!.GetValue<int>());
        Assert.True(store.Save(config));
        Assert.Equal(seconds,store.Load()["interval"]!.GetValue<int>());
        Assert.Equal("keep",store.Load()["user_sentinel"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("de")]
    [InlineData("ja")]
    [InlineData("kk")]
    [InlineData("pl")]
    [InlineData("pt")]
    [InlineData("ru")]
    [InlineData("uk")]
    [InlineData("zh-CN")]
    [InlineData("zh-TW")]
    public void FifteenAndThirtyRemainOrderedAndLocalizedInEverySettingsCatalog(string language)
    {
        var loc=new Localizer();
        Assert.Equal(12,loc.Languages.Count);
        var choices=SettingsParityCatalog.Intervals(loc,language,15);
        Assert.Equal(new[]{15,30,60,120,300},choices.Select(c=>(int)c.Value!));
        for(int index=0;index<2;index++)
        {
            string key="interval."+index;
            Assert.Equal(loc.Languages[language].Messages[key]!.GetValue<string>(),choices[index].Label);
            Assert.False(string.IsNullOrWhiteSpace(choices[index].Label));
            Assert.NotEqual(key,choices[index].Label);
        }
    }

    [Fact]
    public void FallbackPreferencesSelectFifteenWhenIntervalIsMissing()
    {
        var menu=TrayPreferencesFallback.Build(new Localizer(),"en",new JsonObject(),[],[],false,
            new((_,_)=>{},(_,_)=>{},_=>{},()=>{}));
        var choice=menu.Single(row=>row.Id=="fallback:interval").Children.Single(row=>row.IsChecked);
        Assert.Equal("fallback:interval:15",choice.Id);
    }

    private sealed class Clock : TimeProvider
    {
        public long Seconds=100;
        public override long TimestampFrequency=>1;
        public override long GetTimestamp()=>Seconds;
    }
    private sealed class Provider(string name,bool fail=false) : IDeviceProvider
    {
        public int Calls;
        public string Name=>name;
        public IReadOnlyList<string> Diagnostics=>[];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken=default)
        {
            Calls++;
            if(fail)throw new IOException("Test-only receiver failure");
            return Task.FromResult<IReadOnlyList<DeviceStatus>>([new(name,name,75)]);
        }
    }

    [Fact]
    public async Task DefaultFifteenDoesNotOverrideExplicitIntervalsOrFailureBackoff()
    {
        var clock=new Clock();var normal=new Provider("normal");var explicitInterval=new Provider("explicit");var failed=new Provider("failed",true);
        using var polling=new PollingCoordinator([new(normal),new(explicitInterval,TimeSpan.FromSeconds(60)),new(failed)],clock);
        await polling.PollOnceAsync();
        clock.Seconds=104;await polling.PollOnceAsync();
        Assert.Equal(1,normal.Calls);Assert.Equal(1,explicitInterval.Calls);Assert.Equal(1,failed.Calls);
        clock.Seconds=105;await polling.PollOnceAsync();Assert.Equal(2,failed.Calls);
        clock.Seconds=114;await polling.PollOnceAsync();Assert.Equal(1,normal.Calls);Assert.Equal(2,failed.Calls);
        clock.Seconds=115;await polling.PollOnceAsync();Assert.Equal(2,normal.Calls);Assert.Equal(1,explicitInterval.Calls);Assert.Equal(3,failed.Calls);
        clock.Seconds=159;await polling.PollOnceAsync();Assert.Equal(1,explicitInterval.Calls);Assert.Equal(3,failed.Calls);
        clock.Seconds=160;await polling.PollOnceAsync();Assert.Equal(2,explicitInterval.Calls);
        clock.Seconds=174;await polling.PollOnceAsync();Assert.Equal(3,failed.Calls);
        clock.Seconds=175;await polling.PollOnceAsync();Assert.Equal(4,failed.Calls);
    }
}
