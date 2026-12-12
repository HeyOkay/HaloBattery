using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

/// <summary>tests/test_hidapi_report_lengths.py ReportLengthTests (#687, review fix 8155812b).</summary>
public sealed class HidReportLengthLookupTests
{
    private static readonly byte[] P = "p"u8.ToArray();

    private sealed class Caps(params Func<HidReportLengths?>[] answers) : IGenericHidReportCaps
    {
        public int Calls { get; private set; }
        public HidReportLengths? Get(byte[] path) => answers[Math.Min(Calls++, answers.Length - 1)]();
    }

    [Fact]
    public void HidapiValueWinsAndWindowsIsNotAsked()
    {
        var caps = new Caps(() => throw new InvalidOperationException("must not be asked"));
        Assert.Equal(65, new HidReportLengthLookup(caps).ReportLength(P, HidReportField.Input, 65));
        Assert.Equal(0, caps.Calls);
    }

    [Fact]
    public void MissingValueComesFromWindowsOncePerPath()
    {
        var caps = new Caps(() => new(65, 64, 0));
        var lookup = new HidReportLengthLookup(caps);
        Assert.Equal(65, lookup.ReportLength(P, HidReportField.Input));
        Assert.Equal(64, lookup.ReportLength(P, HidReportField.Output));
        Assert.Equal(0, lookup.ReportLength(P, HidReportField.Feature)); // Windows says: no feature report
        Assert.Equal(1, caps.Calls);
        Assert.Equal(65, lookup.ReportLength("q"u8.ToArray(), HidReportField.Input));
        Assert.Equal(2, caps.Calls);
    }

    [Fact]
    public void ZeroFromHidapiIsTreatedAsMissing() =>
        Assert.Equal(9, new HidReportLengthLookup(new Caps(() => new(9, 0, 0))).ReportLength(P, HidReportField.Input, 0));

    [Fact]
    public void UnknownIsNotZero()
    {
        var lookup = new HidReportLengthLookup(new Caps(() => null));
        Assert.Null(lookup.ReportLength(P, HidReportField.Input));
        Assert.True(lookup.LengthAtLeast(P, HidReportField.Input, 64));
        Assert.True(lookup.LengthIs(P, HidReportField.Input, 65));
    }

    [Fact]
    public void AKnownShortOrAbsentReportIsRefused()
    {
        var lookup = new HidReportLengthLookup(new Caps(() => new(8, 0, 0)));
        Assert.False(lookup.LengthAtLeast(P, HidReportField.Input, 24));
        Assert.False(lookup.LengthAtLeast(P, HidReportField.Output, 4));
        Assert.True(lookup.LengthAtLeast(P, HidReportField.Input, 8));
    }

    [Fact]
    public void LengthIsComparesOnlyAKnownLength()
    {
        var lookup = new HidReportLengthLookup(new Caps(() => new(65, 33, 0)));
        Assert.True(lookup.LengthIs(P, HidReportField.Input, 65));
        Assert.False(lookup.LengthIs(P, HidReportField.Output, 65));
        Assert.False(lookup.LengthIs(P, HidReportField.Feature, 65)); // known zero is not unknown
        Assert.True(lookup.LengthIs(P, HidReportField.Feature, 65, 65));
    }

    [Fact]
    public void AFailedLookupIsRetriedAfterTheBackoffAndARealAnswerIsKept()
    {
        double clock = 100;
        var caps = new Caps(() => null, () => new(65, 64, 0));
        var lookup = new HidReportLengthLookup(caps, () => clock);
        Assert.Null(lookup.ReportLength(P, HidReportField.Input));
        clock += HidReportLengthLookup.RetrySeconds - 1;           // still backing off: not asked
        Assert.Null(lookup.ReportLength(P, HidReportField.Input));
        Assert.Equal(1, caps.Calls);
        clock += 1;                                                 // backoff over: asked again
        Assert.Equal(65, lookup.ReportLength(P, HidReportField.Input));
        Assert.Equal(2, caps.Calls);
        clock += 3600;                                              // a real answer is kept
        Assert.Equal(64, lookup.ReportLength(P, HidReportField.Output));
        Assert.Equal(2, caps.Calls);
    }

    [Fact]
    public void AThrowingLookupIsUnknownAndRetriedLikeAFailedOne()
    {
        double clock = 0;
        var caps = new Caps(() => throw new System.ComponentModel.Win32Exception(2), () => new(17, 17, 17));
        var lookup = new HidReportLengthLookup(caps, () => clock);
        Assert.Null(lookup.ReportLength(P, HidReportField.Feature));
        Assert.True(lookup.LengthAtLeast(P, HidReportField.Feature, 17));
        Assert.Equal(1, caps.Calls);
        clock = HidReportLengthLookup.RetrySeconds;
        Assert.Equal(17, lookup.ReportLength(P, HidReportField.Feature));
    }

    [Fact]
    public void CancellationIsNotSwallowed()
    {
        var lookup = new HidReportLengthLookup(new Caps(() => throw new OperationCanceledException()));
        Assert.Throws<OperationCanceledException>(() => lookup.ReportLength(P, HidReportField.Input));
    }

    [Fact]
    public void NoPathMeansUnknown()
    {
        var caps = new Caps(() => new(1, 2, 3));
        var lookup = new HidReportLengthLookup(caps);
        Assert.Null(lookup.ReportLength(null, HidReportField.Input));
        Assert.Null(lookup.ReportLength([], HidReportField.Input));
        Assert.Equal(0, caps.Calls);
    }

    [Fact]
    public void OneSharedLookupPerCapsSource()
    {
        var caps = new Caps(() => new(1, 2, 3));
        Assert.Same(HidReportLengthLookup.For(caps), HidReportLengthLookup.For(caps));
        Assert.NotSame(HidReportLengthLookup.For(caps), HidReportLengthLookup.For(new Caps(() => null)));
    }
}
