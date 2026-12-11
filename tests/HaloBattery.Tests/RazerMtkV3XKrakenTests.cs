using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.Golden.RazerMtkV3XKrakenAdapters;

namespace HaloBattery.Tests;

public sealed class RazerMtkV3XKrakenTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AllFrozenObservationsReplayWithIndependentNamedFixtures(bool reverse)
    {
        // Per-provider record counts come from GoldenIndex, grouped counts from GoldenExpectations.
        var result = await GoldenCoverageHarness.ReplayFamiliesAsync(reverse, output, "RazerMtkV3XKraken");
        Assert.All(result.Records, record => Assert.True(Owns(record)));
        Assert.Equal(GoldenIndex.Count("blackshark_mtk") + GoldenIndex.Count("blackshark_v3x") + GoldenIndex.Count("kraken_v4"), result.Records.Count);
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565)]
    [InlineData("blackshark_v3x", 0x057d)]
    [InlineData("kraken_v4", 0x056c)]
    public void ConstructorsAndDiagnosticsNeverPerformIo(string name, int pid)
    {
        var fixture = Setup(name, pid); var provider = Provider(name, fixture);
        Assert.Equal(name, provider.Name); Assert.Empty(provider.Diagnostics); Assert.Empty(fixture.Steps);
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565)]
    [InlineData("blackshark_v3x", 0x057d)]
    [InlineData("kraken_v4", 0x056c)]
    public async Task PollHasSeparateReadOnlyBatteryAndChargingQueries(string name, int pid)
    {
        var fixture = Setup(name, pid); var provider = Provider(name, fixture);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(47, status.Level); Assert.True(status.Online); Assert.True(status.Charging); Assert.True(status.ChargingKnown);
        Assert.Equal("headset", status.Kind); Assert.Equal(name, status.Source); Assert.Equal(1, fixture.Opens); Assert.Equal(1, fixture.Closes);
        Assert.Equal(new[] { name == "blackshark_v3x" ? 0x80 : 0x21, name == "blackshark_v3x" ? 0x84 : 0x2a }, fixture.Sent.Select(frame => (int)frame[name == "blackshark_v3x" ? 8 : 10]));
        if (name == "blackshark_v3x") Assert.Equal(new[] { .05, .05 }, fixture.Clock.Delays);
        else
        {
            Assert.Equal(new[] { 0x60, 0x61 }, fixture.Sent.Select(frame => (int)frame[2]));
            Assert.All(fixture.Sent, frame => Assert.Equal(0x80, frame[9]));
            Assert.Equal(name == "kraken_v4" ? new[] { .02 } : [], fixture.Clock.Delays);
        }
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565, 0x056e)]
    [InlineData("blackshark_v3x", 0x057d, 0x057c)]
    [InlineData("kraken_v4", 0x056c, 0x056b)]
    public async Task CableFirstUsesOnlyProvenCollection(string name, int receiver, int cable)
    {
        var fixture = Setup(name, receiver);
        var cableInfo = name == "blackshark_v3x" ? V3Info((ushort)cable, "cable-ff82") : MtkInfo((ushort)cable, name == "kraken_v4");
        fixture.Entries = [fixture.Entries[0] with { UsagePage = 12 }, fixture.Entries[0], cableInfo with { Usage = 2 }, cableInfo];
        var result = Assert.Single(await Provider(name, fixture).PollAsync());
        var opened = Assert.Single(fixture.Steps, step => step.Operation == HidReplayOperation.OpenPath);
        Assert.Equal(cableInfo.Path, opened.Request);
        if (name == "blackshark_v3x") Assert.EndsWith(" (USB cable)", result.Name);
        else Assert.All(fixture.Sent, frame => Assert.Equal(0, frame[9]));
        Assert.Equal(1, fixture.Closes);
    }

    [Fact]
    public async Task V3xSilentCableFallsThroughAndBusyReplyIsReadAgainWithoutResending()
    {
        var fixture = Setup("blackshark_v3x", 0x057d);
        fixture.Entries = [fixture.Entries[0], V3Info(0x057c, "cable-ff82")];
        fixture.FeatureReplies = new([[], [], [], [], V3Reply(10, status: 1), V3Reply(64), V3Reply(0, 0x84)]);
        var result = Assert.Single(await Provider("blackshark_v3x", fixture).PollAsync());
        Assert.Equal(64, result.Level); Assert.True(result.ChargingKnown); Assert.False(result.Charging);
        Assert.Equal(2, fixture.Opens); Assert.Equal(2, fixture.Closes); Assert.Equal(new[] { 0x80, 0x80, 0x84 }, fixture.Sent.Select(frame => (int)frame[8]));
        Assert.Equal(7, fixture.Clock.Delays.Count); Assert.Empty(fixture.FeatureReplies);
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565)]
    [InlineData("blackshark_v3x", 0x057d)]
    [InlineData("kraken_v4", 0x056c)]
    public async Task SilentChargeKeepsKnownBatteryWithChargingUnknown(string name, int pid)
    {
        var fixture = Setup(name, pid); fixture.Charging = null;
        var result = Assert.Single(await Provider(name, fixture).PollAsync());
        Assert.Equal(47, result.Level); Assert.True(result.Online); Assert.False(result.Charging); Assert.False(result.ChargingKnown);
        Assert.Equal(name == "blackshark_v3x" ? 5 : 7, fixture.Steps.Count(step => step.Operation is HidReplayOperation.Read or HidReplayOperation.GetFeatureReport));
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565, true)]
    [InlineData("blackshark_v3x", 0x057d, false)]
    [InlineData("kraken_v4", 0x056c, false)]
    public async Task ChargeValueTwoHasProtocolSpecificMeaning(string name, int pid, bool known)
    {
        var fixture = Setup(name, pid); fixture.Charging = 2;
        var result = Assert.Single(await Provider(name, fixture).PollAsync());
        Assert.Equal(47, result.Level); Assert.Equal(known, result.ChargingKnown); Assert.Equal(known, result.Charging);
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565)]
    [InlineData("kraken_v4", 0x056c)]
    public async Task SilentCacheExpiresAt180SecondsButDisconnectDoesNotEraseIt(string name, int pid)
    {
        var fixture = Setup(name, pid); var provider = Provider(name, fixture); var entries = fixture.Entries;
        await provider.PollAsync(); var when = fixture.Clock.Now;
        fixture.Entries = []; Assert.Empty(await provider.PollAsync());
        fixture.Entries = entries; fixture.Battery = null; fixture.Clock.Now = when + 179.999;
        var cached = Assert.Single(await provider.PollAsync()); Assert.Equal(47, cached.Level); Assert.False(cached.Online); Assert.False(cached.ChargingKnown);
        fixture.Clock.Now = when + 180; Assert.Empty(await provider.PollAsync());
        Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task V3xCacheHasNoTimeExpiryAndASilentCableKeepsItsCableName()
    {
        var fixture = Setup("blackshark_v3x", 0x057c); var provider = Provider("blackshark_v3x", fixture);
        Assert.EndsWith(" (USB cable)", Assert.Single(await provider.PollAsync()).Name);
        var entries = fixture.Entries; fixture.Entries = []; Assert.Empty(await provider.PollAsync()); fixture.Entries = entries;
        fixture.Clock.Now += 100000; fixture.Battery = null;
        var result = Assert.Single(await provider.PollAsync()); Assert.Equal(47, result.Level); Assert.False(result.Online); Assert.False(result.ChargingKnown);
        // df370a60 (#624 review): the no-reply fallback is named after what is plugged in.
        Assert.Equal("Razer BlackShark V3 X HyperSpeed (USB cable)", result.Name);
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565)]
    [InlineData("blackshark_v3x", 0x057d)]
    [InlineData("kraken_v4", 0x056c)]
    public async Task FailureAndPrecancelNeverLeakHandlesOrQueryOtherDevices(string name, int pid)
    {
        var fixture = Setup(name, pid); var provider = Provider(name, fixture);
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cts.Token)); Assert.Empty(fixture.Steps);
        fixture.FailEnumeration = true; Assert.Empty(await provider.PollAsync()); fixture.FailEnumeration = false;
        fixture.FailOpen = true; await provider.PollAsync(); Assert.Equal(0, fixture.Opens); fixture.FailOpen = false;
        fixture.FailRead = true; await provider.PollAsync(); fixture.FailRead = false;
        fixture.FailWrite = true; await provider.PollAsync(); fixture.FailWrite = false;
        fixture.RefuseWrite = true; await provider.PollAsync(); fixture.RefuseWrite = false;
        Assert.Equal(fixture.Opens, fixture.Closes);
        fixture.Entries = [fixture.Entries[0] with { ProductId = 0x9999 }]; Assert.Empty(await provider.PollAsync());
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565)]
    [InlineData("blackshark_v3x", 0x057d)]
    [InlineData("kraken_v4", 0x056c)]
    public async Task CancellationDuringQueryClosesHandleAndDoesNotCachePartialBattery(string name, int pid)
    {
        var fixture = Setup(name, pid); var provider = Provider(name, fixture); using var cts = new CancellationTokenSource();
        if (name == "blackshark_v3x") fixture.Clock.OnDelay = cts.Cancel; else fixture.OnRead = cts.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cts.Token));
        Assert.Equal(1, fixture.Closes); Assert.Single(fixture.Sent); fixture.OnRead = null; fixture.Clock.OnDelay = null; fixture.Battery = null;
        var result = await provider.PollAsync();
        if (name == "blackshark_v3x") Assert.Null(Assert.Single(result).Level); else Assert.Empty(result);
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565)]
    [InlineData("kraken_v4", 0x056c)]
    public async Task RollingFiveBitSequenceContinuesAcrossPollAndWraps(string name, int pid)
    {
        var fixture = Setup(name, pid); var provider = Provider(name, fixture);
        for (var index = 0; index < 17; index++) Assert.True(Assert.Single(await provider.PollAsync()).Online);
        Assert.Equal(Enumerable.Range(0, 34).Select(index => 0x60 | (index & 31)), fixture.Sent.Select(frame => (int)frame[2]));
        Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565, 0x056e)]
    [InlineData("kraken_v4", 0x056c, 0x056b)]
    public async Task SilentCableFallsThroughWithNextSequenceAndNoExtraWriteRetries(string name, int receiver, int cable)
    {
        var fixture = Setup(name, receiver); fixture.Entries = [fixture.Entries[0], MtkInfo((ushort)cable, name == "kraken_v4")];
        fixture.ReplyOverride = frame => frame[9] == 0 ? null : Reply(frame[2], frame[9], frame[10], frame[10] == 0x21 ? 72 : 0);
        var status = Assert.Single(await Provider(name, fixture).PollAsync());
        Assert.Equal(72, status.Level); Assert.True(status.ChargingKnown); Assert.False(status.Charging);
        Assert.Equal(new[] { 0x60, 0x61, 0x62 }, fixture.Sent.Select(frame => (int)frame[2]));
        Assert.Equal(new[] { 0, 0x80, 0x80 }, fixture.Sent.Select(frame => (int)frame[9]));
        Assert.Equal(8, fixture.Steps.Count(step => step.Operation == HidReplayOperation.Read));
        Assert.Equal(2, fixture.Opens); Assert.Equal(2, fixture.Closes);
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565)]
    [InlineData("kraken_v4", 0x056c)]
    public async Task StaleReplyIsReadAgainWithoutChangingQuerySequence(string name, int pid)
    {
        var fixture = Setup(name, pid); var replies = 0;
        fixture.ReplyOverride = frame => Reply(frame[2] + (replies++ == 0 ? 1 : 0), frame[9], frame[10], frame[10] == 0x21 ? 47 : 1);
        var result = Assert.Single(await Provider(name, fixture).PollAsync());
        Assert.Equal(47, result.Level); Assert.True(result.Charging);
        Assert.Equal(2, fixture.Sent.Count); Assert.Equal(3, replies); Assert.Equal(1, fixture.Closes);
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565)]
    [InlineData("blackshark_v3x", 0x057d)]
    [InlineData("kraken_v4", 0x056c)]
    public async Task ChargeReadExceptionFollowsEachSourceProtocol(string name, int pid)
    {
        var fixture = Setup(name, pid); var reads = 0; fixture.OnRead = () => { if (++reads == 2) throw new IOException("disconnected during charge"); };
        var result = await Provider(name, fixture).PollAsync();
        if (name == "blackshark_v3x") { var status = Assert.Single(result); Assert.Null(status.Level); Assert.False(status.Online); }
        else { var status = Assert.Single(result); Assert.Equal(47, status.Level); Assert.True(status.Online); Assert.False(status.ChargingKnown); }
        Assert.Equal(1, fixture.Closes);
    }

    [Theory]
    [InlineData("blackshark_mtk", 0x0565)]
    [InlineData("kraken_v4", 0x056c)]
    public async Task MissingVendorCollectionSendsNothingAndImpossibleLevelNeverCaches(string name, int pid)
    {
        var fixture = Setup(name, pid); var provider = Provider(name, fixture); var entry = fixture.Entries[0];
        fixture.Entries = [entry with { UsagePage = 12 }]; Assert.Empty(await provider.PollAsync()); Assert.Equal(0, fixture.Opens);
        fixture.Entries = [entry]; fixture.Battery = 101; Assert.Empty(await provider.PollAsync());
        fixture.Battery = null; Assert.Empty(await provider.PollAsync());
        Assert.Equal(2, fixture.Sent.Count); Assert.All(fixture.Sent, frame => Assert.Equal(0x21, frame[10]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task RealLevelBoundariesAreKept(int value)
    {
        foreach (var (name, pid) in new[] { ("blackshark_mtk", 0x0565), ("blackshark_v3x", 0x057d), ("kraken_v4", 0x056c) })
        {
            var fixture = Setup(name, pid); fixture.Battery = value;
            Assert.Equal(value, Assert.Single(await Provider(name, fixture).PollAsync()).Level);
        }
    }

    [Fact]
    public void V3xDoesNotAdmitV3OrV3ProAndChecksEveryReplyIdentityField()
    {
        Assert.Empty(BlackSharkV3XProvider.Candidates([V3Info(0x057a), V3Info(0x0577)]));
        // 22e18f40: the Xbox edition 0A5B is read with the same protocol, after the 057C cable.
        Assert.Equal(new ushort[] { 0x057c, 0x0a5b, 0x057d }, BlackSharkV3XProvider.Candidates([V3Info(0x0a5b), V3Info(0x057c), V3Info(0x057d)]).Select(info => info.ProductId));
        Assert.False(BlackSharkV3XProvider.IsCommandCollection(V3Info() with { InterfaceNumber = 1 }));
        Assert.False(BlackSharkV3XProvider.IsCommandCollection(V3Info() with { Usage = 2 }));
        foreach (var (offset, value) in new[] { (0, 2), (1, 1), (2, 4), (6, 1), (6, 53), (7, 8), (8, 0x81) })
        {
            var frame = V3Reply(70); frame[offset] = (byte)value; frame[62] = BlackSharkV3XProvider.Checksum(frame);
            Assert.Null(BlackSharkV3XProvider.ParseReply(frame));
        }
        var charging = V3Reply(1, 0x84); charging[6] = 1; charging[62] = BlackSharkV3XProvider.Checksum(charging);
        Assert.Equal(1, BlackSharkV3XProvider.ParseReply(charging, 0x84));
    }

    [Fact]
    public void MtkReplyGatesChecksumDomainSequenceAndTruncation()
    {
        var good = Reply(3, 0x80, 0x21, 47);
        Assert.Equal(47, BlackSharkMtkProvider.ParseReply(good, 3, 0, 0x21));
        Assert.Equal(47, KrakenV4Provider.ParseReply(good.AsSpan(1), 3, 0x80, 0x21));
        for (var length = 0; length < 14; length++) Assert.Null(BlackSharkMtkProvider.ParseReply(good.AsSpan(0, length), 3, 0x80, 0x21));
        foreach (var (offset, value) in new[] { (2, 0x64), (8, 0x60), (9, 0x40), (10, 0x2a), (11, 0), (12, 0), (12, 49), (62, 0xff) })
        {
            var bad = good.ToArray(); bad[offset] = (byte)value;
            Assert.Null(BlackSharkMtkProvider.ParseReply(bad, 3, 0x80, 0x21));
        }
        good[62] ^= 2; Assert.Equal(47, BlackSharkMtkProvider.ParseReply(good, 3, 0x80, 0x21));
    }

    [Fact]
    public void MatchingTruncatedMtkChecksumPreservesPythonIndexErrorBoundary()
    {
        var good = Reply(3, 0x80, 0x21, 47);
        for (var length = 14; length < 63; length++)
        {
            var truncated = good.AsSpan(0, length).ToArray();
            Assert.Throws<IndexOutOfRangeException>(() => BlackSharkMtkProvider.ParseReply(truncated, 3, 0x80, 0x21));
            Assert.Throws<IndexOutOfRangeException>(() => KrakenV4Provider.ParseReply(truncated, 3, 0x80, 0x21));
            Assert.Null(BlackSharkMtkProvider.ParseReply(truncated, 4, 0x80, 0x21));
        }
        Assert.Throws<IndexOutOfRangeException>(() => BlackSharkMtkProvider.ReplyChecksumOk(new byte[61]));
        Assert.Throws<IndexOutOfRangeException>(() => KrakenV4Provider.ReplyChecksumOk(new byte[61]));
    }

    // tests/test_device_280_blackshark_v3x.py (22e18f40, d1d25187, df370a60): the Xbox edition 0A5B.
    [Fact]
    public async Task V3xXboxEdition0a5bIsReadAndNamed()
    {
        var fixture = new Fixture { Entries = [V3Info(0x0a5b, "xbox-ff82")], FeatureReplies = new([V3Reply(75), V3Reply(0, 0x84)]) };
        var status = Assert.Single(await Provider("blackshark_v3x", fixture).PollAsync());
        Assert.Equal(("blackshark_v3x:0a5b", "Razer BlackShark V3 X Xbox", (int?)75, false, true, true), (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Online));
        Assert.Equal(new[] { "xbox-ff82" }, fixture.Steps.Where(step => step.Operation == HidReplayOperation.OpenPath).Select(step => System.Text.Encoding.ASCII.GetString(step.Request!)));
        Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task V3xXboxEditionIsASeparateHeadsetFromThePcEdition()
    {
        var fixture = new Fixture { Entries = [V3Info(0x057d, "ff82"), V3Info(0x0a5b, "xbox-ff82")], FeatureReplies = new([V3Reply(77), V3Reply(0, 0x84), V3Reply(75), V3Reply(0, 0x84)]) };
        var statuses = await Provider("blackshark_v3x", fixture).PollAsync();
        Assert.Equal(new[] { ("blackshark_v3x:057d", (int?)77), ("blackshark_v3x:0a5b", (int?)75) }, statuses.Select(status => (status.Key, status.Level)));
        Assert.Equal(new[] { "ff82", "xbox-ff82" }, fixture.Steps.Where(step => step.Operation == HidReplayOperation.OpenPath).Select(step => System.Text.Encoding.ASCII.GetString(step.Request!)));
    }

    [Fact]
    public async Task V3xASilentXboxReceiverDoesNotShowThePcHeadsetsLevel()
    {
        var fixture = new Fixture { Entries = [V3Info(0x057d, "ff82")] }; var provider = Provider("blackshark_v3x", fixture);
        Assert.Equal(47, Assert.Single(await provider.PollAsync()).Level);
        fixture.Entries = [V3Info(0x0a5b, "xbox-ff82")]; fixture.FeatureReplies = new();
        var silent = Assert.Single(await provider.PollAsync());
        Assert.Equal(("blackshark_v3x:0a5b", "Razer BlackShark V3 X Xbox", (int?)null, false, false), (silent.Key, silent.Name, silent.Level, silent.Online, silent.ChargingKnown));
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(100, 100)] [InlineData(101, null)] [InlineData(255, null)]
    public async Task V3xXboxLevelBoundsAreKeptAndOutOfRangeIsRefused(int raw, int? expected)
    {
        var fixture = new Fixture { Entries = [V3Info(0x0a5b, "xbox-ff82")], Battery = raw };
        var status = Assert.Single(await Provider("blackshark_v3x", fixture).PollAsync());
        Assert.Equal((expected, expected is not null), (status.Level, status.Online)); Assert.Equal("blackshark_v3x:0a5b", status.Key);
        Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task V3xXboxShortRepliesAndAVanishingDeviceGiveNoLevel()
    {
        var shortReply = new Fixture { Entries = [V3Info(0x0a5b, "xbox-ff82")], FeatureReplies = new([new byte[10], V3Reply(75)[..63]]) };
        var truncated = Assert.Single(await Provider("blackshark_v3x", shortReply).PollAsync()); Assert.Null(truncated.Level); Assert.False(truncated.Online);
        var gone = new Fixture { Entries = [V3Info(0x0a5b, "xbox-ff82")], FailRead = true };
        var vanished = Assert.Single(await Provider("blackshark_v3x", gone).PollAsync());
        Assert.Equal(("blackshark_v3x:0a5b", (int?)null, false), (vanished.Key, vanished.Level, vanished.Online)); Assert.Equal(gone.Opens, gone.Closes);
    }

    private static Fixture Setup(string name, int pid) => new() { Entries = [name == "blackshark_v3x" ? V3Info((ushort)pid) : MtkInfo((ushort)pid, name == "kraken_v4")] };
}
