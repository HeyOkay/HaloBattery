using System.ComponentModel;
using System.Reflection;
using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

public sealed class NativeSurfaceWindowBatchTests
{
    [Fact]
    public void PixelSubmissionRequiresExplicitBitmapSizeWhilePositionRemainsOptional()
    {
        var method=typeof(NativeSurfaceInterop).GetMethod("UpdateLayeredWindowPixels",BindingFlags.Static|BindingFlags.NonPublic)!;
        var parameters=method.GetParameters();Assert.Equal(typeof(nint),parameters[2].ParameterType);
        Assert.Equal(typeof(NativeSurfaceInterop.SIZE).MakeByRefType(),parameters[3].ParameterType);
    }
    private sealed class Api:NativeSurfaceWindowBatch.IApi
    {
        internal int Begun,Ended,FailAt=-1;internal nint EndHandle;
        internal bool FailBegin,FailEnd;internal readonly List<NativeSurfaceWindowPlacement> Placements=[];
        public nint Begin(int count){Begun=count;return FailBegin?0:100;}
        public nint Defer(nint batch,NativeSurfaceWindowPlacement p)
        {Placements.Add(p);return Placements.Count==FailAt?0:batch+1;}
        public bool End(nint batch){Ended++;EndHandle=batch;return !FailEnd;}
    }
    [Fact]
    public void ThreeLevelsMoveAndRestackAllNineLayersWithoutActivationInOneTransaction()
    {
        var layers=Enumerable.Range(1,9).Select(i=>new NativeSurfaceLayerPosition(i,new(i*10,i*20,i*10+400,i*20+300))).ToArray();
        var plan=NativeSurfaceWindowBatch.Plan(layers,900);var api=new Api();NativeSurfaceWindowBatch.Commit(plan,api);
        Assert.Equal(9,api.Begun);Assert.Equal(1,api.Ended);Assert.Equal((nint)109,api.EndHandle);
        Assert.Equal(new nint[]{9,8,7,6,5,4,3,2,1},api.Placements.Select(p=>p.Window));
        Assert.Equal(new nint[]{900,9,8,7,6,5,4,3,2},api.Placements.Select(p=>p.InsertAfter));
        foreach(var p in api.Placements)
        {
            Assert.Equal(400,p.Bounds.Width);Assert.Equal(300,p.Bounds.Height);
            Assert.Equal(NativeSurfaceWindowBatch.NoActivate|NativeSurfaceWindowBatch.NoOwnerZOrder,p.Flags);
            Assert.Equal(layers[(int)p.Window-1].Bounds,p.Bounds);
        }
    }
    [Theory]
    [InlineData(NativeSurfaceWindowBatch.Show)]
    [InlineData(NativeSurfaceWindowBatch.Hide)]
    public void VisibilityChangesShareOneBatchAndPreservePreviouslyCommittedGeometry(uint visibility)
    {
        var layers=new[]{new NativeSurfaceLayerPosition(10,new(100,200,300,500)),new NativeSurfaceLayerPosition(20,new(100,200,300,500)),new NativeSurfaceLayerPosition(30,new(100,200,300,500))};
        var api=new Api();NativeSurfaceWindowBatch.Commit(NativeSurfaceWindowBatch.Plan(layers,0,NativeSurfaceWindowBatch.NoMoveOrSize|4|visibility),api);
        Assert.Equal(3,api.Begun);Assert.Equal(1,api.Ended);
        Assert.All(api.Placements,p=>Assert.Equal(visibility|3u|4u|0x10u|0x200u,p.Flags));
    }
    [Fact]
    public void FailedDeferAbandonsItsInvalidatedHandleWithoutEndingOrIndividualFallback()
    {
        var plan=NativeSurfaceWindowBatch.Plan([new(1,default),new(2,default),new(3,default)],-1);var api=new Api{FailAt=2};
        Assert.Throws<Win32Exception>(()=>NativeSurfaceWindowBatch.Commit(plan,api));
        Assert.Equal(2,api.Placements.Count);Assert.Equal(0,api.Ended);
    }
    [Fact]
    public void FailedBeginCannotSubmitOrEndAnUnallocatedTransaction()
    {
        var api=new Api{FailBegin=true};Assert.Throws<Win32Exception>(()=>NativeSurfaceWindowBatch.Commit(NativeSurfaceWindowBatch.Plan([new(1,default)],-1),api));
        Assert.Empty(api.Placements);Assert.Equal(0,api.Ended);
    }
    [Fact]
    public void FailedEndIsReportedWithoutPretendingGeometryWasCommitted()
    {
        var api=new Api{FailEnd=true};Assert.Throws<Win32Exception>(()=>NativeSurfaceWindowBatch.Commit(NativeSurfaceWindowBatch.Plan([new(1,default)],-1),api));
        Assert.Single(api.Placements);Assert.Equal(1,api.Ended);
    }
    [Fact]
    public void NoHiddenPoolMeansAnEmptyGroupDoesNotAllocateAUserTransaction()
    {
        var api=new Api();NativeSurfaceWindowBatch.Commit([],api);Assert.Equal(0,api.Begun);Assert.Equal(0,api.Ended);
        Assert.Throws<ArgumentException>(()=>NativeSurfaceWindowBatch.Plan([new(0,default)],-1));
    }
}
