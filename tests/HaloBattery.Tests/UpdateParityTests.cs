using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Config;
using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

public sealed class UpdateParityTests : IDisposable
{
    // Model the token/signature explicitly; hosted Windows runners may be elevated.
    private static readonly UpdateProcessSecurity TestSecurity=new(false,_=>true);
    private static WindowsUpdateInstaller TestInstaller(Func<UpdateCleanupResult,CancellationToken,Task<bool>>? commit=null,
        IInstalledVersionRegistry? registry=null,Func<string?>? executable=null,Func<int,long,bool?>? helperAlive=null)=>
        new(commit,registry??new FakeInstalledVersionRegistry(""),executable??(()=>null),TestSecurity,helperAlive);
    private readonly string root=Path.Combine(Environment.GetEnvironmentVariable("HALOBATTERY_TEST_ROOT")??Path.GetTempPath(),"halo-update-parity-"+Guid.NewGuid().ToString("N"));
    public UpdateParityTests()=>Directory.CreateDirectory(root);
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
    private UpdateRuntimeContext Context(string channel="stable")=>new("2.0.0",channel,Path.Combine(root,"app"),Path.Combine(root,"app","HaloBattery.exe"),Path.Combine(root,"profile"),Path.Combine(root,"stage"));
    private static byte[] Zip(params (string Name,string Text)[] rows)
    {
        using var buffer=new MemoryStream();using(var archive=new ZipArchive(buffer,ZipArchiveMode.Create,true))foreach(var (name,text)in rows){var entry=archive.CreateEntry(name);using var writer=new StreamWriter(entry.Open());writer.Write(text);}return buffer.ToArray();
    }
    private static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static string Release(byte[] archive,string version="2.1.0",string? digest=null)=>new JsonObject
    {
        ["tag_name"]="v"+version,["html_url"]="https://github.com/HeyOkay/HaloBattery/releases/tag/v"+version,["body"]="### Changed\n- Current release",["published_at"]="2026-12-06",
        ["assets"]=new JsonArray(new JsonObject{["name"]="HaloBattery-"+version+".zip",["browser_download_url"]="https://example.test/release.zip",["size"]=archive.Length,["digest"]="sha256:"+(digest??Digest(archive))})
    }.ToJsonString();
    private sealed class Handler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send):HttpMessageHandler
    {
        public int Requests;protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){Requests++;return send(request,token);}
    }
    private static HttpResponseMessage Reply(byte[] data)=>new(HttpStatusCode.OK){Content=new ByteArrayContent(data)};
    private sealed class FakeInstaller : IUpdateInstaller
    {
        public bool Allowed=true;public bool Launched=true;public int Launches;public int Cleanups;public Action<UpdateInstallRequest>? OnLaunch;
        public UpdateInstallEligibility GetEligibility(UpdateRuntimeContext context)=>new(Allowed,Allowed?"":"test read-only install");
        public Task<bool> PrepareAndLaunchAsync(UpdateInstallRequest request,CancellationToken token){token.ThrowIfCancellationRequested();Launches++;OnLaunch?.Invoke(request);return Task.FromResult(Launched);}
        public Task CleanupCompletedAsync(UpdateRuntimeContext context,CancellationToken token){Cleanups++;return Task.CompletedTask;}
    }
    private sealed class Owner
    {
        public List<UpdateCommitIntent> Commits=[];public List<UpdateNotice> Notices=[];public List<Uri> Opened=[];public int Exits;public string? RejectKind;
        public UpdateServiceCallbacks Callbacks=>new(){CommitAsync=(intent,token)=>{token.ThrowIfCancellationRequested();Commits.Add(intent);return Task.FromResult(intent.Kind!=RejectKind);},Notify=Notices.Add,OpenRelease=Opened.Add,RequestExit=()=>Exits++};
    }
    private static (HttpClient Client,Handler Handler) Http(byte[] archive,string? json=null)
    {
        var handler=new Handler((request,_)=>Task.FromResult(Reply(request.RequestUri!.AbsolutePath.EndsWith(".zip",StringComparison.Ordinal)?archive:Encoding.UTF8.GetBytes(json??Release(archive)))));return(new HttpClient(handler),handler);
    }
    [Theory]
    [InlineData("1.18.0","stable",false)]
    [InlineData("2.0.0","stable",false)]
    [InlineData("2.0.0","pre-release",true)]
    [InlineData("1.18.0","pre-release",false)]
    [InlineData("v2.0.1","stable",true)]
    [InlineData("2.0","stable",false)]
    [InlineData("2.1.0-beta.1","stable",false)]
    [InlineData("9999999999999999.1","stable",false)]
    public void ReleaseComparisonNeverDowngradesAndHandlesStableReplacingPreview(string offered,string channel,bool available)=>Assert.Equal(available,UpdateVersionPolicy.IsAvailable(offered,"2.0.0",channel));
    [Fact]
    public void AutoInstallIsTypedExplicitOptInAndRoundTrips()
    {
        Assert.False(new UpdatePreferences().AutoInstallEnabled);
        // Python #631 key name "update_auto" (halo_battery.pyw DEFAULTS), default off, typed boolean.
        var defaults=ConfigStore.CreateDefaults();Assert.False(defaults["update_auto"]!.GetValue<bool>());Assert.False(defaults.ContainsKey("auto_install_updates"));
        Assert.True(ConfigStore.IsValidSetting("update_auto",JsonValue.Create(true)));Assert.False(ConfigStore.IsValidSetting("update_auto",JsonValue.Create("true")));Assert.False(ConfigStore.IsValidSetting("update_auto",JsonValue.Create(1)));
        string path=Path.Combine(root,"config.json");var store=new ConfigStore(path);Assert.True(store.Save(defaults));Assert.False(store.Load()["update_auto"]!.GetValue<bool>());
        defaults["update_auto"]=true;Assert.True(store.Save(defaults));Assert.True(store.Load()["update_auto"]!.GetValue<bool>());
    }
    [Theory]
    [InlineData("{\"auto_install_updates\":true}",true)]
    [InlineData("{\"auto_install_updates\":false}",false)]
    [InlineData("{\"auto_install_updates\":\"true\"}",false)]
    [InlineData("{\"auto_install_updates\":true,\"update_auto\":false}",false)]
    public void UnreleasedCSharpOptInKeyMigratesToThePythonName(string json,bool enabled)
    {
        string path=Path.Combine(root,"config.json");File.WriteAllText(path,json);
        var loaded=new ConfigStore(path).Load();
        Assert.Equal(enabled,loaded["update_auto"]!.GetValue<bool>());Assert.False(loaded.ContainsKey("auto_install_updates"));
    }
    [Fact]
    public async Task CurrentGitHub118DoesNotOfferOrInstallOver20()
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip,Release(zip,"1.18.0"));using var client=http.Client;var owner=new Owner();var installer=new FakeInstaller();
        using var service=new ApplicationUpdateService(TestSecurity,Context(),owner.Callbacks,new(false,true),client,installer);
        var state=await service.CheckAsync();Assert.Equal("current",state.Status);Assert.Empty(state.Version);Assert.Null(state.Release);Assert.Equal(0,installer.Launches);Assert.Equal(0,owner.Exits);Assert.Contains(owner.Notices,n=>n.Kind=="notification.update_current");
    }
    [Fact]
    public async Task DefaultManualCheckPersistsOfferWithoutStartingInstaller()
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip);using var client=http.Client;var owner=new Owner();var installer=new FakeInstaller();
        using var service=new ApplicationUpdateService(TestSecurity,Context(),owner.Callbacks,new(false,false),client,installer);
        var changed=new List<string>();service.SnapshotChanged+=s=>changed.Add(s.Status);var state=await service.CheckAsync();
        Assert.Equal("2.1.0",state.Version);Assert.Equal("available",state.Status);Assert.Equal(new[]{"checking","available"},changed);Assert.Equal(1,http.Handler.Requests);Assert.Equal(0,installer.Launches);Assert.Equal(0,owner.Exits);
        var saved=Assert.Single(owner.Commits);Assert.Equal("check",saved.Kind);Assert.Equal(UpdatePackageClient.Repository,saved.Changes["update_repo"]!.GetValue<string>());Assert.True(saved.Changes["update_last"]!.GetValue<double>()>0);Assert.Equal("2.1.0",saved.Changes["update_notified"]!.GetValue<string>());
    }
    [Fact]
    public async Task ExplicitAutoOptInSavesIntentBeforeLaunchAndExitAfterAcknowledgement()
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"),("HaloBattery/hidapi.dll","library"));var http=Http(zip);using var client=http.Client;var owner=new Owner();var installer=new FakeInstaller();
        installer.OnLaunch=request=>{Assert.Equal(0,owner.Exits);Assert.Contains(owner.Commits,c=>c.Kind=="install");Assert.True(File.Exists(Path.Combine(request.PayloadDirectory,"HaloBattery.exe")));};
        using var service=new ApplicationUpdateService(new UpdateProcessSecurity(false,_=>true),Context(),owner.Callbacks,new(true,true),client,installer);
        await service.CheckAsync();await service.AutomaticAttempt;var state=service.Snapshot;Assert.Equal("installing",state.Status);Assert.Equal(100,state.Progress);Assert.Equal(1,installer.Launches);Assert.Equal(1,owner.Exits);
        var intent=Assert.Single(owner.Commits,c=>c.Kind=="install");Assert.Equal("2.0.0",intent.Changes["update_from"]!.GetValue<string>());Assert.Equal("2.1.0",intent.Changes["update_target"]!.GetValue<string>());Assert.Equal("2.1.0",intent.Changes["whats_new_notes"]!["version"]!.GetValue<string>());
    }
    [Fact]
    public async Task UnsignedBuildStillRequiresAnExplicitManualInstallAfterOptIn()
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip);using var client=http.Client;var owner=new Owner();var installer=new FakeInstaller();
        using var service=new ApplicationUpdateService(new UpdateProcessSecurity(false,_=>false),Context(),owner.Callbacks,new(true,true),client,installer);
        await service.CheckAsync();await service.AutomaticAttempt.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("available-unsigned",service.Snapshot.Status);Assert.Equal(1,http.Handler.Requests);Assert.Equal(0,installer.Launches);Assert.Equal(0,owner.Exits);
        Assert.DoesNotContain(owner.Commits,c=>c.Kind=="install");Assert.False(Directory.Exists(Context().StagingDirectory));
        Assert.True(await service.StartUpdateAsync());Assert.Equal(1,installer.Launches);Assert.Equal(1,owner.Exits);
    }
    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public async Task UnsignedBuildCannotAutoDownloadWithSavedOrNewOptIn(bool manualCheck,bool configureOptIn)
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip);using var client=http.Client;var owner=new Owner();var installer=new FakeInstaller();
        using var service=new ApplicationUpdateService(new UpdateProcessSecurity(false,_=>false),Context(),owner.Callbacks,new(true,!configureOptIn),client,installer);
        if(configureOptIn)service.Configure(true,true);
        await service.CheckAsync(manualCheck);await service.AutomaticAttempt.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("available-unsigned",service.Snapshot.Status);Assert.Equal(1,http.Handler.Requests);Assert.Equal(0,installer.Launches);Assert.Equal(0,owner.Exits);
        Assert.DoesNotContain(owner.Commits,c=>c.Kind is "install" or "auto-failure");Assert.Empty(owner.Opened);Assert.False(Directory.Exists(Context().StagingDirectory));
    }
    [Fact]
    public async Task SignedBuildCannotAutomaticallyInstallUnsignedPayloadOrKeepRedownloadingIt()
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip);using var client=http.Client;var owner=new Owner();var installer=new FakeInstaller();var context=Context();
        using var service=new ApplicationUpdateService(new UpdateProcessSecurity(false,path=>path==context.ExecutablePath),context,owner.Callbacks,new(true,true),client,installer);
        await service.CheckAsync();await service.AutomaticAttempt.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("available-unsigned",service.Snapshot.Status);Assert.Null(service.Snapshot.Progress);Assert.False(service.HandoffActive);
        Assert.Equal(2,http.Handler.Requests);Assert.Equal(0,installer.Launches);Assert.Equal(0,owner.Exits);Assert.Empty(owner.Opened);Assert.DoesNotContain(owner.Commits,c=>c.Kind=="install");
        Assert.True(Assert.Single(owner.Commits,c=>c.Kind=="auto-failure").Changes[AutoUpdatePolicy.FailureKey]!["blocked"]!.GetValue<bool>());
        Assert.Empty(Directory.EnumerateFiles(context.StagingDirectory,"*",SearchOption.AllDirectories));
        await service.CheckAsync();await service.AutomaticAttempt.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3,http.Handler.Requests);Assert.Equal(0,installer.Launches);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ElevatedProcessCannotCheckScheduleDownloadInstallOrRestoreCachedOffer(bool autoOptIn)
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip);using var client=http.Client;var owner=new Owner();var installer=new FakeInstaller();
        var prefs=new UpdatePreferences(true,autoOptIn,0,"2.1.0","https://example.test/release",UpdatePackageClient.Repository);
        using var service=new ApplicationUpdateService(new UpdateProcessSecurity(true,_=>throw new InvalidOperationException("Signature inspection must not run while elevated.")),Context(),owner.Callbacks,prefs,client,installer);
        service.StartScheduler();service.Configure(false,false);service.Configure(true,true);
        Assert.Equal("blocked-elevated",(await service.CheckAsync()).Status);Assert.Equal("blocked-elevated",(await service.CheckAsync(false)).Status);
        Assert.False(await service.StartUpdateAsync());Assert.Empty(service.Snapshot.Version);Assert.Null(service.Snapshot.Release);Assert.False(service.Snapshot.InstallOk);Assert.False(service.HandoffActive);
        Assert.Equal(0,http.Handler.Requests);Assert.Equal(0,installer.Cleanups);Assert.Equal(0,installer.Launches);Assert.Equal(0,owner.Exits);Assert.Empty(owner.Commits);Assert.Empty(owner.Opened);
        Assert.Equal(2,owner.Notices.Count);Assert.All(owner.Notices,n=>Assert.Equal("notification.update_blocked_elevated",n.Kind));Assert.False(Directory.Exists(Context().StagingDirectory));
    }
    [Fact]
    public async Task ElevatedInstallerRefusesDirectLaunchAndRetainsVerifiedRecoveryInputs()
    {
        var fixture=RecoveryFixture("installed");var registry=new FakeInstalledVersionRegistry(fixture.Context.ApplicationDirectory);int commits=0;
        var installer=new WindowsUpdateInstaller((_,_)=>{commits++;return Task.FromResult(true);},registry,()=>fixture.Context.ExecutablePath,new UpdateProcessSecurity(true,_=>true));
        var preserved=new[]{fixture.Journal,fixture.Backup,fixture.Staged,fixture.Target}.ToDictionary(path=>path,File.ReadAllBytes);
        var eligibility=installer.GetEligibility(fixture.Context);Assert.False(eligibility.Allowed);Assert.Equal("notification.update_blocked_elevated",eligibility.Reason);
        var release=new UpdateReleaseInfo("2.1.0",new Uri(UpdatePackageClient.ReleasesUrl),"","",null,0,"","",null);
        await Assert.ThrowsAsync<IOException>(()=>installer.PrepareAndLaunchAsync(new(fixture.Context,release,Path.GetDirectoryName(fixture.Staged)!),CancellationToken.None));
        await installer.CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        foreach(var (path,bytes)in preserved)Assert.Equal(bytes,File.ReadAllBytes(path));
        Assert.Equal(0,commits);Assert.Equal(0,registry.Opens);
    }
    [Fact]
    public void MissingAndUnsignedExecutablesFailOfflineSignaturePolicy()
    {
        string unsigned=Path.Combine(root,"unsigned.exe");File.WriteAllText(unsigned,"MZunsigned fixture");
        Assert.False(UpdateProcessSecurity.HasTrustedSignature(unsigned));Assert.False(UpdateProcessSecurity.HasTrustedSignature(Path.Combine(root,"missing.exe")));
    }
    [Fact]
    public void GuardMessagesAreLocalizedAndUsedBySettingsInEverySupportedLocale()
    {
        var localizer=new HaloBattery.Core.Localization.Localizer();Assert.Equal(12,localizer.Languages.Count);
        foreach(string language in localizer.Languages.Keys)
        {
            foreach(var (status,key)in new[]{("blocked-elevated","notification.update_blocked_elevated"),("available-unsigned","notification.update_auto_unsigned")})
            {
                string text=localizer.Translate(key,language);Assert.False(string.IsNullOrWhiteSpace(text));Assert.DoesNotContain("{",text);
                Assert.Equal(text,HaloBattery.Settings.SettingsUpdatePresentation.Message(localizer,language,status,"2.0.0","2.1.0",""));
                if(language!="en")Assert.NotEqual(localizer.Translate(key,"en"),text);
            }
        }
    }
    [Fact]
    public async Task DurableIntentFailurePreventsRunnerAndExit()
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip);using var client=http.Client;var owner=new Owner{RejectKind="install"};var installer=new FakeInstaller();using var service=new ApplicationUpdateService(TestSecurity,Context(),owner.Callbacks,http:client,installer:installer);
        // Python #631: the failure is reported in-app, never by opening the release page; #634: a local
        // save failure after the verified download blocks automatic retries of this target.
        await service.CheckAsync();Assert.False(await service.StartUpdateAsync());Assert.Equal(0,installer.Launches);Assert.Equal(0,owner.Exits);Assert.Equal("failed",service.Snapshot.Status);Assert.Contains(owner.Notices,n=>n.Kind=="notification.update_failed");Assert.Empty(owner.Opened);
        var failure=Assert.Single(owner.Commits,c=>c.Kind=="auto-failure").Changes[AutoUpdatePolicy.FailureKey]!;Assert.True(failure["blocked"]!.GetValue<bool>());Assert.Equal("2.1.0",failure["version"]!.GetValue<string>());
    }
    [Fact]
    public async Task RunnerFailureClearsPendingIntentAndNeverRequestsExit()
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip);using var client=http.Client;var owner=new Owner();var installer=new FakeInstaller{Launched=false};using var service=new ApplicationUpdateService(TestSecurity,Context(),owner.Callbacks,http:client,installer:installer);
        await service.CheckAsync();Assert.False(await service.StartUpdateAsync());Assert.Equal(1,installer.Launches);Assert.Equal(0,owner.Exits);Assert.Contains(owner.Commits,c=>c.Kind=="install-failed"&&c.RemoveKeys.Contains("update_target"));Assert.False(Directory.Exists(Path.Combine(root,"stage"))&&Directory.EnumerateFiles(Path.Combine(root,"stage"),"*",SearchOption.AllDirectories).Any());
    }
    [Fact]
    public async Task IneligibleInstallOpensReleaseWithoutDownloading()
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip);using var client=http.Client;var owner=new Owner();var installer=new FakeInstaller{Allowed=false};using var service=new ApplicationUpdateService(TestSecurity,Context(),owner.Callbacks,http:client,installer:installer);
        Assert.False(await service.StartUpdateAsync());Assert.Equal(0,http.Handler.Requests);Assert.Equal(new Uri(UpdatePackageClient.ReleasesUrl),Assert.Single(owner.Opened));Assert.Equal(0,owner.Exits);
    }
    [Fact]
    public async Task CorruptArchiveCannotProduceInstallIntentOrExecute()
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip,Release(zip,digest:new string('a',64)));using var client=http.Client;var owner=new Owner();var installer=new FakeInstaller();using var service=new ApplicationUpdateService(TestSecurity,Context(),owner.Callbacks,http:client,installer:installer);
        await service.CheckAsync();Assert.False(await service.StartUpdateAsync());Assert.Equal(0,installer.Launches);Assert.DoesNotContain(owner.Commits,c=>c.Kind=="install");Assert.Equal(0,owner.Exits);
    }
    [Fact]
    public async Task CheckFailureRetainsCachedOfferAndSchedulesThreeHourRetry()
    {
        using var http=new HttpClient(new Handler((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));var owner=new Owner();var installer=new FakeInstaller();
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();using var service=new ApplicationUpdateService(TestSecurity,Context(),owner.Callbacks,new(true,false,0,"2.1.0","https://example.test/release",UpdatePackageClient.Repository),http,installer);
        var state=await service.CheckAsync();Assert.Equal("error",state.Status);Assert.Equal("2.1.0",state.Version);var retry=Assert.Single(owner.Commits).Changes["update_last"]!.GetValue<double>();Assert.InRange(retry,now-21*3600-2,now-21*3600+10);Assert.Contains(owner.Notices,n=>n.Kind=="notification.update_check_failed");
    }
    [Fact]
    public void CacheFromOtherRepositoryAndDisabledChecksDoNotRestoreOffer()
    {
        var owner=new Owner();var installer=new FakeInstaller();using var http=new HttpClient(new Handler((_,_)=>throw new InvalidOperationException("No network expected")));
        using var wrong=new ApplicationUpdateService(TestSecurity,Context(),owner.Callbacks,new(true,false,0,"9.0.0","https://example.test/release","Other/Repository"),http,installer);Assert.Empty(wrong.Snapshot.Version);
        using var off=new ApplicationUpdateService(TestSecurity,Context(),owner.Callbacks,new(false,false,0,"9.0.0","https://example.test/release",UpdatePackageClient.Repository),http,installer);Assert.Empty(off.Snapshot.Version);
    }
    [Theory]
    [InlineData("../outside.dll")]
    [InlineData("/absolute.dll")]
    [InlineData("C:/evil.dll")]
    [InlineData("file.dll:stream")]
    [InlineData("Config.json")]
    [InlineData("iconify/selected.png")]
    [InlineData(".git/objects/unsafe")]
    [InlineData("_internal/python.dll")]
    [InlineData("dir/NUL.txt")]
    [InlineData("dir./evil.dll")]
    public void ArchiveRejectsTraversalProtectedSourceProfileAndWindowsAliasPaths(string malicious)
    {
        byte[] zip=Zip(("HaloBattery.exe","MZfixture"),(malicious,"untrusted"));string path=Path.Combine(root,"bad.zip");File.WriteAllBytes(path,zip);Assert.Throws<InvalidDataException>(()=>UpdatePackageClient.ExtractArchive(path,Path.Combine(root,"new")));Assert.False(Directory.Exists(Path.Combine(root,"new")));
    }
    [Fact]
    public void ArchiveRejectsCaseAliasesAndSymbolicLinksBeforeWriting()
    {
        string path=Path.Combine(root,"bad.zip");File.WriteAllBytes(path,Zip(("HaloBattery.exe","MZ"),("HID.dll","first"),("hid.dll","alias")));Assert.Throws<InvalidDataException>(()=>UpdatePackageClient.ExtractArchive(path,Path.Combine(root,"case")));
        using(var stream=File.Create(path))using(var zip=new ZipArchive(stream,ZipArchiveMode.Create)){var exe=zip.CreateEntry("HaloBattery.exe");using(var output=new StreamWriter(exe.Open()))output.Write("MZ");var link=zip.CreateEntry("alias.dll");link.ExternalAttributes=unchecked((int)0xA0000000);}
        Assert.Throws<InvalidDataException>(()=>UpdatePackageClient.ExtractArchive(path,Path.Combine(root,"link")));
    }
    [Fact]
    public async Task PackageDownloadUsesExactChecksumManifestAndValidatesExtraction()
    {
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"),("HaloBattery/UIAssets/font.ttf","font"));string sum=Digest(zip);using var http=new HttpClient(new Handler((request,_)=>Task.FromResult(Reply(request.RequestUri!.AbsolutePath.EndsWith("SHA256SUMS.txt",StringComparison.Ordinal)?Encoding.ASCII.GetBytes(sum+" *HaloBattery-2.1.0.zip\n"):zip))));
        using var client=new UpdatePackageClient("2.0.0",http);var release=new UpdateReleaseInfo("2.1.0",new("https://example.test/release"),"","",new("https://example.test/app.zip"),zip.Length,"HaloBattery-2.1.0.zip","",new("https://example.test/SHA256SUMS.txt"));var progress=new List<int>();
        string payload=await client.DownloadAndExtractAsync(release,Path.Combine(root,"attempt-test"),progress.Add,CancellationToken.None);Assert.Equal("MZfixture",File.ReadAllText(Path.Combine(payload,"HaloBattery.exe")));Assert.Equal(100,progress[^1]);Assert.Equal("font",File.ReadAllText(Path.Combine(payload,"UIAssets","font.ttf")));
    }
    [Fact]
    public void MissingMalformedOrAmbiguousChecksumCannotAuthorizeArchive()
    {
        string hash=new('a',64);Assert.Throws<InvalidDataException>(()=>UpdatePackageClient.ParseChecksumManifest(hash+" *other.zip","wanted.zip"));Assert.Throws<InvalidDataException>(()=>UpdatePackageClient.ParseChecksumManifest(hash+" *wanted.zip\n"+hash+" *wanted.zip","wanted.zip"));Assert.Throws<InvalidDataException>(()=>UpdatePackageClient.ParseChecksumManifest("malformed","wanted.zip"));
    }
    [Fact]
    public async Task HttpsDowngradeRedirectIsRefusedBeforeFollowing()
    {
        var handler=new Handler((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect){Headers={Location=new Uri("http://example.test/unsafe")}}));using var http=new HttpClient(handler);using var client=new UpdatePackageClient("2.0.0",http);await Assert.ThrowsAsync<InvalidDataException>(()=>client.FetchLatestAsync(CancellationToken.None));Assert.Equal(1,handler.Requests);
    }
    [Fact]
    public void ReleaseParserRejectsPreviewAndUntrustedDigest()
    {
        using var preview=JsonDocument.Parse("{\"tag_name\":\"v2.1.0\",\"prerelease\":true}");Assert.Throws<InvalidDataException>(()=>UpdatePackageClient.ParseRelease(preview.RootElement));
        byte[] zip=Zip(("HaloBattery.exe","MZ"));using var bad=JsonDocument.Parse(Release(zip,digest:"wrong"));Assert.Throws<InvalidDataException>(()=>UpdatePackageClient.ParseRelease(bad.RootElement));
    }
    [Fact]
    public void ProductionHelperIsLocalTransactionalAndNeverKillsApplicationOrUsesRecursiveDeletion()
    {
        string script=WindowsUpdateInstaller.RunnerScript;Assert.Contains("processStartTicks",script);Assert.Contains("oldSha256",script);Assert.Contains("Staged payload changed",script);Assert.Contains("rolled_back",script);Assert.Contains("readyPath",script);Assert.Contains("Check-Cancel",script);Assert.DoesNotContain("Stop-Process",script);Assert.DoesNotContain("Remove-Item",script);Assert.DoesNotContain("Invoke-Expression",script);
        var installer=TestInstaller();Assert.False(installer.GetEligibility(Context() with{AllowInstall=false}).Allowed);
    }
    [Fact]
    public void NativePayloadOwnershipDoesNotAllowArbitraryUserFiles()
    {
        Assert.True(WindowsUpdateInstaller.IsProgramPayloadPath("HaloBattery.exe"));Assert.True(WindowsUpdateInstaller.IsProgramPayloadPath("hidapi.dll"));
        Assert.True(WindowsUpdateInstaller.IsProgramPayloadPath("Assets/TrayFonts/GoogleSans-500.ttf"));Assert.True(WindowsUpdateInstaller.IsProgramPayloadPath("en-us/Microsoft.ui.xaml.dll.mui"));
        Assert.False(WindowsUpdateInstaller.IsProgramPayloadPath("my-notes.txt"));Assert.False(WindowsUpdateInstaller.IsProgramPayloadPath("family-photo.png"));Assert.False(WindowsUpdateInstaller.IsProgramPayloadPath("config.json"));Assert.False(WindowsUpdateInstaller.IsProgramPayloadPath("unknown-plugin.dll"));
    }
    private (UpdateRuntimeContext Context,string Journal,string Backup,string Staged,string Target,JsonObject Record) RecoveryFixture(string state)
    {
        var context=Context();Directory.CreateDirectory(context.ApplicationDirectory);Directory.CreateDirectory(context.StagingDirectory);
        string id=new('a',32),attempt=Path.Combine(context.StagingDirectory,"attempt-"+id),payload=Path.Combine(attempt,"payload"),backup=Path.Combine(context.ApplicationDirectory,".halobattery-backup-"+id);
        Directory.CreateDirectory(payload);Directory.CreateDirectory(backup);string target=Path.Combine(context.ApplicationDirectory,"hidapi.dll"),old=Path.Combine(backup,"hidapi.dll"),staged=Path.Combine(payload,"hidapi.dll");
        File.WriteAllText(context.ExecutablePath,"exe");File.WriteAllText(target,state=="installed"?"new":"old");File.WriteAllText(old,"old");File.WriteAllText(staged,"new");
        var record=new JsonObject{["format"]=1,["id"]=id,["state"]=state,["appDirectory"]=context.ApplicationDirectory,["executable"]=context.ExecutablePath,["oldExeSha256"]=Digest(Encoding.UTF8.GetBytes("exe")),["newExeSha256"]=Digest(Encoding.UTF8.GetBytes("exe")),["backupDirectory"]=backup,["attemptDirectory"]=attempt,["scriptSha256"]="",["archiveSha256"]="",["files"]=new JsonArray(new JsonObject{["relative"]="hidapi.dll",["sha256"]=Digest(Encoding.UTF8.GetBytes("new")),["oldSha256"]=Digest(Encoding.UTF8.GetBytes("old")),["existed"]=true})};
        string journal=Path.Combine(context.ApplicationDirectory,WindowsUpdateInstaller.JournalName);File.WriteAllText(journal,record.ToJsonString());return(context,journal,old,staged,target,record);
    }
    [Theory]
    [InlineData("installed")]
    [InlineData("rolled_back")]
    [InlineData("failed")]
    public async Task VerifiedCompletedTransactionCleansOnlyKnownDerivativeFiles(string state)
    {
        var fixture=RecoveryFixture(state);string user=Path.Combine(fixture.Context.ApplicationDirectory,"family-photo.png");File.WriteAllText(user,"unique user input");
        await TestInstaller().CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.False(File.Exists(fixture.Journal));Assert.False(File.Exists(fixture.Backup));Assert.False(File.Exists(fixture.Staged));Assert.Equal("unique user input",File.ReadAllText(user));Assert.Equal(state=="installed"?"new":"old",File.ReadAllText(fixture.Target));
    }
    [Theory]
    [InlineData("installed",1)]
    [InlineData("rolled_back",0)]
    public async Task OnlyVerifiedInstalledNativeTransactionSynchronizesMatchedVersionMetadata(string state,int writes)
    {
        var fixture=RecoveryFixture(state);
        var registry=new FakeInstalledVersionRegistry(fixture.Context.ApplicationDirectory);
        var installer=TestInstaller(null,registry,()=>fixture.Context.ExecutablePath);
        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.False(File.Exists(fixture.Journal));
        Assert.Equal(writes,registry.Entry.Writes);
        Assert.Equal(writes==1?"2.0.0":"1.18.0",registry.Entry.Version);
    }
    [Fact]
    public async Task ChangedTargetNeverLosesItsOnlyRollbackCopy()
    {
        var fixture=RecoveryFixture("installed");File.WriteAllText(fixture.Target,"changed after installation");await TestInstaller().CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.True(File.Exists(fixture.Journal));Assert.Equal("old",File.ReadAllText(fixture.Backup));Assert.Equal("new",File.ReadAllText(fixture.Staged));
    }
    [Fact]
    public async Task PendingOrIncompleteFailedTransactionIsPreservedForRecovery()
    {
        var fixture=RecoveryFixture("failed");File.WriteAllText(fixture.Target,"new");await TestInstaller().CleanupCompletedAsync(fixture.Context,CancellationToken.None);Assert.True(File.Exists(fixture.Journal));Assert.True(File.Exists(fixture.Backup));
        // A pending transaction whose helper reached handoff and is not known to have stopped may be mid-swap.
        fixture.Record["state"]="pending";File.WriteAllText(fixture.Journal,fixture.Record.ToJsonString());File.WriteAllText(fixture.Target,"old");File.WriteAllText(Path.Combine(Attempt(fixture.Staged),"runner.ready"),new string('a',32));
        await TestInstaller().CleanupCompletedAsync(fixture.Context,CancellationToken.None);Assert.True(File.Exists(fixture.Journal));Assert.True(File.Exists(fixture.Backup));
    }
    private static string Attempt(string staged)=>Path.GetDirectoryName(Path.GetDirectoryName(staged)!)!;
    private static readonly string TransactionId=new('a',32);
    [Fact]
    public async Task PendingTransactionWhoseRecordedHelperHasStoppedIsRecoveredAsFailed()
    {
        var fixture=RecoveryFixture("pending");UpdateCleanupResult? committed=null;string attempt=Attempt(fixture.Staged);
        string user=Path.Combine(fixture.Context.ApplicationDirectory,"family-photo.png");File.WriteAllText(user,"unique user input");
        // The helper had reached handoff, then died during the copy of a file: its partial copy is left behind.
        File.WriteAllText(Path.Combine(attempt,"runner.ready"),TransactionId);
        WindowsUpdateInstaller.WriteHelperIdentity(attempt,TransactionId,4242,638000000000000000);
        string partial=fixture.Target+".halobattery-"+TransactionId+".tmp";File.WriteAllText(partial,"ne");
        (int Id,long Ticks)? asked=null;
        await TestInstaller((result,_)=>{committed=result;return Task.FromResult(true);},helperAlive:(id,ticks)=>{asked=(id,ticks);return false;}).CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.Equal((4242,638000000000000000),asked);
        Assert.False(File.Exists(fixture.Journal));Assert.False(File.Exists(fixture.Backup));Assert.False(File.Exists(fixture.Staged));Assert.False(File.Exists(partial));
        Assert.Equal("old",File.ReadAllText(fixture.Target));Assert.Equal("unique user input",File.ReadAllText(user));
        Assert.Equal("failed",committed!.State);
    }
    [Fact]
    public async Task PendingTransactionWithARunningHelperIsNeverTouchedHoweverOldItsJournalIs()
    {
        var fixture=RecoveryFixture("pending");string attempt=Attempt(fixture.Staged);bool alive=true;int commits=0;
        File.WriteAllText(Path.Combine(attempt,"runner.ready"),TransactionId);
        WindowsUpdateInstaller.WriteHelperIdentity(attempt,TransactionId,4242,638000000000000000);
        // Age is not evidence: a helper can be suspended across a sleep or held on a locked file.
        File.SetLastWriteTimeUtc(fixture.Journal,DateTime.UtcNow-TimeSpan.FromDays(2));
        var installer=TestInstaller((_,_)=>{commits++;return Task.FromResult(true);},helperAlive:(_,_)=>alive);
        await installer.CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.True(File.Exists(fixture.Journal));Assert.Equal("old",File.ReadAllText(fixture.Backup));Assert.Equal("new",File.ReadAllText(fixture.Staged));Assert.Equal(0,commits);
        // The cancel request is written so that it stops before its next mutation and rolls back itself.
        Assert.True(File.Exists(Path.Combine(attempt,"runner.cancel")));
        alive=false; // The same journal is recovered once that process is gone.
        await installer.CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.False(File.Exists(fixture.Journal));Assert.False(File.Exists(fixture.Backup));Assert.Equal(1,commits);
    }
    [Theory]
    [InlineData(false,false,true)]   // No record, never signalled ready: the runner cannot reach a move after the cancel request.
    [InlineData(false,true,false)]   // No record, signalled ready: it may be swapping.
    [InlineData(true,true,false)]    // A record for another transaction is no record.
    public async Task PendingTransactionWithoutAHelperRecordIsRecoveredOnlyWhenItNeverSignalledReady(bool foreignRecord,bool ready,bool recovered)
    {
        var fixture=RecoveryFixture("pending");string attempt=Attempt(fixture.Staged);
        if(ready)File.WriteAllText(Path.Combine(attempt,"runner.ready"),TransactionId);
        if(foreignRecord)WindowsUpdateInstaller.WriteHelperIdentity(attempt,new string('b',32),4242,1);
        await TestInstaller(helperAlive:(_,_)=>throw new InvalidOperationException("No usable record: liveness must not be asked.")).CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.Equal(!recovered,File.Exists(fixture.Journal));Assert.Equal(!recovered,File.Exists(fixture.Backup));Assert.Equal(!recovered,File.Exists(fixture.Staged));
        Assert.Equal("old",File.ReadAllText(fixture.Target));
    }
    [Theory]
    [InlineData("new")]
    [InlineData(null)]
    public async Task PendingTransactionWithASwappedOrMissingTargetStaysBlockedEvenAfterItsHelperStopped(string? target)
    {
        var fixture=RecoveryFixture("pending");
        if(target is null)File.Delete(fixture.Target);else File.WriteAllText(fixture.Target,target);
        WindowsUpdateInstaller.WriteHelperIdentity(Attempt(fixture.Staged),TransactionId,4242,1);
        await TestInstaller(helperAlive:(_,_)=>false).CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.True(File.Exists(fixture.Journal));Assert.Equal("old",File.ReadAllText(fixture.Backup));Assert.Equal("new",File.ReadAllText(fixture.Staged));
    }
    // #957 review: recovery's cancel request checks the exact marker path for a reparse point before writing, like the
    // updater's other paths. A real junction stands in for a planted link (file symlinks need a privilege the
    // test runner may not hold); writing through it would fail anyway, so the seam is checked for the guard's own refusal.
    private async Task<string> JunctionAsync(string link,string target)
    {
        var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"cmd.exe"))
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string argument in new[]{"/d","/c","mklink","/J",link,target})start.ArgumentList.Add(argument);
        using var command=System.Diagnostics.Process.Start(start)!;
        string output=await command.StandardOutput.ReadToEndAsync(),error=await command.StandardError.ReadToEndAsync();
        await command.WaitForExitAsync();
        Assert.True(command.ExitCode==0,output+error);Assert.True((File.GetAttributes(link)&FileAttributes.ReparsePoint)!=0);return link;
    }
    [Fact]
    public async Task RecoveryCancelRequestRefusesAMarkerThatIsAReparsePointAndWritesAPlainOne()
    {
        string attempt=Path.Combine(root,"stage","attempt-x"),elsewhere=Path.Combine(root,"elsewhere");Directory.CreateDirectory(attempt);Directory.CreateDirectory(elsewhere);
        WindowsUpdateInstaller.RequestCancel(attempt,TransactionId);
        Assert.Equal(TransactionId,File.ReadAllText(Path.Combine(attempt,"runner.cancel")));
        File.Delete(Path.Combine(attempt,"runner.cancel"));
        string link=await JunctionAsync(Path.Combine(attempt,"runner.cancel"),elsewhere);
        try
        {
            var refused=Assert.Throws<InvalidDataException>(()=>WindowsUpdateInstaller.RequestCancel(attempt,TransactionId));
            Assert.Equal("Update path traverses a reparse point.",refused.Message);
            Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
        }
        finally { Directory.Delete(link,false); }
    }
    [Fact]
    public async Task PendingTransactionWhoseCancelMarkerIsAJunctionKeepsItsJournalUntilThePathIsPlain()
    {
        var fixture=RecoveryFixture("pending");string attempt=Attempt(fixture.Staged),elsewhere=Path.Combine(root,"elsewhere");Directory.CreateDirectory(elsewhere);int commits=0;
        WindowsUpdateInstaller.WriteHelperIdentity(attempt,TransactionId,4242,1); // A stopped helper: only the marker holds recovery back.
        var installer=TestInstaller((_,_)=>{commits++;return Task.FromResult(true);},helperAlive:(_,_)=>false);
        string link=await JunctionAsync(Path.Combine(attempt,"runner.cancel"),elsewhere);
        try
        {
            await installer.CleanupCompletedAsync(fixture.Context,CancellationToken.None);
            Assert.True(File.Exists(fixture.Journal));Assert.Equal("old",File.ReadAllText(fixture.Backup));Assert.Equal("new",File.ReadAllText(fixture.Staged));
            Assert.Equal("old",File.ReadAllText(fixture.Target));Assert.Equal(0,commits);Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
        }
        finally { Directory.Delete(link,false); }
        await installer.CleanupCompletedAsync(fixture.Context,CancellationToken.None); // The same journal, once the marker is a plain path.
        Assert.False(File.Exists(fixture.Journal));Assert.False(File.Exists(fixture.Backup));Assert.Equal(1,commits);
        Assert.Equal(TransactionId,File.ReadAllText(Path.Combine(attempt,"runner.cancel")));
    }
    // The case the guard exists for: a planted file link at the marker, which a plain write would follow and overwrite
    // the file it points at. A junction can't show that (a write into one fails anyway). Creating a file link needs
    // SeCreateSymbolicLinkPrivilege or Developer Mode; hosted CI runners are elevated. Where it can't be created the
    // test stops at setup, and the junction tests above still pin the guard at the RequestCancel seam.
    [Fact]
    public async Task PendingTransactionWhoseCancelMarkerIsAFileLinkNeverWritesThroughIt()
    {
        var fixture=RecoveryFixture("pending");string attempt=Attempt(fixture.Staged),victim=Path.Combine(root,"victim.txt");File.WriteAllText(victim,"user data");
        WindowsUpdateInstaller.WriteHelperIdentity(attempt,TransactionId,4242,1);
        try { File.CreateSymbolicLink(Path.Combine(attempt,"runner.cancel"),victim); }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException) { return; }
        await TestInstaller(helperAlive:(_,_)=>false).CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.Equal("user data",File.ReadAllText(victim));
        Assert.True(File.Exists(fixture.Journal));Assert.Equal("old",File.ReadAllText(fixture.Backup));Assert.Equal("new",File.ReadAllText(fixture.Staged));
    }
    [Fact]
    public void HelperRecordIsReadBackExactlyAndAnythingElseIsNoRecord()
    {
        string attempt=Path.Combine(root,"stage","attempt-x");Directory.CreateDirectory(attempt);
        Assert.Null(WindowsUpdateInstaller.HelperStopped(attempt,TransactionId,(_,_)=>true)); // Absent.
        WindowsUpdateInstaller.WriteHelperIdentity(attempt,TransactionId,77,123456789);
        Assert.False(WindowsUpdateInstaller.HelperStopped(attempt,TransactionId,(id,ticks)=>id==77&&ticks==123456789));
        Assert.True(WindowsUpdateInstaller.HelperStopped(attempt,TransactionId,(_,_)=>false));
        Assert.Null(WindowsUpdateInstaller.HelperStopped(attempt,new string('b',32),(_,_)=>false)); // Another transaction's.
        string path=Path.Combine(attempt,WindowsUpdateInstaller.HelperIdentityName);
        foreach(string garbage in new[]{"","{","[]","{\"id\":\""+TransactionId+"\"}","{\"id\":\""+TransactionId+"\",\"processId\":\"x\",\"startTicks\":1}",new string(' ',5000)})
        {
            File.WriteAllText(path,garbage);
            Assert.Null(WindowsUpdateInstaller.HelperStopped(attempt,TransactionId,(_,_)=>false));
        }
    }
    [Fact]
    public void ProcessLivenessMatchesTheExactProcessAndNeverAReusedId()
    {
        using var self=System.Diagnostics.Process.GetCurrentProcess();long ticks=self.StartTime.ToUniversalTime().Ticks;
        Assert.Equal(true,WindowsUpdateInstaller.ProcessAlive(self.Id,ticks));
        Assert.Equal(false,WindowsUpdateInstaller.ProcessAlive(self.Id,ticks-1)); // Same id, another process lifetime.
        Assert.Equal(false,WindowsUpdateInstaller.ProcessAlive(int.MaxValue-7,ticks)); // No such process.
        // A live process is never called stopped because of the boot-time rule, even with a boot time after its start.
        Assert.Equal(true,WindowsUpdateInstaller.ProcessAlive(self.Id,ticks,ticks+TimeSpan.TicksPerHour));
    }
    [Fact]
    public void AnIdNowHeldByAProcessThisUserCannotOpenIsNeverTakenForALiveHelper()
    {
        // The System process (id 4) denies StartTime to a normal user and reports it to an elevated one.
        long boot=WindowsUpdateInstaller.BootTicksUtc();
        Assert.InRange(boot,DateTime.UtcNow.Ticks-TimeSpan.TicksPerDay*400,DateTime.UtcNow.Ticks);
        // Recorded before this boot (power loss): stopped, whoever holds the id now.
        Assert.Equal(false,WindowsUpdateInstaller.ProcessAlive(4,boot-TimeSpan.TicksPerMinute,boot));
        // Recorded in this boot: either unknown (denied, so the ready rule decides) or stopped (inspected, another start time).
        Assert.NotEqual(true,WindowsUpdateInstaller.ProcessAlive(4,boot+TimeSpan.TicksPerHour,boot));
    }
    [Fact]
    public async Task UninspectableHelperRecordFallsBackToTheReadyRule()
    {
        // Liveness answers "cannot tell": exactly as with no record, runner.ready decides.
        var blocked=RecoveryFixture("pending");File.WriteAllText(Path.Combine(Attempt(blocked.Staged),"runner.ready"),TransactionId);
        WindowsUpdateInstaller.WriteHelperIdentity(Attempt(blocked.Staged),TransactionId,4,1);
        await TestInstaller(helperAlive:(_,_)=>null).CleanupCompletedAsync(blocked.Context,CancellationToken.None);
        Assert.True(File.Exists(blocked.Journal));Assert.True(File.Exists(blocked.Backup));
        File.Delete(Path.Combine(Attempt(blocked.Staged),"runner.ready")); // It never signalled ready.
        await TestInstaller(helperAlive:(_,_)=>null).CleanupCompletedAsync(blocked.Context,CancellationToken.None);
        Assert.False(File.Exists(blocked.Journal));Assert.False(File.Exists(blocked.Backup));
    }
    [Fact]
    public async Task RealHelperProcessBlocksRecoveryWhileItRunsAndAllowsItOnceItHasExited()
    {
        var fixture=RecoveryFixture("pending");string attempt=Attempt(fixture.Staged);
        File.WriteAllText(Path.Combine(attempt,"runner.ready"),TransactionId); // Past handoff: only the process record can decide.
        var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"cmd.exe"))
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
        using var helper=WindowsUpdateInstaller.StartHelper(start,attempt,TransactionId,fixture.Journal,[]); // Waits on its open standard input.
        try
        {
            Assert.True(File.Exists(Path.Combine(attempt,WindowsUpdateInstaller.HelperIdentityName)));
            await TestInstaller().CleanupCompletedAsync(fixture.Context,CancellationToken.None); // The real liveness check.
            Assert.False(helper.HasExited);
            Assert.True(File.Exists(fixture.Journal));Assert.Equal("old",File.ReadAllText(fixture.Backup));Assert.Equal("new",File.ReadAllText(fixture.Staged));
        }
        finally { helper.Kill();helper.WaitForExit(10000); }
        await TestInstaller().CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.False(File.Exists(fixture.Journal));Assert.False(File.Exists(fixture.Backup));Assert.Equal("old",File.ReadAllText(fixture.Target));
    }
    [Fact]
    public void StartingTheHelperRecordsItsProcessAndAFailedStartLeavesNoJournal()
    {
        var h=Handoff();string attempt=Path.GetDirectoryName(h.Ready)!;var info=new System.Diagnostics.ProcessStartInfo("unused");
        using(var started=WindowsUpdateInstaller.StartHelper(info,attempt,TransactionId,h.Journal,h.Manifest,_=>System.Diagnostics.Process.GetCurrentProcess()))
        {
            Assert.Equal(Environment.ProcessId,started.Id);
            Assert.Equal(false,WindowsUpdateInstaller.HelperStopped(attempt,TransactionId,WindowsUpdateInstaller.ProcessAlive)); // Recorded, and running.
            Assert.True(File.Exists(h.Journal));
        }
        File.Delete(Path.Combine(attempt,WindowsUpdateInstaller.HelperIdentityName));
        Assert.Throws<IOException>(()=>WindowsUpdateInstaller.StartHelper(info,attempt,TransactionId,h.Journal,h.Manifest,_=>null));
        Assert.False(File.Exists(h.Journal));Assert.False(File.Exists(Path.Combine(attempt,WindowsUpdateInstaller.HelperIdentityName)));
        File.WriteAllBytes(h.Journal,h.Manifest);
        Assert.Throws<System.ComponentModel.Win32Exception>(()=>WindowsUpdateInstaller.StartHelper(info,attempt,TransactionId,h.Journal,h.Manifest,_=>throw new System.ComponentModel.Win32Exception(2)));
        Assert.False(File.Exists(h.Journal));
    }
    private (string Ready,string Cancel,string Journal,byte[] Manifest) Handoff()
    {
        string attempt=Path.Combine(root,"stage","attempt-h");Directory.CreateDirectory(attempt);Directory.CreateDirectory(Path.Combine(root,"app"));
        string journal=Path.Combine(root,"app",WindowsUpdateInstaller.JournalName);byte[] manifest=Encoding.UTF8.GetBytes("{\"state\":\"pending\"}");File.WriteAllBytes(journal,manifest);
        return(Path.Combine(attempt,"runner.ready"),Path.Combine(attempt,"runner.cancel"),journal,manifest);
    }
    [Fact]
    public async Task HandoffSucceedsOnTheReadySignalAndLeavesTheJournalToTheHelper()
    {
        var h=Handoff();File.WriteAllText(h.Ready,TransactionId+"\n");
        Assert.True(await WindowsUpdateInstaller.AwaitHandoffAsync(()=>true,h.Ready,h.Cancel,TransactionId,h.Journal,h.Manifest,TimeSpan.FromSeconds(5),CancellationToken.None));
        Assert.True(File.Exists(h.Journal));Assert.False(File.Exists(h.Cancel));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HelperThatExitedBeforeHandoffLosesItsJournalOnlyWhileItIsStillTheWrittenManifest(bool helperRecordedAResult)
    {
        var h=Handoff();if(helperRecordedAResult)File.WriteAllText(h.Journal,"{\"state\":\"failed\"}");
        var error=await Assert.ThrowsAsync<IOException>(()=>WindowsUpdateInstaller.AwaitHandoffAsync(()=>true,h.Ready,h.Cancel,TransactionId,h.Journal,h.Manifest,TimeSpan.FromSeconds(5),CancellationToken.None));
        Assert.Contains("before handoff",error.Message);
        Assert.Equal(helperRecordedAResult,File.Exists(h.Journal));
        Assert.Equal(TransactionId,File.ReadAllText(h.Cancel));
    }
    [Fact]
    public async Task HelperStillRunningAtTheHandoffTimeoutOrCancellationKeepsItsJournal()
    {
        var h=Handoff();
        var error=await Assert.ThrowsAsync<IOException>(()=>WindowsUpdateInstaller.AwaitHandoffAsync(()=>false,h.Ready,h.Cancel,TransactionId,h.Journal,h.Manifest,TimeSpan.FromMilliseconds(120),CancellationToken.None));
        Assert.Contains("timed out",error.Message);
        Assert.True(File.Exists(h.Journal));Assert.Equal(TransactionId,File.ReadAllText(h.Cancel));
        File.Delete(h.Cancel);using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>WindowsUpdateInstaller.AwaitHandoffAsync(()=>false,h.Ready,h.Cancel,TransactionId,h.Journal,h.Manifest,TimeSpan.FromSeconds(5),cancelled.Token));
        Assert.True(File.Exists(h.Journal));Assert.True(File.Exists(h.Cancel));
    }
    [Fact]
    public async Task UnwritableCancelRequestNeverKeepsTheJournalOfAHelperThatExited()
    {
        var h=Handoff();string missing=Path.Combine(root,"stage","gone","runner.cancel");
        await Assert.ThrowsAnyAsync<IOException>(()=>WindowsUpdateInstaller.AwaitHandoffAsync(()=>true,h.Ready,missing,TransactionId,h.Journal,h.Manifest,TimeSpan.FromSeconds(5),CancellationToken.None));
        Assert.False(File.Exists(h.Journal));
    }
    // Refuses while a journal exists, as WindowsUpdateInstaller.GetEligibility does; cleanup removes it when recoverable.
    private sealed class JournalAwareInstaller(string journal,bool recoverable) : IUpdateInstaller
    {
        public int Launches,Cleanups;
        public UpdateInstallEligibility GetEligibility(UpdateRuntimeContext context)=>File.Exists(journal)?new(false,"Previous update cleanup or recovery is pending."):new(true,"");
        public Task<bool> PrepareAndLaunchAsync(UpdateInstallRequest request,CancellationToken token){Launches++;return Task.FromResult(true);}
        public Task CleanupCompletedAsync(UpdateRuntimeContext context,CancellationToken token){Cleanups++;if(recoverable)File.Delete(journal);return Task.CompletedTask;}
    }
    [Theory]
    [InlineData(true,true)]    // A journal whose transaction has ended since startup: recovered, and the install goes ahead.
    [InlineData(true,false)]   // Still unrecoverable: refused as before, after one cleanup attempt.
    [InlineData(false,false)]  // No journal: no extra cleanup.
    public async Task InstallAttemptRepeatsCleanupBeforeItsFirstEligibilityCheck(bool journalPresent,bool recoverable)
    {
        var context=Context();Directory.CreateDirectory(context.ApplicationDirectory);
        string journal=Path.Combine(context.ApplicationDirectory,WindowsUpdateInstaller.JournalName);
        if(journalPresent)File.WriteAllText(journal,"{}");
        byte[] zip=Zip(("HaloBattery/HaloBattery.exe","MZfixture"));var http=Http(zip);using var client=http.Client;var owner=new Owner();var installer=new JournalAwareInstaller(journal,recoverable);
        using var service=new ApplicationUpdateService(TestSecurity,context,owner.Callbacks,http:client,installer:installer);
        await service.CheckAsync();bool started=await service.StartUpdateAsync();
        Assert.Equal(journalPresent?1:0,installer.Cleanups);
        bool blocked=journalPresent&&!recoverable;
        Assert.Equal(!blocked,started);Assert.Equal(blocked?0:1,installer.Launches);
        Assert.Equal(blocked?1:0,owner.Opened.Count); // The release page opens only when it really cannot install.
    }
    [Fact]
    public void JournalOfAHelperThatNeverStartedIsRemovedOnlyWhileItIsStillTheWrittenManifest()
    {
        Directory.CreateDirectory(Path.Combine(root,"app"));string journal=Path.Combine(root,"app",WindowsUpdateInstaller.JournalName);
        byte[] manifest=Encoding.UTF8.GetBytes("{\"state\":\"pending\"}");
        WindowsUpdateInstaller.RemoveUnstartedJournal(journal,manifest); // Absent: nothing to do.
        File.WriteAllBytes(journal,Encoding.UTF8.GetBytes("{\"state\":\"failed\"}"));
        WindowsUpdateInstaller.RemoveUnstartedJournal(journal,manifest);Assert.True(File.Exists(journal)); // The helper recorded a result.
        File.WriteAllBytes(journal,manifest);
        WindowsUpdateInstaller.RemoveUnstartedJournal(journal,manifest);Assert.False(File.Exists(journal));
    }
    [Fact]
    public async Task SchedulerStartsCleanupOnceAndDisposeCancelsGraceWithoutNetwork()
    {
        byte[] zip=Zip(("HaloBattery.exe","MZ"));var http=Http(zip);using var client=http.Client;var installer=new FakeInstaller();var owner=new Owner();var service=new ApplicationUpdateService(TestSecurity,Context(),owner.Callbacks,http:client,installer:installer);
        service.StartScheduler();service.StartScheduler();for(int i=0;i<100&&installer.Cleanups==0;i++)await Task.Delay(5);Assert.Equal(1,installer.Cleanups);service.Dispose();await Task.Delay(20);Assert.Equal(0,http.Handler.Requests);Assert.Equal(0,owner.Exits);
    }

    [Fact]
    public async Task ReadOnlyQaContextDoesNotCleanExistingJournalBackupOrStagedPayload()
    {
        var fixture=RecoveryFixture("installed");
        string history=Path.Combine(fixture.Context.ApplicationDirectory,"history.json");File.WriteAllText(history,"live-history-sentinel");
        var before=Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).ToDictionary(path=>path,path=>Digest(File.ReadAllBytes(path)),StringComparer.OrdinalIgnoreCase);
        await TestInstaller().CleanupCompletedAsync(fixture.Context with{AllowInstall=false},CancellationToken.None);
        var after=Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).ToDictionary(path=>path,path=>Digest(File.ReadAllBytes(path)),StringComparer.OrdinalIgnoreCase);
        Assert.Equal(before.Count,after.Count);Assert.All(before,pair=>Assert.Equal(pair.Value,after[pair.Key]));
        Assert.True(File.Exists(fixture.Journal));Assert.True(File.Exists(fixture.Backup));Assert.True(File.Exists(fixture.Staged));Assert.Equal("live-history-sentinel",File.ReadAllText(history));
    }

    [DllImport("shell32.dll",EntryPoint="CommandLineToArgvW",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern nint ParseWindowsArguments(string commandLine,out int count);
    [DllImport("kernel32.dll",EntryPoint="LocalFree")]
    private static extern nint FreeWindowsArguments(nint memory);
    private static string[] WindowsArguments(string value)
    {
        nint memory=ParseWindowsArguments("HaloBattery.exe "+value,out int count);
        if(memory==0)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try{return Enumerable.Range(1,count-1).Select(index=>Marshal.PtrToStringUni(Marshal.ReadIntPtr(memory,index*IntPtr.Size))!).ToArray();}
        finally{_ = FreeWindowsArguments(memory);}
    }
    [Theory]
    [InlineData(@"D:\",@"D:\")]
    [InlineData(@"\\server\share\",@"\\server\share\")]
    [InlineData(@"D:\My Profile\",@"D:\My Profile")]
    [InlineData(@"D:\Профили\Мышь 😀",@"D:\Профили\Мышь 😀")]
    public void RestartArgumentsKeepAbsoluteDriveUncSpaceAndUnicodeProfiles(string profile,string expected)
    {
        Assert.Equal(expected,UpdateCommandLine.NormalizePath(profile));
        var parsed=WindowsArguments(UpdateCommandLine.RestartArguments(profile));
        Assert.Equal(new[]{"--profile-dir",expected},parsed);
        Assert.True(Path.IsPathFullyQualified(parsed[1]));
    }
    [Theory]
    [InlineData("")]
    [InlineData(@"D:\")]
    [InlineData("space and trailing\\")]
    [InlineData("embedded\"quote")]
    [InlineData("slashes\\\\\"quote\\")]
    public void WindowsQuotingRoundTripsThroughNativeParser(string argument)=>
        Assert.Equal(argument,Assert.Single(WindowsArguments(UpdateCommandLine.QuoteArgument(argument))));

    [Theory]
    [InlineData(false, "Update handoff cancelled")]
    [InlineData(true, "Staged payload changed")]
    public async Task WindowsPowerShellValidatesLicenseAndPersistsFailureBeforeSwap(bool tampered, string expected)
    {
        var context = Context();
        string attempt = Path.Combine(context.StagingDirectory, "attempt-test");
        string payload = Path.Combine(attempt, "payload");
        Directory.CreateDirectory(context.ApplicationDirectory);
        Directory.CreateDirectory(payload);
        const string name = "LICENSE-EXCEPTION.txt";
        string license = Path.Combine(payload, name);
        string script = Path.Combine(attempt, "runner.ps1");
        string manifest = Path.Combine(attempt, "runner.json");
        string journal = Path.Combine(context.ApplicationDirectory, WindowsUpdateInstaller.JournalName);
        string id = Guid.NewGuid().ToString("N");
        File.WriteAllText(script, WindowsUpdateInstaller.RunnerScript, new UTF8Encoding(false));
        File.WriteAllText(context.ExecutablePath, "old");
        File.WriteAllText(license, "license");
        var record = new
        {
            format = 1, id, state = "pending", appDirectory = context.ApplicationDirectory,
            executable = context.ExecutablePath, oldExeSha256 = Digest(File.ReadAllBytes(context.ExecutablePath)),
            payloadDirectory = payload, backupDirectory = Path.Combine(context.ApplicationDirectory, ".halobattery-backup-" + id),
            scriptSha256 = Digest(File.ReadAllBytes(script)), cancelPath = Path.Combine(attempt, "runner.cancel"),
            readyPath = Path.Combine(attempt, "runner.ready"),
            files = new[] { new { relative = name, sha256 = Digest(File.ReadAllBytes(license)), existed = false } }
        };
        File.WriteAllText(manifest, JsonSerializer.Serialize(record));
        File.Copy(manifest, journal);
        File.WriteAllText(record.cancelPath, id);
        if (tampered) File.AppendAllText(license, "changed");

        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = attempt, RedirectStandardError = true
        };
        foreach (string value in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-Manifest", manifest })
            start.ArgumentList.Add(value);
        using var runner = Process.Start(start)!;
        var errors = runner.StandardError.ReadToEndAsync();
        await runner.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(runner.ExitCode == 1, await errors);
        using var result = JsonDocument.Parse(File.ReadAllBytes(journal));
        Assert.Equal("failed", result.RootElement.GetProperty("state").GetString());
        Assert.Equal(expected, result.RootElement.GetProperty("error").GetString());
        Assert.Equal("old", File.ReadAllText(context.ExecutablePath));
        Assert.False(File.Exists(Path.Combine(context.ApplicationDirectory, name)));
        Assert.False(File.Exists(record.readyPath));
        Assert.False(File.Exists(journal + ".tmp"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerifiedRollbackAlwaysRestartsWhenTerminalJournalSaveFails(bool saveThrows)
    {
        // Execute ONLY the reusable ordering function with fake save/start delegates.
        // No real runner transaction, executable launch, replacement or rollback I/O is present in this harness.
        string harness="$ErrorActionPreference='Stop'\n$script:trace=New-Object 'Collections.Generic.List[string]'\n"+
            "function Save-State { param($value,$errorText) $script:trace.Add('save'); "+(saveThrows?"throw 'fake journal locked'":"")+" }\n"+
            "function Start-Application { $script:trace.Add('start') }\n"+
            WindowsUpdateInstaller.RollbackRestartScript+"\nRestart-RestoredApplication 'simulated verified rollback'\nConvertTo-Json -Compress -InputObject @($script:trace.ToArray())\n";
        Assert.DoesNotContain("[Diagnostics.Process]::Start",harness);Assert.DoesNotContain("Start-Process",harness);
        string path=Path.Combine(root,"rollback-ordering-fakes.ps1");File.WriteAllText(path,harness,new UTF8Encoding(false));
        string shell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
        var start=new ProcessStartInfo(shell){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string value in new[]{"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File",path})start.ArgumentList.Add(value);
        using var process=Process.Start(start)??throw new IOException("Fake ordering harness did not start.");
        var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try{await process.WaitForExitAsync(timeout.Token);}catch{if(!process.HasExited)process.Kill();throw;}
        string error=await errors;Assert.True(process.ExitCode==0,error);
        using var json=JsonDocument.Parse(await output);Assert.Equal(new[]{"save","start"},json.RootElement.EnumerateArray().Select(value=>value.GetString()));
    }
    [Fact]
    public async Task CleanupKeepsTerminalEvidenceUntilDurableOwnerCommitAndCanRetry()
    {
        var fixture=RecoveryFixture("installed");int commits=0;
        Task<bool> Commit(UpdateCleanupResult result,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();commits++;
            Assert.Equal("installed",result.State);Assert.Equal(fixture.Record["attemptDirectory"]!.GetValue<string>(),result.StagingDirectory);
            Assert.True(File.Exists(fixture.Journal));Assert.Equal("new",File.ReadAllText(fixture.Target));
            return Task.FromResult(commits>1);
        }
        var installer=TestInstaller(Commit);
        await installer.CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.Equal(1,commits);Assert.True(File.Exists(fixture.Journal));Assert.False(File.Exists(fixture.Backup));Assert.False(File.Exists(fixture.Staged));
        await installer.CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.Equal(2,commits);Assert.False(File.Exists(fixture.Journal));Assert.Equal("new",File.ReadAllText(fixture.Target));
    }
    [Fact]
    public async Task UnverifiedCleanupNeverAsksOwnerToLoseRecoveryPointer()
    {
        var fixture=RecoveryFixture("installed");File.WriteAllText(fixture.Target,"changed target");int commits=0;
        var installer=TestInstaller((_,_)=>{commits++;return Task.FromResult(true);});
        await installer.CleanupCompletedAsync(fixture.Context,CancellationToken.None);
        Assert.Equal(0,commits);Assert.True(File.Exists(fixture.Journal));Assert.True(File.Exists(fixture.Backup));Assert.True(File.Exists(fixture.Staged));
    }
    [Fact]
    public async Task SchedulerSendsVerifiedExpectedStagingIntentBeforeRemovingJournal()
    {
        var fixture=RecoveryFixture("installed");var owner=new Owner();using var client=new HttpClient(new Handler((_,_)=>throw new InvalidOperationException("No network expected during startup grace.")));
        var received=new TaskCompletionSource<UpdateCommitIntent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callbacks=new UpdateServiceCallbacks{CommitAsync=(intent,token)=>{token.ThrowIfCancellationRequested();received.TrySetResult(intent);return Task.FromResult(true);},OpenRelease=owner.Opened.Add,RequestExit=()=>owner.Exits++};
        using var service=new ApplicationUpdateService(TestSecurity,fixture.Context,callbacks,new(false),client);
        service.StartScheduler();var intent=await received.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("cleanup",intent.Kind);Assert.Equal(fixture.Record["attemptDirectory"]!.GetValue<string>(),intent.ExpectedStagingDirectory);Assert.Equal("update_staging",Assert.Single(intent.RemoveKeys));Assert.Empty(intent.Changes);
        for(int i=0;i<200&&File.Exists(fixture.Journal);i++)await Task.Delay(5);
        Assert.False(File.Exists(fixture.Journal));Assert.Equal(0,owner.Exits);Assert.Empty(owner.Opened);
    }

}
