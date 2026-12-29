using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace HaloBattery.Core.Updates;

/// <summary>
/// Real out-of-process handoff, adapted from halo/updates.py:263-294,392-420,511-713,740-910.
/// Only trusted application-generated script executes; the release contributes validated payload bytes, never commands.
/// No admin elevation, no process termination, no recursive deletion. Backup retained until next verified startup.
/// </summary>
public sealed class WindowsUpdateInstaller : IUpdateInstaller
{
    public const string JournalName=".halobattery-update.json";
    internal const string HelperIdentityName="runner.pid";
    private readonly Func<UpdateCleanupResult,CancellationToken,Task<bool>>? commitCleanup;
    private readonly IInstalledVersionRegistry installedVersions;
    private readonly Func<string?> runningExecutable;
    private readonly UpdateProcessSecurity security;
    private readonly Func<int,long,bool?> helperAlive;
    public WindowsUpdateInstaller(Func<UpdateCleanupResult,CancellationToken,Task<bool>>? commitCleanup=null)
        : this(commitCleanup,new WindowsInstalledVersionRegistry(),()=>Environment.ProcessPath) { }
    internal WindowsUpdateInstaller(Func<UpdateCleanupResult,CancellationToken,Task<bool>>? commitCleanup,
        IInstalledVersionRegistry installedVersions,Func<string?> runningExecutable,UpdateProcessSecurity? security=null,
        Func<int,long,bool?>? helperAlive=null)
    { this.commitCleanup=commitCleanup;this.installedVersions=installedVersions;this.runningExecutable=runningExecutable;this.security=security??UpdateProcessSecurity.Current;this.helperAlive=helperAlive??ProcessAlive; }
    private static string Canonical(string value)=>UpdateCommandLine.NormalizePath(value);
    private static string DirectoryPrefix(string value)=>Path.EndsInDirectorySeparator(value)?value:value+Path.DirectorySeparatorChar;
    // Owned NativeAOT publish layout, not arbitrary files placed next to the executable.
    // Unknown top-level files remain untouched; new deployment layouts fall back to the release page.
    public static bool IsProgramPayloadPath(string relative)
    {
        UpdatePathSafety.ValidateRelative(relative);
        var parts=relative.Split('/');string name=parts[^1];
        if(UpdatePackageClient.IsProtectedRelativePath(relative))return false;
        // Stage 4.3c is one NativeAOT executable. These are never application
        // resources, including when nested below an otherwise owned asset root.
        if(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&!relative.Equals("HaloBattery.exe",StringComparison.OrdinalIgnoreCase))return false;
        if(new[]{".pdb",".py",".pyw",".pyc",".pyo",".pyd"}.Any(extension=>name.EndsWith(extension,StringComparison.OrdinalIgnoreCase)))return false;
        if(new[]{"coreclr.dll","clrjit.dll","hostfxr.dll","hostpolicy.dll","mscordaccore.dll","mscordbi.dll"}.Contains(name,StringComparer.OrdinalIgnoreCase))return false;
        if(parts.Length>1)
        {
            // Compiled settings XAML is deployed under the embedded UI assembly's
            // name even though that assembly is linked into HaloBattery.exe.
            if(parts[0].Equals("HaloBattery.UI",StringComparison.Ordinal))return parts.Length==2&&name.Equals("App.xbf",StringComparison.OrdinalIgnoreCase);
            if(parts[0] is "Assets" or "Rendering" or "Microsoft.UI.Xaml")return true;
            return parts[0].Length<=24 && parts[0].All(c=>char.IsAsciiLetter(c)||c=='-') && name.EndsWith(".dll.mui",StringComparison.OrdinalIgnoreCase);
        }
        if(name.StartsWith("Microsoft.",StringComparison.OrdinalIgnoreCase))return name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".winmd",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".pri",StringComparison.OrdinalIgnoreCase);
        return new[]{"HaloBattery.exe","ToastGlass.dll","HaloBattery.pri","HaloBattery.UI.pri","HaloBattery.publish.json","App.xbf","hidapi.dll","hidapi-LICENSE-bsd.txt","LICENSE-EXCEPTION.txt","libSkiaSharp.dll","libHarfBuzzSharp.dll","CoreMessagingXP.dll","dcompi.dll","dwmcorei.dll","DwmSceneI.dll","marshal.dll","MRM.dll","PushNotificationsLongRunningTask.ProxyStub.dll","WebView2Loader.dll","WinUIEdit.dll","wuceffectsi.dll"}.Contains(name,StringComparer.OrdinalIgnoreCase);
    }
    internal static string Hash(string path) { using var file=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant(); }
    public UpdateInstallEligibility GetEligibility(UpdateRuntimeContext context)
    {
        try
        {
            if(security.IsElevated)return new(false,"notification.update_blocked_elevated",InstalledBuild:false);
            if(!context.AllowInstall)return new(false,"Automatic installation is unavailable for this launch.",InstalledBuild:false);
            if(!OperatingSystem.IsWindows())return new(false,"Installation requires Windows.",InstalledBuild:false);
            string app=Canonical(context.ApplicationDirectory),exe=Canonical(context.ExecutablePath);
            if(!exe.Equals(Path.Combine(app,"HaloBattery.exe"),StringComparison.OrdinalIgnoreCase)||!File.Exists(exe)||!exe.Equals(runningExecutable(),StringComparison.OrdinalIgnoreCase))return new(false,"Running from source or a non-application executable.",InstalledBuild:false);
            if(Directory.Exists(Path.Combine(app,".git"))||File.Exists(Path.Combine(app,"halo_battery.pyw")))return new(false,"An updater cannot replace a source checkout.",InstalledBuild:false);
            // #925: RequireNoReparse throws InvalidDataException (not an IOException) for a junction. A Scoop install
            // runs through the apps\<name>\current junction and this probe runs while the tray starts, so an escaped
            // exception stopped every non-elevated start. Such a path only means "no automatic install"; it is a
            // Recheck refusal because the junction can go away (a temp folder moved back) without a newer release.
            // Other failures of the same calls (IOException, UnauthorizedAccessException) keep the outer catch.
            try { UpdatePathSafety.RequireNoReparse(app);UpdatePathSafety.RequireNoReparse(exe);UpdatePathSafety.RequireNoReparse(context.StagingDirectory); }
            catch(InvalidDataException error) { return new(false,error.Message,Recheck:true); }
            if(File.Exists(Path.Combine(app,JournalName)))return new(false,"Previous update cleanup or recovery is pending.");
            if(File.Exists(exe+".old")||Directory.Exists(Path.Combine(app,"_internal.old")))return new(false,"A previous update backup requires recovery.");
            // Source can_install verifies the directory with one exclusive, delete-on-close temporary file.
            string probe=Path.Combine(app,".halobattery-write-"+Guid.NewGuid().ToString("N")+".tmp");
            using(var writable=new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) { }
            return new(true,"");
        }
        // The reparse-point InvalidDataException is handled at its call above; nothing else in this block throws it.
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return new(false,error.Message); }
    }
    public async Task<bool> PrepareAndLaunchAsync(UpdateInstallRequest request,CancellationToken cancellationToken)
    {
        var eligible=GetEligibility(request.Context);if(!eligible.Allowed)throw new IOException(eligible.Reason);
        if(!UpdateVersionPolicy.IsAvailable(request.Release.Version,request.Context.CurrentVersion,request.Context.Channel))throw new InvalidDataException("Update is not newer than running application.");
        string app=Canonical(request.Context.ApplicationDirectory),payload=Canonical(request.PayloadDirectory),staging=Canonical(request.Context.StagingDirectory);
        string attempt=Path.GetDirectoryName(payload)??throw new InvalidDataException("Missing update attempt root.");
        if(!payload.Equals(Path.Combine(attempt,"payload"),StringComparison.OrdinalIgnoreCase)||!attempt.StartsWith(DirectoryPrefix(staging),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(attempt).StartsWith("attempt-",StringComparison.Ordinal))throw new InvalidDataException("Unowned update staging directory.");
        if(staging.StartsWith(DirectoryPrefix(app),StringComparison.OrdinalIgnoreCase)||app.StartsWith(DirectoryPrefix(staging),StringComparison.OrdinalIgnoreCase)||staging.Equals(app,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Staging overlaps application directory.");
        UpdatePathSafety.RequireNoReparse(payload);UpdatePathSafety.RequireNoReparse(attempt);
        string candidate=Path.Combine(payload,"HaloBattery.exe");
        if(!File.Exists(candidate)||!UpdateVersionPolicy.TryParse(FileVersionInfo.GetVersionInfo(candidate).FileVersion,out var fileVersion)||!UpdateVersionPolicy.TryParse(request.Release.Version,out var releaseVersion)||fileVersion.Major!=releaseVersion.Major||fileVersion.Minor!=releaseVersion.Minor||Math.Max(fileVersion.Build,0)!=Math.Max(releaseVersion.Build,0)||Math.Max(fileVersion.Revision,0)!=Math.Max(releaseVersion.Revision,0))throw new InvalidDataException("Native executable version does not match the release.");
        string profile=Canonical(request.Context.DataDirectory);
        if(profile.Contains('"')||profile.Any(c=>c<32))throw new InvalidDataException("Invalid restart profile path.");
        string identity=Guid.NewGuid().ToString("N");string backup=Path.Combine(app,".halobattery-backup-"+identity);
        string ready=Path.Combine(attempt,"runner.ready"),cancel=Path.Combine(attempt,"runner.cancel");
        var files=new JsonArray();var queue=new Queue<string>();queue.Enqueue(payload);
        while(queue.TryDequeue(out var directory))
        {
            UpdatePathSafety.RequireNoReparse(directory);
            foreach(var child in Directory.EnumerateDirectories(directory)){UpdatePathSafety.RequireNoReparse(child);queue.Enqueue(child);}
            foreach(var source in Directory.EnumerateFiles(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();UpdatePathSafety.RequireNoReparse(source);
                string relative=Path.GetRelativePath(payload,source).Replace('\\','/');UpdatePathSafety.ValidateRelative(relative);
                if(!IsProgramPayloadPath(relative))throw new InvalidDataException("Update payload is outside the owned native application layout.");
                string target=UpdatePathSafety.Child(app,relative);UpdatePathSafety.RequireNoReparse(target);
                string data=Canonical(request.Context.DataDirectory);
                if(!data.Equals(app,StringComparison.OrdinalIgnoreCase)&&(target.Equals(data,StringComparison.OrdinalIgnoreCase)||target.StartsWith(DirectoryPrefix(data),StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Update payload overlaps user profile.");
                if(Directory.Exists(target))throw new InvalidDataException("Update payload conflicts with an existing directory.");
                bool exists=File.Exists(target);
                files.Add((JsonNode)new JsonObject{["relative"]=relative,["sha256"]=Hash(source),["bytes"]=new FileInfo(source).Length,["existed"]=exists,["oldSha256"]=exists?Hash(target):""});
                if(files.Count>30000)throw new InvalidDataException("Too many update payload files.");
            }
        }
        using var current=Process.GetCurrentProcess();
        var state=new JsonObject{["format"]=1,["id"]=identity,["state"]="pending",["appDirectory"]=app,["executable"]=request.Context.ExecutablePath,["oldExeSha256"]=Hash(request.Context.ExecutablePath),["newExeSha256"]=Hash(candidate),["payloadDirectory"]=payload,["attemptDirectory"]=attempt,["backupDirectory"]=backup,["readyPath"]=ready,["cancelPath"]=cancel,["restartArguments"]=UpdateCommandLine.RestartArguments(profile),["processId"]=current.Id,["processStartTicks"]=current.StartTime.ToUniversalTime().Ticks,["version"]=request.Release.Version,["files"]=files};
        string scriptPath=Path.Combine(attempt,"runner.ps1"),manifestPath=Path.Combine(attempt,"runner.json"),journal=Path.Combine(app,JournalName);
        File.WriteAllText(scriptPath,RunnerScript,new UTF8Encoding(false));state["scriptSha256"]=Hash(scriptPath);
        string zip=Path.Combine(attempt,"release.zip");state["archiveSha256"]=File.Exists(zip)?Hash(zip):"";
        byte[] manifest=Encoding.UTF8.GetBytes(state.ToJsonString());
        using(var file=new FileStream(manifestPath,FileMode.CreateNew,FileAccess.Write,FileShare.None)){file.Write(manifest);file.Flush(true);}
        using(var file=new FileStream(journal,FileMode.CreateNew,FileAccess.Write,FileShare.None)){file.Write(manifest);file.Flush(true);}
        string shell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
        var start=new ProcessStartInfo(shell){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=attempt};
        foreach(string value in new[]{"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File",scriptPath,"-Manifest",manifestPath})start.ArgumentList.Add(value);
        using var runner=StartHelper(start,attempt,identity,journal,manifest);
        return await AwaitHandoffAsync(()=>runner.HasExited,ready,cancel,identity,journal,manifest,TimeSpan.FromSeconds(15),cancellationToken).ConfigureAwait(false);
    }
    /// <summary>Starts the helper and records its process identity beside the manifest, which is what
    /// startup recovery later reads. A helper that could not be started leaves no journal behind.</summary>
    internal static Process StartHelper(ProcessStartInfo start,string attempt,string identity,string journal,byte[] manifest,
        Func<ProcessStartInfo,Process?>? launch=null)
    {
        Process helper;
        try { helper=(launch??(info=>Process.Start(info)))(start)??throw new IOException("Could not start the trusted update helper."); }
        catch { RemoveUnstartedJournal(journal,manifest);throw; }
        WriteHelperIdentity(attempt,identity,helper);
        return helper;
    }
    /// <summary>Waits for the helper to signal ready. On any failure the cancel request is written; a
    /// helper that has already exited without signalling ready never reached a mutation, so its journal
    /// is removed at once while it is still the exact manifest this application wrote. A helper that is
    /// still running (timeout, caller cancellation) keeps its journal: only it may finish or fail it.</summary>
    internal static async Task<bool> AwaitHandoffAsync(Func<bool> helperExited,string ready,string cancel,string identity,
        string journal,byte[] manifest,TimeSpan timeout,CancellationToken cancellationToken)
    {
        bool exitedBeforeHandoff=false;
        try
        {
            var deadline=Stopwatch.StartNew();
            while(deadline.Elapsed<timeout)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if(File.Exists(ready)&&File.ReadAllText(ready).Trim()==identity)return true;
                if(helperExited()){exitedBeforeHandoff=true;throw new IOException("Update helper failed before handoff; application remains running.");}
                await Task.Delay(50,cancellationToken).ConfigureAwait(false);
            }
            throw new IOException("Update helper startup timed out; application remains running.");
        }
        catch
        {
            // The removal must not depend on the cancel write: the attempt folder may be gone or read-only.
            try
            {
                // Helper owns only this transaction. It observes cancellation before EVERY mutation and never kills the application.
                File.WriteAllText(cancel,identity,new UTF8Encoding(false));
            }
            finally
            {
                // If the helper could not record a terminal state either (a script policy stopped it before it
                // parsed the manifest), the journal left behind blocks every later update as "recovery is pending".
                if(exitedBeforeHandoff)RemoveUnstartedJournal(journal,manifest);
            }
            throw;
        }
    }
    internal static void RemoveUnstartedJournal(string journal,byte[] manifest)
    {
        try { if(File.Exists(journal)&&File.ReadAllBytes(journal).AsSpan().SequenceEqual(manifest))File.Delete(journal); }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException) { /* startup recovery handles it once the helper is known to have stopped */ }
    }
    // The helper's process identity, recorded by the application that started it. Startup recovery reads
    // it to know whether that exact process still exists; a journal's age says nothing about that.
    internal static void WriteHelperIdentity(string attempt,string identity,Process helper)
    {
        try { WriteHelperIdentity(attempt,identity,helper.Id,helper.StartTime.ToUniversalTime().Ticks); }
        catch(Exception error) when(error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { /* recovery then relies on runner.ready alone */ }
    }
    internal static void WriteHelperIdentity(string attempt,string identity,int processId,long startTicks)
    {
        try { File.WriteAllText(Path.Combine(attempt,HelperIdentityName),new JsonObject{["id"]=identity,["processId"]=processId,["startTicks"]=startTicks}.ToJsonString(),new UTF8Encoding(false)); }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException) { }
    }
    /// <summary>True: the recorded helper process no longer exists. False: it is still running.
    /// Null: there is no usable record for this transaction, or its process cannot be inspected.</summary>
    internal static bool? HelperStopped(string attempt,string identity,Func<int,long,bool?> alive)
    {
        try
        {
            string path=Path.Combine(attempt,HelperIdentityName);
            if(!File.Exists(path)||new FileInfo(path).Length>4096)return null;
            UpdatePathSafety.RequireNoReparse(path);
            if(JsonNode.Parse(File.ReadAllText(path,Encoding.UTF8)) is not JsonObject record||record["id"]?.GetValue<string>()!=identity)return null;
            return alive(record["processId"]!.GetValue<int>(),record["startTicks"]!.GetValue<long>()) is bool running?!running:null;
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or FormatException or NullReferenceException or InvalidDataException) { return null; }
    }
    internal static bool? ProcessAlive(int processId,long startTicks)=>ProcessAlive(processId,startTicks,BootTicksUtc());
    /// <summary>True only for the exact recorded process. Null when whatever holds the id cannot be
    /// inspected and nothing else settles it.</summary>
    internal static bool? ProcessAlive(int processId,long startTicks,long bootTicksUtc)
    {
        try { using var process=Process.GetProcessById(processId);return process.StartTime.ToUniversalTime().Ticks==startTicks&&!process.HasExited; }
        catch(ArgumentException) { return false; } // No process has this id.
        catch(InvalidOperationException) { return false; } // It exited while being inspected.
        catch(System.ComponentModel.Win32Exception)
        {
            // The id now belongs to a process this user may not open. The helper is always started by this
            // user and never elevated, so that is not the helper, but it is not proof by itself either. A
            // helper recorded before this boot cannot be running (the power-loss case); otherwise the
            // caller falls back to the ready rule, as if there were no record.
            return startTicks<bootTicksUtc?false:null;
        }
    }
    internal static long BootTicksUtc()=>DateTime.UtcNow.Ticks-TimeSpan.FromMilliseconds(Environment.TickCount64).Ticks;
    /// <summary>Startup recovery's cancel request for an abandoned pending transaction. The attempt folder is checked
    /// before this; the marker itself is checked here too (#957 review): a marker that is a reparse point is refused
    /// with InvalidDataException before anything is written, and the caller then keeps the journal like any other
    /// uncertain recovery path.</summary>
    internal static void RequestCancel(string attempt,string identity)
    {
        string marker=Path.Combine(attempt,"runner.cancel");
        UpdatePathSafety.RequireNoReparse(marker);
        File.WriteAllText(marker,identity,new UTF8Encoding(false));
    }
    public async Task CleanupCompletedAsync(UpdateRuntimeContext context,CancellationToken cancellationToken)
    {
        if(security.IsElevated)return; // Retain recovery evidence for the next normal launch.
        if(!context.AllowInstall)return; // QA/read-only launches must never mutate application rollback/staging.
        string app=Canonical(context.ApplicationDirectory),journal=Path.Combine(app,JournalName);
        if(!File.Exists(journal))return;
        try
        {
            UpdatePathSafety.RequireNoReparse(journal);
            if(new FileInfo(journal).Length>16*1024*1024)return;
            if(JsonNode.Parse(File.ReadAllText(journal,Encoding.UTF8)) is not JsonObject record)return;
            if(record["schema"] is not null)
            {
                if(await LegacyPythonUpdateCleanup.TryCleanupAsync(context,record,journal,commitCleanup,cancellationToken).ConfigureAwait(false))
                    InstalledUpdateVersion.TrySync(context,installedVersions,runningExecutable());
                return;
            }
            string Read(string key)=>record[key]?.GetValue<string>()??"";
            string state=Read("state");
            // Only the helper moves a journal out of "pending". One that died first (killed, power loss, a
            // script policy) used to leave it there for good, and eligibility then refused every update.
            bool abandonedPending=state=="pending";
            if(state is not ("installed" or "rolled_back" or "failed" or "pending"))return;
            if(abandonedPending&&(Read("id").Length!=32||!Read("id").All(char.IsAsciiHexDigitLower)))return;
            if(!Read("appDirectory").Equals(app,StringComparison.OrdinalIgnoreCase)||!Read("executable").Equals(context.ExecutablePath,StringComparison.OrdinalIgnoreCase))return;
            string expected=Read(state=="installed"?"newExeSha256":"oldExeSha256");
            if(!UpdatePackageClient.ValidDigest(expected)||!Hash(context.ExecutablePath).Equals(expected,StringComparison.OrdinalIgnoreCase))return;
            string backup=Canonical(Read("backupDirectory"));
            if(!backup.Equals(Path.Combine(app,".halobattery-backup-"+Read("id")),StringComparison.OrdinalIgnoreCase))return;
            string attempt=Canonical(Read("attemptDirectory")),staging=Canonical(context.StagingDirectory);
            if(!attempt.StartsWith(DirectoryPrefix(staging),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(attempt).StartsWith("attempt-",StringComparison.Ordinal))return;
            UpdatePathSafety.RequireNoReparse(backup);UpdatePathSafety.RequireNoReparse(attempt);
            if(abandonedPending)
            {
                // Recovery may read the targets and delete backups only once the helper can no longer change
                // them. The cancel file is a request, not an acknowledgement, so it is never the evidence:
                // - its recorded process no longer exists: it has stopped;
                // - no record, and no runner.ready after the cancel request: the runner writes ready before
                //   its first mutation and checks cancel again after writing it, so it cannot reach a move;
                // - otherwise it may be mid-swap or rolling back: leave journal, backups and staging alone.
                if(Directory.Exists(attempt))RequestCancel(attempt,Read("id"));
                bool? stopped=HelperStopped(attempt,Read("id"),helperAlive);
                if(stopped==false)return;
                if(stopped is null)
                {
                    string ready=Path.Combine(attempt,"runner.ready");
                    if(!Directory.Exists(attempt)||File.Exists(ready))return;
                }
                // Hold the transaction to the "failed" rule below: every target must still be the old file.
                // A half-swapped installation fails that rule and stays blocked for manual recovery.
                state="failed";
            }
            if(record["files"] is not JsonArray files||files.Count>30000)return;
            var remove=new List<string>();
            foreach(var row in files.OfType<JsonObject>())
            {
                cancellationToken.ThrowIfCancellationRequested();string relative=row["relative"]!.GetValue<string>();
                if(!IsProgramPayloadPath(relative))return;
                string target=UpdatePathSafety.Child(app,relative),old=UpdatePathSafety.Child(backup,relative),source=UpdatePathSafety.Child(Path.Combine(attempt,"payload"),relative);
                foreach(var path in new[]{target,old,source})UpdatePathSafety.RequireNoReparse(path);
                string newHash=row["sha256"]!.GetValue<string>(),oldHash=row["oldSha256"]!.GetValue<string>();bool existed=row["existed"]!.GetValue<bool>();
                if(state=="installed" && (!File.Exists(target)||Hash(target)!=newHash))return;
                if(state is "rolled_back" or "failed")
                {
                    if(existed && (!File.Exists(target)||Hash(target)!=oldHash))return;
                    if(!existed && File.Exists(target))return;
                }
                if(File.Exists(old)){if(!existed||Hash(old)!=oldHash)return;remove.Add(old);}
                if(File.Exists(source)){if(Hash(source)!=newHash)return;remove.Add(source);}
                if(abandonedPending)
                {
                    // A helper that died during its copy leaves this partial file next to the target. Its name
                    // carries the transaction id, only the runner creates it, and the runner's own rollback
                    // deletes the same file.
                    string partial=target+".halobattery-"+Read("id")+".tmp";
                    if(File.Exists(partial)){UpdatePathSafety.RequireNoReparse(partial);remove.Add(partial);}
                }
            }
            string script=Path.Combine(attempt,"runner.ps1"),zip=Path.Combine(attempt,"release.zip");
            if(File.Exists(script)){if(Hash(script)!=Read("scriptSha256"))return;remove.Add(script);}
            if(File.Exists(zip)){if(Hash(zip)!=Read("archiveSha256"))return;remove.Add(zip);}
            foreach(string path in remove){cancellationToken.ThrowIfCancellationRequested();UpdatePathSafety.RequireNoReparse(path);File.Delete(path);}
            // Small immutable intent/ready records can remain for diagnosis. No directories or unrelated files are removed.
            // Keep the terminal journal until its config recovery pointer has been durably consumed.
            // A failed commit leaves sufficient evidence to verify/retry on the next startup.
            if(commitCleanup is not null && !await commitCleanup(new(state,attempt),cancellationToken).ConfigureAwait(false))return;
            File.Delete(journal);
            if(state=="installed")InstalledUpdateVersion.TrySync(context,installedVersions,runningExecutable());
        }
        catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException) { /* Refuse uncertain cleanup; eligibility remains blocked for recovery. */ }
        return;
    }

    public const string RollbackRestartScript = """
function Restart-RestoredApplication([string]$failure) {
 # Payload restoration has already succeeded. Journal persistence must not prevent restart.
 try { Save-State 'rolled_back' $failure } catch { }
 Start-Application
}
""";

    public const string RunnerScript = """
param([Parameter(Mandatory=$true)][string]$Manifest)
$ErrorActionPreference='Stop'
$record=$null
function Assert-Path([string]$path) {
 $part=[IO.Path]::GetFullPath($path)
 while ($part) {
  if (([IO.File]::Exists($part) -or [IO.Directory]::Exists($part)) -and (([IO.File]::GetAttributes($part) -band [IO.FileAttributes]::ReparsePoint) -ne 0)) {throw 'Reparse path refused'}
  $part=[IO.Path]::GetDirectoryName($part)
 }
}
function Child([string]$root,[string]$relative) {
 if (!$relative -or $relative.Contains('\') -or $relative.Contains(':') -or [IO.Path]::IsPathRooted($relative)) {throw 'Unsafe relative path'}
 foreach($piece in $relative.Split('/')) {if(!$piece -or $piece -eq '.' -or $piece -eq '..' -or $piece.EndsWith('.') -or $piece.EndsWith(' ')){throw 'Unsafe path component'}}
 $full=[IO.Path]::GetFullPath([IO.Path]::Combine($root,$relative.Replace('/',[IO.Path]::DirectorySeparatorChar)))
 if(!$full.StartsWith($root.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Path escapes root'}
 Assert-Path $full
 return $full
}
function Hash([string]$path) {
 # Get-FileHash may be unavailable when the parent inherited another PowerShell version's module path.
 $sha=[Security.Cryptography.SHA256]::Create()
 try {
  $stream=[IO.File]::OpenRead($path)
  try {return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant()}
  finally {$stream.Dispose()}
 } finally {$sha.Dispose()}
}
function Save-State([string]$value,[string]$errorText='') {
 $record.state=$value
 $record | Add-Member -NotePropertyName error -NotePropertyValue $errorText -Force
 $tmp=$journal+'.tmp'
 [IO.File]::WriteAllText($tmp,($record|ConvertTo-Json -Depth 12),(New-Object Text.UTF8Encoding($false)))
 # Windows PowerShell 5.1 binds $null to an empty backup path for this string parameter.
 [IO.File]::Replace($tmp,$journal,[NullString]::Value)
}
function Check-Cancel {if([IO.File]::Exists($record.cancelPath)){throw 'Update handoff cancelled'}}
function Move-Retry([string]$from,[string]$to) {
 $until=[DateTime]::UtcNow.AddSeconds(10)
 while($true) {try{[IO.File]::Move($from,$to);return}catch{if([DateTime]::UtcNow -ge $until){throw};Start-Sleep -Milliseconds 100}}
}
function Start-Application {
 $start=New-Object Diagnostics.ProcessStartInfo
 $start.FileName=$record.executable;$start.Arguments=$record.restartArguments;$start.WorkingDirectory=$app;$start.UseShellExecute=$false;$start.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
 $started=[Diagnostics.Process]::Start($start)
 if(!$started){throw 'Application executable did not start'}
 $started.Dispose()
}
""" + "\n" + RollbackRestartScript + "\n" + """
try {
 Assert-Path $Manifest
 $record=[IO.File]::ReadAllText($Manifest)|ConvertFrom-Json
 if($record.format -ne 1 -or $record.id -notmatch '^[a-f0-9]{32}$'){throw 'Invalid transaction identity'}
 $app=[IO.Path]::GetFullPath($record.appDirectory)
 $volumeRoot=[IO.Path]::GetPathRoot($app)
 if($app.Length -gt $volumeRoot.Length){$app=$app.TrimEnd('\')}
 $journal=[IO.Path]::Combine($app,'.halobattery-update.json')
 Assert-Path $app;Assert-Path $record.payloadDirectory;Assert-Path $record.backupDirectory;Assert-Path $journal
 if($record.backupDirectory -ne [IO.Path]::Combine($app,'.halobattery-backup-'+$record.id)){throw 'Invalid backup root'}
 if((Hash $record.executable) -ne $record.oldExeSha256){throw 'Running executable changed'}
 if((Hash $PSCommandPath) -ne $record.scriptSha256){throw 'Trusted helper changed'}
 foreach($file in $record.files) {
  $source=Child $record.payloadDirectory $file.relative
  $target=Child $app $file.relative
  if((Hash $source) -ne $file.sha256){throw 'Staged payload changed'}
  if($file.existed){if(!(Test-Path -LiteralPath $target -PathType Leaf) -or (Hash $target) -ne $file.oldSha256){throw 'Installed payload changed'}}
  elseif(Test-Path -LiteralPath $target){throw 'New payload path is occupied'}
 }
 Check-Cancel
 [IO.File]::WriteAllText($record.readyPath,$record.id,(New-Object Text.UTF8Encoding($false)))
 # Covers the tray's slowest exit: 20 s shutdown acknowledgement, 25 s exit allowance and 5 s to
 # observe an unresponsive Settings child end after its job is closed. A shorter wait gave up first,
 # and the tray then exited anyway: no update and no running application.
 $deadline=[DateTime]::UtcNow.AddSeconds(75)
 while($true) {
  Check-Cancel
  $running=$null
  try{$running=[Diagnostics.Process]::GetProcessById([int]$record.processId)}catch [ArgumentException]{}
  if(!$running){break}
  try {
   if($running.StartTime.ToUniversalTime().Ticks -ne [long]$record.processStartTicks){break}
   if($running.HasExited){break}
   if([DateTime]::UtcNow -ge $deadline){throw 'Application exit was not confirmed'}
  }finally{$running.Dispose()}
  Start-Sleep -Milliseconds 100
 }
 Check-Cancel
 # Validate every target again after the original process has exited. No other process is terminated.
 foreach($file in $record.files) {
  $target=Child $app $file.relative
  if($file.existed){if((Hash $target) -ne $file.oldSha256){throw 'Installed payload changed before swap'}}elseif(Test-Path -LiteralPath $target){throw 'New payload path became occupied'}
 }
 $completed=New-Object 'Collections.Generic.List[object]'
 try {
  foreach($file in $record.files) {
   Check-Cancel
   $source=Child $record.payloadDirectory $file.relative;$target=Child $app $file.relative;$saved=Child $record.backupDirectory $file.relative
   if((Hash $source) -ne $file.sha256){throw 'Staged payload changed before swap'}
   [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))|Out-Null
   if($file.existed){[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($saved))|Out-Null;Move-Retry $target $saved}
   $completed.Add($file)
   $temporary=$target+'.halobattery-'+$record.id+'.tmp'
   Assert-Path $temporary
   [IO.File]::Copy($source,$temporary,$false)
   if((Hash $temporary) -ne $file.sha256){throw 'Payload copy changed'}
   Move-Retry $temporary $target
  }
  Save-State 'installed'
  Start-Application
 } catch {
  $failure=$_.Exception.Message
  for($index=$completed.Count-1;$index -ge 0;$index--) {
   $file=$completed[$index];$target=Child $app $file.relative;$saved=Child $record.backupDirectory $file.relative
   if([IO.File]::Exists($target)) {if((Hash $target) -ne $file.sha256){throw 'Rollback refused to remove changed payload'};[IO.File]::Delete($target)}
   $temporary=$target+'.halobattery-'+$record.id+'.tmp'
   if([IO.File]::Exists($temporary)){Assert-Path $temporary;[IO.File]::Delete($temporary)}
   if($file.existed){if((Hash $saved) -ne $file.oldSha256){throw 'Rollback backup changed'};Move-Retry $saved $target}
  }
  Restart-RestoredApplication $failure
 }
} catch {
 if($record -and $journal -and [IO.File]::Exists($journal)) {try{Save-State 'failed' $_.Exception.Message}catch{}}
 exit 1
}
exit 0
""";
}
