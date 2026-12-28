using System.Text.Json.Nodes;
using HaloBattery.Host;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class UiChildManagerTests
{
    private static UiChildManager Manager(Func<CancellationToken, Task<IUiChildConnection>> connect) =>
        new("unused-isolated-profile", new TrayOptions(true), (_, _, _) => Task.FromResult<JsonObject?>(new()), connect);

    [Fact]
    public async Task ColdStartIsLazyAndConcurrentOpensShareOneCompanion()
    {
        int starts = 0;
        var launched = new TaskCompletionSource<IUiChildConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var manager = Manager(async token => { Interlocked.Increment(ref starts); return await launched.Task.WaitAsync(token); });
        Assert.Null(manager.ProcessId);
        Assert.Null(await manager.CallExistingAsync("snapshot", new()));
        Assert.Equal(0, starts);
        var first = manager.CallAsync("open", new() { ["key"] = "first", ["requestGeneration"] = 1 });
        var latest = manager.CallAsync("open", new() { ["key"] = "latest", ["requestGeneration"] = 2 });
        Assert.Equal(1, starts);
        var connection = new Companion(); launched.SetResult(connection);
        await Task.WhenAll(first, latest);
        Assert.Equal(1, manager.LaunchCount);
        Assert.Equal(2, connection.Calls.Count);
        Assert.Contains(connection.Calls, call => call.Payload?["key"]?.GetValue<string>() == "latest" && call.Payload!["requestGeneration"]!.GetValue<int>() == 2);
        await manager.CallAsync("open", new() { ["key"] = "warm" });
        Assert.Equal(1, starts);
    }

    [Fact]
    public async Task FailedColdStartEnablesFallbackAndSuccessfulRetryClearsIt()
    {
        int starts = 0;
        var connection = new Companion();
        await using var manager = Manager(_ => ++starts == 1
            ? Task.FromException<IUiChildConnection>(new FileNotFoundException("Companion unavailable"))
            : Task.FromResult<IUiChildConnection>(connection));
        var policy = new UiPresentationPolicy();
        long first = policy.Begin();
        await Assert.ThrowsAsync<FileNotFoundException>(() => manager.CallAsync("open", new()));
        Assert.True(policy.Complete(first, successful: false));
        Assert.True(policy.PreferencesOnly);
        long retry = policy.Begin();
        await manager.CallAsync("open", new());
        Assert.True(policy.Complete(retry, successful: true));
        Assert.False(policy.PreferencesOnly);
        Assert.Equal(2, starts);
    }

    [Fact]
    public void LatestRequestOwnsFallbackWhenCompletionsArriveInEitherOrder()
    {
        var policy = new UiPresentationPolicy();
        long old = policy.Begin(), latest = policy.Begin();
        Assert.True(policy.Complete(latest, successful: false));
        Assert.False(policy.Complete(old, successful: true));
        Assert.True(policy.PreferencesOnly);
        long recovered = policy.Begin();
        Assert.True(policy.Complete(recovered, successful: true));
        Assert.False(policy.Complete(old, successful: false));
        Assert.False(policy.PreferencesOnly);
        policy.Stop();
        Assert.False(policy.Complete(recovered, successful: false));
    }

    [Fact]
    public async Task OpenRacingCleanIdleRetirementStartsExactlyOneReplacement()
    {
        var first = new Companion(); var second = new Companion(43); int starts = 0;
        first.Handler = (_, _) => { first.Exit(0); throw new EndOfStreamException("idle exit"); };
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(++starts == 1 ? first : second));
        await manager.CallAsync("open", new() { ["key"] = "latest" });
        Assert.Equal(2, starts);
        Assert.Single(first.Calls);
        Assert.Single(second.Calls);
        Assert.Equal("latest", second.Calls[0].Payload!["key"]!.GetValue<string>());
        Assert.Equal(0, manager.LastExitCode);
        Assert.Equal(43, manager.ProcessId);
    }

    [Fact]
    public async Task AcknowledgedRetirementAlsoRestartsWithoutDroppingTheClick()
    {
        var first = new Companion(); var second = new Companion(43); int starts = 0;
        first.Handler = (_, _) => throw new IOException("IOException: UI process is retiring");
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(++starts == 1 ? first : second));
        await manager.CallAsync("open", new());
        Assert.Equal(2, starts);
        Assert.Equal(1, first.DisposeCount);
        Assert.Single(second.Calls);
    }

    [Fact]
    public async Task MutationsAreNeverReplayedAfterAnAmbiguousDisconnect()
    {
        var connection = new Companion(); int starts = 0;
        connection.Handler = (_, _) => { connection.Exit(0); throw new EndOfStreamException("response lost"); };
        await using var manager = Manager(_ => { starts++; return Task.FromResult<IUiChildConnection>(connection); });
        await Assert.ThrowsAsync<EndOfStreamException>(() => manager.CallAsync("runtime-command", new() { ["name"] = "SetSetting" }));
        Assert.Equal(1, starts);
        Assert.Single(connection.Calls);
    }

    [Fact]
    public async Task IdleExitReleasesConnectionWithoutAnotherOpenOrShutdown()
    {
        var connection = new Companion();
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Disposal = release.Task;
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(connection));
        manager.ProcessExited += _ => disposed.SetResult();
        await manager.CallAsync("open", new());
        connection.Exit(0);
        try
        {
            await connection.DisposalStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, connection.DisposeAttempts);
            Assert.False(disposed.Task.IsCompleted);
            Assert.Null(manager.ProcessId);
        }
        finally { release.TrySetResult(); }
        await disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(manager.IsConnected);
        Assert.Equal(0, manager.LastExitCode);
        Assert.Equal(0, connection.ShutdownCount);
        await manager.ShutdownAsync();
        Assert.Equal(1, connection.DisposeAttempts);
    }

    [Fact]
    public async Task ConcurrentRetiringOpensWaitForOneAsynchronousDisposalAndShareReplacement()
    {
        var first = new Companion(); var second = new Companion(43); int starts = 0, calls = 0;
        var bothCalling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retire = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Disposal = release.Task;
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(++starts == 1 ? first : second));
        await manager.CallAsync("open", new());
        first.Handler = async (_, _) =>
        {
            if (Interlocked.Increment(ref calls) == 2) bothCalling.SetResult();
            await retire.Task;
            throw new IOException("UI process is retiring");
        };
        Task opening = manager.CallAsync("open", new() { ["key"] = "first" });
        Task latest = manager.CallAsync("open", new() { ["key"] = "latest" });
        try
        {
            await bothCalling.Task.WaitAsync(TimeSpan.FromSeconds(2));
            retire.SetResult();
            await first.DisposalStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, first.DisposeAttempts);
            Assert.Equal(1, starts);
            Assert.False(opening.IsCompleted);
            Assert.False(latest.IsCompleted);
        }
        finally { retire.TrySetResult(); release.TrySetResult(); }
        await Task.WhenAll(opening, latest).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, first.DisposeAttempts);
        Assert.Equal(2, starts);
        Assert.Equal(2, second.Calls.Count);
        Assert.Contains(second.Calls, call => call.Payload?["key"]?.GetValue<string>() == "latest");
    }

    [Fact]
    public async Task StaleExitCannotReleaseOrReportExitForTheReplacement()
    {
        var first = new Companion(); var second = new Companion(43); int starts = 0;
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(++starts == 1 ? first : second));
        var exits = new List<int>(); manager.ProcessExited += exits.Add;
        await manager.CallAsync("open", new());
        first.Handler = (_, _) => throw new IOException("UI process is retiring");
        await manager.CallAsync("open", new());
        first.Exit(7); // Delayed notification from the already released generation.
        Assert.Empty(exits);
        Assert.Equal(0, manager.LastExitCode);
        Assert.Equal(43, manager.ProcessId);
        Assert.True(manager.IsConnected);
        Assert.Equal(0, second.DisposeAttempts);
    }

    [Fact]
    public async Task DisconnectedOldOpenIsReplayedWhenAnotherOpenAlreadyInstalledReplacement()
    {
        var first = new Companion(); var second = new Companion(43); int starts = 0;
        var delayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(++starts == 1 ? first : second));
        await manager.CallAsync("open", new());
        first.Handler = async (_, _) => { await delayed.Task; throw new EndOfStreamException("idle exit"); };
        Task oldOpen = manager.CallAsync("open", new() { ["key"] = "delayed" });
        first.Exit(0);
        await manager.CallAsync("open", new() { ["key"] = "replacement" });
        delayed.SetResult();
        await oldOpen.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, starts);
        Assert.Equal(2, second.Calls.Count);
        Assert.Equal("delayed", second.Calls[1].Payload!["key"]!.GetValue<string>());
        Assert.Equal(1, first.DisposeAttempts);
    }

    [Fact]
    public async Task QuitWaitsForChildCleanupAndRejectsFutureColdStarts()
    {
        var connection = new Companion();
        var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Cleanup = cleanup.Task;
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(connection));
        await manager.CallAsync("open", new());
        Task quit = manager.ShutdownAsync();
        Assert.False(quit.IsCompleted);
        Assert.Equal(1, connection.ShutdownCount);
        Assert.Equal(0, connection.DisposeCount);
        cleanup.SetResult(); await quit;
        Assert.Equal(1, connection.DisposeCount);
        Assert.Equal(0, manager.LastExitCode);
        Assert.Null(manager.ProcessId);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.CallAsync("open", new()));
    }

    [Fact]
    public async Task QuitCancelsAnInFlightColdStartWithoutStartingAReplacement()
    {
        int starts = 0;
        var release = new TaskCompletionSource<IUiChildConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var manager = Manager(async token => { starts++; return await release.Task.WaitAsync(token); });
        Task opening = manager.CallAsync("open", new());
        await manager.ShutdownAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        Assert.Equal(1, starts);
        Assert.Null(manager.ProcessId);
    }

    [Fact]
    public async Task QuitReplyFlushNotificationSurvivesConnectionAbstraction()
    {
        var connection = new Companion();
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(connection));
        var operations = new List<string>(); manager.ResponseWritten += operations.Add;
        await manager.CallAsync("open", new());
        Assert.Empty(operations);
        connection.ReplyFlushed("quit");
        Assert.Equal(new[] { "quit" }, operations);
    }

    [Fact]
    public async Task ShutdownKeepsDuplexConnectionAliveAfterAckUntilDurableWorkAndProcessExit()
    {
        var waitingForExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processExited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool connectionOpen = true, acknowledged = false, durableWriteCommitted = false;
        Task shutdown = UiShutdownSequence.RunAsync(
            _ => { acknowledged = true; return Task.CompletedTask; },
            async cancel => { waitingForExit.SetResult(); await processExited.Task.WaitAsync(cancel); },
            () => { Assert.True(durableWriteCommitted); connectionOpen = false; return ValueTask.CompletedTask; });
        await waitingForExit.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(acknowledged);
        Assert.True(connectionOpen);
        Assert.False(shutdown.IsCompleted);
        // Simulates a child Apply RPC issued after its shutdown acknowledgement.
        Assert.True(connectionOpen); durableWriteCommitted = true;
        processExited.SetResult(); await shutdown;
        Assert.False(connectionOpen);
    }

    [Fact]
    public async Task ShutdownTimeoutDoesNotClosePipeOrClaimThatTheChildExited()
    {
        bool closed = false;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UiShutdownSequence.RunAsync(
            _ => Task.CompletedTask,
            cancel => Task.Delay(Timeout.InfiniteTimeSpan, cancel),
            () => { closed = true; return ValueTask.CompletedTask; },
            exitTimeout: TimeSpan.FromMilliseconds(20)));
        Assert.False(closed);
    }

    [Fact]
    public async Task QuitEndsAChildThatIgnoredShutdownForItsWholeAllowanceSoExitCompletes()
    {
        // UiShutdownSequence reports an exhausted exit allowance as cancellation and leaves the
        // child alive. Exit must still finish: the manager is already stopped at that point.
        var connection = new Companion { ShutdownFailure = new OperationCanceledException("exit allowance elapsed") };
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(connection));
        await manager.CallAsync("open", new());
        await manager.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, connection.ShutdownCount);
        Assert.Equal(1, connection.TerminateCount);
        Assert.Equal(1, connection.DisposeCount);
        Assert.Null(manager.ProcessId);
        Assert.False(manager.IsConnected);
    }

    [Fact]
    public async Task FailedExitOverAPipeErrorNeverEndsAHealthyChildAndLeavesAUsableManager()
    {
        var connection = new Companion { ShutdownFailure = new IOException("pipe fault") };
        int starts = 0;
        await using var manager = Manager(_ => { starts++; return Task.FromResult<IUiChildConnection>(connection); });
        await manager.CallAsync("open", new());
        await Assert.ThrowsAsync<IOException>(() => manager.ShutdownAsync());
        Assert.Equal(0, connection.TerminateCount);
        Assert.Equal(0, connection.DisposeCount);
        // The tray restores itself after a failed Exit: Settings must still open, on the same child.
        await manager.CallAsync("open", new() { ["key"] = "after failed exit" }).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, starts);
        Assert.Equal(2, connection.Calls.Count);
        Assert.True(manager.IsConnected);
        // And a later Exit can still complete.
        connection.ShutdownFailure = null;
        await manager.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, connection.ShutdownCount);
        Assert.Equal(1, connection.DisposeCount);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.CallAsync("open", new()));
    }

    [Fact]
    public async Task PipeErrorFromAChildThatAlreadyExitedDoesNotFailExit()
    {
        var connection = new Companion { ShutdownFailure = new IOException("pipe closed"), ExitsBeforeShutdownFails = true };
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(connection));
        await manager.CallAsync("open", new());
        await manager.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, connection.TerminateCount);
        Assert.Equal(1, connection.DisposeCount);
        Assert.Null(manager.ProcessId);
        Assert.Equal(0, manager.LastExitCode);
    }

    [Fact]
    public async Task ExitCompletesWhenATerminatedChildIsStillEndingAfterTheDisposalWait()
    {
        // A thread stuck in a driver call can outlast the 5 s wait after the job is closed.
        var connection = new Companion
        {
            ShutdownFailure = new OperationCanceledException("exit allowance elapsed"),
            Disposal = Task.FromException(new TimeoutException("still ending"))
        };
        await using var manager = Manager(_ => Task.FromResult<IUiChildConnection>(connection));
        await manager.CallAsync("open", new());
        await manager.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, connection.TerminateCount);
        Assert.Null(manager.ProcessId);
        Assert.False(manager.IsConnected);
    }

    [Fact]
    public async Task DisposalTimeoutOfAChildThatWasNeverTerminatedStillFailsExit()
    {
        var connection = new Companion { Disposal = Task.FromException(new TimeoutException("unresponsive")) };
        var manager = Manager(_ => Task.FromResult<IUiChildConnection>(connection));
        await manager.CallAsync("open", new());
        connection.KeepAliveAfterShutdown = true;
        await Assert.ThrowsAsync<TimeoutException>(() => manager.ShutdownAsync());
        Assert.Equal(0, connection.TerminateCount);
    }

    [Fact]
    public async Task FailedConnectEndsTheStuckChildAtOnceAndTheNextOpenLaunchesAFreshOne()
    {
        var stuck = new StartingChild();
        var replacement = new Companion();
        int starts = 0, exits = 0;
        UiChildManager manager = null!;
        manager = Manager(_ =>
        {
            if (++starts > 1) return Task.FromResult<IUiChildConnection>(replacement);
            manager.AdoptStartingChild(stuck); // Launched, then the handshake wait gave up.
            throw new IOException("The UI did not connect.");
        });
        manager.ProcessExited += _ => exits++;
        await using var owned = manager;
        // "At once": without the Terminate in the failure path the child would only end after the
        // retirement helper's five-second wait.
        await Assert.ThrowsAsync<IOException>(() => manager.CallAsync("open", new()).WaitAsync(TimeSpan.FromSeconds(2)));
        // Ended in the failure path itself: it no longer counts as a running UI (BusyForUpdate).
        Assert.Equal(1, stuck.TerminateCount);
        Assert.Equal(1, stuck.DisposeCount);
        Assert.Null(manager.ProcessId);
        Assert.Equal(StartingChild.Code, manager.LastExitCode);
        Assert.Equal(1, exits);
        await manager.CallAsync("open", new()).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, starts);
        Assert.Single(replacement.Calls);
        Assert.Equal(1, stuck.TerminateCount); // Ended once, never touched again.
        Assert.Equal(1, stuck.ExitWaits); // One wait for the exit, not the helper's wait-terminate-wait.
    }

    private sealed class StartingChild : IUiStartingChild
    {
        internal const int Code = 1067;
        private readonly TaskCompletionSource exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int TerminateCount, DisposeCount, ExitWaits;
        public int? RunningProcessId => exited.Task.IsCompleted ? null : 4242;
        public int ExitCode => exited.Task.IsCompleted ? Code : throw new InvalidOperationException("Still running.");
        public Task WaitForExitAsync(CancellationToken cancel) { ExitWaits++; return exited.Task.WaitAsync(cancel); }
        public void Terminate() { TerminateCount++; exited.TrySetResult(); }
        public void Dispose() => DisposeCount++;
    }

    [Fact]
    public async Task UnconnectedChildThatExitsInTimeIsNeverTerminated()
    {
        int terminated = 0;
        await UiStartingChildRetirement.RunAsync(_ => Task.CompletedTask, () => terminated++, TimeSpan.FromSeconds(2));
        Assert.Equal(0, terminated);
    }

    [Fact]
    public async Task UnconnectedChildThatStaysAliveIsEndedOnceAndItsExitObserved()
    {
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int terminated = 0, waits = 0;
        await UiStartingChildRetirement.RunAsync(
            cancel => { waits++; return exited.Task.WaitAsync(cancel); },
            () => { terminated++; exited.SetResult(); },
            TimeSpan.FromMilliseconds(20)).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, terminated);
        Assert.Equal(2, waits); // The exit is awaited again after the job closes, never assumed.
    }

    [Fact]
    public async Task UnconnectedChildRetirementHonoursCancellationWithoutTerminating()
    {
        int terminated = 0;
        using var cancel = new CancellationTokenSource();
        Task retiring = UiStartingChildRetirement.RunAsync(token => Task.Delay(Timeout.InfiniteTimeSpan, token), () => terminated++,
            TimeSpan.FromSeconds(30), cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => retiring);
        Assert.Equal(0, terminated);
    }

    [Fact]
    public async Task UnconnectedChildThatSurvivesTerminationIsReportedNotAssumedGone()
    {
        int terminated = 0;
        await Assert.ThrowsAsync<TimeoutException>(() => UiStartingChildRetirement.RunAsync(
            token => Task.Delay(Timeout.InfiniteTimeSpan, token), () => terminated++,
            TimeSpan.FromMilliseconds(20), terminationTimeout: TimeSpan.FromMilliseconds(20)));
        Assert.Equal(1, terminated);
    }

    [Fact]
    public async Task RealNativeOpenTransfersPermissionAfterColdStartAndBeforeEveryWarmOpen()
    {
        var connection = new Companion();
        var launched = new TaskCompletionSource<IUiChildConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new List<string>();
        connection.Handler = (operation, _) => { order.Add("call:" + operation); return Task.FromResult<JsonObject?>(new()); };
        await using var manager = new UiChildManager("unused-profile", new TrayOptions(false),
            (_, _, _) => Task.FromResult<JsonObject?>(new()), token => launched.Task.WaitAsync(token),
            pid => { order.Add("grant:" + pid); return true; });
        Task cold = manager.CallAsync("open", new() { ["kind"] = "settings" }, nativeInputIntent: true);
        Assert.Empty(order); // The child PID is not known before launch completes.
        launched.SetResult(connection); await cold;
        await manager.CallAsync("open", new() { ["kind"] = "menu" }, nativeInputIntent: true);
        Assert.Equal(new[] { "grant:42", "call:open", "grant:42", "call:open" }, order);
    }

    [Fact]
    public async Task ProgrammaticQaAndSnapshotNeverReceiveForegroundPermission()
    {
        var connection = new Companion(); int grants = 0;
        await using var manager = new UiChildManager("unused-profile", new TrayOptions(false),
            (_, _, _) => Task.FromResult<JsonObject?>(new()), _ => Task.FromResult<IUiChildConnection>(connection),
            _ => { grants++; return true; });
        await manager.CallAsync("open", new() { ["kind"] = "none" });
        await manager.CallAsync("open", new() { ["kind"] = "none" }, nativeInputIntent: true);
        await manager.CallAsync("qa", new(), nativeInputIntent: true);
        await manager.CallAsync("snapshot", new(), nativeInputIntent: true);
        Assert.Equal(0, grants);
    }

    [Fact]
    public async Task InteractiveVerificationFlagCannotTransferForegroundPermission()
    {
        int grants = 0;
        await using var manager = new UiChildManager("unused-profile", new TrayOptions(false, UiSmoke: true),
            (_, _, _) => Task.FromResult<JsonObject?>(new()), _ => Task.FromResult<IUiChildConnection>(new Companion()),
            _ => { grants++; return true; });
        await manager.CallAsync("open", new() { ["kind"] = "settings" }, nativeInputIntent: true);
        Assert.Equal(0, grants);
    }

    private sealed class Companion(int pid = 42) : IUiChildConnection
    {
        private readonly object gate = new();
        private bool disposed;
        public int? ProcessId => IsConnected ? pid : null;
        public bool IsConnected { get; private set; } = true;
        public int? ExitCode { get; private set; }
        public event Action<int>? Exited;
        public event Action<string>? ResponseWritten;
        internal readonly List<(string Operation, JsonObject? Payload)> Calls = [];
        internal Func<string, JsonObject?, Task<JsonObject?>>? Handler;
        internal Task Cleanup = Task.CompletedTask;
        internal Task Disposal = Task.CompletedTask;
        internal readonly TaskCompletionSource DisposalStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int ShutdownCount, DisposeCount, DisposeAttempts;
        public Task<JsonObject?> CallAsync(string operation, JsonObject? payload, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            lock (gate) Calls.Add((operation, (JsonObject?)payload?.DeepClone()));
            return Handler?.Invoke(operation, payload) ?? Task.FromResult<JsonObject?>(new());
        }
        internal void Exit(int code) { ExitCode = code; IsConnected = false; Exited?.Invoke(code); }
        internal void ReplyFlushed(string operation) => ResponseWritten?.Invoke(operation);
        internal Exception? ShutdownFailure;
        internal bool ExitsBeforeShutdownFails, KeepAliveAfterShutdown;
        internal int TerminateCount;
        public async Task ShutdownAsync()
        {
            ShutdownCount++;
            if (ExitsBeforeShutdownFails) Exit(0);
            if (ShutdownFailure is { } failure) throw failure;
            await Cleanup;
            if (!KeepAliveAfterShutdown) Exit(0);
        }
        public void Terminate() { TerminateCount++; Exit(1); }
        public async ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref DisposeAttempts);
            if (disposed) return;
            DisposeCount++; DisposalStarted.TrySetResult();
            await Disposal;
            disposed = true; IsConnected = false; ExitCode ??= 0;
        }
    }
}
