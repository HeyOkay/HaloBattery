using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json.Nodes;
using HaloBattery.Core.Metadata;
using HaloBattery.Core.Updates;

namespace HaloBattery.Host;

internal sealed partial class NativeApplication
{
    // ShellQaServer authenticates the nonce before dispatching. This command additionally
    // requires synthetic Demo, whose profile/mutex never touches the user's running instance.
    // The real service/public constructor uses UpdateProcessSecurity.Current, the actual
    // process token/signature, the real installer and its ordinary 30-second startup grace.
    // Only HTTP and durable/output callbacks are replaced with fail-closed tripwires.
    private async Task<JsonObject> CheckUnsignedUpdaterForQaAsync(CancellationToken cancellationToken)
    {
        if (!options.Demo || !QaGuard.Enabled(options))
            throw new InvalidOperationException("Unsigned updater verification requires authenticated isolated Demo.");
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Missing running executable path.");
        string staging = Path.Combine(runtime.Paths.DataDirectory, "unsigned-update-qa-staging");
        bool stagingBefore = Directory.Exists(staging);
        bool elevated;
        using (var identity = WindowsIdentity.GetCurrent())
            elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        using var exe = File.OpenRead(executable);
        string executableSha = Convert.ToHexString(SHA256.HashData(exe));
        using var httpTrap = new UpdateQaHttpTripwire();
        using var http = new HttpClient(httpTrap);
        int commits = 0, releaseOpens = 0, exits = 0, notices = 0;
        var terminal = new TaskCompletionSource<ApplicationUpdateSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = new UpdateRuntimeContext(ApplicationVersion.Current, ApplicationVersion.Channel,
            AppContext.BaseDirectory, executable, runtime.Paths.DataDirectory, staging, AllowInstall: false);
        var preferences = new UpdatePreferences(CheckEnabled: true, AutoInstallEnabled: true,
            LastCheckUnixSeconds: DateTimeOffset.UtcNow.ToUnixTimeSeconds(), CachedVersion: "99.0.0",
            CachedUrl: "https://github.com/HeyOkay/HaloBattery/releases/tag/v99.0.0",
            CachedRepo: UpdatePackageClient.Repository, NotifiedVersion: "99.0.0");
        using var service = new ApplicationUpdateService(context, new()
        {
            CommitAsync = (_, _) => { Interlocked.Increment(ref commits); throw new InvalidOperationException("QA refused an unexpected updater write."); },
            OpenRelease = _ => { Interlocked.Increment(ref releaseOpens); throw new InvalidOperationException("QA refused an unexpected browser launch."); },
            RequestExit = () => { Interlocked.Increment(ref exits); throw new InvalidOperationException("QA refused an unexpected restart."); },
            Notify = _ => Interlocked.Increment(ref notices),
        }, preferences, http);
        string initialStatus = service.Snapshot.Status;
        service.SnapshotChanged += snapshot =>
        {
            if (snapshot.Status is "available-unsigned" or "error" or "failed" or "blocked-elevated")
                terminal.TrySetResult(snapshot);
        };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(40));
        var elapsed = Stopwatch.StartNew();
        bool timedOut = false;
        service.StartScheduler();
        if (elevated) terminal.TrySetResult(service.Snapshot);
        ApplicationUpdateSnapshot final;
        try { final = await terminal.Task.WaitAsync(deadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { timedOut = true; final = service.Snapshot; }
        bool stagingAfter = Directory.Exists(staging);
        return new JsonObject
        {
            ["Passed"] = !timedOut && !elevated && final.Status == "available-unsigned" && elapsed.Elapsed >= TimeSpan.FromSeconds(29)
                && httpTrap.Requests == 0 && commits == 0 && releaseOpens == 0 && exits == 0 && notices == 0 && stagingBefore == stagingAfter,
            ["Pid"] = Environment.ProcessId, ["Executable"] = executable, ["ExecutableSha256"] = executableSha,
            ["ActualElevated"] = elevated, ["ExpectedElevated"] = false, ["AllowInstall"] = context.AllowInstall,
            ["SecurityPolicy"] = "Real process token and offline Authenticode, no injected security policy",
            ["SchedulerGraceSeconds"] = 30, ["ElapsedSeconds"] = elapsed.Elapsed.TotalSeconds, ["TimedOut"] = timedOut,
            ["InitialStatus"] = initialStatus, ["Status"] = final.Status, ["OfferedVersion"] = final.Version,
            ["Progress"] = final.Progress, ["InstallOk"] = final.InstallOk, ["InstallReason"] = final.InstallReason,
            ["HttpRequests"] = httpTrap.Requests, ["CommitAttempts"] = commits, ["ReleaseOpenAttempts"] = releaseOpens,
            ["ExitAttempts"] = exits, ["Notices"] = notices, ["MutationAttempts"] = commits + releaseOpens + exits,
            ["StagingDirectory"] = staging, ["StagingExistedBefore"] = stagingBefore, ["StagingExistsAfter"] = stagingAfter,
        };
    }

    private sealed class UpdateQaHttpTripwire : HttpMessageHandler
    {
        private int requests;
        internal int Requests => Volatile.Read(ref requests);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref requests);
            throw new InvalidOperationException("QA refused an unexpected HTTP request before any network access.");
        }
    }
}
