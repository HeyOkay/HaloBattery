using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HaloBattery.Core.Interprocess;
using HaloBattery.Tray.Diagnostics;
using HaloBattery.Tray.Shell;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Host;

// Tests supply an in-memory companion through this factory seam; no processes,
// native pipes, devices or applications are needed to exercise lifetime races.
internal interface IUiChildConnection : IAsyncDisposable
{
    int? ProcessId { get; }
    bool IsConnected { get; }
    int? ExitCode { get; }
    event Action<int>? Exited;
    event Action<string>? ResponseWritten;
    Task<JsonObject?> CallAsync(string operation, JsonObject? payload, CancellationToken cancel);
    Task ShutdownAsync();
    /// <summary>Ends the child's kill-on-close job without waiting. Only for a child that ignored a
    /// requested shutdown for its whole allowance; DisposeAsync then observes the exit.</summary>
    void Terminate();
}

// A launched child that has not completed the authenticated handshake. Tests adopt an in-memory
// one through UiChildManager.AdoptStartingChild to exercise the failed-connect paths.
internal interface IUiStartingChild : IDisposable
{
    int? RunningProcessId { get; }
    int ExitCode { get; }
    Task WaitForExitAsync(CancellationToken cancel);
    void Terminate();
}

/// <summary>One authenticated companion. Child exit is independent of the permanent tray lifetime.</summary>
internal sealed partial class UiChildManager : IAsyncDisposable
{
    private readonly string profile;
    private readonly TrayOptions options;
    private readonly Func<string, JsonObject?, CancellationToken, Task<JsonObject?>> request;
    private readonly Func<CancellationToken, Task<IUiChildConnection>> connect;
    private readonly Func<int, bool> grantForeground;
    private readonly SemaphoreSlim launchGate = new(1, 1);
    // Replaced, never reused, when a failed Exit leaves the tray running.
    private CancellationTokenSource stop = new();
    private IUiChildConnection? connection;
    private IUiStartingChild? startingChild;
    private int stopping;
    internal event Action<int>? ProcessExited;
    internal event Action<string>? ResponseWritten;
    internal int? ProcessId => connection?.ProcessId ?? RunningStartingChildId;
    private int? RunningStartingChildId => startingChild?.RunningProcessId;
    internal void AdoptStartingChild(IUiStartingChild child) => startingChild = child;
    internal UiChildLaunchReceipt? LastLaunch { get; private set; }
    internal bool IsConnected => connection?.IsConnected == true;
    internal int LaunchCount { get; private set; }
    internal int? LastExitCode { get; private set; }
    internal UiChildManager(string profile, TrayOptions options,
        Func<string, JsonObject?, CancellationToken, Task<JsonObject?>> request,
        Func<CancellationToken, Task<IUiChildConnection>>? connect = null,
        Func<int, bool>? grantForeground = null)
    {
        this.profile = profile; this.options = options; this.request = request;
        this.connect = connect ?? ConnectNativeAsync;
        this.grantForeground = grantForeground ?? (pid => AllowSetForegroundWindow((uint)pid));
    }
    internal async Task<JsonObject?> CallAsync(string operation, JsonObject? payload, CancellationToken cancel = default,
        bool nativeInputIntent = false)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var active = await GetOrStartAsync(timeout.Token).ConfigureAwait(false);
        TransferForegroundIfRequested(active);
        try { return await active.CallAsync(operation, payload, timeout.Token).ConfigureAwait(false); }
        catch (Exception error) when (operation == "open" && (error is IOException or OperationCanceledException) &&
            (!active.IsConnected || error.Message.Contains("UI process is retiring", StringComparison.Ordinal)) && !timeout.IsCancellationRequested)
        {
            // Only replay presentation after committed idle retirement. Mutations
            // and QA are never retried, as their first result may already be applied.
            active = await GetOrStartAsync(timeout.Token, active).ConfigureAwait(false);
            TransferForegroundIfRequested(active);
            return await active.CallAsync(operation, payload, timeout.Token).ConfigureAwait(false);
        }
        void TransferForegroundIfRequested(IUiChildConnection target)
        {
            if (!nativeInputIntent || operation != "open" ||
                payload?["kind"]?.GetValue<string>() is not ("flyout" or "menu" or "settings") ||
                options.UiSmoke || QaGuard.Enabled(options) || target.ProcessId is not { } pid) return;
            // Permission only: the existing ordinary UI intent chooses whether
            // to activate. QA never grants permission or activates a window here.
            bool granted = grantForeground(pid);
            TrayTrace.Log($"Native tray foreground permission child={pid} granted={granted}");
        }
    }
    internal async Task<JsonObject?> CallExistingAsync(string operation, JsonObject? payload, CancellationToken cancel = default)
    {
        var active = connection;
        if (active is null || !active.IsConnected) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        return await active.CallAsync(operation, payload, timeout.Token).ConfigureAwait(false);
    }
    private async Task<IUiChildConnection> GetOrStartAsync(CancellationToken cancel, IUiChildConnection? retiring = null)
    {
        await launchGate.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref stopping) != 0, this);
            if (retiring is not null && ReferenceEquals(connection, retiring))
                await ReleaseConnectionAsync(retiring).ConfigureAwait(false);
            if (connection?.IsConnected == true) return connection;
            if (connection is { } previous)
                await ReleaseConnectionAsync(previous).ConfigureAwait(false);
            await RetireStartingChildAsync(TimeSpan.FromSeconds(5), cancel).ConfigureAwait(false);
            IUiChildConnection active;
            try { active = await connect(cancel).ConfigureAwait(false); }
            catch { await EndUnconnectedChildAsync().ConfigureAwait(false); throw; }
            connection = active; LaunchCount++;
            active.Exited += code => _ = ReleaseExitedConnectionAsync(active, code);
            active.ResponseWritten += operation => ResponseWritten?.Invoke(operation);
            // Exit can precede subscription during a very short startup failure.
            if (active.ExitCode is { } startupExitCode) _ = ReleaseExitedConnectionAsync(active, startupExitCode);
            return active;
        }
        finally { launchGate.Release(); }
    }
    // Every release runs under launchGate, including an acknowledged retirement
    // retried by concurrent opens and an idle exit with no subsequent UI request.
    private async Task ReleaseConnectionAsync(IUiChildConnection active)
    {
        await active.DisposeAsync().ConfigureAwait(false);
        LastExitCode = active.ExitCode;
        connection = null;
    }
    private async Task ReleaseExitedConnectionAsync(IUiChildConnection active, int code)
    {
        await launchGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(connection, active) || active.ProcessId.HasValue) return;
            await ReleaseConnectionAsync(active).ConfigureAwait(false);
            LastExitCode = code;
            ProcessExited?.Invoke(code);
        }
        catch (Exception error) { TrayTrace.Log("UI exited connection cleanup: " + error); }
        finally { launchGate.Release(); }
    }
    private async Task<IUiChildConnection> ConnectNativeAsync(CancellationToken cancel)
    {
        string executable = Environment.ProcessPath ?? throw new IOException("The executable path is unavailable.");
        if (!File.Exists(executable)) throw new FileNotFoundException("The UI companion is unavailable.", executable);
        string token = SplitPipeProtocol.NewToken();
        string pipeName = UserPipeEndpoint.Name(profile, Guid.NewGuid().ToString("N"));
        var pipe = UserPipeEndpoint.CreateServer(pipeName);
        bool transferred = false;
        try
        {
            var arguments = Arguments(profile, options, pipeName, token, Environment.ProcessId);
            var child = UiChildProcess.Start(executable, arguments, AppContext.BaseDirectory);
            var process = child.Process;
            AdoptStartingChild(child); LastLaunch = child.Receipt;
            TrayTrace.Log($"UI child started pid={process.Id} selfLaunch=True startupFlags=0x{child.Receipt.StartupFlags:X8} killOnJobClose=True inJob=True");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            Task connected = pipe.WaitForConnectionAsync(deadline.Token);
            Task exited = process.WaitForExitAsync(deadline.Token);
            if (await Task.WhenAny(connected, exited).ConfigureAwait(false) == exited && !connected.IsCompletedSuccessfully)
                throw new IOException("The UI exited before connecting.");
            await connected.ConfigureAwait(false);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint pid) || pid != (uint)process.Id)
                throw new UnauthorizedAccessException("The pipe client is not the launched UI process.");
            var peer = new SplitPipePeer(pipe, token) { Request = request };
            var result = new NativeUiChildConnection(peer, child);
            peer.Start();
            startingChild = null; transferred = true;
            return result;
        }
        finally { if (!transferred) pipe.Dispose(); }
    }
    internal static IReadOnlyList<string> Arguments(string profile, TrayOptions options, string pipeName, string token, int parentId)
    {
        List<string> arguments = ["--settings", "--profile-dir", profile];
        if (options.Demo) arguments.Add("--demo-tray");
        if (options.Verbose) arguments.Add("--verbose");
        if (options.ReportPath is { } report && options.RunForSeconds is { } duration)
        { Add("--report", report); Add("--run-for", duration.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        Add("--ipc-pipe", pipeName); Add("--ipc-token", token);
        Add("--parent-pid", parentId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return arguments;
        void Add(string name, string value) { arguments.Add(name); arguments.Add(value); }
    }
    private async Task RetireStartingChildAsync(TimeSpan timeout, CancellationToken cancel = default)
    {
        if (startingChild is not { } child) return;
        await UiStartingChildRetirement.RunAsync(child.WaitForExitAsync, child.Terminate, timeout, cancel).ConfigureAwait(false);
        CompleteStartingChild(child);
    }
    private void CompleteStartingChild(IUiStartingChild child)
    {
        int code = child.ExitCode;
        LastExitCode = code; ProcessExited?.Invoke(code);
        child.Dispose(); startingChild = null;
    }
    // The connect attempt failed, so the pipe this child was started for is gone and it can never
    // connect. End it here rather than at the next open: until it exits it counts as a running UI,
    // which holds back automatic updates for a session in which Settings is not clicked again.
    private async Task EndUnconnectedChildAsync()
    {
        if (startingChild is not { } child) return;
        try
        {
            // Its job is closed here, so wait once for the exit. The retirement helper would wait,
            // report that it "did not exit", close the job again and wait a second time.
            child.Terminate();
            await child.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            CompleteStartingChild(child);
        }
        catch (Exception error) when (error is TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Never mask the connect failure. The next open or Exit retires it again.
            TrayTrace.Log("UI child that never connected is still ending: " + error.Message);
        }
    }
    internal async Task ShutdownAsync()
    {
        Interlocked.Exchange(ref stopping, 1); stop.Cancel();
        await launchGate.WaitAsync().ConfigureAwait(false);
        bool completed = false;
        try
        {
            if (connection is { } active)
            {
                bool terminated = false;
                if (active.ProcessId.HasValue)
                {
                    try { await active.ShutdownAsync().ConfigureAwait(false); }
                    catch (OperationCanceledException error)
                    {
                        // The child ignored shutdown for its whole acknowledgement and exit allowance.
                        // The tray is the sole config/history writer, so nothing durable lives only in
                        // the child. Leaving it alive failed Exit with this manager already stopped:
                        // Settings then never opened again and every further Exit timed out the same way.
                        TrayTrace.Log("UI child did not exit after shutdown; ending its job: " + error.Message);
                        active.Terminate(); terminated = true;
                    }
                    catch (Exception error) when (!active.ProcessId.HasValue)
                    {
                        // The child is already gone. A pipe error on its way out is not a failed Exit.
                        TrayTrace.Log("UI child exited during shutdown: " + error.Message);
                    }
                }
                try { await ReleaseConnectionAsync(active).ConfigureAwait(false); }
                catch (TimeoutException error) when (terminated)
                {
                    // Its job is closed, so Windows completes the kill even when a thread stuck in a
                    // driver call outlasts this wait. Exit must not fail the old way over that.
                    TrayTrace.Log("UI child is still ending after its job was closed: " + error.Message);
                    connection = null;
                }
            }
            await RetireStartingChildAsync(TimeSpan.FromSeconds(25)).ConfigureAwait(false);
            completed = true;
        }
        finally
        {
            if (!completed)
            {
                // Exit failed for a reason other than an exhausted allowance (a pipe or disposal
                // error with the child still alive) and the tray keeps running. Leave a manager
                // that can open Settings and attempt Exit again, not one stopped for good. A
                // healthy child is never ended over such an error.
                stop = new CancellationTokenSource(); Interlocked.Exchange(ref stopping, 0);
            }
            launchGate.Release();
        }
    }
    public async ValueTask DisposeAsync() => await ShutdownAsync().ConfigureAwait(false);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}

internal sealed class NativeUiChildConnection : IUiChildConnection
{
    private readonly SplitPipePeer peer;
    private readonly Process process;
    private readonly UiChildProcess child;
    private bool released;
    private int? exitCode;
    public event Action<int>? Exited;
    public event Action<string>? ResponseWritten;
    public int? ProcessId { get { try { return !released && !process.HasExited ? process.Id : null; } catch (InvalidOperationException) { return null; } } }
    public bool IsConnected => !peer.Completion.IsCompleted && ProcessId.HasValue;
    public int? ExitCode { get { try { return exitCode ?? (!released && process.HasExited ? process.ExitCode : null); } catch (InvalidOperationException) { return exitCode; } } }
    internal NativeUiChildConnection(SplitPipePeer peer, UiChildProcess child)
    {
        this.peer = peer; this.child = child; process = child.Process;
        peer.ResponseWritten += operation => ResponseWritten?.Invoke(operation);
        peer.Disconnected += error => TrayTrace.Log("UI pipe disconnected" + (error is null ? "" : ": " + error.Message));
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) =>
        {
            try { exitCode = process.ExitCode; TrayTrace.Log($"UI child exited pid={process.Id} code={exitCode}"); Exited?.Invoke(exitCode.Value); }
            catch (InvalidOperationException) { }
        };
    }
    public Task<JsonObject?> CallAsync(string operation, JsonObject? payload, CancellationToken cancel) => peer.CallAsync(operation, payload, cancel);
    public async Task ShutdownAsync()
    {
        await UiShutdownSequence.RunAsync(
            async cancel => { await peer.CallAsync("shutdown", new(), cancel).ConfigureAwait(false); },
            cancel => process.WaitForExitAsync(cancel),
            () => peer.DisposeAsync()).ConfigureAwait(false);
        exitCode = process.ExitCode;
    }
    public void Terminate() => child.Terminate();
    public async ValueTask DisposeAsync()
    {
        if (released) return;
        await peer.DisposeAsync().ConfigureAwait(false);
        // A click can race normal Exit0 retirement. Wait without a dispatcher block;
        // an unresponsive child remains intact and is reported to the fallback.
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        exitCode = process.ExitCode; child.Dispose(); released = true;
    }
}

internal static class UiStartingChildRetirement
{
    // A child that never completed the authenticated pipe handshake accepted no request, so it
    // has nothing to drain. Waiting on it without ending it made every later open, and Exit,
    // wait out the same timeout and fail for as long as that process stayed alive.
    internal static async Task RunAsync(Func<CancellationToken, Task> waitForExit, Action terminate,
        TimeSpan timeout, CancellationToken cancel = default, TimeSpan? terminationTimeout = null)
    {
        try { await waitForExit(cancel).WaitAsync(timeout, cancel).ConfigureAwait(false); return; }
        catch (TimeoutException) { TrayTrace.Log("UI child never connected and did not exit; ending its job"); }
        terminate();
        await waitForExit(cancel).WaitAsync(terminationTimeout ?? TimeSpan.FromSeconds(5), cancel).ConfigureAwait(false);
    }
}

internal static class UiShutdownSequence
{
    // A shutdown acknowledgement is not proof of process exit. Keep duplex RPC
    // available while the child finishes its accepted Apply/Restore and saves.
    internal static async Task RunAsync(Func<CancellationToken, Task> requestShutdown,
        Func<CancellationToken, Task> waitForExit, Func<ValueTask> closeConnection,
        TimeSpan? acknowledgementTimeout = null, TimeSpan? exitTimeout = null)
    {
        using var acknowledgement = new CancellationTokenSource(acknowledgementTimeout ?? TimeSpan.FromSeconds(20));
        try { await requestShutdown(acknowledgement.Token).WaitAsync(acknowledgement.Token).ConfigureAwait(false); }
        catch (Exception error) { TrayTrace.Log("UI shutdown acknowledgement: " + error.Message); }
        using var exiting = new CancellationTokenSource(exitTimeout ?? TimeSpan.FromSeconds(25));
        await waitForExit(exiting.Token).WaitAsync(exiting.Token).ConfigureAwait(false);
        await closeConnection().ConfigureAwait(false);
    }
}
