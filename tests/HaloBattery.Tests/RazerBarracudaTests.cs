using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.Golden.RazerBarracudaAdapters;

namespace HaloBattery.Tests;

public sealed class RazerBarracudaTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireBarracudaCorpusReplaysInBothOrders(bool reverse)
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository());
        var records = corpus.Observations.Where(record => record.Provider is "barracuda" or "barracuda_x").ToArray();
        Assert.Equal(162, records.Length); Assert.Equal(42, records.Count(record => record.Provider == "barracuda")); Assert.Equal(120, records.Count(record => record.Provider == "barracuda_x"));
        if (reverse) Array.Reverse(records);
        var grouped = await ReplayGroupsAsync(records); var set = grouped.ToHashSet();
        Assert.Equal(grouped.Count, set.Count); Assert.All(grouped, record => Assert.Contains(record, records));
        var coverage = await new GoldenReplayRunner(new GoldenAdapterRegistry(Create())).ReplayAsync(records.Where(record => !set.Contains(record)));
        Assert.Equal(0, coverage.Pending); Assert.Equal(162, coverage.Replayed + grouped.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConstructorsAndMetadataPerformNoIo(bool isX)
    {
        var fixture = new Fixture(isX);
        IDeviceProvider provider = isX ? new BarracudaXProvider(fixture, fixture.Clock, new()) : new BarracudaProvider(fixture, fixture.Clock);
        Assert.Equal(isX ? "barracuda_x" : "barracuda", provider.Name); Assert.Empty(provider.Diagnostics); Assert.Empty(provider.LegacyKeyAliases); Assert.Empty(fixture.Steps);
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(canceled.Token)); Assert.Empty(fixture.Steps);
    }

    [Theory]
    [InlineData(false, 0x053a, 0x000c)]
    [InlineData(false, 0x0552, 0xff00)]
    [InlineData(false, 0x0529, 0xff00)]
    [InlineData(true, 0x0550, 0xff00)]
    [InlineData(true, 0x053a, 0xff00)]
    [InlineData(true, 0x0552, 0x000c)]
    public async Task ForeignPidAndCollectionNeverOpen(bool isX, int pid, int page)
    {
        var fixture = new Fixture(isX); fixture.Entries = [fixture.Entries[0] with { ProductId = (ushort)pid, UsagePage = (ushort)page }];
        IDeviceProvider provider = isX ? new BarracudaXProvider(fixture, fixture.Clock, new()) : new BarracudaProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync()); Assert.Equal(1, fixture.Enumerations); Assert.Equal(0, fixture.Opens); Assert.Empty(fixture.Sent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothProvidersUseSharedVendorCacheAndAbsentVidSkipsNative(bool absent)
    {
        var fixture = new Fixture(false) { Entries = [ProInfo() with { UsagePage = 0xc }] };
        var cache = new HidEnumerationCache(fixture, new Presence(absent ? [] : [@"hid#vid_1532&pid_053a"]), fixture.Clock);
        Assert.Empty(await new BarracudaProvider(cache, fixture.Clock).PollAsync());
        Assert.Empty(await new BarracudaXProvider(cache, fixture.Clock, new()).PollAsync());
        Assert.Equal(absent ? 0 : 1, fixture.Enumerations); Assert.Equal(0, fixture.Opens);
        Assert.Equal(absent ? 2 : 0, cache.AbsentSkips); Assert.Equal(absent ? 0 : 1, cache.CacheHits);
    }
    private sealed class Presence(string[] paths) : IHidPresenceSource
    {
        public IReadOnlySet<string>? InterfacePaths() => paths.ToHashSet(StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnumerationAndOpenFailuresRemainOfflineAndCloseOnlyOpenedDevices(bool isX)
    {
        var fixture = new Fixture(isX) { FailEnumeration = true };
        IDeviceProvider provider = isX ? new BarracudaXProvider(fixture, fixture.Clock, new()) : new BarracudaProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync()); Assert.Equal(0, fixture.Opens);
        fixture.FailEnumeration = false; fixture.FailOpen = true;
        var status = Assert.Single(await provider.PollAsync()); Assert.Null(status.Level); Assert.False(status.Online); Assert.Equal(0, fixture.Closes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(255)]
    public async Task ProUsesBatteryBoundariesAndUnknownCharging(int level)
    {
        var fixture = new Fixture(false) { Answers = new() { [0x21] = (byte)level } };
        var status = Assert.Single(await new BarracudaProvider(fixture, fixture.Clock).PollAsync());
        Assert.Equal(level <= 100 ? (int?)level : null, status.Level); Assert.Equal(level <= 100, status.Online); Assert.False(status.Charging); Assert.True(status.ChargingKnown);
        Assert.Equal(2, fixture.Sent.Count(frame => frame[7] == 2)); Assert.Equal(1, fixture.Closes);
    }

    [Fact]
    public void ProReplyOffsetsTruncationAndMarkerMatchPython()
    {
        var prefixed = ProReply(0x21, 77);
        Assert.True(BarracudaProvider.IsReply(prefixed)); Assert.Equal(new byte[] { 77 }, BarracudaProvider.ParseReply(prefixed, 0x21));
        var bare = prefixed[1..]; Assert.True(BarracudaProvider.IsReply(bare)); Assert.Equal(new byte[] { 77 }, BarracudaProvider.ParseReply(bare, 0x21));
        Assert.Null(BarracudaProvider.ParseReply(prefixed[..16], 0x21)); Assert.Null(BarracudaProvider.ParseLevel([]));
        prefixed[15] = 32; Assert.Equal(new byte[] { 77 }, BarracudaProvider.ParseReply(prefixed[..17], 0x21)); // Python slice is deliberately short.
        prefixed[15] = 33; Assert.Null(BarracudaProvider.ParseReply(prefixed, 0x21));
        prefixed[15] = 1; prefixed[14] = 2; Assert.Equal(new byte[] { 77 }, BarracudaProvider.ParseReply(prefixed, 0x21));
        prefixed[4] = 0x4a; Assert.False(BarracudaProvider.IsReply(prefixed)); Assert.Equal(new byte[] { 77 }, BarracudaProvider.ParseReply(prefixed, 0x21)); // Parser does not require marker in Python.
        for (var length = 0; length < 16; length++) { Assert.Null(BarracudaProvider.ParseReply(prefixed[..length], 0x21)); }
    }

    [Fact]
    public async Task ProCancellationAfterRemoteStillRestoresAndCloses()
    {
        var fixture = new Fixture(false); using var cancel = new CancellationTokenSource();
        fixture.Clock.OnDelay = _ => cancel.Cancel();
        var provider = new BarracudaProvider(fixture, fixture.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token));
        Assert.Equal(new[] { 1, 0 }, fixture.Sent.Select(frame => (int)frame[9])); Assert.Equal(1, fixture.Closes);
        // Cancellation must release the poll gate too.
        fixture.Clock.OnDelay = null; fixture.Answers = new() { [0x21] = 50, [0x2a] = 0 };
        Assert.Equal(50, Assert.Single(await provider.PollAsync()).Level);
    }

    [Fact]
    public async Task ProReadDisconnectAndAmbiguousWritesStillRestoreWithoutNewRetries()
    {
        var fixture = new Fixture(false) { ReadFailure = _ => new IOException("disconnected") };
        var result = await new BarracudaProvider(fixture, fixture.Clock).ReadBatteryAsync(ProInfo().Path);
        Assert.Equal(("offline", (int?)null, false), result); Assert.Equal(1, fixture.Closes); Assert.Equal(0, fixture.Sent[^1][9]);
        fixture = new Fixture(false) { WriteFailure = frame => frame[9] == 1 ? new IOException("ambiguous write") : null };
        result = await new BarracudaProvider(fixture, fixture.Clock).ReadBatteryAsync(ProInfo().Path);
        Assert.Equal("offline", result.State); Assert.Equal(4, fixture.Sent.Count); Assert.Equal(0, fixture.Sent[^1][9]); Assert.Equal(1, fixture.Closes);
    }

    [Fact]
    public async Task ProLaterExplicitRefusalCannotEraseEarlierAmbiguousRemoteAttempt()
    {
        var fixture = new Fixture(false) { WriteResults = new([-1, -1, 64]) }; var attempts = 0;
        fixture.WriteFailure = frame => frame[9] == 1 && attempts++ == 0 ? new IOException("first write may have reached device") : null;
        var provider = new BarracudaProvider(fixture, fixture.Clock);
        Assert.Equal("offline", (await provider.ReadBatteryAsync(ProInfo().Path)).State);
        Assert.Equal(new[] { 1, 1, 1, 0 }, fixture.Sent.Select(frame => (int)frame[9])); Assert.Equal(1, fixture.Closes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(63)]
    public async Task NativeNonnegativeShortWriteRetainsPythonAcceptance(int writeResult)
    {
        var fixture = new Fixture(false) { Answers = new() { [0x21] = 77, [0x2a] = 0 }, WriteResults = new([writeResult, writeResult, writeResult, writeResult]) };
        Assert.Equal(77, (await new BarracudaProvider(fixture, fixture.Clock).ReadBatteryAsync(ProInfo().Path)).Level);
        Assert.Equal(1, fixture.Closes);
    }

    [Fact]
    public void XPickKeepsStableMetadataPriorityAndUnknownFallback()
    {
        var a = new BarracudaXCandidate(XInfo() with { InterfaceNumber = 1 });
        var b = new BarracudaXCandidate(XInfo() with { InterfaceNumber = 2 }, 32, 32);
        var c = new BarracudaXCandidate(XInfo() with { InterfaceNumber = 3 }, 64, 64);
        var d = new BarracudaXCandidate(XInfo() with { InterfaceNumber = 4 }, 64, 64);
        Assert.Same(c, BarracudaXProvider.Pick([a, b, c, d])); Assert.Same(b, BarracudaXProvider.Pick([a, b])); Assert.Same(a, BarracudaXProvider.Pick([a]));
        Assert.Null(BarracudaXProvider.Pick(new[] { a with { Info = a.Info with { UsagePage = 0xc } } }));
        Assert.Same(a.Info, BarracudaXProvider.Pick(new[] { a.Info, b.Info }));
    }

    [Fact]
    public void XSequenceRollsOneTo127AndNeverZero()
    {
        var sequence = new BarracudaXSequence();
        for (var index = 0; index < 3 * 127; index++) Assert.Equal(index % 127 + 1, sequence.Next());
    }

    [Theory]
    [InlineData(2499, null)]
    [InlineData(2500, 2500)]
    [InlineData(4500, 4500)]
    [InlineData(4501, null)]
    public void XVoltageBoundsAndFrameValidation(int millivolts, int? expected)
    {
        byte[] payload = [6, 0x82, 0, (byte)millivolts, (byte)(millivolts >> 8)];
        Assert.Equal(expected, BarracudaXProvider.BatteryMillivolts(payload)); payload[2] = 5; Assert.Null(BarracudaXProvider.BatteryMillivolts(payload));
        Assert.Null(BarracudaXProvider.BatteryMillivolts(payload[..4])); payload[2] = 0; payload[0] = 0xe; Assert.Null(BarracudaXProvider.BatteryMillivolts(payload));
    }

    [Fact]
    public void XConcatenatedFramesWrongSequenceAndTruncation()
    {
        var eventFrame = XReply(0x11, 1, mv: 4000)[3..]; var answer = XReply(6, 9, mv: 3975)[3..];
        byte[] report = [1, 0x80, (byte)(eventFrame.Length + answer.Length), ..eventFrame, ..answer];
        Assert.Equal(new byte[] { 6, 0x89, 0, 0x87, 0x0f }, BarracudaXProvider.FindFrame(report, 3, report.Length - 3, 6, 9));
        Assert.Null(BarracudaXProvider.FindFrame(report, 3, report.Length - 3, 6, 10));
        for (var length = 0; length < answer.Length; length++) Assert.Null(BarracudaXProvider.FindFrame(answer[..length], 0, length, 6, 9));
        report[3] = 0x51; Assert.Null(BarracudaXProvider.FindFrame(report, 3, report.Length - 3, 6, 9));
    }

    [Fact]
    public async Task XRemoteMissingAckAndReadFailureStillRestoreLocal()
    {
        foreach (var failRead in new[] { false, true })
        {
            var fixture = new Fixture(true) { AcknowledgeLocal = true };
            fixture.Replies.Enqueue([1, 0x40, 1, 1]); if (failRead) fixture.ReadFailure = index => index == 1 ? new IOException("remote ACK read failed") : null;
            var provider = new BarracudaXProvider(fixture, fixture.Clock, new());
            Assert.Null(await provider.AskAsync(XInfo())); Assert.Equal(3, fixture.Sent.Count); Assert.Equal(0, fixture.Sent[^1][^1]); Assert.Equal(1, fixture.Closes);
            Assert.Contains(provider.Diagnostics, line => line.Contains(failRead ? "remote ACK read failed" : "remote mode refused", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task XEmptyShortAndRefusedRemoteAcksStillIssueExactlyOneLocalCommand(int variant)
    {
        var fixture = new Fixture(true) { AcknowledgeLocal = true }; fixture.Replies.Enqueue([1, 0x40, 1, 1]);
        byte[] payload = variant switch { 0 => [], 1 => [0xe], 2 => [0xe, 0x81], _ => [0xe, 0x81, 2] };
        fixture.Replies.Enqueue([1, 0x80, (byte)(10 + payload.Length), 0x50, 0x49, 0, 0, 0, 0, 0, 0, (byte)payload.Length, 0, ..payload]);
        var provider = new BarracudaXProvider(fixture, fixture.Clock, new()); Assert.Null(await provider.AskAsync(XInfo()));
        Assert.Equal(3, fixture.Sent.Count); Assert.Equal(0, fixture.Sent[^1][^1]); Assert.Equal(1, fixture.Closes);
        Assert.Contains(provider.Diagnostics, line => line.Contains("remote mode refused", StringComparison.Ordinal));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("local mode restoration", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task XInvalidSamplesAreDiscardedAndOnlyValidSamplesDriveTrend(bool allInvalid)
    {
        var fixture = new Fixture(true);
        fixture.Script(allInvalid ? [0, 2499, 4501, 5000, 0, 100, 5000] : [2499, 4501, 3975, 0, 5000, 3976, 3978]);
        var provider = new BarracudaXProvider(fixture, fixture.Clock, new()); var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(allInvalid ? null : (int?)72, status.Level); Assert.Equal(!allInvalid, status.Online); Assert.False(status.Charging);
        Assert.Equal(10, fixture.Sent.Count); Assert.Equal(0, fixture.Sent[^1][^1]); Assert.Equal(1, fixture.Closes);
        if (allInvalid) Assert.Contains(provider.Diagnostics, line => line.Contains("no voltage in any sample", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task XCancelDuringRemoteOrSampleStillRestoresLocal(bool duringSample)
    {
        var fixture = new Fixture(true) { AcknowledgeLocal = true }; using var cancel = new CancellationTokenSource();
        fixture.Replies.Enqueue([1, 0x40, 1, 1]);
        fixture.Replies.Enqueue(XReply(0xe, 1));
        if (duringSample) { fixture.Replies.Enqueue(XReply(6, 2, mv: 3975)); fixture.Clock.OnDelay = _ => cancel.Cancel(); }
        else fixture.OnWrite = frame => { if (frame.Length == 10 && frame[^1] == 1 && frame[^2] == 0xe1) cancel.Cancel(); };
        var provider = new BarracudaXProvider(fixture, fixture.Clock, new());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token));
        Assert.Equal(0, fixture.Sent[^1][^1]); Assert.Equal(1, fixture.Closes); Assert.Single(fixture.Sent, frame => frame.Length == 10 && frame[^2] == 0xe1 && frame[^1] == 0);
    }

    [Fact]
    public async Task XSamplingAndRestorationErrorsBothRemainVisibleAndClose()
    {
        var fixture = new Fixture(true); fixture.Replies.Enqueue([1, 0x40, 1, 1]); fixture.Replies.Enqueue(XReply(0xe, 1));
        fixture.WriteFailure = frame => frame.Length == 10 && frame[5] == 6 ? new IOException("battery disconnected") : frame.Length == 10 && frame[^1] == 0 ? new IOException("local disconnected") : null;
        var provider = new BarracudaXProvider(fixture, fixture.Clock, new());
        Assert.Null(await provider.AskAsync(XInfo())); Assert.Equal(1, fixture.Closes);
        Assert.Contains(provider.Diagnostics, line => line.Contains("battery disconnected", StringComparison.Ordinal));
        Assert.Contains(provider.Diagnostics, line => line.Contains("local mode restoration failed", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task XBadHandshakeNeverSendsRemoteOrLocal(int variant)
    {
        var fixture = new Fixture(true); fixture.Replies.Enqueue(variant switch { 0 => [1], 1 => [1, 0x40], 2 => [1, 0x40, 1], _ => [1, 0x40, 0, 1] });
        Assert.Null(await new BarracudaXProvider(fixture, fixture.Clock, new()).AskAsync(XInfo())); Assert.Single(fixture.Sent); Assert.Equal(1, fixture.Closes);
    }

    [Fact]
    public async Task XOfflineCacheIsStrictlyYoungerThan300SecondsAndAbsentDongleDoesNotForgetIt()
    {
        var fixture = new Fixture(true); fixture.Clock.Tick = false; fixture.Script(Enumerable.Repeat(3975, 7).ToArray());
        var provider = new BarracudaXProvider(fixture, fixture.Clock, new()); Assert.Equal(72, Assert.Single(await provider.PollAsync()).Level);
        var when = fixture.Clock.Now; fixture.Clock.Tick = false; fixture.Clock.Now = when + 299;
        fixture.WriteResults = new([-1]); var offline = Assert.Single(await provider.PollAsync()); Assert.Equal(72, offline.Level); Assert.False(offline.Online); Assert.False(offline.Charging);
        var entries = fixture.Entries; fixture.Entries = []; Assert.Empty(await provider.PollAsync()); fixture.Entries = entries;
        fixture.WriteResults = new([-1]); Assert.Equal(72, Assert.Single(await provider.PollAsync()).Level);
        fixture.Clock.Now = when + 300; fixture.WriteResults = new([-1]); Assert.Null(Assert.Single(await provider.PollAsync()).Level);
        fixture.Clock.Now = when - 1; fixture.WriteResults = new([-1]); Assert.Equal(72, Assert.Single(await provider.PollAsync()).Level); // Python wall-clock semantics.
    }

    [Fact]
    public async Task XUnconfirmedRestoreAndCloseFailureAreReportedWithoutLosingReading()
    {
        var fixture = new Fixture(true) { FailClose = true }; fixture.Script(Enumerable.Repeat(4190, 7).ToArray());
        // Replace the last local ACK with a refusal; battery remains valid.
        var replies = fixture.Replies.ToArray(); replies[^1] = XReply(0xe, 9, status: 2); fixture.Replies = new(replies);
        var provider = new BarracudaXProvider(fixture, fixture.Clock, new()); var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(100, status.Level); Assert.True(status.Charging); Assert.True(status.Online); Assert.Equal(1, fixture.Closes);
        Assert.Contains(provider.Diagnostics, line => line.Contains("local mode restoration unconfirmed", StringComparison.Ordinal)); Assert.Contains(provider.Diagnostics, line => line.Contains("close failed", StringComparison.Ordinal));
    }
}
