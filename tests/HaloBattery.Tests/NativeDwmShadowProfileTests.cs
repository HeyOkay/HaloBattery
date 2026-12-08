using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeDwmShadowProfileTests
{
    private sealed class Api:NativeSurfaceShadowLayer.IApi
    {
        internal int Creates,Destroys;internal bool FailOpacity;
        internal readonly List<byte> Alphas=[];
        internal readonly List<NativeSurfaceInterop.RECT> Viewports=[];
        public nint Create(){Creates++;return 123;}
        public void SetOpacity(nint hwnd,byte alpha){if(FailOpacity)throw new InvalidOperationException("synthetic alpha failure");Alphas.Add(alpha);}
        public void SetViewport(nint hwnd,NativeSurfaceInterop.RECT clip)=>Viewports.Add(clip);
        public void Destroy(nint hwnd)=>Destroys++;
    }
    [Fact]
    public void SharedProfileIdentifiesBackdropAsVisualOwnerAndDoesNotInventCpuParameters()
    {
        var state=NativeDwmShadowProfile.Diagnostics(true,20,10);
        Assert.Equal("DwmBackdrop",state["Backend"]!.GetValue<string>());
        Assert.Equal("TransparentCoordinator",state["Role"]!.GetValue<string>());
        Assert.Equal(20,state["VisualOwnerHwnd"]!.GetValue<long>());Assert.Equal(10,state["CoordinatorHwnd"]!.GetValue<long>());
        Assert.Null(state["SigmaPhysical"]);Assert.Null(state["ColorAlpha"]);Assert.Null(state["OffsetDip"]);
        Assert.False(state["FootprintIsVisualRadius"]!.GetValue<bool>());Assert.False(state["FadeVerifiedByThisDiagnostic"]!.GetValue<bool>());
    }
    [Fact]
    public void DefaultCoordinatorHasNoWindowPixelsOrCpuBufferBeforeShowing()
    {
        int before=NativeSurfaceShadowLayer.LiveWindowCount;var api=new Api();using var layer=new NativeSurfaceShadowLayer(api);
        Assert.Equal(nint.Zero,layer.Handle);Assert.Equal(0,layer.BufferBytes);Assert.Equal(0,api.Creates);
        var state=layer.Diagnostics();Assert.Equal("TransparentCoordinator",state["Role"]!.GetValue<string>());
        Assert.False(state["DrawsPixels"]!.GetValue<bool>());Assert.False(state["UsesUpdateLayeredWindow"]!.GetValue<bool>());
        Assert.Equal(before,NativeSurfaceShadowLayer.LiveWindowCount);
    }
    [Theory]
    [InlineData(1.25f,100)]
    [InlineData(1.5f,120)]
    public void EveryPanelAnimationAlphaKeepsTheCoordinatorCompletelyTransparent(float scale,int padding)
    {
        var api=new Api();using var layer=new NativeSurfaceShadowLayer(api);layer.Prepare(450,309,scale,false);
        Assert.Equal((nint)123,layer.Handle);Assert.Equal(0,layer.BufferBytes);Assert.Equal(padding,layer.Layout.Padding);
        var bounds=layer.BoundsAt(new(500,600,950,909));Assert.Equal(500-padding,bounds.Left);Assert.Equal(600-padding,bounds.Top);
        foreach(byte alpha in new byte[]{0,100,255,128,0})layer.Present(500,600,alpha,new(0,0,2560,1440));
        Assert.Equal(6,api.Alphas.Count);Assert.All(api.Alphas,alpha=>Assert.Equal(0,alpha));
        Assert.Single(api.Viewports);Assert.Equal(0,layer.Diagnostics()["PanelAlphaRequested"]!.GetValue<byte>());
    }
    [Fact]
    public void LiveThemeSizeAndDpiChangesReuseTheSameCoordinatorWithoutABitmap()
    {
        var api=new Api();using var layer=new NativeSurfaceShadowLayer(api);
        layer.Prepare(225,293,1.25f,false);nint handle=layer.Handle;
        layer.Prepare(225,293,1.25f,true);layer.Prepare(450,309,1.5f,true);
        Assert.Equal(handle,layer.Handle);Assert.Equal(1,api.Creates);Assert.Equal(0,api.Destroys);Assert.Equal(0,layer.BufferBytes);
        Assert.Equal(690,layer.Layout.Width);Assert.Equal(549,layer.Layout.Height);
    }
    [Fact]
    public void RetiringAGroupDestroysItsCoordinatorExactlyOnceAndReturnsTheLiveCount()
    {
        int before=NativeSurfaceShadowLayer.LiveWindowCount;var api=new Api();var layer=new NativeSurfaceShadowLayer(api);
        layer.Prepare(225,293,1.25f,false);Assert.Equal(before+1,NativeSurfaceShadowLayer.LiveWindowCount);
        layer.Present(500,600,0,null);layer.Dispose();layer.Dispose();
        Assert.Equal(1,api.Destroys);Assert.Equal(nint.Zero,layer.Handle);Assert.Equal(0,layer.BufferBytes);
        Assert.Equal(before,NativeSurfaceShadowLayer.LiveWindowCount);
        Assert.Throws<ObjectDisposedException>(()=>layer.Prepare(225,293,1.25f,false));
    }
    [Fact]
    public void FailureToInitializeZeroAlphaDestroysTheStillUnmappedWindow()
    {
        int before=NativeSurfaceShadowLayer.LiveWindowCount;var api=new Api{FailOpacity=true};using var layer=new NativeSurfaceShadowLayer(api);
        Assert.Throws<InvalidOperationException>(()=>layer.Prepare(225,293,1.25f,false));
        Assert.Equal(1,api.Creates);Assert.Equal(1,api.Destroys);Assert.Equal(nint.Zero,layer.Handle);
        Assert.Equal(before,NativeSurfaceShadowLayer.LiveWindowCount);Assert.Equal(0,layer.BufferBytes);
    }
    [Fact]
    public void InvalidGeometryFailsBeforeCreatingAnyCoordinator()
    {
        var api=new Api();using var layer=new NativeSurfaceShadowLayer(api);
        Assert.Throws<ArgumentOutOfRangeException>(()=>layer.Prepare(0,309,1.25f,false));
        Assert.Throws<ArgumentOutOfRangeException>(()=>layer.Prepare(450,309,float.NaN,false));Assert.Equal(0,api.Creates);
    }
    [Fact]
    public void HintPolicyDoesNotReceiveTheMainPanelProfileOrCoordinator()
    {
        using var hint=new HintProbe();var state=hint.SurfaceVisualDiagnostics();
        Assert.False(state["NativeShadow"]!.GetValue<bool>());Assert.False(state["DropShadow"]!.GetValue<bool>());
        Assert.Equal("None",state["ShadowProfile"]!["Backend"]!.GetValue<string>());
        Assert.Equal(0,state["ShadowHwnd"]!.GetValue<long>());Assert.Null(state["ShadowSigmaPhysical"]);
    }
    private sealed class HintProbe:NativeSkiaSurface
    {
        internal HintProbe():base(_=>{}){}
        protected override bool HasDropShadow=>false;
        protected override bool HasSystemAcrylic=>false;
        protected override void Draw(SKCanvas canvas,SKRect bounds,float scale){}
    }
}
