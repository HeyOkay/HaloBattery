using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

public sealed class LogitechG435Tests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AllSixtyUniqueGoldensIncludingWholePollScenariosReplayInEitherOrder(bool reverse)
    {
        var records = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository()).Observations.Where(record => record.Provider == "logitech_g435_rtk").ToArray();
        Assert.Equal(60, records.Length);
        if (reverse) Array.Reverse(records);
        var grouped = await LogitechG435Adapters.ReplayGroupsAsync(records);
        Assert.Equal(18, grouped.Count);
        var set = grouped.ToHashSet(); Assert.Equal(grouped.Count, set.Count);
        Assert.All(grouped, record => Assert.Contains(record, records));
        var result = await new GoldenReplayRunner(new GoldenAdapterRegistry(LogitechG435Adapters.Create())).ReplayAsync(records.Where(record => !set.Contains(record)));
        Assert.Equal(0, result.Pending); Assert.Equal(60, result.Replayed + grouped.Count);
    }

    [Theory]
    [InlineData(3200, 0)] [InlineData(3300, 0)] [InlineData(3400, 2)]
    [InlineData(3500, 5)] [InlineData(3550, 8)] [InlineData(3600, 10)]
    [InlineData(3650, 20)] [InlineData(3700, 30)] [InlineData(3750, 40)]
    [InlineData(3800, 50)] [InlineData(3840, 56)] [InlineData(3900, 65)]
    [InlineData(4000, 80)] [InlineData(4100, 90)] [InlineData(4200, 100)] [InlineData(4300, 100)]
    public void CurvePreservesPythonBankersRoundingAndEndpoints(int millivolts, int expected) => Assert.Equal(expected, LogitechG435RtkProvider.VoltsToPercent(millivolts));

    [Fact]
    public void ParserRejectsFirstInvalidMarkerEvenIfLaterMarkerIsValid()
    {
        Assert.Null(LogitechG435RtkProvider.ParseMillivolts([6, 0x80, 0, 102, 0, ..LogitechG435Adapters.Good]));
        Assert.Equal(3840, LogitechG435RtkProvider.ParseMillivolts([6, 0x50, 0x49, 1, 0xc2, 0x24, 0xa8, 5, 0, 7, 0, 6, 0x80, 0, 0, 0xf, 0, 0]));
    }

    [Fact]
    public async Task ConstructorDoesNoIoAndWrongProductOrCollectionIsNeverOpened()
    {
        var fixture = new LogitechG435Adapters.Fixture();
        var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
        Assert.Empty(fixture.Steps);
        fixture.Entries = [LogitechG435Adapters.Info() with { ProductId = 0x0adf }];
        Assert.Empty(await provider.PollAsync());
        fixture.Entries = [LogitechG435Adapters.Info() with { UsagePage = 0x0c }];
        Assert.Empty(await provider.PollAsync()); Assert.Equal(0, fixture.OpenAttempts);
    }

    [Fact]
    public async Task FailedEntryClosesWithoutExitAndRetriesNextPoll()
    {
        var fixture = new LogitechG435Adapters.Fixture { SendResult = bytes => bytes[1] == 1 ? -1 : null };
        var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
        var failed = Assert.Single(await provider.PollAsync());
        Assert.False(failed.Online); Assert.Null(failed.Level); Assert.Equal(0, fixture.ExitAttempts); Assert.Equal(1, fixture.Closes);
        Assert.Single(fixture.Sent);
        fixture.SendResult = null; fixture.Replies = new([[], LogitechG435Adapters.Good]); fixture.Clock.Now += 60;
        Assert.Equal(56, Assert.Single(await provider.PollAsync()).Level); Assert.Equal(2, fixture.OpenAttempts);
    }

    [Theory]
    [InlineData("enter")] [InlineData("remote-on")] [InlineData("battery")] [InlineData("remote-off")]
    public async Task WriteExceptionsPreservePythonCleanupAndTransientEntryRetry(string command)
    {
        var fixture = new LogitechG435Adapters.Fixture { Replies = new([[], LogitechG435Adapters.Good]) };
        fixture.SendFailure = frame => (command switch
        {
            "enter" => frame[1] == 1,
            "remote-on" => frame[1] == 4 && frame[10] == 0xe1 && frame[11] == 1,
            "battery" => frame[1] == 4 && frame[11] == 0x31,
            "remote-off" => frame[1] == 4 && frame[10] == 0xe1 && frame[11] == 0,
            _ => false
        }) ? new IOException("write failed") : null;
        var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
        await provider.PollAsync(); Assert.Equal(1, fixture.Closes);
        if (command == "enter")
        {
            Assert.Equal(0, fixture.ExitAttempts);
            fixture.SendFailure = null; await provider.PollAsync(); Assert.Equal(2, fixture.OpenAttempts);
        }
        else
        {
            Assert.Equal(1, fixture.ExitAttempts);
            var requests = fixture.Steps.Where(step => step.Operation == HidReplayOperation.SendFeatureReport).Select(step => step.Request!).ToArray();
            Assert.Equal(0xe1, requests[^2][10]); Assert.Equal(0, requests[^2][11]); Assert.Equal(8, requests[^1][1]);
            fixture.Clock.Now += 60; await provider.PollAsync(); Assert.Equal(1, fixture.OpenAttempts);
        }
    }

    [Fact]
    public async Task ExactReportBytesRestoreRemoteModeBeforeExitingAndCloseLast()
    {
        var fixture = new LogitechG435Adapters.Fixture { Replies = new([[], LogitechG435Adapters.Good]) };
        var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
        await provider.PollAsync();
        // Independently spell the source's five requests, including all 64 bytes.
        byte[][] expected = [[6, 1, 3], [6, 4, 3, 0, 7, 0x50, 0x41, 0x0e, 0, 2, 0xe1, 1], [6, 4, 3, 0, 7, 0x50, 0x41, 6, 0, 1, 0, 0x31], [6, 4, 3, 0, 7, 0x50, 0x41, 0x0e, 0, 2, 0xe1, 0], [6, 8, 3]];
        Assert.Equal(expected.Length, fixture.Sent.Count);
        for (var index = 0; index < expected.Length; index++) Assert.Equal(expected[index].Concat(new byte[64 - expected[index].Length]), fixture.Sent[index]);
        Assert.Equal(HidReplayOperation.Close, fixture.Steps[^1].Operation);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)]
    public async Task ReadErrorsStillRestoreBothModesAndArmCompletedSessionFloor(int failingRead)
    {
        var fixture = new LogitechG435Adapters.Fixture { ReadFailure = index => index >= failingRead ? new IOException("unplug") : null };
        var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
        var status = Assert.Single(await provider.PollAsync()); Assert.False(status.Online); Assert.Null(status.Level);
        AssertRestored(fixture); var attempts = fixture.OpenAttempts;
        fixture.Clock.Now += 60; await provider.PollAsync(); Assert.Equal(attempts, fixture.OpenAttempts);
    }

    [Fact]
    public async Task FailedRemoteOffDoesNotPreventExitAndTwoFailedExitsStillClose()
    {
        var fixture = new LogitechG435Adapters.Fixture
        {
            Replies = new([[], LogitechG435Adapters.Good]), ExitFailures = 2,
            SendResult = frame => frame[1] == 4 && frame[10] == 0xe1 && frame[11] == 0 ? -1 : null
        };
        var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
        Assert.Equal(56, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal(2, fixture.ExitAttempts); Assert.Equal(1, fixture.Closes);
        Assert.Equal(HidReplayOperation.Close, fixture.Steps[^1].Operation);
        Assert.Contains(provider.Diagnostics, text => text.Contains("feature write refused"));
        // Python does not promise verified restoration: two failed EXIT sends
        // remain diagnostic errors, with the completed-session floor retained.
        fixture.Clock.Now += 60; await provider.PollAsync(); Assert.Equal(1, fixture.OpenAttempts);
    }

    [Theory]
    [InlineData(.25, false)] [InlineData(.12, true)] [InlineData(.05, true)]
    public async Task CancellationRestoresAnyEnteredModesAndDoesNotArmCache(double delayToCancel, bool remoteEntered)
    {
        var fixture = new LogitechG435Adapters.Fixture();
        using var cancellation = new CancellationTokenSource();
        fixture.Clock.OnDelay = delay => { if (Math.Abs(delay.TotalSeconds - delayToCancel) < .001) cancellation.Cancel(); };
        var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancellation.Token));
        Assert.Equal(1, fixture.Closes); Assert.Equal(8, fixture.Sent[^1][1]);
        Assert.Equal(remoteEntered, fixture.Sent.Any(frame => frame[1] == 4 && frame[10] == 0xe1 && frame[11] == 0));
        fixture.Clock.OnDelay = null; fixture.Replies = new([[], LogitechG435Adapters.Good]);
        Assert.Equal(56, Assert.Single(await provider.PollAsync()).Level); Assert.Equal(2, fixture.OpenAttempts);
    }

    [Fact]
    public async Task EnterAcknowledgementIsDiscardedEvenIfItLooksLikeBatteryAndLocal102NeverBecomesLevel()
    {
        var fixture = new LogitechG435Adapters.Fixture { Replies = new([LogitechG435Adapters.Good, [6, 6, 0x80, 0, 102, 0]]) };
        var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
        var result = Assert.Single(await provider.PollAsync()); Assert.Null(result.Level); Assert.False(result.Online); AssertRestored(fixture);
    }

    [Fact]
    public async Task ExactCacheBoundaryStartsFromCompletedReadAndEnumerationFailurePreservesCache()
    {
        var fixture = new LogitechG435Adapters.Fixture { Replies = new([[], LogitechG435Adapters.Good]) };
        // Complete at an exactly representable value so an ULP in subtracting
        // elapsed doubles does not put the nominal boundary just below 900.
        fixture.Clock.Now = 1024 - .25 - .12;
        var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
        await provider.PollAsync(); var completed = fixture.Clock.Now;
        fixture.Clock.Now = completed + 899.999; await provider.PollAsync(); Assert.Equal(1, fixture.OpenAttempts);
        fixture.FailEnumeration = true; Assert.Empty(await provider.PollAsync());
        fixture.FailEnumeration = false; Assert.Equal(56, Assert.Single(await provider.PollAsync()).Level); Assert.Equal(1, fixture.OpenAttempts);
        fixture.Clock.Now = completed + 900; fixture.Replies = new([[], LogitechG435Adapters.Good]); await provider.PollAsync(); Assert.Equal(2, fixture.OpenAttempts);
    }

    [Fact]
    public async Task FailedOpenAfterOldReadingPreservesStatusButDoesNotRearmExpiredCache()
    {
        var fixture = new LogitechG435Adapters.Fixture { Replies = new([[], LogitechG435Adapters.Good]) };
        var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
        await provider.PollAsync(); fixture.Clock.Now += 901; fixture.FailOpen = true;
        var status = Assert.Single(await provider.PollAsync()); Assert.Equal(56, status.Level); Assert.True(status.Online);
        fixture.FailOpen = false; fixture.Replies = new([[], LogitechG435Adapters.Good]); await provider.PollAsync(); Assert.Equal(3, fixture.OpenAttempts);
    }
    private static void AssertRestored(LogitechG435Adapters.Fixture fixture)
    {
        Assert.Equal(8, fixture.Sent[^1][1]); Assert.Equal(1, fixture.Closes);
        Assert.Contains(fixture.Sent, frame => frame[1] == 4 && frame[10] == 0xe1 && frame[11] == 0);
    }
}
