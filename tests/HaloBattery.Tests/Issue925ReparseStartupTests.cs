using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

/// <summary>#925: a copy started through a junction (Scoop's apps\halobattery\current) or with its temp
/// staging folder behind one must still start without admin: the updater only refuses automatic installs.</summary>
public sealed class Issue925ReparseStartupTests : IDisposable
{
    private readonly string root=Path.Combine(Environment.GetEnvironmentVariable("HALOBATTERY_TEST_ROOT")??Path.GetTempPath(),"halo-925-"+Guid.NewGuid().ToString("N"));
    private readonly List<string> links=new();
    public Issue925ReparseStartupTests()=>Directory.CreateDirectory(root);
    public void Dispose()
    {
        // The junction only, never its target; a test may have replaced it with a plain folder already.
        foreach(string link in links)if(Directory.Exists(link)&&(File.GetAttributes(link)&FileAttributes.ReparsePoint)!=0)Directory.Delete(link,false);
        if(Directory.Exists(root))Directory.Delete(root,true);
    }

    private string App(string name)
    {
        string app=Path.Combine(root,name);Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app,"HaloBattery.exe"),"fixture");return app;
    }
    private async Task<string> JunctionAsync(string link,string target)
    {
        var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"cmd.exe"))
        {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string argument in new[]{"/d","/c","mklink","/J",link,target})start.ArgumentList.Add(argument);
        using var command=Process.Start(start)!;
        string output=await command.StandardOutput.ReadToEndAsync(),error=await command.StandardError.ReadToEndAsync();
        await command.WaitForExitAsync();
        Assert.True(command.ExitCode==0,output+error);links.Add(link);
        Assert.True((File.GetAttributes(link)&FileAttributes.ReparsePoint)!=0);return link;
    }
    private UpdateRuntimeContext Context(string app,string? stage=null)=>
        new("2.1.1","stable",app,Path.Combine(app,"HaloBattery.exe"),Path.Combine(root,"profile"),stage??Path.Combine(root,"temp","HaloBattery-update"));
    private static WindowsUpdateInstaller Installer(UpdateRuntimeContext context)=>
        new(null,new FakeInstalledVersionRegistry(""),()=>context.ExecutablePath,new UpdateProcessSecurity(false,_=>true));

    [Fact]
    public void ThePlainFolderIsAllowedSoTheJunctionCasesBelowFailOnlyOnTheJunction()
    {
        var context=Context(App("plain"));
        var eligibility=Installer(context).GetEligibility(context);
        Assert.True(eligibility.Allowed,eligibility.Reason);
    }

    [Fact]
    public async Task AScoopStyleCurrentJunctionRefusesAutomaticInstallInsteadOfThrowing()
    {
        string target=App("1.0");string current=await JunctionAsync(Path.Combine(root,"current"),target);
        var context=Context(current);
        var eligibility=Installer(context).GetEligibility(context);
        Assert.False(eligibility.Allowed);Assert.Equal("Update path traverses a reparse point.",eligibility.Reason);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target,".halobattery-write-*")); // refused before the write probe
    }

    [Fact]
    public async Task AStagingFolderBehindAJunctionRefusesAutomaticInstallInsteadOfThrowing()
    {
        string real=Path.Combine(root,"real-temp");Directory.CreateDirectory(real);
        string temp=await JunctionAsync(Path.Combine(root,"temp"),real);
        var context=Context(App("plain"),Path.Combine(temp,"HaloBattery-update"));
        var eligibility=Installer(context).GetEligibility(context);
        Assert.False(eligibility.Allowed);Assert.Equal("Update path traverses a reparse point.",eligibility.Reason);
    }

    [Fact]
    public async Task TheUpdateServiceStillStartsFromAJunctionWithInstallsOff()
    {
        string current=await JunctionAsync(Path.Combine(root,"current"),App("1.0"));
        var context=Context(current);
        var callbacks=new UpdateServiceCallbacks{CommitAsync=(_,_)=>Task.FromResult(true),OpenRelease=_=>{},RequestExit=()=>{}};
        using var service=new ApplicationUpdateService(new UpdateProcessSecurity(false,_=>true),context,callbacks,new(false,false),null,Installer(context));
        Assert.False(service.Snapshot.InstallOk);Assert.Equal("Update path traverses a reparse point.",service.Snapshot.InstallReason);
    }

    // ---- Review follow-up (PR #949, inline 5065466915): the junction refusal with automatic installs on. ----
    // Eligibility comes from the real WindowsUpdateInstaller on real junctions; only the runner launch is faked.
    private sealed class RealEligibility(WindowsUpdateInstaller real) : IUpdateInstaller
    {
        public int Launches;
        public UpdateInstallEligibility GetEligibility(UpdateRuntimeContext context)=>real.GetEligibility(context);
        public Task<bool> PrepareAndLaunchAsync(UpdateInstallRequest request,CancellationToken token){token.ThrowIfCancellationRequested();Launches++;return Task.FromResult(true);}
        public Task CleanupCompletedAsync(UpdateRuntimeContext context,CancellationToken token)=>Task.CompletedTask;
    }
    private sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(1_800_000_000); }
    private sealed class Owner
    {
        public readonly List<UpdateCommitIntent> Commits=[];public readonly List<UpdateNotice> Notices=[];public readonly List<Uri> Opened=[];
        public int Exits;public int ReadyCalls;public Action<int>? OnReady;public Action<UpdateCommitIntent>? OnCommit;
        public UpdateServiceCallbacks Callbacks=>new()
        {
            CommitAsync=(intent,_)=>{lock(Commits)Commits.Add(intent);OnCommit?.Invoke(intent);return Task.FromResult(true);},
            Notify=notice=>{lock(Notices)Notices.Add(notice);},OpenRelease=Opened.Add,RequestExit=()=>Exits++,
            AutomaticInstallReadyAsync=(admit,_)=>{int call=Interlocked.Increment(ref ReadyCalls);OnReady?.Invoke(call);return Task.FromResult(admit());}
        };
        public int Count(string kind){lock(Commits)return Commits.Count(c=>c.Kind==kind);}
        public JsonNode? Failure(){lock(Commits)return Commits.LastOrDefault(c=>c.Kind=="auto-failure")?.Changes[AutoUpdatePolicy.FailureKey];}
        public bool FailedNotice(){lock(Notices)return Notices.Any(n=>n.Kind=="notification.update_failed");}
    }
    private sealed class Handler : HttpMessageHandler
    {
        private readonly byte[] zip=Zip();public int Archives;public Action? OnArchive;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            HttpResponseMessage response;
            if(request.RequestUri!.AbsolutePath.EndsWith(".zip",StringComparison.Ordinal)){Interlocked.Increment(ref Archives);OnArchive?.Invoke();response=new(HttpStatusCode.OK){Content=new ByteArrayContent(zip)};}
            else response=new(HttpStatusCode.OK){Content=new StringContent(new JsonObject
            {
                ["tag_name"]="v2.2.0",["html_url"]="https://github.com/HeyOkay/HaloBattery/releases/tag/v2.2.0",["body"]="notes",["published_at"]="2026-12-28",
                ["assets"]=new JsonArray(new JsonObject{["name"]="HaloBattery-2.2.0.zip",["browser_download_url"]="https://example.test/release.zip",["size"]=zip.Length,
                    ["digest"]="sha256:"+Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant()})
            }.ToJsonString())};
            response.RequestMessage??=request;return Task.FromResult(response);
        }
        private static byte[] Zip()
        {
            using var buffer=new MemoryStream();
            using(var archive=new ZipArchive(buffer,ZipArchiveMode.Create,true)){var entry=archive.CreateEntry("HaloBattery/HaloBattery.exe");using var writer=new StreamWriter(entry.Open());writer.Write("MZfixture");}
            return buffer.ToArray();
        }
    }
    // update_check and update_auto both on, no saved auto-failure record.
    private static ApplicationUpdateService AutoService(UpdateRuntimeContext context,Owner owner,Handler http,RealEligibility installer)=>
        new(new UpdateProcessSecurity(false,_=>true),context,owner.Callbacks,new(true,true),new HttpClient(http),installer,new FixedClock()){AutomaticWaitInterval=TimeSpan.FromMilliseconds(5)};

    [Fact]
    public async Task AutoInstallOnAScoopJunctionSavesNoBlockAndAsksAgainAtTheNextCheck()
    {
        string current=await JunctionAsync(Path.Combine(root,"current"),App("1.0"));
        var context=Context(current);var owner=new Owner();var http=new Handler();var installer=new RealEligibility(Installer(context));
        using var service=AutoService(context,owner,http,installer);
        await service.CheckAsync(false);await service.AutomaticAttempt;
        Assert.Equal(1,owner.ReadyCalls); // the automatic attempt ran and reached eligibility
        Assert.False(service.Snapshot.InstallOk);Assert.Equal("Update path traverses a reparse point.",service.Snapshot.InstallReason);
        Assert.Equal("available",service.Snapshot.Status);Assert.Equal("2.2.0",service.Snapshot.Version);
        Assert.Equal(0,owner.Count("auto-failure"));Assert.Null(owner.Failure());
        Assert.Equal(0,http.Archives);Assert.Empty(owner.Opened);Assert.False(owner.FailedNotice());
        // The scheduler's 30 s pass does not start a new attempt for the same offer before the next check.
        service.StartAutomaticAttempt();await service.AutomaticAttempt;
        Assert.Equal(1,owner.ReadyCalls);
        // The next update check asks again; the Scoop junction is still there, so still refused and still nothing saved.
        await service.CheckAsync(false);await service.AutomaticAttempt;
        Assert.Equal(2,owner.ReadyCalls);
        Assert.Equal(0,owner.Count("auto-failure"));Assert.Equal(0,http.Archives);Assert.Equal(0,installer.Launches);Assert.Equal(0,owner.Exits);
    }

    [Fact]
    public async Task AutoInstallRunsAtTheNextCheckOnceTheStagingJunctionIsGone()
    {
        string real=Path.Combine(root,"real-temp");Directory.CreateDirectory(real);
        string temp=await JunctionAsync(Path.Combine(root,"temp"),real);
        var context=Context(App("plain"),Path.Combine(temp,"HaloBattery-update"));var owner=new Owner();var http=new Handler();var installer=new RealEligibility(Installer(context));
        using var service=AutoService(context,owner,http,installer);
        await service.CheckAsync(false);await service.AutomaticAttempt;
        Assert.Equal(1,owner.ReadyCalls);Assert.False(service.Snapshot.InstallOk);Assert.Equal(0,owner.Count("auto-failure"));
        Directory.Delete(temp,false);Directory.CreateDirectory(temp); // the junction is gone: a plain temp folder now
        service.StartAutomaticAttempt();await service.AutomaticAttempt;
        Assert.Equal(1,owner.ReadyCalls);Assert.Equal(0,installer.Launches); // a 30 s pass still waits for the check
        await service.CheckAsync(false);await service.AutomaticAttempt;
        Assert.Equal(1,http.Archives);Assert.Equal(1,installer.Launches);Assert.Equal(1,owner.Exits);
        Assert.Equal(1,owner.Count("install"));Assert.Equal(0,owner.Count("auto-failure"));Assert.False(owner.FailedNotice());
    }

    [Fact]
    public async Task AStagingJunctionThatAppearsWhileTheAttemptWaitsSavesNoBlockEither()
    {
        string real=Path.Combine(root,"real-temp");Directory.CreateDirectory(real);
        string temp=Path.Combine(root,"temp"); // absent at the first eligibility check
        var context=Context(App("plain"),Path.Combine(temp,"HaloBattery-update"));var http=new Handler();var installer=new RealEligibility(Installer(context));
        // Readiness call 1 is before the first eligibility check, call 2 is the wait before the second one.
        var owner=new Owner{OnReady=call=>{if(call==2)JunctionAsync(temp,real).GetAwaiter().GetResult();}};
        using var service=AutoService(context,owner,http,installer);
        await service.CheckAsync(false);await service.AutomaticAttempt;
        Assert.Equal(2,owner.ReadyCalls);Assert.True((File.GetAttributes(temp)&FileAttributes.ReparsePoint)!=0);
        Assert.False(service.Snapshot.InstallOk);Assert.Equal("Update path traverses a reparse point.",service.Snapshot.InstallReason);
        Assert.Equal("available",service.Snapshot.Status);Assert.Null(service.Snapshot.Progress);
        Assert.Equal(0,owner.Count("auto-failure"));Assert.Equal(0,http.Archives);Assert.False(owner.FailedNotice());
        service.StartAutomaticAttempt();await service.AutomaticAttempt;
        Assert.Equal(2,owner.ReadyCalls); // held until the next check, like a refusal at the first check
        Directory.Delete(temp,false);
        await service.CheckAsync(false);await service.AutomaticAttempt;
        Assert.Equal(1,http.Archives);Assert.Equal(1,installer.Launches);Assert.Equal(0,owner.Count("auto-failure"));
    }

    [Fact]
    public async Task AManualClickThatMeetsANewStagingJunctionStillFailsVisibly()
    {
        // The quiet Recheck return is for automatic attempts only: a click keeps reporting the refusal as before.
        string real=Path.Combine(root,"real-temp");Directory.CreateDirectory(real);
        string temp=Path.Combine(root,"temp");
        var context=Context(App("plain"),Path.Combine(temp,"HaloBattery-update"));var http=new Handler();var installer=new RealEligibility(Installer(context));
        // A saved block makes the click clear it first; the junction appears at that save, between the two eligibility checks.
        var owner=new Owner{OnCommit=intent=>{if(intent.Kind=="auto-failure-cleared")JunctionAsync(temp,real).GetAwaiter().GetResult();}};
        using var service=new ApplicationUpdateService(new UpdateProcessSecurity(false,_=>true),context,owner.Callbacks,
            new(true,false,HasAutoFailure:true,AutoFailure:AutoUpdatePolicy.CreateFailure("2.2.0",1,permanent:true)),new HttpClient(http),installer,new FixedClock());
        await service.CheckAsync(false);
        Assert.False(await service.StartUpdateAsync());
        Assert.True((File.GetAttributes(temp)&FileAttributes.ReparsePoint)!=0);
        Assert.Equal("failed",service.Snapshot.Status);Assert.Equal("Update path traverses a reparse point.",service.Snapshot.Message);
        Assert.True(owner.FailedNotice());Assert.Equal(0,http.Archives);Assert.Equal(0,installer.Launches);
    }

    [Fact]
    public async Task AStagingJunctionThatAppearsDuringTheDownloadLeavesTheAttemptAndTheUpdaterUsable()
    {
        // Same bug class in the attempt cleanup: the extract refuses the junction, and the cleanup in the finally
        // threw InvalidDataException past operation.Release(), so the click threw and every later check hung.
        string temp=Path.Combine(root,"temp"),moved=Path.Combine(root,"real-temp");
        var context=Context(App("plain"),Path.Combine(temp,"HaloBattery-update"));var owner=new Owner();var installer=new RealEligibility(Installer(context));
        var http=new Handler{OnArchive=()=>{Directory.Move(temp,moved);JunctionAsync(temp,moved).GetAwaiter().GetResult();}};
        using var service=new ApplicationUpdateService(new UpdateProcessSecurity(false,_=>true),context,owner.Callbacks,new(true,false),new HttpClient(http),installer,new FixedClock());
        await service.CheckAsync(false);
        Assert.False(await service.StartUpdateAsync().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True((File.GetAttributes(temp)&FileAttributes.ReparsePoint)!=0);
        Assert.Equal("failed",service.Snapshot.Status);Assert.Equal("Update path traverses a reparse point.",service.Snapshot.Message);
        Assert.Equal(1,http.Archives);Assert.Equal(0,installer.Launches);
        Assert.Single(Directory.EnumerateFiles(moved,"release.zip",SearchOption.AllDirectories)); // nothing deleted through the junction
        var next=await service.CheckAsync(false).WaitAsync(TimeSpan.FromSeconds(10)); // the updater is not stuck
        Assert.Equal("2.2.0",next.Version);Assert.Equal("available",next.Status);
    }

    [Fact]
    public async Task APendingRecoveryInAPlainFolderStillBlocksTheVersionWithAutoInstallOn()
    {
        // Control: refusals other than the junction keep the saved per-version block (#634), unchanged by #925.
        string app=App("plain");File.WriteAllText(Path.Combine(app,WindowsUpdateInstaller.JournalName),"{}");
        var context=Context(app);var owner=new Owner();var http=new Handler();var installer=new RealEligibility(Installer(context));
        using var service=AutoService(context,owner,http,installer);
        await service.CheckAsync(false);await service.AutomaticAttempt;
        Assert.Equal("Previous update cleanup or recovery is pending.",service.Snapshot.InstallReason);
        var failure=owner.Failure()!;
        Assert.True(failure["blocked"]!.GetValue<bool>());Assert.Equal("2.2.0",failure["version"]!.GetValue<string>());
        Assert.Equal(0,http.Archives);
    }

    [Fact]
    public async Task InstalledVersionSyncThroughAJunctionIsSkippedNotThrown()
    {
        string current=await JunctionAsync(Path.Combine(root,"current"),App("1.0"));
        var context=Context(current);var registry=new FakeInstalledVersionRegistry(current);
        Assert.False(InstalledUpdateVersion.TrySync(context,registry,context.ExecutablePath));
        Assert.Equal(0,registry.Opens);
    }
}
