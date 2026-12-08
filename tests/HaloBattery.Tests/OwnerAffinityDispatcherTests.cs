using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class OwnerAffinityDispatcherTests
{
    private sealed class UiQueue
    {
        internal readonly ConcurrentQueue<Action> Pending = new();
        internal readonly ConcurrentQueue<int> Callers = new();
        internal bool Accept = true;
        internal Exception? Error;
        internal bool Enqueue(Action callback)
        {
            Callers.Enqueue(Environment.CurrentManagedThreadId);
            if (Error is not null) throw Error;
            if (!Accept) return false;
            Pending.Enqueue(callback); return true;
        }
        internal void Drain() { while (Pending.TryDequeue(out var callback)) callback(); }
    }
    private sealed class Owner : IDisposable
    {
        private readonly BlockingCollection<Action> pending = new();
        private readonly Thread thread;
        internal int Id;
        internal Owner()
        {
            using var ready = new ManualResetEventSlim();
            thread = new Thread(() => { Id = Environment.CurrentManagedThreadId; ready.Set(); foreach (var command in pending.GetConsumingEnumerable()) command(); }) { IsBackground = true };
            thread.Start(); Assert.True(ready.Wait(TimeSpan.FromSeconds(4)));
        }
        internal bool Invoke(Func<bool> operation)
        {
            if (Environment.CurrentManagedThreadId == Id) return operation();
            using var done = new ManualResetEventSlim(); bool result = false; Exception? error = null;
            pending.Add(() => { try { result = operation(); } catch (Exception caught) { error = caught; } finally { done.Set(); } });
            if (!done.Wait(TimeSpan.FromSeconds(4))) throw new TimeoutException("Fake owner did not complete.");
            if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
            return result;
        }
        public void Dispose() { pending.CompleteAdding(); Assert.True(thread.Join(TimeSpan.FromSeconds(4))); pending.Dispose(); }
    }
    private static void Worker(Action operation)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { operation(); } catch (Exception caught) { error = caught; } }) { IsBackground = true };
        thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }
    private sealed class OriginalContext : SynchronizationContext
    {
        internal readonly NotSupportedException Failure = new("Original Send behavior");
        internal int Sends;
        public override void Send(SendOrPostCallback d, object? state) { Sends++; throw Failure; }
    }

    [Fact]
    public void CreatorEnqueueIsDeferredAndCallbackRestoresPreviousContext()
    {
        var ui = new UiQueue(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new());
        var previous = SynchronizationContext.Current; bool ran = false;
        Assert.True(routed.TryEnqueue(() => { Assert.Same(routed, SynchronizationContext.Current); ran = true; }));
        Assert.False(ran); Assert.Same(previous, SynchronizationContext.Current);
        ui.Drain(); Assert.True(ran); Assert.Same(previous, SynchronizationContext.Current);
    }
    [Fact]
    public void WorkerQueueAccessUsesBoundOwnerAndNeverRunsUserCallbackInline()
    {
        var ui = new UiQueue(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new()); using var owner = new Owner();
        routed.Bind(owner.Invoke); int ran = 0;
        Worker(() => Assert.True(routed.TryEnqueue(() => ran++)));
        Assert.Equal(0, ran); Assert.Equal(owner.Id, Assert.Single(ui.Callers));
        ui.Drain(); Assert.Equal(1, ran);
    }
    [Fact]
    public void PrebindWorkerFifoDrainsBeforeBoundWorkerCanEnqueue()
    {
        var ui = new UiQueue(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new()); using var owner = new Owner();
        var observed = new List<int>();
        Worker(() => { for (int i = 0; i < 3; i++) { int value = i; Assert.True(routed.TryEnqueue(() => observed.Add(value))); } });
        Assert.Empty(ui.Pending); Assert.Equal(3, routed.EarlyPendingCount);
        routed.Bind(owner.Invoke);
        Worker(() => Assert.True(routed.TryEnqueue(() => observed.Add(3))));
        Assert.Empty(observed); ui.Drain(); Assert.Equal(new[] { 0, 1, 2, 3 }, observed);
        Assert.Equal(0, routed.EarlyPendingCount);
    }
    [Fact]
    public void PrebindAdmissionIsBoundedAndStopRejectsWithoutAnyQueueFallback()
    {
        var ui = new UiQueue(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new());
        Worker(() => { for (int i = 0; i < 64; i++) Assert.True(routed.TryEnqueue(static () => { })); Assert.False(routed.TryEnqueue(static () => { })); });
        Assert.Equal(64, routed.EarlyPendingCount); routed.Stop();
        Worker(() => Assert.False(routed.TryEnqueue(static () => { })));
        Assert.Empty(ui.Callers); Assert.Equal(0, routed.EarlyPendingCount); Assert.True(routed.Stopping.IsCancellationRequested);
    }
    [Fact]
    public void BindRejectsWrongThreadAndDuplicateBinding()
    {
        var ui = new UiQueue(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new()); using var owner = new Owner();
        Worker(() => Assert.Throws<InvalidOperationException>(() => routed.Bind(owner.Invoke)));
        routed.Bind(owner.Invoke); Assert.True(routed.IsBound);
        Assert.Throws<InvalidOperationException>(() => routed.Bind(owner.Invoke));
    }
    [Fact]
    public void QueueRejectionAndFailureAreNotReplacedByWorkerExecution()
    {
        var ui = new UiQueue { Accept = false }; using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new()); using var owner = new Owner();
        routed.Bind(owner.Invoke); int ran = 0;
        Worker(() => Assert.False(routed.TryEnqueue(() => ran++)));
        var expected = new IOException("Queue failed"); ui.Error = expected;
        Worker(() => Assert.Same(expected, Assert.Throws<IOException>(() => routed.TryEnqueue(() => ran++))));
        Assert.Equal(0, ran); Assert.All(ui.Callers, id => Assert.Equal(owner.Id, id));
    }
    [Fact]
    public void SendDelegatesExactOriginalBehaviorAndCopySharesBindingAndStop()
    {
        var ui = new UiQueue(); var original = new OriginalContext(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, original);
        var copy = Assert.IsType<OwnerAffinityDispatcher>(routed.CreateCopy()); using var owner = new Owner(); routed.Bind(owner.Invoke);
        Assert.True(copy.IsBound); Assert.Same(original.Failure, Assert.Throws<NotSupportedException>(() => copy.Send(static _ => { }, null)));
        Assert.Equal(1, original.Sends); copy.Stop(); Assert.False(routed.TryEnqueue(static () => { }));
        Assert.True(routed.Stopping.IsCancellationRequested);
    }
    [Fact]
    public void CallbackExceptionRestoresContextWithoutBeingSwallowed()
    {
        var ui = new UiQueue(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new()); var previous = SynchronizationContext.Current;
        var expected = new IOException("Callback failed"); Assert.True(routed.TryEnqueue(() => throw expected));
        Assert.Same(expected, Assert.Throws<IOException>(ui.Drain)); Assert.Same(previous, SynchronizationContext.Current);
    }
    [Fact]
    public async Task AwaitedContinuationPostsThroughOwnerAndKeepsRoutedContext()
    {
        var ui = new UiQueue(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new()); using var owner = new Owner(); routed.Bind(owner.Invoke);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int creator = Environment.CurrentManagedThreadId;
        Task<int> result = routed.InvokeAsync(async () =>
        {
            Assert.Same(routed, SynchronizationContext.Current);
            await release.Task;
            Assert.Same(routed, SynchronizationContext.Current);
            Assert.Equal(creator, Environment.CurrentManagedThreadId);
            return 42;
        });
        ui.Drain(); Assert.False(result.IsCompleted);
        Worker(() => release.SetResult());
        Assert.True(SpinWait.SpinUntil(() => !ui.Pending.IsEmpty, TimeSpan.FromSeconds(4)));
        Assert.Equal(owner.Id, ui.Callers.Last()); ui.Drain();
        Assert.Equal(42, await result.WaitAsync(TimeSpan.FromSeconds(4)));
    }
    [Fact]
    public async Task FinalStopCompletesAcceptedRequestEvenWhenItsQueueCallbackNeverRuns()
    {
        var ui = new UiQueue(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new()); int ran = 0;
        Task request = routed.InvokeAsync(() => ran++); Assert.Single(ui.Pending);
        routed.Stop(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        ui.Drain(); Assert.Equal(0, ran);
    }
    [Fact]
    public async Task RequestCancellationBeforeAdmissionDoesNotQueueOrRunOperation()
    {
        var ui = new UiQueue(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new()); using var cancel = new CancellationTokenSource(); cancel.Cancel();
        int ran = 0; Task request = routed.InvokeAsync(() => ran++, cancel.Token);
        Assert.Empty(ui.Pending); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request); Assert.Equal(0, ran);
    }
    [Fact]
    public async Task RequestCancellationAfterAdmissionSkipsItsPendingOperation()
    {
        var ui = new UiQueue(); using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new()); using var cancel = new CancellationTokenSource();
        int ran = 0; Task request = routed.InvokeAsync(() => ran++, cancel.Token); cancel.Cancel(); ui.Drain();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request); Assert.Equal(0, ran);
    }
    [Fact]
    public async Task InvokeAsyncPropagatesQueueRejectionAndOperationFailure()
    {
        var ui = new UiQueue { Accept = false }; using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new());
        Task rejected = routed.InvokeAsync(static () => { }); ui.Accept = true;
        var expected = new IOException("Operation failed"); Task failed = routed.InvokeAsync(() => throw expected); ui.Drain();
        await Assert.ThrowsAsync<InvalidOperationException>(() => rejected);
        Assert.Same(expected, await Assert.ThrowsAsync<IOException>(() => failed));
    }
    [Fact]
    public async Task FailedPrebindDrainCancelsPreviouslyAcceptedTask()
    {
        var ui = new UiQueue { Accept = false }; using var routed = new OwnerAffinityDispatcher(ui.Enqueue, new()); using var owner = new Owner(); Task? early = null;
        Worker(() => early = routed.InvokeAsync(static () => { }));
        Assert.Equal(1, routed.EarlyPendingCount);
        Assert.Throws<InvalidOperationException>(() => routed.Bind(owner.Invoke));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => early!);
    }
}
