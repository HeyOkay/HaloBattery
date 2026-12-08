using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using NSubstitute;
using static HaloBattery.Tests.AsusTestWire;

namespace HaloBattery.Tests;

public sealed class AsusHeadsetTests
{
    [Fact]
    public async Task CancelledThreeSecondRecheckWaitHasNoOpenDataHandleAndDoesNotSettleBattery()
    {
        var info = Info(0x1963); var steps = new List<HidReplayStep> { Enumerate(info) }; FeatureQuery(steps, info, Headset(3916, 3, true), true);
        var test = new AsusTestTransport(steps); using var cancel = new CancellationTokenSource();
        test.Clock.AfterDelay = () => { if (test.Clock.Delays[^1] == 3000d) cancel.Cancel(); };
        var provider = test.Provider(Substitute.For<IGenericHidReportCaps>());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); Assert.Empty(provider.SnapshotSettled()); test.Complete();
    }

    [Fact]
    public async Task CloseFaultAfterFeatureReadingDoesNotRetainTheHandleOrInventAnotherQuery()
    {
        var info = Info(0x18d6); var steps = new List<HidReplayStep> { Open(info), SendFeature(), Feature(Headset(3831)), Close() with { Failure = new IOException("close failed after owner retired") } };
        var test = new AsusTestTransport(steps); Assert.Equal(75, (await test.Provider().ReadHeadsetAsync(info.Path))?.Level); test.Complete();
    }

    [Theory]
    [InlineData(3743, 3, 50)]
    [InlineData(3831, 3, 75)]
    [InlineData(4077, 3, 75)]
    [InlineData(3897, 10, 50)]
    [InlineData(3828, 10, 25)]
    [InlineData(4100, 10, 100)]
    [InlineData(0, 3, 10)]
    public void StrixVoltageUsesQuarterTableAndOnlyItsOwnChargerLift(int mv, int state, int expected)
    {
        var response = Headset(mv, (byte)state); var got = AsusProvider.ParseHeadsetReply(response);
        Assert.Equal(expected, got?.Level); Assert.Equal(state == 10, got?.Charging);
        response[13] = 99; Assert.Equal(expected, AsusProvider.ParseHeadsetReply(response)?.Level); // Constant byte13 is not battery.
        Assert.Equal(expected, AsusProvider.ParseHeadsetReply(response[1..])?.Level);
    }

    [Theory]
    [InlineData(3000, 0)]
    [InlineData(3596, 25)]
    [InlineData(3916, 75)]
    [InlineData(3970, 100)]
    [InlineData(4500, 100)]
    [InlineData(2999, null)]
    [InlineData(4501, null)]
    public void TufVoltageHasOneCellBoundsAndRoundsUpToArmouryQuarterSteps(int mv, int? expected)
    {
        var got = AsusProvider.ParseTufH3Reply(Headset(mv, 3, true)); Assert.Equal(expected, got?.Level);
        if (got is not null) Assert.False(got.Value.Charging);
    }

    [Fact]
    public void HeadsetParsersRejectForeignHeadersErrorAndTruncatedVoltage()
    {
        Assert.Null(AsusProvider.ParseHeadsetReply(Headset(3831, 3, true)));
        Assert.Null(AsusProvider.ParseTufH3Reply(Headset(3916)));
        foreach (var response in new[] { Packet(64, 0xff, 0xff, 0xaa), Packet(64, 0xff), new byte[3], Headset(3831)[..12], Enumerable.Repeat((byte)0x5a, 64).ToArray() })
        { Assert.Null(AsusProvider.ParseHeadsetReply(response)); Assert.Null(AsusProvider.ParseTufH3Reply(response)); }
    }

    [Fact]
    public async Task TufChoosesFirstFeatureLengthAtLeast64AndSettlesBatteryWithFreshHandle()
    {
        var shortInfo = Info(0x1963, 9, 0x000c, path: "short"); var chosen = Info(0x1963, 9, 0x000c, path: "chosen"); var later = Info(0x1963, 3, 0xffc0, path: "later");
        var caps = Substitute.For<IGenericHidReportCaps>(); caps.Get(Arg.Is<byte[]>(path => path.SequenceEqual(shortInfo.Path))).Returns(new HaloBattery.Core.Transport.HidReportLengths(4, 0, 4)); caps.Get(Arg.Is<byte[]>(path => path.SequenceEqual(chosen.Path))).Returns(new HaloBattery.Core.Transport.HidReportLengths(0, 0, 64));
        var steps = new List<HidReplayStep> { Enumerate(shortInfo, chosen, later) }; FeatureQuery(steps, chosen, Headset(3916, 3, true), true); FeatureQuery(steps, chosen, Headset(3916, 3, true), true);
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider(caps).PollAsync());
        Assert.Equal(75, status.Level); Assert.False(status.Charging); Assert.True(status.ChargingKnown);
        Assert.Equal(new[] { 35d, 3000d, 35d }, test.Clock.Delays); Assert.DoesNotContain(caps.ReceivedCalls(), call => call.GetArguments()[0] is byte[] path && path.SequenceEqual(later.Path)); test.Complete();
    }

    [Fact]
    public async Task UnknownFeatureCapsAuthorizeFirstHeadsetCollectionAndWiredPresenceAloneDoesNotForceCharge()
    {
        var receiver = Info(0x18d6, 0, 1, path: "receiver"); var wired = Info(0x18d7, 3, 0xffc0, path: "wired");
        var caps = Substitute.For<IGenericHidReportCaps>(); //null metadata is unknown, not zero
        var steps = new List<HidReplayStep> { Enumerate(receiver, wired) }; FeatureQuery(steps, receiver, Headset(3831));
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider(caps).PollAsync()); Assert.Equal(75, status.Level); Assert.False(status.Charging); test.Complete();
    }

    [Fact]
    public async Task ChosenWiredStrixIdentityForcesChargingWithoutGuessingFromVoltage()
    {
        var wired = Info(0x18d7); var steps = new List<HidReplayStep> { Enumerate(wired) }; FeatureQuery(steps, wired, Headset(3831));
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider(Substitute.For<IGenericHidReportCaps>()).PollAsync()); Assert.Equal(75, status.Level); Assert.True(status.Charging); test.Complete();
    }

    [Fact]
    public async Task TufSettledBatteryNextFalseFrameHasNoWaitButUnknownFramesDoNotEraseSettlement()
    {
        var info = Info(0x1963); var steps = new List<HidReplayStep> { Enumerate(info) }; FeatureQuery(steps, info, Headset(3916, 3, true), true); FeatureQuery(steps, info, Headset(3916, 3, true), true);
        steps.Add(Enumerate(info)); for (int i = 0; i < 3; i++) FeatureQuery(steps, info, Headset(3916, 10, true), true);
        steps.Add(Enumerate(info)); FeatureQuery(steps, info, Headset(3916, 3, true), true);
        var test = new AsusTestTransport(steps); var provider = test.Provider(Substitute.For<IGenericHidReportCaps>());
        Assert.True(Assert.Single(await provider.PollAsync()).ChargingKnown); Assert.False(Assert.Single(await provider.PollAsync()).ChargingKnown);
        int before = test.Clock.Delays.Count; var status = Assert.Single(await provider.PollAsync()); Assert.True(status.ChargingKnown); Assert.False(status.Charging);
        Assert.Equal(new[] { 35d }, test.Clock.Delays.Skip(before)); test.Complete();
    }

    [Fact]
    public async Task TufRotationKeepsNewestLevelAndStopsAsSoonAsChargingIsSeen()
    {
        var info = Info(0x1963); var steps = new List<HidReplayStep> { Enumerate(info) }; FeatureQuery(steps, info, Headset(3916, 10, true), true); FeatureQuery(steps, info, Headset(3916, 3, true), true); FeatureQuery(steps, info, Headset(3970, 5, true), true);
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider(Substitute.For<IGenericHidReportCaps>()).PollAsync());
        Assert.Equal(100, status.Level); Assert.True(status.Charging); Assert.True(status.ChargingKnown); Assert.Equal(new[] { 35d, 3000d, 35d, 3000d, 35d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task TufImmediateChargingRequiresNoRecheckAndOffFrameCreatesNoReadingCache()
    {
        var info = Info(0x1963); var steps = new List<HidReplayStep> { Enumerate(info) }; FeatureQuery(steps, info, Headset(3916, 5, true), true); steps.Add(Enumerate(info)); FeatureQuery(steps, info, Packet(64, 0xff), true);
        var test = new AsusTestTransport(steps); var provider = test.Provider(Substitute.For<IGenericHidReportCaps>());
        Assert.True(Assert.Single(await provider.PollAsync()).Charging); Assert.Empty(await provider.PollAsync()); Assert.Equal(new[] { 35d, 35d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task HeadsetEmptyAndReadErrorResendButMalformedNonemptyEndsImmediately()
    {
        var info = Info(0x18d6); var steps = new List<HidReplayStep> { Open(info), SendFeature(), Feature(), SendFeature(), Feature() with { Failure = new IOException("transient") }, SendFeature(), Feature(Headset(3831)), Close(), Open(info), SendFeature(), Feature(Packet(64, 0xff, 0x0c)), Close() };
        var test = new AsusTestTransport(steps); var provider = test.Provider(); Assert.Equal(75, (await provider.ReadHeadsetAsync(info.Path))?.Level); Assert.Null(await provider.ReadHeadsetAsync(info.Path));
        Assert.Equal(new[] { 35d, 35d, 35d, 35d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task RawFeatureSendExceptionClosesWithoutReadingOrRetrying()
    {
        var info = Info(0x18d6); var steps = new List<HidReplayStep> { Open(info), SendFeature() with { Failure = new IOException("send failed") }, Close() };
        var test = new AsusTestTransport(steps); Assert.Null(await test.Provider().ReadHeadsetAsync(info.Path)); Assert.Empty(test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task CancelledFinalTufReadCannotReplacePreviouslySettledChargingState()
    {
        var info = Info(0x1963); var steps = new List<HidReplayStep> { Enumerate(info) }; FeatureQuery(steps, info, Headset(3916, 5, true), true);
        steps.Add(Enumerate(info)); FeatureQuery(steps, info, Headset(3916, 3, true), true); FeatureQuery(steps, info, Headset(3916, 3, true), true);
        steps.Add(Enumerate(info)); FeatureQuery(steps, info, Headset(3916, 3, true), true); FeatureQuery(steps, info, Headset(3916, 5, true), true);
        var test = new AsusTestTransport(steps); var provider = test.Provider(Substitute.For<IGenericHidReportCaps>()); Assert.True(Assert.Single(await provider.PollAsync()).Charging);
        using var cancel = new CancellationTokenSource(); int reads = 0; test.AfterRead = () => { if (++reads == 2) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); Assert.True(Assert.Single(provider.SnapshotSettled()).Value);
        test.AfterRead = null; int waits = test.Clock.Delays.Count;
        Assert.True(Assert.Single(await provider.PollAsync()).Charging); Assert.Contains(3000d, test.Clock.Delays.Skip(waits)); test.Complete();
    }

    [Fact]
    public async Task CancelledFeatureSettleDelayClosesBeforeIssuingFeatureRead()
    {
        var info = Info(0x18d6); var test = new AsusTestTransport([Open(info), SendFeature(), Close()]); using var cancel = new CancellationTokenSource();
        test.Clock.AfterDelay = cancel.Cancel; await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.Provider().ReadHeadsetAsync(info.Path, false, cancel.Token)); test.Complete();
    }
}

