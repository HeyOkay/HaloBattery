using System.Text.Json.Nodes;

namespace HaloBattery.Core.Updates;

/// <summary>
/// Owner-lifetime updater. Source semantics: halo_battery.pyw:3336-3535 and halo/updates.py.
/// The application actor alone commits config. Automatic installation ("update_auto") is false by default.
/// Opt-in automatic updates, in-app failure reporting and the retry policy follow HeyOkay/HaloBattery
/// 7e2fd0b2 (#631) and 449a85f8 (#634): halo_battery.pyw App.maybe_auto_update/start_update/
/// _wait_automatic_update/install_update.
/// </summary>
public sealed class ApplicationUpdateService : IDisposable
{
    private static readonly TimeSpan Daily = TimeSpan.FromDays(1);
    // Python update_loop: wait 30 s while an automatic update is pending, an hour otherwise (#631).
    private static readonly TimeSpan AutomaticPoll = TimeSpan.FromSeconds(30);
    private readonly object gate = new();
    private readonly UpdateRuntimeContext context;
    private readonly UpdateServiceCallbacks callbacks;
    private readonly UpdatePackageClient client;
    private readonly IUpdateInstaller installer;
    private readonly TimeProvider clock;
    private readonly UpdateProcessSecurity security;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim operation = new(1,1);
    private readonly SemaphoreSlim wake = new(0,1);
    private UpdatePreferences preferences;
    private ApplicationUpdateSnapshot snapshot;
    private Task? scheduler;
    private CancellationTokenSource? activeInstall;
    private bool automaticInstall;
    private bool automaticRunning;
    private bool handoff;
    private bool disposed;
    // #925: the offer an automatic attempt left alone after a Recheck refusal (junction on the app or staging path).
    // Memory only, never saved: the scheduler's 30 s passes skip it, and the next completed update check clears it.
    private string? recheckVersion;
    public event Action<ApplicationUpdateSnapshot>? SnapshotChanged;
    public ApplicationUpdateSnapshot Snapshot { get { lock(gate) return snapshot; } }
    /// <summary>Python App._update_handoff: the intent is being saved or the runner started; Settings must not open.</summary>
    public bool HandoffActive { get { lock(gate) return handoff; } }
    /// <summary>Readiness poll while an automatic update waits (Python stop_evt.wait(30)); tests shorten it.</summary>
    internal TimeSpan AutomaticWaitInterval { get; set; } = AutomaticPoll;
    /// <summary>The background automatic attempt last started by a check or the scheduler (Python's install thread).</summary>
    internal Task AutomaticAttempt { get; private set; } = Task.CompletedTask;

    public ApplicationUpdateService(UpdateRuntimeContext context, UpdateServiceCallbacks callbacks,
        UpdatePreferences? preferences = null, HttpClient? http = null, IUpdateInstaller? installer = null, TimeProvider? clock = null)
        : this(UpdateProcessSecurity.Current, context, callbacks, preferences, http, installer, clock) { }
    internal ApplicationUpdateService(UpdateProcessSecurity security, UpdateRuntimeContext context, UpdateServiceCallbacks callbacks,
        UpdatePreferences? preferences = null, HttpClient? http = null, IUpdateInstaller? installer = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(context); ArgumentNullException.ThrowIfNull(callbacks);
        if (!UpdateVersionPolicy.TryParse(context.CurrentVersion,out _) || context.Channel is not ("stable" or "pre-release")) throw new ArgumentException("Invalid running update version/channel.",nameof(context));
        this.context=context; this.callbacks=callbacks; this.preferences=preferences??new(); this.clock=clock??TimeProvider.System;this.security=security;
        client=new(context.CurrentVersion,http);this.installer=installer??new WindowsUpdateInstaller(CommitVerifiedCleanupAsync,new WindowsInstalledVersionRegistry(),()=>Environment.ProcessPath,security);
        var eligible=this.installer.GetEligibility(context);
        UpdateReleaseInfo? offer=null;
        if (!security.IsElevated && this.preferences.CheckEnabled && this.preferences.CachedRepo==UpdatePackageClient.Repository && UpdateVersionPolicy.IsAvailable(this.preferences.CachedVersion,context.CurrentVersion,context.Channel))
        {
            if (Uri.TryCreate(this.preferences.CachedUrl,UriKind.Absolute,out var cached) && cached.Scheme==Uri.UriSchemeHttps && cached.UserInfo.Length==0)
                offer=new(this.preferences.CachedVersion,cached,"","",null,0,"","",null);
        }
        if (this.preferences.CachedRepo!=UpdatePackageClient.Repository) this.preferences=this.preferences with {LastCheckUnixSeconds=0,CachedVersion="",CachedUrl="",NotifiedVersion=""};
        snapshot=new(offer?.Version??"",null,eligible.Allowed,offer is null?"idle":"available","",offer,eligible.Reason);
        if(security.IsElevated)snapshot=new("",null,false,"blocked-elevated","",null,"notification.update_blocked_elevated");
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
            // #631: turning the option (or update checks) off cancels the automatic handoff.
            if ((!autoInstallEnabled || !checkEnabled) && automaticInstall) activeInstall?.Cancel();
            if (!security.IsElevated && !checkEnabled && snapshot.Progress is null) snapshot=snapshot with {Version="",Release=null,Status="idle",Message=""};
        }
        Publish(Snapshot); Wake();
    }
    /// <summary>Synchronize "update_auto_failure" after the owner changed it (startup recovery, run_after_update).</summary>
    public void SetAutoFailure(bool present,JsonNode? record)
    {
        lock(gate)
        {
            if(disposed)return;
            preferences=preferences with {HasAutoFailure=present,AutoFailure=present?record?.DeepClone():null};
        }
        Wake();
    }
    public void StartScheduler()
    {
        lock(gate) { if(disposed||scheduler is not null||security.IsElevated)return; scheduler=Task.Run(ScheduleAsync); }
    }
    private void Wake() { try { if(wake.CurrentCount==0)wake.Release(); } catch(SemaphoreFullException) { } catch(ObjectDisposedException) { } }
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
                double now=Now();
                double last=double.IsFinite(prefs.LastCheckUnixSeconds)?prefs.LastCheckUnixSeconds:0;
                if(prefs.CheckEnabled && now-last>=Daily.TotalSeconds) await CheckAsync(false,token).ConfigureAwait(false);
                StartAutomaticAttempt();
                bool pending;lock(gate)pending=preferences.CheckEnabled && preferences.AutoInstallEnabled && snapshot.Release is not null;
                await wake.WaitAsync(pending?AutomaticPoll:TimeSpan.FromHours(1),token).ConfigureAwait(false);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { }
        catch(Exception error) { Publish(Snapshot with {Status="error",Message=error.Message}); }
    }
    public async Task<ApplicationUpdateSnapshot> CheckAsync(bool manual=true,CancellationToken cancellationToken=default)
    {
        if(security.IsElevated)
        {
            if(manual)Notice(new("notification.update_blocked_elevated",context.CurrentVersion));
            return Snapshot;
        }
        // An automatic attempt holds the operation for its whole lifetime, which can last hours while a
        // full-screen app runs. A check must never queue behind it: the attempt exists only because an offer
        // is already known, so report that offer immediately instead (a manual check re-announces it).
        // Diverges from Python check_update, which fetched again without the update lock; here a concurrent
        // check would overwrite the attempt's waiting/downloading snapshot.
        bool attemptRunning;ApplicationUpdateSnapshot current;
        lock(gate){attemptRunning=automaticRunning;current=snapshot;}
        if(attemptRunning)
        {
            if(manual && current.Release is {} offer)Notice(new("update",offer.Version));
            return current;
        }
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token,cancellationToken);
        var token=linked.Token;
        await operation.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Publish(Snapshot with {Status="checking",Message="",Progress=null});
            var release=await client.FetchLatestAsync(token).ConfigureAwait(false);
            bool available=UpdateVersionPolicy.IsAvailable(release.Version,context.CurrentVersion,context.Channel);
            UpdatePreferences before;lock(gate)before=preferences;
            double now=Now();
            bool notify=available && (manual || before.NotifiedVersion!=release.Version);
            var values=new JsonObject { ["update_last"]=now,["update_latest"]=release.Version,["update_url"]=release.ReleaseUri.AbsoluteUri,["update_repo"]=UpdatePackageClient.Repository };
            if(notify) values["update_notified"]=release.Version;
            if(!await callbacks.CommitAsync(new("check",values,Array.Empty<string>()),token).ConfigureAwait(false)) throw new IOException("Update check result was not saved.");
            lock(gate) { preferences=preferences with {LastCheckUnixSeconds=now,CachedVersion=release.Version,CachedUrl=release.ReleaseUri.AbsoluteUri,CachedRepo=UpdatePackageClient.Repository,NotifiedVersion=notify?release.Version:preferences.NotifiedVersion};recheckVersion=null; }
            var eligible=installer.GetEligibility(context);
            Publish(new(available?release.Version:"",null,eligible.Allowed,available?"available":"current","",available?release:null,eligible.Reason));
            if(notify) Notice(new("update",release.Version));
            else if(manual && !available) Notice(new("notification.update_current",context.CurrentVersion));
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { Publish(Snapshot with {Status="idle",Progress=null});throw; }
        catch(Exception error)
        {
            double retry=Now()-Daily.TotalSeconds+3*3600;
            if(!token.IsCancellationRequested)
            {
                try { if(await callbacks.CommitAsync(new("check-failed",new JsonObject{["update_last"]=retry},Array.Empty<string>()),token).ConfigureAwait(false)) lock(gate)preferences=preferences with {LastCheckUnixSeconds=retry}; }
                catch(Exception commitError) when(commitError is not OperationCanceledException) { error=new IOException(error.Message+"; could not save retry: "+commitError.Message,error); }
            }
            Publish(Snapshot with {Status="error",Message=error.Message,Progress=null});
            if(manual)Notice(new("notification.update_check_failed",context.CurrentVersion,error.Message));
        }
        finally { operation.Release(); }
        // Python update_loop: check_update, then maybe_auto_update on its own thread.
        StartAutomaticAttempt();
        return Snapshot;
    }
    /// <summary>
    /// Python maybe_auto_update: start the background attempt only while the opt-in policy admits this offer.
    /// The scheduler calls it every 30 s while an offer is pending; tests call it directly for such a pass.
    /// </summary>
    internal void StartAutomaticAttempt()
    {
        lock(gate)
        {
            if(disposed || automaticRunning || snapshot.Release is not {} offer || !AutoDueLocked(offer.Version) || offer.Version==recheckVersion)return;
            automaticRunning=true;
            AutomaticAttempt=Task.Run(RunAutomaticAsync);
        }
    }
    private async Task RunAutomaticAsync()
    {
        try { await StartUpdateCoreAsync(true,CancellationToken.None).ConfigureAwait(false); }
        catch(Exception) { /* The attempt reports its own failures; a disposal race ends quietly. */ }
        finally { lock(gate)automaticRunning=false; }
    }
    public Task<bool> StartUpdateAsync(CancellationToken cancellationToken=default)=>StartUpdateCoreAsync(false,cancellationToken);
    private async Task<bool> StartUpdateCoreAsync(bool automatic,CancellationToken cancellationToken)
    {
        if(security.IsElevated)
        {
            if(!automatic)Notice(new("notification.update_blocked_elevated",context.CurrentVersion));
            return false;
        }
        if(automatic && !security.CanAutomaticallyInstall(context.ExecutablePath))
        {
            Publish(Snapshot with {Status="available-unsigned",Progress=null});return false;
        }
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token,cancellationToken);
        var token=linked.Token;
        if(!await operation.WaitAsync(0,token).ConfigureAwait(false))return false;
        string? attempt=null;bool launched=false;bool intentSaved=false;bool permanent=false;bool reported=false;bool reset=false;
        UpdateReleaseInfo? release=null;
        try
        {
            lock(gate)
            {
                if(disposed)return false;
                if(automatic && (snapshot.Release is not {} offer || !AutoDueLocked(offer.Version)))return false;
                activeInstall=linked;automaticInstall=automatic;
            }
            // Python start_update(automatic=True) returns quietly for a run that is not an installed build
            // (QA/demo launch); it never reaches the readiness probe or records a failure.
            if(automatic && !context.AllowInstall)return false;
            // Python start_update(automatic=True): due, then ready (no full-screen app, Settings not busy),
            // then can_install. A busy presentation simply defers to the next 30 s poll, without a block.
            if(automatic && !await AutomaticReadyAsync(static ()=>true,token).ConfigureAwait(false))return false;
            // Startup cleanup may have left a journal whose helper was still running then. Cleanup is safe to
            // repeat, and it must run before the first eligibility check: that check refuses while a journal
            // exists, and would record a permanent automatic failure or open the release page instead.
            if(File.Exists(Path.Combine(context.ApplicationDirectory,WindowsUpdateInstaller.JournalName)))
                await installer.CleanupCompletedAsync(context,token).ConfigureAwait(false);
            var eligible=installer.GetEligibility(context);
            if(!eligible.Allowed)
            {
                if(automatic)
                {
                    Publish(Snapshot with {InstallOk=false,InstallReason=eligible.Reason});
                    // Running from source, a foreign executable or a launch without installation rights is not
                    // an installation failure: skip without recording anything, like Python's unfrozen check.
                    if(!eligible.InstalledBuild)return false;
                    // #925: a junction on the app or staging path can go away without a newer release, so it saves
                    // no per-version block; the next update check asks again (30 s passes until then skip it).
                    if(eligible.Recheck){lock(gate)recheckVersion=snapshot.Release?.Version;return false;}
                    // #634: an installed build that cannot install locally blocks this target until a manual retry or newer release.
                    await RecordAutomaticFailureAsync(Snapshot.Release?.Version,true).ConfigureAwait(false);
                    return false;
                }
                // #634: a manual click reports the reason in-app and opens the release page for a setup repair.
                Publish(Snapshot with {InstallOk=false,InstallReason=eligible.Reason,Status="unavailable",Message=eligible.Reason,Progress=null});
                callbacks.OpenRelease(Snapshot.Release?.ReleaseUri??new Uri(UpdatePackageClient.ReleasesUrl));
                return false;
            }
            // #631: a manual retry clears the automatic backoff/block. Persist that now (best-effort): an attempt
            // that ends early (cancelled, already current) must not leave the stale record to return next start.
            if(!automatic)await ClearAutomaticFailureAsync(token).ConfigureAwait(false);
            reset=true;
            Publish(Snapshot with {Status="downloading",Progress=0,Message="",InstallOk=true,InstallReason=""});
            release=Snapshot.Release;
            if(release is null || release.ArchiveUri is null)release=await client.FetchLatestAsync(token).ConfigureAwait(false);
            if(!UpdateVersionPolicy.IsAvailable(release.Version,context.CurrentVersion,context.Channel)) { reset=false;Publish(new("",null,true,"current","",null,""));return false; }
            if(automatic && !await WaitAutomaticAsync(release.Version,token).ConfigureAwait(false))return false;
            // #634: a folder that became unwritable or a pending recovery is a local, permanent failure.
            eligible=installer.GetEligibility(context);
            if(!eligible.Allowed)
            {
                // #925: same Recheck rule when the junction appeared while this attempt waited; back to the offer quietly.
                if(automatic && eligible.Recheck){lock(gate)recheckVersion=release.Version;Publish(Snapshot with {InstallOk=false,InstallReason=eligible.Reason});return false;}
                permanent=eligible.InstalledBuild;throw new IOException(eligible.Reason);
            }
            Publish(new(release.Version,0,true,"downloading","",release,""));Notice(new("notification.update_downloading",release.Version));
            UpdatePathSafety.RequireNoReparse(context.StagingDirectory);
            string application=Path.GetFullPath(context.ApplicationDirectory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            string staging=Path.GetFullPath(context.StagingDirectory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            if(staging.StartsWith(application,StringComparison.OrdinalIgnoreCase)||application.StartsWith(staging,StringComparison.OrdinalIgnoreCase))throw new IOException("Update staging overlaps application files.");
            Directory.CreateDirectory(staging);attempt=Path.Combine(staging,"attempt-"+Guid.NewGuid().ToString("N"));
            string payload=await client.DownloadAndExtractAsync(release,attempt,p=>Publish(Snapshot with {Progress=p}),token).ConfigureAwait(false);
            // #634: once the verified download is complete, failures concern the local
            // installation. Re-downloading cannot repair that state.
            permanent=true;
            Publish(Snapshot with {Progress=100});
            token.ThrowIfCancellationRequested();
            if(automatic && !security.CanAutomaticallyInstall(Path.Combine(payload,"HaloBattery.exe")))
            {
                // A manual retry remains available, but this target must not be downloaded every 30 s.
                await RecordAutomaticFailureAsync(release.Version,true).ConfigureAwait(false);
                reset=false;Publish(Snapshot with {Status="available-unsigned",Progress=null});return false;
            }
            // #631: conditions are checked again after downloading; turning the option off cancels the handoff.
            // The final readiness observation and handoff=true are one step on the presentation thread, so
            // Settings cannot open in between and then be closed (losing edits) by the restart.
            if(automatic)
            {
                if(!await WaitAutomaticAsync(release.Version,token,()=>TryBeginHandoff(release.Version,linked)).ConfigureAwait(false))return false;
            }
            else lock(gate)handoff=true;
            var values=new JsonObject { ["update_from"]=context.CurrentVersion,["update_target"]=release.Version,["update_staging"]=attempt,["whats_new_notes"]=new JsonObject{["version"]=release.Version,["notes"]=release.Notes,["url"]=release.ReleaseUri.AbsoluteUri,["date"]=release.Published} };
            var remove=automatic?Array.Empty<string>():new[]{AutoUpdatePolicy.FailureKey};
            if(!await callbacks.CommitAsync(new("install",values,remove),token).ConfigureAwait(false))throw new IOException("Update installation intent was not saved.");
            intentSaved=true;token.ThrowIfCancellationRequested();
            Publish(Snapshot with {Status="installing"});
            launched=await installer.PrepareAndLaunchAsync(new(context,release,payload),token).ConfigureAwait(false);
            if(!launched)throw new IOException("The trusted update runner did not acknowledge startup.");
            reset=false;
            Publish(Snapshot with {Status="installing",Progress=100}); callbacks.RequestExit();return true;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { return false; }
        catch(Exception error)
        {
            reported=true;
            lock(gate)handoff=false;
            // #631: failures stay in-app (no release page); #634: the failure state is saved best-effort.
            await RecordAutomaticFailureAsync(release?.Version??Snapshot.Release?.Version,permanent).ConfigureAwait(false);
            Publish(Snapshot with {Status="failed",Message=error.Message,Progress=null});Notice(new("notification.update_failed",Snapshot.Version,error.Message));
            return false;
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
            // Python install_update finally: a cancelled or deferred attempt returns to the offer quietly.
            if(reset && !reported && !launched) Publish(Snapshot with {Status=Snapshot.Release is null?"idle":"available",Progress=null});
            lock(gate) { activeInstall=null;automaticInstall=false;if(!launched)handoff=false; }
            operation.Release();
        }
    }
    /// <summary>
    /// Python _wait_automatic_update: wait while still admitted; false when the opt-in no longer admits it.
    /// With <paramref name="admit"/>, readiness is only accepted when the admission also succeeds in the same
    /// presentation step; a refused or busy observation leaves no handoff behind and keeps waiting.
    /// </summary>
    private async Task<bool> WaitAutomaticAsync(string version,CancellationToken token,Func<bool>? admit=null)
    {
        while(true)
        {
            token.ThrowIfCancellationRequested();
            if(!AutoDue(version))return false;
            if(await AutomaticReadyAsync(admit??(static ()=>true),token).ConfigureAwait(false))return true;
            if(admit is not null)lock(gate)handoff=false;
            Publish(Snapshot with {Status="waiting"});
            await Task.Delay(AutomaticWaitInterval,clock,token).ConfigureAwait(false);
        }
    }
    private async Task<bool> AutomaticReadyAsync(Func<bool> admit,CancellationToken token)
    {
        var ready=callbacks.AutomaticInstallReadyAsync;
        if(ready is null)return admit();
        try { return await ready(admit,token).ConfigureAwait(false); }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { throw; }
        catch(Exception) { return false; } // An unknown presentation state never authorizes a restart.
    }
    /// <summary>
    /// Runs inside the presentation step that observed readiness. Only the still-active, still-admitted attempt
    /// may begin the handoff; a late callback after cancellation or disposal can never leave Settings blocked.
    /// </summary>
    private bool TryBeginHandoff(string version,CancellationTokenSource attempt)
    {
        lock(gate)
        {
            if(disposed || !ReferenceEquals(activeInstall,attempt) || attempt.IsCancellationRequested || !AutoDueLocked(version))return false;
            handoff=true;return true;
        }
    }
    /// <summary>Manual retry: drop the automatic backoff/block in memory and in config (best-effort).</summary>
    private async Task ClearAutomaticFailureAsync(CancellationToken token)
    {
        bool had;
        lock(gate) { had=preferences.HasAutoFailure;preferences=preferences with {HasAutoFailure=false,AutoFailure=null}; }
        if(!had)return;
        try { await callbacks.CommitAsync(new("auto-failure-cleared",new JsonObject(),new[]{AutoUpdatePolicy.FailureKey}),token).ConfigureAwait(false); }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { throw; }
        catch(Exception) { /* The install intent removes the key again; a save failure must not block a manual retry. */ }
    }
    /// <summary>Python defer_auto_update + save_config, best-effort (#634): the block applies in memory even if saving fails.</summary>
    private async Task RecordAutomaticFailureAsync(string? version,bool permanent)
    {
        JsonObject record;
        try { record=AutoUpdatePolicy.CreateFailure(version,Now(),permanent); }
        catch(ArgumentException) { return; }
        lock(gate) { if(disposed)return;preferences=preferences with {HasAutoFailure=true,AutoFailure=record.DeepClone()}; }
        try { await callbacks.CommitAsync(new("auto-failure",new JsonObject{[AutoUpdatePolicy.FailureKey]=record},Array.Empty<string>()),CancellationToken.None).ConfigureAwait(false); }
        catch(Exception) { /* Failure reporting must survive a persistence exception; the retry policy still applies in memory. */ }
    }
    private double Now()=>clock.GetUtcNow().ToUnixTimeMilliseconds()/1000d;
    private bool AutoDueLocked(string version)=>AutoUpdatePolicy.IsDue(preferences.CheckEnabled,preferences.AutoInstallEnabled,preferences.HasAutoFailure,preferences.AutoFailure,version,Now());
    private bool AutoDue(string version) { lock(gate) return !disposed && AutoDueLocked(version); }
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
        // #925 (same class): RequireNoReparse throws InvalidDataException when the staging folder became a junction
        // during the attempt. This runs in StartUpdateCoreAsync's finally; an escape there skipped operation.Release()
        // and left every later check and update waiting for the rest of the session. Leave the folder instead.
        catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }
    public void Dispose()
    {
        lock(gate){if(disposed)return;disposed=true;SnapshotChanged=null;lifetime.Cancel();activeInstall?.Cancel();}
        // Cancellation is nonblocking; disposing the client only after the serialized operations drain avoids a late response race.
        _=ReleaseClientAsync();
    }
    private async Task ReleaseClientAsync(){await operation.WaitAsync().ConfigureAwait(false);try{client.Dispose();}finally{operation.Release();}}
}
