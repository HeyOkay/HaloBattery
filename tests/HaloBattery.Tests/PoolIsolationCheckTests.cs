using HaloBattery.Core.Diagnostics;

namespace HaloBattery.Tests;

[Collection("QA timing isolated")]
public sealed class PoolIsolationCheckTests
{
    [Fact]
    public async Task HealthyProviderPublishesWhileFourRealSynchronousFakeHeadsAreHeldAndCleanupDrains()
    {
        var result = await PoolIsolationCheck.RunAsync();
        Assert.True(result.IsolationPassed, result.Error ?? result.CleanupError);
        Assert.True(result.NoHardware);
        Assert.True(result.All4Entered);
        Assert.True(result.FastCompletedBeforeRelease);
        Assert.True(result.FastPublishedBeforeRelease);
        Assert.Equal(4, result.BlockersStarted); Assert.Equal(4, result.BlockersReturned);
        Assert.Equal(0, result.BlockersActiveAfterCleanup); Assert.Equal(0, result.SelfTimeouts);
        Assert.True(result.CleanupCompleted); Assert.False(result.CleanupDeferred);
        Assert.Equal(4, result.BlockerManagedThreadIds.Distinct().Count());
        Assert.DoesNotContain(result.HealthyManagedThreadId, result.BlockerManagedThreadIds);
        Assert.True(result.PoolThreadsHealthy >= 5);
        Assert.True(result.HealthyAfterAllBlockedMilliseconds >= 0);
        Assert.True(result.PublicationAfterAllBlockedMilliseconds >= result.HealthyAfterAllBlockedMilliseconds);
        Assert.Equal(result.IsolationPassed && result.Minimum4Confirmed, result.Passed);
        Assert.False(PoolIsolationCheck.IsRunning);
        // JIT test-runner minimum is intentionally not changed here. Exact compiled
        // NativeAOT feature invocation must independently confirm MinimumWorkers=4.
    }
    [Fact]
    public async Task PreCancelledCheckAdmitsNoProviderAndReleasesGlobalProbeGuard()
    {
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        var result = await PoolIsolationCheck.RunAsync(cancellation.Token);
        Assert.True(result.Cancelled); Assert.False(result.Passed);
        Assert.Equal(0, result.BlockersStarted); Assert.Equal(0, result.BlockersReturned);
        Assert.Equal(0, result.FastCallbacks); Assert.Empty(result.BlockerManagedThreadIds);
        Assert.True(result.CleanupCompleted); Assert.False(result.CleanupDeferred);
        Assert.False(PoolIsolationCheck.IsRunning);
    }
}
