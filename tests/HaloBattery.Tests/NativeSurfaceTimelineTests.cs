using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

public sealed class NativeSurfaceTimelineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TerminalFramesReachExactZeroAnd255IncludingInterruptedEntry(bool fadeOnly)
    {
        var start=NativeSurfaceMotion.Evaluate(true,fadeOnly,0);Assert.Equal(0,NativeSurfaceMotion.Alpha255(start.Opacity));
        var end=NativeSurfaceMotion.Evaluate(true,fadeOnly,1);Assert.Equal(255,NativeSurfaceMotion.Alpha255(end.Opacity));
        var partial=NativeSurfaceMotion.Evaluate(true,fadeOnly,.31);
        var closing=NativeSurfaceMotion.Evaluate(false,fadeOnly,1,partial.Opacity,partial.TranslationDip);
        Assert.Equal(0,NativeSurfaceMotion.Alpha255(closing.Opacity));Assert.Equal(fadeOnly?0:36,closing.TranslationDip);
    }
    [Theory]
    [InlineData(false,36)]
    [InlineData(true,0)]
    public void SixtyMillisecondPreparationDoesNotConsumeVisibleEntry(bool fadeOnly,double initialTranslation)
    {
        long ticks=0;var timeline=new NativeSurfaceTimeline(()=>ticks,1_000_000);long request=timeline.BeginRequest();
        ticks=60_000;Assert.Equal(0,timeline.Progress(250));
        var first=NativeSurfaceMotion.Evaluate(true,fadeOnly,timeline.Progress(250));
        Assert.Equal(0,first.Opacity);Assert.Equal(initialTranslation,first.TranslationDip);
        // Include another5ms of clock setup/window mapping/ULW in true latency.
        ticks=65_000;timeline.StartAnimationAt(ticks);Assert.Equal(65_000,timeline.AnimationTicks-request);
        Assert.Equal(0,timeline.Progress(250));ticks+=125_000;Assert.Equal(.5,timeline.Progress(250));
        ticks+=125_000;Assert.Equal(1,timeline.Progress(250));Assert.Equal(0,request);
    }
    [Fact]
    public void ReusedPresentationStartsANewRequestBeforeItsPreparation()
    {
        long ticks=1;var timeline=new NativeSurfaceTimeline(()=>ticks,1_000_000);timeline.BeginRequest();timeline.StartAnimation();
        ticks+=250_000;Assert.Equal(1,timeline.Progress(250));long next=timeline.BeginRequest();ticks+=60_000;
        Assert.Equal(250_001,next);Assert.Equal(0,timeline.Progress(250));timeline.StartAnimation();
        Assert.Equal(310_001,timeline.AnimationTicks);Assert.Equal(next,timeline.RequestTicks);Assert.Equal(0,timeline.Progress(250));
    }
}
