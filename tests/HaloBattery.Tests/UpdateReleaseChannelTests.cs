using System.Net;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using HaloBattery.Core.Metadata;
using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

public sealed class UpdateReleaseChannelTests
{
    [Fact]
    public void RuntimeUpdaterUsesValidatedCompiledChannelInsteadOfAnUnconditionalPreview()
    {
        Assert.Contains(ApplicationVersion.Channel,new[]{"stable","pre-release"});
        string repo=ProviderContractTests.FindRepository();
        var targets=XDocument.Load(Path.Combine(repo,"Directory.Build.targets"));
        var defaultChannel=Assert.Single(targets.Descendants("HaloBatteryReleaseChannel"));
        Assert.Equal("pre-release",defaultChannel.Value);
        Assert.Equal("'$(HaloBatteryReleaseChannel)' == ''",defaultChannel.Attribute("Condition")?.Value);
        var validation=Assert.Single(targets.Descendants("Target"),target=>target.Attribute("Name")?.Value=="RequireHaloBatteryReleaseChannel");
        Assert.Contains("'$(HaloBatteryReleaseChannel)' != 'stable'",Assert.Single(validation.Elements("Error")).Attribute("Condition")?.Value);
        string runtime=File.ReadAllText(Path.Combine(repo,"src","HaloBattery.Tray","Shell","TrayApplication.SettingsParity.cs"));
        Assert.Contains("new UpdateRuntimeContext(ApplicationVersion.Current, ApplicationVersion.Channel,",runtime);
        Assert.DoesNotContain("new UpdateRuntimeContext(ApplicationVersion.Current, \"pre-release\",",runtime);
    }

    [Fact]
    public async Task StableSameVersionNeverDownloadsOrReinstallsEvenWhenAutomaticUpdatesAreEnabled()
    {
        var handler=new LatestSameVersion();
        using var http=new HttpClient(handler);
        var installer=new Installer();
        int exits=0,opened=0,commits=0;
        var context=new UpdateRuntimeContext("2.0.0","stable","D:/unused-app","D:/unused-app/HaloBattery.exe","D:/unused-profile","D:/unused-stage");
        using var service=new ApplicationUpdateService(new UpdateProcessSecurity(false,_=>true),context,new()
        {
            CommitAsync=(_,_)=>{commits++;return Task.FromResult(true);},
            OpenRelease=_=>opened++,RequestExit=()=>exits++
        },new(CheckEnabled:true,AutoInstallEnabled:true),http,installer);
        var result=await service.CheckAsync();
        Assert.Equal("current",result.Status);
        Assert.Empty(result.Version);
        Assert.Null(result.Release);
        Assert.Equal(1,handler.Requests);
        Assert.Equal(1,commits);
        Assert.Equal(0,installer.Launches);
        Assert.Equal(0,exits);
        Assert.Equal(0,opened);
    }

    private sealed class LatestSameVersion : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Requests++;
            Assert.Equal(UpdatePackageClient.LatestApi,request.RequestUri!.AbsoluteUri);
            var release=new JsonObject
            {
                ["tag_name"]="v2.0.0",["html_url"]="https://example.test/releases/v2.0.0",
                ["assets"]=new JsonArray(new JsonObject{["name"]="HaloBattery-2.0.0.zip",["browser_download_url"]="https://example.test/app.zip",["size"]=0,["digest"]="sha256:"+new string('a',64)})
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,Content=new StringContent(release.ToJsonString())});
        }
    }
    private sealed class Installer : IUpdateInstaller
    {
        public int Launches;
        public UpdateInstallEligibility GetEligibility(UpdateRuntimeContext context)=>new(true,"");
        public Task<bool> PrepareAndLaunchAsync(UpdateInstallRequest request,CancellationToken token){Launches++;return Task.FromResult(true);}
        public Task CleanupCompletedAsync(UpdateRuntimeContext context,CancellationToken token)=>Task.CompletedTask;
    }
}
