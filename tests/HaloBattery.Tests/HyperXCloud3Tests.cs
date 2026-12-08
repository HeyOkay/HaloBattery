using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.HyperXTestWire;

namespace HaloBattery.Tests;

public sealed class HyperXCloud3Tests
{
    [Theory]
    [InlineData(0x89, 0, 0)] [InlineData(0x0d, 100, 100)] [InlineData(0x89, 101, null)] [InlineData(0x0d, 255, null)]
    public void BatteryAcceptsCommandOrResponseIdAndRequiresNonzeroState(byte command, byte level, int? expected)
    {
        Assert.Equal(expected, HyperXCloud3Provider.ParseBattery(Cloud3Battery(level, command)));
        Assert.Null(HyperXCloud3Provider.ParseBattery(Cloud3Battery(level, command, 0, 0))); Assert.Null(HyperXCloud3Provider.ParseBattery(Cloud3Battery(level, 0x8a)));
    }
    [Theory]
    [InlineData(0, false)] [InlineData(1, true)] [InlineData(2, true)] [InlineData(3, null)] [InlineData(255, null)]
    public void ChargingStateIsSourceDefinedForBothReplyIds(byte value, bool? expected)
    { Assert.Equal(expected, HyperXCloud3Provider.ParseCharging(Cloud3Charge(value))); Assert.Equal(expected, HyperXCloud3Provider.ParseCharging(Cloud3Charge(value, 0x0c))); }
    [Theory]
    [InlineData("Incorrect function.", true)] [InlineData("WriteFile 0x00000001", true)]
    [InlineData("Access is denied", false)] [InlineData("device disconnected", false)] [InlineData("", false)]
    public async Task NegativeOutputFallsBackOnlyForTheTwoSourceErrorSpellings(string error, bool fallback)
    {
        var a = Info(0x05b7); var s = new List<HyperXTestStep> { Open(a), Write(Cloud3Request(0x89), -1), Error(error) };
        if (fallback) { s.Add(Send(Cloud3Request(0x89))); s.Add(Read(64, 200, Cloud3Battery())); } s.Add(Close());
        var f = new HyperXTestFixture(s); var r = await new HyperXCloud3Provider(f, f.Clock, f).QueryAsync(a.Path, 0x89, [0x89, 0x0d]);
        if (fallback) Assert.Equal(Cloud3Battery(), r); else Assert.Null(r); Assert.Equal(fallback ? 1 : 0, f.Clock.Delays.Count); f.Complete();
    }
    [Theory]
    [InlineData("Incorrect function.", true)] [InlineData("0x00000001", true)] [InlineData("Access is denied", false)]
    public async Task RawWriteExceptionUsesItsOwnTextAndNeverLooksUpStaleError(string message, bool fallback)
    {
        var a = Info(0x05b7); var s = new List<HyperXTestStep> { Open(a), Write(Cloud3Request(0x89)) with { Failure = new IOException(message) } };
        if (fallback) { s.Add(Send(Cloud3Request(0x89), 0)); s.Add(Read(64, 200, Cloud3Battery())); } s.Add(Close());
        var f = new HyperXTestFixture(s); var r = await new HyperXCloud3Provider(f, f.Clock, f).QueryAsync(a.Path, 0x89, [0x89, 0x0d]);
        if (fallback) Assert.NotNull(r); else Assert.Null(r); f.Complete();
    }
    [Fact]
    public async Task RefusedFeatureDoesNotReadAndReportsItsOwnError()
    {
        var a = Info(0x05b7); var f = new HyperXTestFixture([Open(a), Write(Cloud3Request(0x89), -1), Error("Incorrect function"), Send(Cloud3Request(0x89), -1), Error("feature refused"), Close()]);
        Assert.Null(await new HyperXCloud3Provider(f, f.Clock, f).QueryAsync(a.Path, 0x89, [0x89, 0x0d])); f.Complete();
    }
    [Fact]
    public async Task SixReadsIncludeEmptyAndForeignFramesUntilMatchingAlternativeId()
    {
        var a = Info(0x05b7); var s = new List<HyperXTestStep> { Open(a), Write(Cloud3Request(0x89)) };
        for (int i = 0; i < 5; i++) s.Add(Read(64, 200, i % 2 == 0 ? [] : Cloud3Charge(1)));
        s.Add(Read(64, 200, Cloud3Battery(80, 0x0d))); s.Add(Close());
        var f = new HyperXTestFixture(s); Assert.Equal(Cloud3Battery(80, 0x0d), await new HyperXCloud3Provider(f, f.Clock, f).QueryAsync(a.Path, 0x89, [0x89, 0x0d])); f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CoreModeMergeKeepsFirstUnlessLaterReadingIsCharging(bool laterCharging)
    {
        var a = Info(0x0795); var b = Info(0x0995, "b"); var s = new List<HyperXTestStep> { Enum(0x03f0, b, a) };
        Cloud3Query(s, a, 0x89, Cloud3Battery(40)); Cloud3Query(s, a, 0x8a, Cloud3Charge(0));
        Cloud3Query(s, b, 0x89, Cloud3Battery(60), "b"); Cloud3Query(s, b, 0x8a, Cloud3Charge(laterCharging ? (byte)2 : (byte)0), "b");
        var f = new HyperXTestFixture(s); var r = Assert.Single(await new HyperXCloud3Provider(f, f.Clock, f).PollAsync());
        Assert.Equal("hyperx:0995", r.Key); Assert.Equal(laterCharging ? 60 : 40, r.Level); Assert.Equal(laterCharging, r.Charging); f.Complete();
    }
    [Fact]
    public async Task AlternateReceiverZeroFccKeepsIndependentIdentity()
    {
        var a = Info(0x05b7); var b = Info(0x0fcc, "b"); var s = new List<HyperXTestStep> { Enum(0x03f0, a, b) };
        Cloud3Query(s, a, 0x89, Cloud3Battery(40)); Cloud3Query(s, a, 0x8a, Cloud3Charge(0));
        Cloud3Query(s, b, 0x89, Cloud3Battery(60), "b"); Cloud3Query(s, b, 0x8a, Cloud3Charge(1), "b");
        var f = new HyperXTestFixture(s); var rows = await new HyperXCloud3Provider(f, f.Clock, f).PollAsync(); Assert.Equal(new[] { "hyperx:05b7", "hyperx:0fcc" }, rows.Select(r => r.Key)); f.Complete();
    }
    [Fact]
    public async Task CancellationDuringErrorLookupNeverSendsFeatureFallback()
    {
        var a = Info(0x05b7); using var cancel = new CancellationTokenSource(); var f = new HyperXTestFixture([Open(a), Write(Cloud3Request(0x89), -1), Error("Incorrect function") with { After = cancel.Cancel }, Close()]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new HyperXCloud3Provider(f, f.Clock, f).QueryAsync(a.Path, 0x89, [0x89, 0x0d], cancel.Token)); f.Complete();
    }
    [Fact]
    public async Task CancellationInWritePauseClosesWithoutReading()
    {
        var a = Info(0x05b7); using var cancel = new CancellationTokenSource(); var f = new HyperXTestFixture([Open(a), Write(Cloud3Request(0x89)), Close()]); f.Clock.AfterDelay = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new HyperXCloud3Provider(f, f.Clock, f).QueryAsync(a.Path, 0x89, [0x89, 0x0d], cancel.Token)); f.Complete();
    }
    [Fact]
    public async Task ReadDisappearanceNeverTriggersOutputToFeatureFallback()
    {
        var a = Info(0x05b7); var f = new HyperXTestFixture([Open(a), Write(Cloud3Request(0x89)), Read(64, 200) with { Failure = new IOException("Incorrect function during read") }, Close()]);
        Assert.Null(await new HyperXCloud3Provider(f, f.Clock, f).QueryAsync(a.Path, 0x89, [0x89, 0x0d])); f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FinalReadOrDisposeCancellationRejectsOutputAnswer(bool close)
    {
        var a = Info(0x05b7); using var cancel = new CancellationTokenSource(); var s = new List<HyperXTestStep>(); Cloud3Query(s, a, 0x89, Cloud3Battery()); int index = s.Count - (close ? 1 : 2); s[index] = s[index] with { After = cancel.Cancel };
        var f = new HyperXTestFixture(s); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new HyperXCloud3Provider(f, f.Clock, f).QueryAsync(a.Path, 0x89, [0x89, 0x0d], cancel.Token)); f.Complete();
    }
}
