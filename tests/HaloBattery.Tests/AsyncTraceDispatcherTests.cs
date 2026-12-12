using System.Collections.Concurrent;
using HaloBattery.Tray.Diagnostics;

namespace HaloBattery.Tests;

public sealed class AsyncTraceDispatcherTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task BlockedConsoleDoesNotBlockProducerOrIndependentFileWriter()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fileMarker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var trace = new AsyncTraceDispatcher(_ => { entered.TrySetResult(); release.Wait(); },
            line => { if (line.EndsWith("latest marker", StringComparison.Ordinal)) fileMarker.TrySetResult(); });
        try
        {
            trace.Publish("block console");
            await entered.Task.WaitAsync(Deadline);
            await Task.Run(() => { for (int i = 0; i < 1000; i++) trace.Publish("burst " + i); trace.Publish("latest marker"); }).WaitAsync(Deadline);
            await fileMarker.Task.WaitAsync(Deadline);
            var stats = trace.GetStatistics();
            Assert.Equal(0, stats.ConsoleWritten);
            Assert.True(stats.ConsoleDropped > 0);
            Assert.InRange(stats.ConsolePending, 0, AsyncTraceDispatcher.Capacity);
            Assert.True(stats.FileWritten > 0);
        }
        finally { release.Set(); trace.Dispose(); await trace.Completion.WaitAsync(Deadline); }
    }

    [Fact]
    public async Task OverflowDropsOldestAndRetainsLatestMarkerWithExactCounters()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new ConcurrentQueue<string>();
        var trace = new AsyncTraceDispatcher(line => { entered.TrySetResult(); release.Wait(); received.Enqueue(line); }, null);
        try
        {
            trace.Publish("in flight");
            await entered.Task.WaitAsync(Deadline);
            for (int i = 0; i < 100; i++) trace.Publish("queued " + i);
            trace.Publish("latest marker");
            var blocked = trace.GetStatistics();
            Assert.Equal(AsyncTraceDispatcher.Capacity, blocked.ConsolePending);
            Assert.Equal(102, blocked.ConsoleQueued);
            Assert.Equal(37, blocked.ConsoleDropped);
            release.Set(); trace.Dispose();
            await trace.Completion.WaitAsync(Deadline);
            Assert.EndsWith("latest marker", received.Last());
            Assert.DoesNotContain(received, line => line.EndsWith("queued 0", StringComparison.Ordinal));
            var final = trace.GetStatistics();
            Assert.Equal(final.ConsoleQueued, final.ConsoleWritten + final.ConsoleDropped);
            Assert.Equal(0, final.ConsolePending);
        }
        finally { release.Set(); trace.Dispose(); await trace.Completion.WaitAsync(Deadline); }
    }

    [Fact]
    public async Task ConcurrentProducersRemainBoundedAndAccountForBothSinks()
    {
        var trace = new AsyncTraceDispatcher(_ => { }, _ => { });
        try
        {
            await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
            {
                for (int i = 0; i < 1000; i++) trace.Publish(worker + ":" + i);
            }))).WaitAsync(Deadline);
            Assert.Equal(2, trace.GetStatistics().WorkerCount);
            trace.Dispose();
            await trace.Completion.WaitAsync(Deadline);
            var stats = trace.GetStatistics();
            Assert.Equal(8000, stats.ConsoleQueued);
            Assert.Equal(8000, stats.FileQueued);
            Assert.Equal(stats.ConsoleQueued, stats.ConsoleWritten + stats.ConsoleDropped);
            Assert.Equal(stats.FileQueued, stats.FileWritten + stats.FileDropped);
            Assert.Equal(0, stats.ConsolePending);
            Assert.Equal(0, stats.FilePending);
            Assert.Equal(0, stats.WorkerCount);
        }
        finally { trace.Dispose(); await trace.Completion.WaitAsync(Deadline); }
    }

    [Fact]
    public async Task SinkExceptionsAreContainedAndDoNotPreventLaterWrites()
    {
        int calls = 0;
        var trace = new AsyncTraceDispatcher(_ => { if (Interlocked.Increment(ref calls) == 1) throw new IOException("sink unavailable"); }, _ => throw new IOException("file unavailable"));
        try
        {
            trace.Publish("first"); trace.Publish("second");
            trace.Dispose(); await trace.Completion.WaitAsync(Deadline);
            var stats = trace.GetStatistics();
            Assert.Equal(1, stats.ConsoleFailures);
            Assert.Equal(1, stats.ConsoleWritten);
            Assert.Equal(2, stats.FileFailures);
            Assert.Equal(0, stats.FileWritten);
        }
        finally { trace.Dispose(); await trace.Completion.WaitAsync(Deadline); }
    }

    [Fact]
    public async Task DisposeNeverWaitsForBlockedSinkAndRejectsLaterMessages()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var trace = new AsyncTraceDispatcher(_ => { entered.TrySetResult(); release.Wait(); }, null);
        try
        {
            trace.Publish("blocked"); await entered.Task.WaitAsync(Deadline);
            await Task.Run(trace.Dispose).WaitAsync(Deadline);
            Assert.False(trace.Completion.IsCompleted);
            long accepted = trace.GetStatistics().ConsoleQueued;
            trace.Publish("after disposal"); trace.Dispose();
            Assert.Equal(accepted, trace.GetStatistics().ConsoleQueued);
        }
        finally { release.Set(); trace.Dispose(); await trace.Completion.WaitAsync(Deadline); }
    }

    [Fact]
    public async Task DisabledSinksAndUnusedEnabledSinksAllocateNoWorker()
    {
        var disabled = new AsyncTraceDispatcher(null, null);
        var unused = new AsyncTraceDispatcher(_ => throw new InvalidOperationException("must remain lazy"), null);
        try
        {
            disabled.Publish("ignored");
            Assert.Equal(default(TraceStatistics), disabled.GetStatistics());
            Assert.Equal(0, unused.GetStatistics().WorkerCount);
        }
        finally
        {
            disabled.Dispose(); unused.Dispose();
            await Task.WhenAll(disabled.Completion, unused.Completion).WaitAsync(Deadline);
        }
    }

    [Fact]
    public async Task CallerTextIsCappedBeforeEitherSinkReceivesIt()
    {
        var console = new ConcurrentQueue<string>();
        var file = new ConcurrentQueue<string>();
        var trace = new AsyncTraceDispatcher(console.Enqueue, file.Enqueue);
        try
        {
            trace.Publish(new string('x', 10000) + "must be truncated");
            trace.Dispose(); await trace.Completion.WaitAsync(Deadline);
            string line = Assert.Single(console);
            Assert.Equal(line, Assert.Single(file));
            Assert.EndsWith(new string('x', AsyncTraceDispatcher.MaximumTextLength), line);
            Assert.DoesNotContain("must be truncated", line);
            Assert.InRange(line.Length, AsyncTraceDispatcher.MaximumTextLength, AsyncTraceDispatcher.MaximumTextLength + 40);
        }
        finally { trace.Dispose(); await trace.Completion.WaitAsync(Deadline); }
    }
}
