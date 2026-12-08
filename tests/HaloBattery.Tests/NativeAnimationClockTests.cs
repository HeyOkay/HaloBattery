using HaloBattery.Host.Surfaces;
using System.Reflection;
using System.Runtime.InteropServices;

namespace HaloBattery.Tests;

public sealed class NativeAnimationClockTests
{
    private sealed class OneShot(Action callback):NativeAnimationClock.IOneShot
    {
        internal int Arms;internal TimeSpan Delay;internal bool Disposed,FailArm;
        public void Arm(TimeSpan delay){if(FailArm)throw new InvalidOperationException("synthetic arm failure");Arms++;Delay=delay;}
        internal void Signal()=>callback(); // Can deliberately deliver a stale native callback.
        public void Dispose()=>Disposed=true;
    }
    [Fact]
    public void RepeatedSignalQueuesOneDispatcherFrameAndDoesNotRunOnWaitThread()
    {
        long time=0;Queue<Action> queue=[];OneShot? timer=null;int frames=0;
        using var clock=new NativeAnimationClock(queue.Enqueue,()=>frames++,callback=>timer=new(callback),()=>time,1_000_000);
        clock.Begin(144);clock.ScheduleNext();timer!.Signal();timer.Signal();timer.Signal();
        Assert.Single(queue);Assert.Equal(1,clock.PendingFrames);Assert.Equal(0,frames);
        time=7_000;queue.Dequeue()();Assert.Equal(1,frames);Assert.Equal(0,clock.PendingFrames);Assert.Equal(2,timer.Arms);
    }
    [Fact]
    public void BlockedUiSkipsElapsedSlotsInsteadOfQueuingCatchUpFrames()
    {
        long time=0;Queue<Action> queue=[];OneShot? timer=null;int frames=0;
        using var clock=new NativeAnimationClock(queue.Enqueue,()=>frames++,callback=>timer=new(callback),()=>time,1_000_000);
        clock.Begin(144);clock.ScheduleNext();timer!.Signal();time=100_000;
        Assert.Single(queue);Assert.Equal(1,timer.Arms);queue.Dequeue()();
        Assert.Equal(1,frames);Assert.Equal(2,timer.Arms);Assert.InRange(timer.Delay.TotalMilliseconds,4.16,4.18);
    }
    [Fact]
    public void StopCancelsPendingDispatcherFrameAndDisposesOwnedWait()
    {
        Queue<Action> queue=[];OneShot? timer=null;int frames=0;
        using var clock=new NativeAnimationClock(queue.Enqueue,()=>frames++,callback=>timer=new(callback),()=>0,1_000_000);
        clock.Begin(144);clock.ScheduleNext();timer!.Signal();clock.Stop();
        Assert.True(timer.Disposed);Assert.False(clock.IsActive);Assert.Equal(0,clock.PendingFrames);
        queue.Dequeue()();timer.Signal();Assert.Equal(0,frames);Assert.Empty(queue);
    }
    [Fact]
    public void RestartCannotLetOldQueuedFrameAnimateTheNewPresentation()
    {
        Queue<Action> queue=[];List<OneShot> timers=[];int frames=0;
        using var clock=new NativeAnimationClock(queue.Enqueue,()=>frames++,callback=>{var timer=new OneShot(callback);timers.Add(timer);return timer;},()=>0,1_000_000);
        clock.Begin(144);clock.ScheduleNext();timers[0].Signal();clock.Begin(240);clock.ScheduleNext();timers[1].Signal();
        Assert.True(timers[0].Disposed);queue.Dequeue()();Assert.Equal(0,frames);Assert.Equal(1,clock.PendingFrames);
        queue.Dequeue()();Assert.Equal(1,frames);Assert.Equal(2,timers[1].Arms);
    }
    [Fact]
    public void FinalFrameCanStopClockWithoutRearmingAnIdleWait()
    {
        Queue<Action> queue=[];OneShot? timer=null;NativeAnimationClock? clock=null;
        clock=new(queue.Enqueue,()=>clock!.Stop(),callback=>timer=new(callback),()=>0,1_000_000);
        using(clock){clock.Begin(144);clock.ScheduleNext();timer!.Signal();queue.Dequeue()();Assert.False(clock.IsActive);Assert.True(timer.Disposed);Assert.Equal(1,timer.Arms);}
    }
    [Fact]
    public void ExitDeadlineIsNotSkippedWhenItFallsBetweenRefreshSlots()
    {
        long time=0;Queue<Action> queue=[];OneShot? timer=null;NativeAnimationClock? clock=null;
        var timeline=new NativeSurfaceTimeline(()=>time,1_000_000);timeline.BeginRequest();timeline.StartAnimation();
        clock=new(queue.Enqueue,()=>
        {
            double progress=timeline.Progress(167);var frame=NativeSurfaceMotion.Evaluate(false,false,progress);
            clock!.RecordSubmission(time,NativeSurfaceMotion.Alpha255(frame.Opacity),(int)frame.TranslationDip,progress,progress==1);
            if(progress==1)clock.Stop();
        },callback=>timer=new(callback),()=>time,1_000_000);
        using(clock)
        {
            clock.Begin(144);clock.SetDeadlineAt(0,167);time=166_900;clock.ScheduleNext();
            Assert.InRange(timer!.Delay.TotalMilliseconds,.099,.101);
            // The next callback is delayed past the terminal deadline. It must
            // submit the clamped zero frame, never stop at the previous slot.
            timer.Signal();time=210_000;queue.Dequeue()();
            var terminal=Assert.Single(clock.Snapshot().Samples!);Assert.Equal(1,terminal.Progress);Assert.True(terminal.Terminal);Assert.Equal(0,terminal.Alpha255);
            Assert.False(clock.IsActive);Assert.Equal(1,timer.Arms);Assert.True(timer.Disposed);
        }
    }
    [Fact]
    public void BoundedDiagnosticsAlwaysRetainTheActualTerminalSubmission()
    {
        using var clock=new NativeAnimationClock(_=>{},()=>{},callback=>new OneShot(callback),()=>0,1_000_000);
        clock.Begin(240);for(int i=0;i<300;i++)clock.RecordSubmission(i*1000,200,20,.5);
        clock.RecordSubmission(310_000,0,36,1,true);clock.Stop();
        var stats=clock.Snapshot();Assert.Equal(301,stats.SubmitCount);Assert.Equal(128,stats.Samples!.Length);
        Assert.Equal(new NativeAnimationSample(310_000,0,36,1,true),stats.Samples[^1]);
    }
    [Fact]
    public void CadenceReportsActualQpcSubmitIntervalsAndOpacityRatherThanPresentFps()
    {
        using var clock=new NativeAnimationClock(_=>{},()=>{},callback=>new OneShot(callback),()=>0,1_000_000);
        clock.Begin(240);clock.RecordSubmission(0,1,36);clock.RecordSubmission(4_000,100,20);clock.RecordSubmission(9_000,200,5);clock.RecordSubmission(15_000,255,0);
        var stats=clock.Snapshot();Assert.Equal(4,stats.SubmitCount);Assert.Equal(3,stats.IntervalCount);Assert.Equal(240,stats.TargetHz);
        Assert.Equal(5,stats.P50Ms);Assert.Equal(5.9,stats.P95Ms,8);Assert.Equal(6,stats.MaxMs);Assert.Equal(1_000_000,stats.QpcFrequency);
        var samples=Assert.IsType<NativeAnimationSample[]>(stats.Samples);
        Assert.Equal(new[]{1,100,200,255},samples.Select(sample=>sample.Alpha255));Assert.Equal(15_000,samples[^1].Qpc);
        clock.Stop();Assert.Equal(stats.P95Ms,clock.Snapshot().P95Ms);
    }
    [Fact]
    public void DiagnosticSamplesStayBoundedEvenIfContentInvalidatesVeryOften()
    {
        using var clock=new NativeAnimationClock(_=>{},()=>{},callback=>new OneShot(callback),()=>0,1_000_000);
        clock.Begin(360);for(int i=0;i<1000;i++)clock.RecordSubmission(i*1000);
        var stats=clock.Snapshot();Assert.Equal(1000,stats.SubmitCount);Assert.Equal(128,stats.Samples!.Length);Assert.Equal(127,stats.IntervalCount);
    }
    [Fact]
    public void ArmingFailureReleasesTheRunRatherThanLeavingAnIdleRegistration()
    {
        OneShot? timer=null;using var clock=new NativeAnimationClock(_=>{},()=>{},callback=>timer=new(callback){FailArm=true},()=>0,1_000_000);
        clock.Begin(144);Assert.Throws<InvalidOperationException>(clock.ScheduleNext);Assert.True(timer!.Disposed);Assert.False(clock.IsActive);
    }
    [Fact]
    public void ReadOnlyDisplayQueryUsesThePinnedSdkWideStructureLayout()
    {
        var type=typeof(NativeAnimationClock);var mode=type.GetNestedType("DEVMODE",BindingFlags.NonPublic)!;
        var monitor=type.GetNestedType("MONITORINFOEX",BindingFlags.NonPublic)!;
        Assert.Equal(220,Marshal.SizeOf(mode));Assert.Equal(68,Marshal.OffsetOf(mode,"Size").ToInt32());Assert.Equal(184,Marshal.OffsetOf(mode,"Frequency").ToInt32());
        Assert.Equal(104,Marshal.SizeOf(monitor));Assert.Equal(40,Marshal.OffsetOf(monitor,"Device").ToInt32());
    }
}
