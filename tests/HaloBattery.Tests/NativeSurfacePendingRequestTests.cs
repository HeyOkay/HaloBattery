using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

public sealed class NativeSurfacePendingRequestTests
{
    private sealed record Request(string Device,long RequestTicks);
    [Fact]
    public void OnlyACompleteZeroExitCanScheduleTheKnownSuccessor()
    {
        var slot=new NativeSurfacePendingRequest<Request>();slot.Replace(new("mouse",100));
        Assert.False(slot.TrySchedule(.99,0,out _));Assert.False(slot.TrySchedule(1,1,out _));
        Assert.True(slot.TrySchedule(1,0,out long ticket));Assert.False(slot.TrySchedule(1,0,out _));
        Assert.True(slot.TryTake(ticket,out var next));Assert.Equal("mouse",next!.Device);Assert.Null(slot.Latest);
    }
    [Fact]
    public void BurstBeforeAndAfterSchedulingConsumesOnlyTheLatestPayloadAndRequestOrigin()
    {
        var slot=new NativeSurfacePendingRequest<Request>();slot.Replace(new("old",10));slot.Replace(new("new",20));
        Assert.True(slot.TrySchedule(1,0,out long ticket));slot.Replace(new("latest",30));
        Assert.True(slot.TryTake(ticket,out var next));Assert.Equal(new Request("latest",30),next);
        Assert.False(slot.TryTake(ticket,out _));Assert.False(slot.TrySchedule(1,0,out _));
    }
    [Fact]
    public void HideOrDisposeCancellationInvalidatesTheOneAlreadyPostedCallback()
    {
        var slot=new NativeSurfacePendingRequest<Request>();slot.Replace(new("old",10));Assert.True(slot.TrySchedule(1,0,out long stale));
        slot.Cancel();slot.Replace(new("successor",20));Assert.True(slot.TrySchedule(1,0,out long current));
        Assert.False(slot.TryTake(stale,out _));Assert.True(slot.TryTake(current,out var next));Assert.Equal("successor",next!.Device);
    }
    [Fact]
    public void AnExitWithoutAKnownSuccessorCannotRetainASurfaceOrPostAResume()
    {
        var slot=new NativeSurfacePendingRequest<Request>();
        Assert.Null(slot.Latest);Assert.False(slot.TrySchedule(1,0,out _));
        slot.Replace(new("cancelled",1));slot.Cancel();
        Assert.Null(slot.Latest);Assert.False(slot.TrySchedule(1,0,out _));
    }
}
