using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

public sealed class LegacyPythonUpdateCleanupTests
{
    [Fact]
    public async Task VerifiedLegacyCleanupSynchronizesOnlyTheMatchedInjectedInstalledVersion()
    {
        using var fixture=new Fixture();
        var registry=new FakeInstalledVersionRegistry(fixture.App);
        var installer=CreateInstaller(null,registry,()=>fixture.Exe);
        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.False(File.Exists(fixture.Journal));
        Assert.Equal("2.0.0",registry.Entry.Version);
        Assert.Equal(1,registry.Entry.Writes);
    }

    [Fact]
    public async Task UnverifiedLegacyCleanupNeverOpensEvenTheInjectedRegistry()
    {
        using var fixture=new Fixture();fixture.Tamper("journal-hash");
        var registry=new FakeInstalledVersionRegistry(fixture.App);
        await CreateInstaller(null,registry,()=>fixture.Exe).CleanupCompletedAsync(fixture.Context,default);
        Assert.True(File.Exists(fixture.Journal));Assert.True(File.Exists(fixture.OldExe));
        Assert.Equal(0,registry.Opens);Assert.Equal(0,registry.Entry.Writes);
    }
    [Fact]
    // Keep the historical test name for baseline identity; verified Python trees
    // are now removed, while user data remains byte-for-byte unchanged.
    public async Task VerifiedLegacyTerminalTransactionUnblocksFutureUpdatesWithoutDeletingUserOrPythonTrees()
    {
        using var fixture=new Fixture();
        var before=fixture.SnapshotProtectedFiles();
        int commits=0;
        var installer=CreateInstaller((result,token)=>
        {
            commits++;
            Assert.Equal("installed",result.State);
            Assert.Equal(fixture.Stage,result.StagingDirectory);
            Assert.True(File.Exists(fixture.Journal));
            Assert.False(File.Exists(fixture.OldExe));
            fixture.AssertLegacyTreesPresent();
            return Task.FromResult(true);
        });

        await installer.CleanupCompletedAsync(fixture.Context,default).WaitAsync(TimeSpan.FromSeconds(7));

        Assert.Equal(1,commits);
        Assert.False(File.Exists(fixture.Journal));
        Assert.False(File.Exists(fixture.OldExe));
        Fixture.AssertSnapshot(before);
        fixture.AssertLegacyTreesRemoved();
        Assert.Equal("native 2.0.0",File.ReadAllText(fixture.Exe));
    }

    [Theory]
    [InlineData("journal-hash")]
    [InlineData("marker-hash")]
    [InlineData("marker-token")]
    [InlineData("marker-owner")]
    [InlineData("marker-root")]
    [InlineData("rollback-hash")]
    [InlineData("staged-exe")]
    [InlineData("installed-exe")]
    [InlineData("extra-journal-key")]
    [InlineData("schema")]
    [InlineData("pending")]
    [InlineData("rolled_back")]
    [InlineData("failed")]
    [InlineData("ambiguous-backups")]
    [InlineData("profile-overlap")]
    [InlineData("app-overlap")]
    [InlineData("missing-marker")]
    [InlineData("case-duplicate-files")]
    public async Task UnverifiedLegacyReceiptPreservesExecutableBackupAndJournal(string change)
    {
        using var fixture=new Fixture();
        fixture.Tamper(change);
        var before=fixture.Snapshot();
        int commits=0;
        var installer=CreateInstaller((_,_)=>{commits++;return Task.FromResult(true);});
        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.Equal(0,commits);
        Assert.True(File.Exists(fixture.Journal));
        Assert.Equal("old Python executable",File.ReadAllText(fixture.OldExe));
        Assert.Equal("unique user file",File.ReadAllText(fixture.UserFile));
        Assert.Equal("profile history sentinel",File.ReadAllText(fixture.ProfileFile));
        Fixture.AssertSnapshot(before);
        fixture.AssertLegacyTreesPresent(requireMarker:change!="missing-marker");
    }

    [Fact]
    public async Task DurableCommitFailureKeepsLegacyReceiptAndCanRetryAfterOnlyVerifiedBackupWasRemoved()
    {
        using var fixture=new Fixture();
        var before=fixture.Snapshot();
        int commits=0;
        var installer=CreateInstaller((_,_)=>Task.FromResult(++commits>1));
        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.Equal(1,commits);
        Assert.True(File.Exists(fixture.Journal));
        Assert.False(File.Exists(fixture.OldExe));
        Assert.True(File.Exists(fixture.Marker));
        Fixture.AssertSnapshot(before.Where(pair=>pair.Key!=fixture.OldExe));
        fixture.AssertLegacyTreesPresent();
        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.Equal(2,commits);
        Assert.False(File.Exists(fixture.Journal));
        fixture.AssertLegacyTreesRemoved();
    }

    [Fact]
    public async Task ReadOnlyAndAlreadyCancelledContextsNeverDeleteLegacyEvidence()
    {
        using var fixture=new Fixture();
        var before=fixture.Snapshot();
        var installer=CreateInstaller();
        await installer.CleanupCompletedAsync(fixture.Context with{AllowInstall=false},default);
        Assert.True(File.Exists(fixture.OldExe));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>installer.CleanupCompletedAsync(fixture.Context,new CancellationToken(true)));
        Assert.True(File.Exists(fixture.OldExe));
        Assert.True(File.Exists(fixture.Journal));
        Fixture.AssertSnapshot(before);
    }

    [Fact]
    public async Task FastNativeStartupWaitsForVerifiedOldRunnerTerminalReceiptWithoutDeletingPendingEvidence()
    {
        using var fixture=new Fixture();fixture.Tamper("pending");
        Task cleanup=CreateInstaller().CleanupCompletedAsync(fixture.Context,default);
        await Task.Delay(200);
        Assert.True(File.Exists(fixture.OldExe));Assert.True(File.Exists(fixture.Journal));
        fixture.AssertLegacyTreesPresent();
        fixture.CompletePending();
        await cleanup.WaitAsync(TimeSpan.FromSeconds(7));
        Assert.False(File.Exists(fixture.OldExe));Assert.False(File.Exists(fixture.Journal));
        fixture.AssertLegacyTreesRemoved();
    }

    [Fact]
    public async Task ChangedPendingTransactionCannotBePromotedIntoCleanupPermission()
    {
        using var fixture=new Fixture();fixture.Tamper("pending");
        Task cleanup=CreateInstaller().CleanupCompletedAsync(fixture.Context,default);
        await Task.Delay(200);fixture.CompletePending(changed:true);
        await cleanup.WaitAsync(TimeSpan.FromSeconds(7));
        Assert.True(File.Exists(fixture.OldExe));Assert.True(File.Exists(fixture.Journal));
        Assert.Equal("unique user file",File.ReadAllText(fixture.UserFile));
        fixture.AssertLegacyTreesPresent();
    }

    [Fact]
    public async Task ReparseStagingRootCannotAuthorizeLegacyBackupDeletion()
    {
        using var fixture=new Fixture();
        string actual=fixture.Stage+"-actual";
        Directory.Move(fixture.Stage,actual);
        try
        {
            var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"cmd.exe"))
            {UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardOutput=true,RedirectStandardError=true};
            start.ArgumentList.Add("/d");start.ArgumentList.Add("/c");start.ArgumentList.Add("mklink");start.ArgumentList.Add("/J");
            start.ArgumentList.Add(fixture.Stage);start.ArgumentList.Add(actual);
            using var command=Process.Start(start)!;
            string output=await command.StandardOutput.ReadToEndAsync(),error=await command.StandardError.ReadToEndAsync();
            await command.WaitForExitAsync();
            Assert.True(command.ExitCode==0,output+error);
            Assert.True((File.GetAttributes(fixture.Stage)&FileAttributes.ReparsePoint)!=0);
            await CreateInstaller().CleanupCompletedAsync(fixture.Context,default);
            Assert.True(File.Exists(fixture.OldExe));
            Assert.True(File.Exists(fixture.Journal));
            Assert.Equal("profile history sentinel",File.ReadAllText(fixture.ProfileFile));
        }
        finally
        {
            if(Directory.Exists(fixture.Stage))Directory.Delete(fixture.Stage);
            Directory.Move(actual,fixture.Stage);
        }
    }

    [Fact]
    public async Task VerifiedLegacyCleanupPreservesNativePayloadPortableDataAndIsIdempotent()
    {
        using var fixture=new Fixture();
        var before=fixture.SnapshotProtectedFiles();
        int commits=0;
        var installer=CreateInstaller((_,_)=>{commits++;return Task.FromResult(true);});

        await installer.CleanupCompletedAsync(fixture.Context,default);
        fixture.AssertLegacyTreesRemoved();
        Assert.False(File.Exists(fixture.Journal));
        Assert.False(File.Exists(fixture.OldExe));
        Fixture.AssertSnapshot(before);

        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.Equal(1,commits);
        Fixture.AssertSnapshot(before);
        fixture.AssertLegacyTreesRemoved();
    }

    [Fact]
    public async Task PortableProfileAtApplicationRootPreservesDataWhileRemovingVerifiedLegacyTrees()
    {
        using var fixture=new Fixture();
        var before=fixture.SnapshotProtectedFiles();
        await CreateInstaller().CleanupCompletedAsync(fixture.Context with{DataDirectory=fixture.App},default);
        Assert.False(File.Exists(fixture.Journal));
        Assert.False(File.Exists(fixture.OldExe));
        fixture.AssertLegacyTreesRemoved();
        Fixture.AssertSnapshot(before);
    }

    [Fact]
    public async Task RetryWithAlreadyMissingAppTreesStillVerifiesStagingAndRetiresReceipt()
    {
        using var fixture=new Fixture();
        var before=fixture.SnapshotProtectedFiles();
        int commits=0;
        var installer=CreateInstaller((_,_)=>Task.FromResult(++commits>1));
        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.True(File.Exists(fixture.Journal));
        Assert.False(File.Exists(fixture.OldExe));
        fixture.AssertLegacyTreesPresent();
        // Model completed tree work from an interrupted previous cleanup. The
        // still-intact receipt, marker and staged EXE remain mandatory proof.
        Directory.Delete(Path.Combine(fixture.App,"_internal"),true);
        Directory.Delete(Path.Combine(fixture.App,"_internal.old"),true);
        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.Equal(2,commits);
        Assert.False(File.Exists(fixture.Journal));
        fixture.AssertLegacyTreesRemoved();
        Fixture.AssertSnapshot(before);
    }

    [Theory]
    [InlineData("_internal")]
    [InlineData("_internal.old")]
    [InlineData("nested-internal")]
    [InlineData("nested-staging")]
    public async Task ReparseLegacyTreesNeverDeleteTheirContentsOrExternalTargets(string location)
    {
        using var fixture=new Fixture();
        var before=fixture.Snapshot();
        var protectedBefore=fixture.SnapshotProtectedFiles();
        string external=Path.Combine(fixture.Root,"external");
        Directory.CreateDirectory(external);
        string sentinel=Path.Combine(external,"history.json");
        File.WriteAllText(sentinel,"external data must survive");
        bool replaceRoot=location is "_internal" or "_internal.old";
        string link=replaceRoot?Path.Combine(fixture.App,location):
            Path.Combine(location=="nested-internal"?Path.GetDirectoryName(fixture.PythonFile)!:fixture.Stage,"zz-linked-tree");
        string moved=Path.Combine(fixture.Root,"preserved-original-tree");
        if(replaceRoot)Directory.Move(link,moved);
        try
        {
            await CreateJunctionAsync(link,external);
            await CreateInstaller().CleanupCompletedAsync(fixture.Context,default).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal("external data must survive",File.ReadAllText(sentinel));
            Assert.True(Directory.Exists(link));
            Assert.True(File.Exists(fixture.OldExe));
            Assert.True(File.Exists(fixture.Journal));
            if(!replaceRoot)Fixture.AssertSnapshot(before);
            else Assert.True(File.Exists(Path.Combine(moved,"python312.dll")));
        }
        finally
        {
            // Remove the junction itself without traversing the external tree.
            if(Directory.Exists(link))Directory.Delete(link);
            if(replaceRoot)Directory.Move(moved,link);
        }
        Fixture.AssertSnapshot(before);
        Fixture.AssertSnapshot(protectedBefore);
    }

    [Theory]
    [InlineData("_internal",false)]
    [InlineData("_internal.old",false)]
    [InlineData("_internal",true)]
    [InlineData("_internal.old",true)]
    public async Task ProfileInsideLegacyTreeCannotAuthorizeRecursiveCleanup(string directory,bool nested)
    {
        using var fixture=new Fixture();
        string profile=Path.Combine(fixture.App,directory);
        if(nested)profile=Path.Combine(profile,"portable-profile");
        Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(profile,"user-settings.json"),"protected overlapping profile");
        var before=fixture.Snapshot();
        int commits=0;
        var installer=CreateInstaller((_,_)=>{commits++;return Task.FromResult(true);});
        await installer.CleanupCompletedAsync(fixture.Context with{DataDirectory=profile},default);
        Assert.Equal(0,commits);
        Fixture.AssertSnapshot(before);
        fixture.AssertLegacyTreesPresent();
    }

    [Theory]
    [InlineData("_internal")]
    [InlineData("_internal.old")]
    public async Task FileOccupyingLegacyDirectoryNameIsPreserved(string directory)
    {
        using var fixture=new Fixture();
        string target=Path.Combine(fixture.App,directory),moved=Path.Combine(fixture.Root,"original-tree");
        Directory.Move(target,moved);
        File.WriteAllText(target,"not an owned directory");
        var before=fixture.Snapshot();
        await CreateInstaller().CleanupCompletedAsync(fixture.Context,default);
        Fixture.AssertSnapshot(before);
        Assert.True(File.Exists(fixture.OldExe));
        Assert.True(File.Exists(fixture.Journal));
    }

    [Theory]
    [InlineData("_internal")]
    [InlineData("_internal.old")]
    public async Task LockedLegacyFileKeepsReceiptAndStagingAnchorsUntilRetry(string directory)
    {
        using var fixture=new Fixture();
        string locked=Path.Combine(fixture.App,directory,"python312.dll");
        var anchors=new[]{fixture.Journal,fixture.Marker,fixture.StagedExe,fixture.RunnerFile}.ToDictionary(path=>path,File.ReadAllBytes);
        int commits=0;
        var installer=CreateInstaller((_,_)=>{commits++;return Task.FromResult(true);});
        using(var held=new FileStream(locked,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            await installer.CleanupCompletedAsync(fixture.Context,default).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1,commits);
            Assert.Equal("legacy Python library retained",File.ReadAllText(locked));
            Assert.False(File.Exists(fixture.OldExe));
            Fixture.AssertSnapshot(anchors);
            Assert.Equal("native 2.0.0",File.ReadAllText(fixture.Exe));
        }
        await installer.CleanupCompletedAsync(fixture.Context,default).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(2,commits);
        Assert.False(File.Exists(fixture.Journal));
        fixture.AssertLegacyTreesRemoved();
    }

    [Fact]
    public async Task LockedStagingRunnerLeavesOnlySafeOrphansAfterTerminalJournalRetires()
    {
        using var fixture=new Fixture();
        var before=fixture.SnapshotProtectedFiles();
        int commits=0;
        var installer=CreateInstaller((_,_)=>{commits++;return Task.FromResult(true);});
        using(var held=new FileStream(fixture.RunnerFile,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            await installer.CleanupCompletedAsync(fixture.Context,default).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1,commits);
            Assert.False(File.Exists(fixture.Journal));
            Assert.False(File.Exists(fixture.OldExe));
            Assert.False(Directory.Exists(Path.GetDirectoryName(fixture.PythonFile)));
            Assert.False(Directory.Exists(Path.GetDirectoryName(fixture.OldPythonFile)));
            Assert.True(File.Exists(fixture.Marker));
            Assert.Equal("legacy runner retained",File.ReadAllText(fixture.RunnerFile));
            Fixture.AssertSnapshot(before);
        }
        // Staging cleanup is best effort after retirement, so a later startup is
        // deliberately a no-op rather than inventing new recovery authority.
        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.Equal(1,commits);
        Assert.True(File.Exists(fixture.RunnerFile));
        Fixture.AssertSnapshot(before);
    }

    [Fact]
    public async Task JunctionInsertedByDurableCommitCannotAuthorizeAppTreeDeletion()
    {
        using var fixture=new Fixture();
        var before=fixture.Snapshot();
        string external=Path.Combine(fixture.Root,"external-after-commit");
        Directory.CreateDirectory(external);
        string sentinel=Path.Combine(external,"unique.bin"),link=Path.Combine(Path.GetDirectoryName(fixture.PythonFile)!,"zz-late-link");
        File.WriteAllText(sentinel,"external after commit");
        try
        {
            var installer=CreateInstaller(async(_,_)=>
            {
                fixture.AssertLegacyTreesPresent();
                await CreateJunctionAsync(link,external);
                return true;
            });
            await installer.CleanupCompletedAsync(fixture.Context,default);
            Assert.False(File.Exists(fixture.OldExe));
            Fixture.AssertSnapshot(before.Where(pair=>pair.Key!=fixture.OldExe));
            Assert.Equal("external after commit",File.ReadAllText(sentinel));
            fixture.AssertLegacyTreesPresent();
        }
        finally{if(Directory.Exists(link))Directory.Delete(link);}
    }

    [Theory]
    [InlineData("marker-token")]
    [InlineData("installed-exe")]
    [InlineData("staged-exe")]
    public async Task CommitTimeEvidenceChangeCannotAuthorizeRecursiveDeletion(string change)
    {
        using var fixture=new Fixture();
        var installer=CreateInstaller((_,_)=>{fixture.Tamper(change);return Task.FromResult(true);});
        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.False(File.Exists(fixture.OldExe));
        Assert.True(File.Exists(fixture.Journal));
        fixture.AssertLegacyTreesPresent();
        Assert.Equal("legacy Python library retained",File.ReadAllText(fixture.PythonFile));
        Assert.Equal("legacy Python library retained",File.ReadAllText(fixture.OldPythonFile));
    }

    [Fact]
    public async Task CancellationDuringCommitPreservesAllTreesAndRecoveryEvidence()
    {
        using var fixture=new Fixture();
        using var cancellation=new CancellationTokenSource();
        var before=fixture.Snapshot();
        var installer=CreateInstaller((_,_)=>{cancellation.Cancel();return Task.FromResult(true);});
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>installer.CleanupCompletedAsync(fixture.Context,cancellation.Token));
        Assert.False(File.Exists(fixture.OldExe));
        Fixture.AssertSnapshot(before.Where(pair=>pair.Key!=fixture.OldExe));
        fixture.AssertLegacyTreesPresent();
    }

    [Theory]
    [InlineData("_internal","config.json")]
    [InlineData("_internal.old","history.json")]
    [InlineData("_internal","day-history.json")]
    [InlineData("_internal.old","portable.txt")]
    [InlineData("stage","config.json")]
    [InlineData("stage","history.json")]
    [InlineData("stage","day-history.json")]
    [InlineData("stage","portable.txt")]
    public async Task ProtectedDataMisplacedInsideLegacyTreePreventsWholeTransactionCleanup(string location,string name)
    {
        using var fixture=new Fixture();
        string parent=Path.Combine(location=="stage"?fixture.Stage:Path.Combine(fixture.App,location),"nested-data");
        Directory.CreateDirectory(parent);
        File.WriteAllText(Path.Combine(parent,name),"irreplaceable misplaced user data");
        var before=fixture.Snapshot();
        int commits=0;
        var installer=CreateInstaller((_,_)=>{commits++;return Task.FromResult(true);});
        await installer.CleanupCompletedAsync(fixture.Context,default);
        Assert.Equal(0,commits);
        Fixture.AssertSnapshot(before);
        fixture.AssertLegacyTreesPresent();
    }

    [Fact]
    public async Task MatchingMarkerOutsideRuntimeOwnedStagingRootCannotAuthorizeCleanup()
    {
        using var fixture=new Fixture();
        var before=fixture.Snapshot();
        await CreateInstaller().CleanupCompletedAsync(fixture.Context with
        {
            StagingDirectory=Path.Combine(fixture.Root,"another-owner","HaloBattery-update")
        },default);
        Fixture.AssertSnapshot(before);
        Assert.True(File.Exists(fixture.OldExe));
        Assert.True(File.Exists(fixture.Journal));
    }

    // These cleanup fixtures exercise an ordinary user launch regardless of the
    // hosted runner's actual token; elevated-launch coverage lives in security tests.
    private static WindowsUpdateInstaller CreateInstaller(
        Func<UpdateCleanupResult,CancellationToken,Task<bool>>? commitCleanup=null,
        IInstalledVersionRegistry? installedVersions=null,Func<string?>? runningExecutable=null)
        =>new(commitCleanup,installedVersions??new WindowsInstalledVersionRegistry(),
            runningExecutable??(()=>Environment.ProcessPath),new UpdateProcessSecurity(false,_=>true));

    private static async Task CreateJunctionAsync(string link,string target)
    {
        var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"cmd.exe"))
        {UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string argument in new[]{"/d","/c","mklink","/J",link,target})start.ArgumentList.Add(argument);
        using var command=Process.Start(start)!;
        string output=await command.StandardOutput.ReadToEndAsync(),error=await command.StandardError.ReadToEndAsync();
        await command.WaitForExitAsync();
        Assert.True(command.ExitCode==0,output+error);
        Assert.True((File.GetAttributes(link)&FileAttributes.ReparsePoint)!=0);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string root=Path.Combine(Environment.GetEnvironmentVariable("HALOBATTERY_TEST_ROOT")??Path.GetTempPath(),"HaloBattery-legacy-update-"+Guid.NewGuid().ToString("N"));
        public string Root=>root;
        public string App=>Path.Combine(root,"app");
        public string Stage=>Path.Combine(root,"HaloBattery-update");
        public string Exe=>Path.Combine(App,"HaloBattery.exe");
        public string OldExe=>Exe+".old";
        public string StagedExe=>Path.Combine(Stage,"new","HaloBattery.exe");
        public string Journal=>Path.Combine(App,WindowsUpdateInstaller.JournalName);
        public string Marker=>Path.Combine(Stage,".halobattery-stage.json");
        public string UserFile=>Path.Combine(App,"family-photo.txt");
        public string ProfileFile=>Path.Combine(root,"profile","history.json");
        public string PythonFile=>Path.Combine(App,"_internal","python312.dll");
        public string OldPythonFile=>Path.Combine(App,"_internal.old","python312.dll");
        public string RunnerFile=>Path.Combine(Stage,"runner","HaloBattery.exe");
        public UpdateRuntimeContext Context;
        private readonly JsonObject journal,marker;
        public Fixture()
        {
            foreach(string directory in new[]{App,Path.Combine(Stage,"new"),Path.Combine(Stage,"runner"),Path.Combine(root,"profile"),Path.Combine(App,"_internal"),Path.Combine(App,"_internal.old"),Path.Combine(App,"_internal","nested"),Path.Combine(Stage,"runner","_internal"),Path.Combine(App,"Assets"),Path.Combine(App,"HaloBattery.UI"),Path.Combine(App,"user-folder","_internal")})Directory.CreateDirectory(directory);
            File.WriteAllText(Exe,"native 2.0.0");File.WriteAllText(StagedExe,"native 2.0.0");File.WriteAllText(OldExe,"old Python executable");
            File.WriteAllText(Path.Combine(App,"hidapi.dll"),"native HID");File.WriteAllText(Path.Combine(App,"HaloBattery.UI.pri"),"UI resources");
            File.WriteAllText(UserFile,"unique user file");File.WriteAllText(ProfileFile,"profile history sentinel");File.WriteAllText(PythonFile,"legacy Python library retained");File.WriteAllText(RunnerFile,"legacy runner retained");
            File.WriteAllText(OldPythonFile,"legacy Python library retained");
            File.WriteAllText(Path.Combine(App,"_internal","nested","module.pyc"),"nested compiled legacy module");
            File.WriteAllText(Path.Combine(Stage,"runner","_internal","python312.dll"),"staged Python runtime");
            File.WriteAllText(Path.Combine(App,"Assets","native-resource.png"),"native application resource");
            File.WriteAllText(Path.Combine(App,"HaloBattery.UI","App.xbf"),"compiled native UI");
            File.WriteAllText(Path.Combine(App,"config.json"),"portable config sentinel");
            File.WriteAllText(Path.Combine(App,"history.json"),"portable history sentinel");
            File.WriteAllText(Path.Combine(App,"day-history.json"),"portable day history sentinel");
            File.WriteAllText(Path.Combine(App,"portable.txt"),"portable mode sentinel");
            File.WriteAllText(Path.Combine(root,"profile","config.json"),"profile config sentinel");
            File.WriteAllText(Path.Combine(root,"profile","day-history.json"),"profile day history sentinel");
            File.WriteAllText(Path.Combine(App,"user-folder","_internal","unique.txt"),"unrelated similarly named tree");
            Context=new("2.0.0","stable",App,Exe,Path.GetDirectoryName(ProfileFile)!,Stage);
            var files=new JsonArray("HaloBattery.exe","hidapi.dll","HaloBattery.UI.pri","HaloBattery.UI","Assets");
            var backups=new JsonArray("HaloBattery.exe");string token=new('a',32),hash=Hash(Exe);
            journal=new(){["schema"]=1,["state"]="installed",["backups"]=backups.DeepClone(),["files"]=files.DeepClone(),["exe_sha256"]=hash,["staging"]=new JsonArray(Stage,Path.Combine(Stage,"new")),["stage_token"]=token};
            marker=new(){["schema"]=1,["owner"]=App,["root"]=Stage,["token"]=token,["files"]=files.DeepClone(),["backups"]=backups.DeepClone(),["installed_exe_sha256"]=hash,["rollback_exe_sha256"]=Hash(OldExe)};
            Save();
        }
        public void Tamper(string change)
        {
            string different=new('b',64);
            switch(change)
            {
                case "journal-hash":journal["exe_sha256"]=different;break;
                case "marker-hash":marker["installed_exe_sha256"]=different;break;
                case "marker-token":marker["token"]=new string('b',32);break;
                case "marker-owner":marker["owner"]=root;break;
                case "marker-root":marker["root"]=root;break;
                case "rollback-hash":marker["rollback_exe_sha256"]=different;break;
                case "staged-exe":File.WriteAllText(StagedExe,"changed staged native executable");break;
                case "installed-exe":File.WriteAllText(Exe,"changed installed executable");break;
                case "extra-journal-key":journal["unknown"]="not the known 1.18 schema";break;
                case "schema":journal["schema"]=2;break;
                case "pending":case "rolled_back":case "failed":journal["state"]=change;break;
                case "ambiguous-backups":journal["backups"]=new JsonArray("HaloBattery.exe","hidapi.dll");break;
                case "profile-overlap":Context=Context with{DataDirectory=Stage};break;
                case "app-overlap":journal["staging"]=new JsonArray(Path.Combine(App,"HaloBattery-update"),Path.Combine(App,"HaloBattery-update","new"));break;
                case "missing-marker":break;
                case "case-duplicate-files":journal["files"]!.AsArray().Add("halobattery.EXE");break;
                default:throw new ArgumentOutOfRangeException(nameof(change));
            }
            Save();if(change=="missing-marker")File.Delete(Marker);
        }
        private void Save(){File.WriteAllText(Journal,journal.ToJsonString(),new UTF8Encoding(false));File.WriteAllText(Marker,marker.ToJsonString(),new UTF8Encoding(false));}
        public Dictionary<string,byte[]> Snapshot()=>Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).ToDictionary(path=>path,File.ReadAllBytes);
        public Dictionary<string,byte[]> SnapshotProtectedFiles()
        {
            string[] files=[Exe,UserFile,ProfileFile,Path.Combine(App,"hidapi.dll"),Path.Combine(App,"HaloBattery.UI.pri"),
                Path.Combine(App,"Assets","native-resource.png"),Path.Combine(App,"HaloBattery.UI","App.xbf"),
                Path.Combine(App,"config.json"),Path.Combine(App,"history.json"),Path.Combine(App,"day-history.json"),Path.Combine(App,"portable.txt"),
                Path.Combine(root,"profile","config.json"),Path.Combine(root,"profile","day-history.json"),Path.Combine(App,"user-folder","_internal","unique.txt")];
            return files.ToDictionary(path=>path,File.ReadAllBytes);
        }
        public static void AssertSnapshot(IEnumerable<KeyValuePair<string,byte[]>> snapshot)
        {
            foreach(var pair in snapshot)
            {
                Assert.True(File.Exists(pair.Key),"Unexpectedly removed "+pair.Key);
                Assert.Equal(pair.Value,File.ReadAllBytes(pair.Key));
            }
        }
        public void AssertLegacyTreesPresent(bool requireMarker=true)
        {
            Assert.True(File.Exists(PythonFile));
            Assert.True(File.Exists(OldPythonFile));
            Assert.True(File.Exists(Path.Combine(App,"_internal","nested","module.pyc")));
            Assert.True(File.Exists(RunnerFile));
            Assert.True(File.Exists(StagedExe));
            Assert.True(File.Exists(Path.Combine(Stage,"runner","_internal","python312.dll")));
            if(requireMarker)Assert.True(File.Exists(Marker));
        }
        public void AssertLegacyTreesRemoved()
        {
            Assert.False(Directory.Exists(Path.Combine(App,"_internal")));
            Assert.False(Directory.Exists(Path.Combine(App,"_internal.old")));
            Assert.False(Directory.Exists(Stage));
        }
        public void CompletePending(bool changed=false)
        {
            journal["state"]="installed";if(changed)journal["unknown"]="changed transaction";
            string temporary=Journal+".next";
            File.WriteAllText(temporary,journal.ToJsonString(),new UTF8Encoding(false));
            try
            {
                for(int attempt=0;;attempt++)
                    try{File.Move(temporary,Journal,true);break;}
                    catch(Exception error)when((error is IOException or UnauthorizedAccessException)&&attempt<9){Thread.Sleep(10);}
            }
            finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
        private static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
