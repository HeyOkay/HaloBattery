using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Scheduling;

namespace HaloBattery.Core.Diagnostics;

public sealed record PoolIsolationResult
{
    public bool NoHardware => true;
    public bool All4Entered { get; init; }
    public bool FastCompletedBeforeRelease { get; init; }
    public bool FastPublishedBeforeRelease { get; init; }
    public int BlockersStarted { get; init; }
    public int BlockersReturned { get; init; }
    public int BlockersActiveAfterCleanup { get; init; }
    public int SelfTimeouts { get; init; }
    public int FastCallbacks { get; init; }
    public bool CleanupCompleted { get; init; }
    public bool CleanupDeferred { get; init; }
    public bool Cancelled { get; init; }
    public string? Error { get; init; }
    public string? CleanupError { get; init; }
    public double ElapsedMilliseconds { get; init; }
    public double? AllBlockedAtMilliseconds { get; init; }
    public double? HealthyAfterAllBlockedMilliseconds { get; init; }
    public double? PublicationAfterAllBlockedMilliseconds { get; init; }
    public int ProcessorCount { get; init; }
    public int MinimumWorkers { get; init; }
    public int MinimumIo { get; init; }
    public int MaximumWorkers { get; init; }
    public int MaximumIo { get; init; }
    public int PoolThreadsBefore { get; init; }
    public int PoolThreadsAllBlocked { get; init; }
    public int PoolThreadsHealthy { get; init; }
    public int PoolThreadsAfter { get; init; }
    public int[] BlockerManagedThreadIds { get; init; } = [];
    public int HealthyManagedThreadId { get; init; }
    public int OrchestratorManagedThreadId { get; init; }
    public bool AllBlockersWerePoolWorkers { get; init; }
    public bool HealthyWasPoolWorker { get; init; }
    public bool Minimum4Confirmed => MinimumWorkers == 4 && MaximumWorkers > 4;
    public bool IsolationPassed => All4Entered && FastCompletedBeforeRelease && FastPublishedBeforeRelease &&
        BlockersStarted == 4 && BlockersReturned == 4 && BlockersActiveAfterCleanup == 0 && SelfTimeouts == 0 &&
        FastCallbacks == 1 && CleanupCompleted && !CleanupDeferred && !Cancelled && Error is null && CleanupError is null &&
        AllBlockersWerePoolWorkers && HealthyWasPoolWorker && PoolThreadsHealthy >= 5;
    public bool Passed => Minimum4Confirmed && IsolationPassed;
}

/// <summary>Explicit guarded QA only: four fixed fake synchronous provider heads and
/// one healthy fake provider. It never sets pool limits, uses devices, or owns a thread.</summary>
public static class PoolIsolationCheck
{
    private static int active;
    public static bool IsRunning => Volatile.Read(ref active) != 0;
    public static async Task<PoolIsolationResult> RunAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
            throw new InvalidOperationException("A pool isolation check is already running.");
        long startedAt = Stopwatch.GetTimestamp();
        ThreadPool.GetMinThreads(out int minimumWorkers, out int minimumIo);
        ThreadPool.GetMaxThreads(out int maximumWorkers, out int maximumIo);
        int before = ThreadPool.ThreadCount;
        RunState? run = null;
        bool cancelled = false, cleanupCompleted = true, cleanupDeferred = false;
        string? error = null, cleanupError = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            run = new RunState(startedAt);
            // Caller cancellation is observed by the orchestration awaits. The four
            // admitted fake heads always drain after Release, even if caller cancels.
            run.InitialPoll = run.Coordinator.PollOnceAsync();
            await run.AllEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            run.RecordOrchestrator();
            run.Coordinator.SetProviderEnabled(FastProvider.NameValue, true);
            run.FastPoll = run.Coordinator.PollOnceAsync(force: true);
            await run.FastPublished.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException failure) { cancelled = true; error = Describe(failure); }
        catch (Exception failure) { error = Describe(failure); }
        finally
        {
            if (run is null) Volatile.Write(ref active, 0);
            else
            {
                run.Release();
                Task drain = Task.WhenAll(run.InitialPoll, run.FastPoll, run.AllReturned.Task);
                try { await drain.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); }
                catch (Exception failure) { cleanupError = Describe(failure); }
                cleanupCompleted = drain.IsCompleted;
                if (cleanupCompleted) Finish(run);
                else
                {
                    cleanupDeferred = true;
                    // A stalled scheduler must not cause use-after-dispose of MRES.
                    // Retain at most this ONE batch and reject another until it drains.
                    _ = drain.ContinueWith(static (completed, state) =>
                    {
                        _ = completed.Exception;
                        Finish((RunState)state!);
                    }, run, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
            }
        }
        PoolIsolationResult result = run?.Snapshot() ?? new() { CleanupCompleted = true };
        return result with
        {
            Cancelled = cancelled, Error = error, CleanupError = cleanupError,
            CleanupCompleted = cleanupCompleted, CleanupDeferred = cleanupDeferred,
            ElapsedMilliseconds = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
            ProcessorCount = Environment.ProcessorCount, MinimumWorkers = minimumWorkers, MinimumIo = minimumIo,
            MaximumWorkers = maximumWorkers, MaximumIo = maximumIo,
            PoolThreadsBefore = before, PoolThreadsAfter = ThreadPool.ThreadCount
        };
    }
    private static string Describe(Exception error)
    {
        string text = error.GetType().Name + ": " + error.Message;
        return text.Length <= 256 ? text : text[..256];
    }
    private static void Finish(RunState run)
    {
        try { run.Dispose(); }
        finally { Volatile.Write(ref active, 0); }
    }
    private sealed class RunState : IDisposable
    {
        private readonly object gate = new();
        private readonly ManualResetEventSlim release = new();
        private readonly long startedAt;
        private readonly int[] blockerThreads = new int[4];
        private int started, returned, held, selfTimeouts, fastCallbacks, healthyThread, orchestratorThread;
        private int threadsAllBlocked, threadsHealthy, disposed;
        private bool released, fastBeforeRelease, publishedBeforeRelease, allPoolWorkers = true, healthyPoolWorker;
        private long allBlockedAt, healthyAt, publishedAt;
        internal readonly TaskCompletionSource AllEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource AllReturned = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource FastPublished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly PollingCoordinator Coordinator;
        internal Task InitialPoll = Task.CompletedTask, FastPoll = Task.CompletedTask;
        internal RunState(long startedAt)
        {
            this.startedAt = startedAt;
            Coordinator = new PollingCoordinator([
                new(new BlockingProvider(this, 0)), new(new BlockingProvider(this, 1)),
                new(new BlockingProvider(this, 2)), new(new BlockingProvider(this, 3)), new(new FastProvider(this))]);
            Coordinator.SetProviderEnabled(FastProvider.NameValue, false);
            Coordinator.Updated += snapshot =>
            {
                if (!snapshot.FreshKeys.Contains(FastProvider.Key)) return;
                lock (gate)
                {
                    if (publishedAt != 0) return;
                    publishedAt = Stopwatch.GetTimestamp();
                    publishedBeforeRelease = held == 4 && !released && selfTimeouts == 0;
                }
                FastPublished.TrySetResult();
            };
        }
        internal Task<IReadOnlyList<DeviceStatus>> Block(int index, CancellationToken token)
        {
            bool entered = false;
            try
            {
                token.ThrowIfCancellationRequested();
                lock (gate)
                {
                    entered = true; started++; held++;
                    blockerThreads[index] = Environment.CurrentManagedThreadId;
                    allPoolWorkers &= Thread.CurrentThread.IsThreadPoolThread;
                    if (held == 4)
                    {
                        // Start latency timing here, before obtaining a fifth worker
                        // for the ConfigureAwait(false) orchestration continuation.
                        allBlockedAt = Stopwatch.GetTimestamp();
                        threadsAllBlocked = ThreadPool.ThreadCount;
                        AllEntered.TrySetResult();
                    }
                }
                if (!release.Wait(TimeSpan.FromSeconds(5), token))
                    lock (gate) selfTimeouts++;
                return Task.FromResult<IReadOnlyList<DeviceStatus>>([]);
            }
            finally
            {
                bool complete;
                lock (gate) { if (entered) held--; returned++; complete = returned == 4; }
                if (complete) AllReturned.TrySetResult();
            }
        }
        internal Task<IReadOnlyList<DeviceStatus>> Healthy()
        {
            var completed = Task.FromResult<IReadOnlyList<DeviceStatus>>([
                new(FastProvider.Key, "QA healthy provider", 50, Source: FastProvider.NameValue)]);
            lock (gate)
            {
                fastCallbacks++; healthyAt = Stopwatch.GetTimestamp();
                fastBeforeRelease = held == 4 && !released && selfTimeouts == 0;
                healthyThread = Environment.CurrentManagedThreadId;
                healthyPoolWorker = Thread.CurrentThread.IsThreadPoolThread;
                threadsHealthy = ThreadPool.ThreadCount;
            }
            return completed;
        }
        internal void RecordOrchestrator() { lock (gate) orchestratorThread = Environment.CurrentManagedThreadId; }
        internal void Release() { lock (gate) released = true; release.Set(); }
        internal PoolIsolationResult Snapshot()
        {
            lock (gate) return new()
            {
                All4Entered = allBlockedAt != 0, FastCompletedBeforeRelease = fastBeforeRelease,
                FastPublishedBeforeRelease = publishedBeforeRelease,
                BlockersStarted = started, BlockersReturned = returned, BlockersActiveAfterCleanup = held,
                SelfTimeouts = selfTimeouts, FastCallbacks = fastCallbacks,
                AllBlockedAtMilliseconds = allBlockedAt == 0 ? null : Stopwatch.GetElapsedTime(startedAt, allBlockedAt).TotalMilliseconds,
                HealthyAfterAllBlockedMilliseconds = allBlockedAt == 0 || healthyAt == 0 ? null : Stopwatch.GetElapsedTime(allBlockedAt, healthyAt).TotalMilliseconds,
                PublicationAfterAllBlockedMilliseconds = allBlockedAt == 0 || publishedAt == 0 ? null : Stopwatch.GetElapsedTime(allBlockedAt, publishedAt).TotalMilliseconds,
                PoolThreadsAllBlocked = threadsAllBlocked, PoolThreadsHealthy = threadsHealthy,
                BlockerManagedThreadIds = blockerThreads.ToArray(), HealthyManagedThreadId = healthyThread,
                OrchestratorManagedThreadId = orchestratorThread,
                AllBlockersWerePoolWorkers = allPoolWorkers, HealthyWasPoolWorker = healthyPoolWorker
            };
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { Coordinator.Dispose(); }
            finally { release.Dispose(); }
        }
    }
    private sealed class BlockingProvider(RunState owner, int index) : IDeviceProvider
    {
        public string Name => "qa_pool_block_" + index;
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => owner.Block(index, cancellationToken);
    }
    private sealed class FastProvider(RunState owner) : IDeviceProvider
    {
        internal const string NameValue = "qa_pool_fast", Key = "qa_pool_fast:one";
        public string Name => NameValue;
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); return owner.Healthy(); }
    }
}
