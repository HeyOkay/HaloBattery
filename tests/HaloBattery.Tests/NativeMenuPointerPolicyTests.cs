using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

public sealed class NativeMenuPointerPolicyTests
{
    [Fact]
    public void SiblingSwitchRemovesOldChildAndGrandchildBeforeReplacementDelay()
    {
        long clock=0;var timer=new NativeMenuHoverState(()=>clock);var root=new object();List<string> windows=["root","old-child","old-grandchild"];
        var plan=NativeMenuPointerPolicy.Evaluate(windows.Count,0,2,1,true);
        Assert.Equal(0,plan.ImmediateCloseDepth);Assert.Equal(NativeMenuHoverKind.Open,plan.Delay);
        RetireAfter(windows,plan.ImmediateCloseDepth!.Value);Assert.Equal(new[]{"root"},windows);
        timer.Schedule(root,2,()=>windows.Add("replacement"));clock=199;Assert.Null(timer.Take(root));Assert.Single(windows);
        clock=200;timer.Take(root)?.Invoke();Assert.Equal(new[]{"root","replacement"},windows);
    }
    [Fact]
    public void CommandRowSwitchImmediatelyRemovesOldDescendantsWithoutAnotherOpen()
    {
        var plan=NativeMenuPointerPolicy.Evaluate(3,0,4,1,false);
        Assert.Equal(0,plan.ImmediateCloseDepth);Assert.Null(plan.Delay);
    }
    [Fact]
    public void LeavingFinalChildOutsideEveryWindowRetiresOnlyDescendantsAfterGrace()
    {
        long clock=0;var timer=new NativeMenuHoverState(()=>clock);var root=new object();List<string> windows=["root","child"];
        var plan=NativeMenuPointerPolicy.Evaluate(windows.Count,null,null,null,false);
        Assert.Null(plan.ImmediateCloseDepth);Assert.Equal(NativeMenuHoverKind.Outside,plan.Delay);Assert.Equal(0,plan.DelayedCloseDepth);
        timer.Schedule(root,null,()=>RetireAfter(windows,plan.DelayedCloseDepth!.Value),plan.Delay!.Value);
        clock=199;Assert.Null(timer.Take(root));Assert.Equal(2,windows.Count);
        clock=200;timer.Take(root)?.Invoke();Assert.Equal(new[]{"root"},windows);
    }
    [Fact]
    public void LateAncestorLeaveUsesCurrentChildHitAndDoesNotRetireIt()
    {
        var plan=NativeMenuPointerPolicy.Evaluate(2,1,0,null,false);
        Assert.Null(plan.ImmediateCloseDepth);Assert.Null(plan.Delay);
    }
    [Fact]
    public void ReentryCancelsOutsideCloseBeforeItsTimerCanRetireTheChild()
    {
        long clock=0;var timer=new NativeMenuHoverState(()=>clock);var root=new object();bool retired=false;
        var outside=NativeMenuPointerPolicy.Evaluate(2,null,null,null,false);
        timer.Schedule(root,null,()=>retired=true,outside.Delay!.Value);clock=100;
        var reentry=NativeMenuPointerPolicy.Evaluate(2,1,0,null,false);Assert.Null(reentry.Delay);timer.Cancel();
        clock=300;timer.Take(root)?.Invoke();Assert.False(retired);
    }
    [Fact]
    public void ReturningToRootOpenerClosesOnlyTheGrandchild()
    {
        List<string> windows=["root","child","grandchild"];
        var plan=NativeMenuPointerPolicy.Evaluate(windows.Count,0,1,1,true);
        Assert.Null(plan.ImmediateCloseDepth);Assert.Equal(NativeMenuHoverKind.DeepClose,plan.Delay);Assert.Equal(1,plan.DelayedCloseDepth);
        RetireAfter(windows,plan.DelayedCloseDepth!.Value);Assert.Equal(new[]{"root","child"},windows);
    }
    [Fact]
    public void OutsideAndBlankRowDelaysCannotReuseEachOthersValidation()
    {
        var root=new object();var timer=new NativeMenuHoverState(()=>0);
        timer.Schedule(root,null,()=>{},NativeMenuHoverKind.Outside);
        Assert.True(timer.Matches(root,null,NativeMenuHoverKind.Outside));Assert.False(timer.Matches(root,null,NativeMenuHoverKind.Close));
        timer.Schedule(root,null,()=>{},NativeMenuHoverKind.Close);
        Assert.True(timer.Matches(root,null,NativeMenuHoverKind.Close));Assert.False(timer.Matches(root,null,NativeMenuHoverKind.Outside));
    }
    private static void RetireAfter(List<string> windows,int depth)=>windows.RemoveRange(depth+1,windows.Count-depth-1);
}
