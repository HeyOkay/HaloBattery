using System.Text.Json.Nodes;

namespace HaloBattery.Core.Updates;

/// <summary>
/// Owner-lifetime updater. Source semantics: halo_battery.pyw:3336-3535 and halo/updates.py.
/// The application actor alone commits config. New auto-install preference is false by default.
/// </summary>
public sealed class ApplicationUpdateService : IDisposable
{
    private static readonly TimeSpan Daily = TimeSpan.FromDays(1);
    private readonly object gate = new();
    private readonly UpdateRuntimeContext context;
    private readonly UpdateServiceCallbacks callbacks;
    private readonly UpdatePackageClient client;
    private readonly IUpdateInstaller installer;
    private readonly TimeProvider clock;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim operation = new(1,1);
    private readonly SemaphoreSlim wake = new(0,1);
    private UpdatePreferences preferences;
    private ApplicationUpdateSnapshot snapshot;
    private Task? scheduler;
    private CancellationTokenSource? activeInstall;
    private bool automaticInstall;
    private bool disposed;
    public event Action<ApplicationUpdateSnapshot>? SnapshotChanged;
    public ApplicationUpdateSnapshot Snapshot { get { lock(gate) return snapshot; } }

    public ApplicationUpdateService(UpdateRuntimeContext context, UpdateServiceCallbacks callbacks,
        UpdatePreferences? preferences = null, HttpClient? http = null, IUpdateInstaller? installer = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(context); ArgumentNullException.ThrowIfNull(callbacks);
        if (!UpdateVersionPolicy.TryParse(context.CurrentVersion,out _) || context.Channel is not ("stable" or "pre-release")) throw new ArgumentException("Invalid running update version/channel.",nameof(context));
        this.context=context; this.callbacks=callbacks; this.preferences=preferences??new(); this.clock=clock??TimeProvider.System;
        client=new(context.CurrentVersion,http);this.installer=installer??new WindowsUpdateInstaller(CommitVerifiedCleanupAsync);
        var eligible=this.installer.GetEligibility(context);
        UpdateReleaseInfo? offer=null;
        if (this.preferences.CheckEnabled && this.preferences.CachedRepo==UpdatePackageClient.Repository && UpdateVersionPolicy.IsAvailable(this.preferences.CachedVersion,context.CurrentVersion,context.Channel))
        {
            if (Uri.TryCreate(this.preferences.CachedUrl,UriKind.Absolute,out var cached) && cached.Scheme==Uri.UriSchemeHttps && cached.UserInfo.Length==0)
                offer=new(this.preferences.CachedVersion,cached,"","",null,0,"","",null);
        }
        if (this.preferences.CachedRepo!=UpdatePackageClient.Repository) this.preferences=this.preferences with {LastCheckUnixSeconds=0,CachedVersion="",CachedUrl="",NotifiedVersion=""};
        snapshot=new(offer?.Version??"",null,eligible.Allowed,offer is null?"idle":"available","",offer,eligible.Reason);
    }
    private Task<bool> CommitVerifiedCleanupAsync(UpdateCleanupResult result,CancellationToken token) =>
        callbacks.CommitAsync(new("cleanup",new JsonObject(),new[]{"update_staging"})
            {ExpectedStagingDirectory=result.StagingDirectory},token);

    public void Configure(bool checkEnabled,bool autoInstallEnabled)
    {
        lock(gate)
        {
            if(disposed)return;
            bool enabled=!preferences.CheckEnabled && checkEnabled;
            preferences=preferences with {CheckEnabled=checkEnabled,AutoInstallEnabled=autoInstallEnabled,LastCheckUnixSeconds=enabled?0:preferences.LastCheckUnixSeconds};
            if (!autoInstallEnabled && automaticInstall) activeInstall?.Cancel();
            if (!checkEnabled && snapshot.Progress is null) snapshot=snapshot with {Version="",Release=null,Status="idle",Message=""};
        }
        Publish(Snapshot); Wake();
    }
    public void StartScheduler()
    {
        lock(gate) { if(disposed||scheduler is not null)return; scheduler=Task.Run(ScheduleAsync); }
    }
    private void Wake() { try { if(wake.CurrentCount==0)wake.Release(); } catch(SemaphoreFullException) { } }
    private async Task ScheduleAsync()
    {
        var token=lifetime.Token;
        try
        {
            await installer.CleanupCompletedAsync(context,token).ConfigureAwait(false);
            var eligibility=installer.GetEligibility(context);
            Publish(Snapshot with {InstallOk=eligibility.Allowed,InstallReason=eligibility.Reason});
            await Task.Delay(TimeSpan.FromSeconds(30),clock,token).ConfigureAwait(false);
            while(!token.IsCancellationRequested)
            {
                UpdatePreferences prefs;lock(gate)prefs=preferences;
                double now=clock.GetUtcNow().ToUnixTimeMilliseconds()/1000d;
                double last=double.IsFinite(prefs.LastCheckUnixSeconds)?prefs.LastCheckUnixSeconds:0;
                if(prefs.CheckEnabled && now-last>=Daily.TotalSeconds) await CheckAsync(false,token).ConfigureAwait(false);
                await wake.WaitAsync(TimeSpan.FromHours(1),token).ConfigureAwait(false);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { }
        catch(Exception error) { Publish(Snapshot with {Status="error",Message=error.Message}); }
    }
    public async Task<ApplicationUpdateSnapshot> CheckAsync(bool manual=true,CancellationToken cancellationToken=default)
    {
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token,cancellationToken);
        var token=linked.Token; bool auto=false;
        await operation.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Publish(Snapshot with {Status="checking",Message="",Progress=null});
            var release=await client.FetchLatestAsync(token).ConfigureAwait(false);
            bool available=UpdateVersionPolicy.IsAvailable(release.Version,context.CurrentVersion,context.Channel);
            UpdatePreferences before;lock(gate)before=preferences;
            double now=clock.GetUtcNow().ToUnixTimeMilliseconds()/1000d;
            bool notify=available && (manual || before.NotifiedVersion!=release.Version);
            var values=new JsonObject { ["update_last"]=now,["update_latest"]=release.Version,["update_url"]=release.ReleaseUri.AbsoluteUri,["update_repo"]=UpdatePackageClient.Repository };
            if(notify) values["update_notified"]=release.Version;
            if(!await callbacks.CommitAsync(new("check",values,Array.Empty<string>()),token).ConfigureAwait(false)) throw new IOException("Update check result was not saved.");
            lock(gate) { preferences=preferences with {LastCheckUnixSeconds=now,CachedVersion=release.Version,CachedUrl=release.ReleaseUri.AbsoluteUri,CachedRepo=UpdatePackageClient.Repository,NotifiedVersion=notify?release.Version:preferences.NotifiedVersion};auto=preferences.AutoInstallEnabled && available; }
            var eligible=installer.GetEligibility(context);
            Publish(new(available?release.Version:"",null,eligible.Allowed,available?"available":"current","",available?release:null,eligible.Reason));
            if(notify) Notice(new("update",release.Version));
            else if(manual && !available) Notice(new("notification.update_current",context.CurrentVersion));
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { Publish(Snapshot with {Status="idle",Progress=null});throw; }
        catch(Exception error)
        {
            double retry=clock.GetUtcNow().ToUnixTimeMilliseconds()/1000d-Daily.TotalSeconds+3*3600;
            if(!token.IsCancellationRequested)
            {
                try { if(await callbacks.CommitAsync(new("check-failed",new JsonObject{["update_last"]=retry},Array.Empty<string>()),token).ConfigureAwait(false)) lock(gate)preferences=preferences with {LastCheckUnixSeconds=retry}; }
                catch(Exception commitError) when(commitError is not OperationCanceledException) { error=new IOException(error.Message+"; could not save retry: "+commitError.Message,error); }
            }
            Publish(Snapshot with {Status="error",Message=error.Message,Progress=null});
            if(manual)Notice(new("notification.update_check_failed",context.CurrentVersion,error.Message));
        }
        finally { operation.Release(); }
        if(auto)await StartUpdateCoreAsync(true,token).ConfigureAwait(false);
        return Snapshot;
    }
    public Task<bool> StartUpdateAsync(CancellationToken cancellationToken=default)=>StartUpdateCoreAsync(false,cancellationToken);
    private async Task<bool> StartUpdateCoreAsync(bool automatic,CancellationToken cancellationToken)
    {
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token,cancellationToken);
        var token=linked.Token;
        if(!await operation.WaitAsync(0,token).ConfigureAwait(false))return false;
        string? attempt=null;bool launched=false;bool intentSaved=false;
        try
        {
            lock(gate) { if(disposed || automatic && !preferences.AutoInstallEnabled)return false;activeInstall=linked;automaticInstall=automatic; }
            var eligible=installer.GetEligibility(context);
            if(!eligible.Allowed)
            {
                Publish(Snapshot with {InstallOk=false,InstallReason=eligible.Reason});
                if(!automatic)callbacks.OpenRelease(Snapshot.Release?.ReleaseUri??new Uri(UpdatePackageClient.ReleasesUrl));
                return false;
            }
            var release=Snapshot.Release;
            if(release is null || release.ArchiveUri is null)release=await client.FetchLatestAsync(token).ConfigureAwait(false);
            if(!UpdateVersionPolicy.IsAvailable(release.Version,context.CurrentVersion,context.Channel)) { Publish(new("",null,true,"current","",null,""));return false; }
            Publish(new(release.Version,0,true,"downloading","",release,""));Notice(new("notification.update_downloading",release.Version));
            UpdatePathSafety.RequireNoReparse(context.StagingDirectory);
            string application=Path.GetFullPath(context.ApplicationDirectory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            string staging=Path.GetFullPath(context.StagingDirectory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            if(staging.StartsWith(application,StringComparison.OrdinalIgnoreCase)||application.StartsWith(staging,StringComparison.OrdinalIgnoreCase))throw new IOException("Update staging overlaps application files.");
            Directory.CreateDirectory(staging);attempt=Path.Combine(staging,"attempt-"+Guid.NewGuid().ToString("N"));
            string payload=await client.DownloadAndExtractAsync(release,attempt,p=>Publish(Snapshot with {Progress=p}),token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var values=new JsonObject { ["update_from"]=context.CurrentVersion,["update_target"]=release.Version,["update_staging"]=attempt,["whats_new_notes"]=new JsonObject{["version"]=release.Version,["notes"]=release.Notes,["url"]=release.ReleaseUri.AbsoluteUri,["date"]=release.Published} };
            if(!await callbacks.CommitAsync(new("install",values,Array.Empty<string>()),token).ConfigureAwait(false))throw new IOException("Update installation intent was not saved.");
            intentSaved=true;token.ThrowIfCancellationRequested();
            launched=await installer.PrepareAndLaunchAsync(new(context,release,payload),token).ConfigureAwait(false);
            if(!launched)throw new IOException("The trusted update runner did not acknowledge startup.");
            Publish(Snapshot with {Status="installing",Progress=100}); callbacks.RequestExit();return true;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { Publish(Snapshot with {Status="idle",Progress=null});return false; }
        catch(Exception error)
        {
            Publish(Snapshot with {Status="error",Message=error.Message,Progress=null});Notice(new("notification.update_failed",Snapshot.Version,error.Message));
            if(!automatic)callbacks.OpenRelease(Snapshot.Release?.ReleaseUri??new Uri(UpdatePackageClient.ReleasesUrl));return false;
        }
        finally
        {
            // A launched runner owns its transaction and staging; never remove its recovery inputs.
            if(!launched && intentSaved)
            {
                try { await callbacks.CommitAsync(new("install-failed",new JsonObject(),new[]{"update_from","update_target","whats_new_notes","update_staging"}),CancellationToken.None).ConfigureAwait(false); }
                catch(Exception) { /* Persisted intent remains for startup failure reporting; no installation was launched. */ }
            }
            if(!launched && attempt is not null && !File.Exists(Path.Combine(context.ApplicationDirectory,WindowsUpdateInstaller.JournalName)))CleanupAttempt(attempt,context.StagingDirectory);
            lock(gate) { activeInstall=null;automaticInstall=false; }
            operation.Release();
        }
    }
    private void Notice(UpdateNotice notice) { try { callbacks.Notify?.Invoke(notice); } catch(Exception) { /* Notification delivery must not change update transaction outcome. */ } }
    private void Publish(ApplicationUpdateSnapshot value)
    {
        Action<ApplicationUpdateSnapshot>? changed;
        lock(gate){if(disposed)return;snapshot=value;changed=SnapshotChanged;}
        if(changed is null)return;
        foreach(Action<ApplicationUpdateSnapshot> subscriber in changed.GetInvocationList()) { try{subscriber(value);}catch(Exception){/* UI shutdown cannot fail the update worker. */} }
    }
    private static void CleanupAttempt(string attempt,string staging)
    {
        try
        {
            string allowed=Path.GetFullPath(staging).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            string target=Path.GetFullPath(attempt);
            if(!target.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(target).StartsWith("attempt-",StringComparison.Ordinal))return;
            UpdatePathSafety.RequireNoReparse(target);if(!Directory.Exists(target))return;
            var directories=new List<string>();var queue=new Queue<string>();queue.Enqueue(target);
            while(queue.TryDequeue(out var directory))
            {
                UpdatePathSafety.RequireNoReparse(directory);directories.Add(directory);
                foreach(var file in Directory.EnumerateFiles(directory)){UpdatePathSafety.RequireNoReparse(file);File.Delete(file);}
                foreach(var child in Directory.EnumerateDirectories(directory)){UpdatePathSafety.RequireNoReparse(child);queue.Enqueue(child);}
            }
            for(int i=directories.Count-1;i>=0;i--)Directory.Delete(directories[i],false);
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException) { }
    }
    public void Dispose()
    {
        lock(gate){if(disposed)return;disposed=true;SnapshotChanged=null;lifetime.Cancel();activeInstall?.Cancel();}
        // Cancellation is nonblocking; disposing the client only after the serialized operations drain avoids a late response race.
        _=ReleaseClientAsync();
    }
    private async Task ReleaseClientAsync(){await operation.WaitAsync().ConfigureAwait(false);try{client.Dispose();}finally{operation.Release();}}
}
