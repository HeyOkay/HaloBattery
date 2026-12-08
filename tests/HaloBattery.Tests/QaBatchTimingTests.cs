using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using NSubstitute;

namespace HaloBattery.Tests;

[CollectionDefinition("QA timing isolated", DisableParallelization = true)]
public sealed class QaTimingCollection { }

[Collection("QA timing isolated")]
public sealed class QaBatchTimingTests
{
    private sealed class Provider(Func<Task<IReadOnlyList<DeviceStatus>>> poll) : IDeviceProvider
    {
        public string Name => "timing";
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => poll();
    }
    private static QaTimingSnapshot Stage(string name) => QaTimingProbe.ReadStages().Single(x => x.Name == name);
    [Fact]
    public void DisabledProbeDoesNotTakeSamplesEvenWhenEnabledBeforeEnd()
    {
        QaTimingCounter counter = default;
        QaTimingProbe.Enabled = false;
        long start = QaTimingProbe.Begin(ref counter);
        try
        {
            QaTimingProbe.Enabled = true;
            QaTimingProbe.End(ref counter, start);
            Assert.Equal(0, start);
            Assert.Equal(0, QaTimingProbe.Read(ref counter, "disabled").Started);
            Assert.Equal(0, QaTimingProbe.Read(ref counter, "disabled").Completed);
        }
        finally { QaTimingProbe.Enabled = false; }
    }
    [Fact]
    public async Task ProviderHeadEndsWhenTaskIsReturnedBeforeItsAsynchronousTail()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var tail = new TaskCompletionSource<IReadOnlyList<DeviceStatus>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider(() => { entered.Set(); release.Wait(); return tail.Task; });
        using var polling = new PollingCoordinator([new(provider)]);
        QaTimingProbe.Enabled = true;
        Task<PollSnapshot>? poll = null;
        try
        {
            poll = polling.PollOnceAsync();
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            var running = Assert.Single(polling.ProviderPollHeadTimings);
            Assert.Equal("timing:0", running.Name);
            Assert.Equal(1, running.Started);
            Assert.Equal(0, running.Completed);
            release.Set();
            Assert.True(SpinWait.SpinUntil(() => polling.ProviderPollHeadTimings[0].Completed == 1, TimeSpan.FromSeconds(5)));
            var returned = Assert.Single(polling.ProviderPollHeadTimings);
            Assert.False(poll.IsCompleted);
            Assert.True(returned.TotalTicks > 0);
            Assert.True(returned.LastCompletedManagedThreadId > 0);
            tail.SetResult([]);
            await poll.WaitAsync(TimeSpan.FromSeconds(5));
            var complete = Assert.Single(polling.ProviderPollHeadTimings);
            Assert.Equal(returned, complete); // Await completion must add no head time/sample.
        }
        finally
        {
            release.Set(); tail.TrySetResult([]);
            if (poll is not null) await poll.WaitAsync(TimeSpan.FromSeconds(5));
            QaTimingProbe.Enabled = false;
        }
    }
    [Fact]
    public async Task SynchronousProviderFailureKeepsSchedulerErrorAndCompletesHeadSample()
    {
        using var polling = new PollingCoordinator([new(new Provider(() => throw new IOException("head failure")))]);
        QaTimingProbe.Enabled = true;
        try
        {
            var snapshot = await polling.PollOnceAsync();
            Assert.Contains(snapshot.Errors.Values, text => text.Contains("head failure", StringComparison.Ordinal));
            var sample = Assert.Single(polling.ProviderPollHeadTimings);
            Assert.Equal(1, sample.Started); Assert.Equal(1, sample.Completed);
        }
        finally { QaTimingProbe.Enabled = false; }
    }
    [Fact]
    public void PresenceAndNativeFailuresPreserveExceptionsAndCompleteTheirReadSamples()
    {
        var presence = Substitute.For<IHidPresenceSource>();
        var native = Substitute.For<IHidTransport>();
        var firstFailure = new IOException("presence failure");
        presence.InterfacePaths().Returns(_ => throw firstFailure);
        var presenceBefore = Stage("HidPresenceRead");
        QaTimingProbe.Enabled = true;
        try
        {
            Assert.Same(firstFailure, Assert.Throws<IOException>(() => new HidEnumerationCache(native, presence).Enumerate()));
            var presenceAfter = Stage("HidPresenceRead");
            Assert.Equal(presenceBefore.Started + 1, presenceAfter.Started);
            Assert.Equal(presenceBefore.Completed + 1, presenceAfter.Completed);
            var absentPresence = Substitute.For<IHidPresenceSource>();
            absentPresence.InterfacePaths().Returns((IReadOnlySet<string>?)null);
            var nativeFailure = new IOException("native failure");
            native.Enumerate(0, 0).Returns(_ => throw nativeFailure);
            var nativeBefore = Stage("HidNativeRead");
            Assert.Same(nativeFailure, Assert.Throws<IOException>(() => new HidEnumerationCache(native, absentPresence).Enumerate()));
            var nativeAfter = Stage("HidNativeRead");
            Assert.Equal(nativeBefore.Started + 1, nativeAfter.Started);
            Assert.Equal(nativeBefore.Completed + 1, nativeAfter.Completed);
        }
        finally { QaTimingProbe.Enabled = false; }
    }
}
