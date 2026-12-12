using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeSurfaceBackdropTests
{
    [Theory]
    [InlineData(true,0x4DF3F3F3u,.30,.90)]
    [InlineData(false,0x8C202020u,.55,.94)]
    public void BackdropTintUsesTheSourceColorAndOpacityWithoutDenseCpuOverpaint(bool light,uint abgr,double tint,double luminosity)
    {
        Assert.Equal(abgr,NativeBackdropMaterial.TintAbgr(light));
        Assert.Equal(tint,NativeBackdropMaterial.TintOpacity(light));
        Assert.Equal(luminosity,NativeBackdropMaterial.SourceLuminosityOpacity(light));
        using var content=new ContentProbe();Assert.Equal(0,content.FillAlpha);
        var state=content.SurfaceVisualDiagnostics();
        Assert.False(state["ContentUsesSwca"]!.GetValue<bool>());Assert.Equal(0,state["ContentFillAlpha"]!.GetValue<byte>());
        Assert.Equal(0,state["BackdropHwnd"]!.GetValue<long>());
    }
    [Fact]
    public void ThreeLevelStackKeepsEachShadowBelowItsBackdropAndContent()
    {
        var stack=new[]{NativeBackdropMaterial.WindowsBottomToTop(10,11,12),NativeBackdropMaterial.WindowsBottomToTop(20,21,22),NativeBackdropMaterial.WindowsBottomToTop(30,31,32)}.SelectMany(value=>value).ToArray();
        Assert.Equal(new nint[]{10,11,12,20,21,22,30,31,32},stack);
        Assert.Equal(new nint[]{12},NativeBackdropMaterial.WindowsBottomToTop(0,0,12));
        Assert.Equal(new nint[]{11,12},NativeBackdropMaterial.WindowsBottomToTop(0,11,12));
    }
    [Fact]
    public void CanonicalSwcaDoesNotRequestEvenTheNoneSystemBackdropAndNoHintOmitsFrameStyles()
    {
        Assert.Null(NativeBackdropMaterial.SystemBackdropType(NativeBackdropBackend.CanonicalTintSwca));
        Assert.Equal(3,NativeBackdropMaterial.SystemBackdropType(NativeBackdropBackend.SystemTransient));
        Assert.Equal(0u,NativeBackdropMaterial.WindowStyle(false)&0x00C40000u);
        Assert.Equal(0x00C40000u,NativeBackdropMaterial.WindowStyle(true)&0x00C40000u);
    }
    [Fact]
    public void ProductionDefaultNeverCreatesCaptionBorderOrThickFrameStyles()
    {
        Assert.False(NativeBackdropMaterial.DefaultNativeFrameHint);
        Assert.Equal(0x80000000u,NativeBackdropMaterial.WindowStyle(NativeBackdropMaterial.DefaultNativeFrameHint));
        Assert.Equal(0u,NativeBackdropMaterial.WindowStyle(NativeBackdropMaterial.DefaultNativeFrameHint)&0x00C40000u);
        var state=NativeSkiaSurface.BackdropConfigurationDiagnostics();
        Assert.Equal("CanonicalTintSwca",state["Backend"]!.GetValue<string>());
        Assert.False(state["NativeFrameHint"]!.GetValue<bool>());
        Assert.Null(NativeBackdropMaterial.SystemBackdropType(NativeBackdropBackend.CanonicalTintSwca));
    }
    [Fact]
    public void UnshownBackdropHasNoWindowBitmapOrClaimedVisualSuccess()
    {
        int before=NativeSurfaceBackdropLayer.LiveWindowCount;var layer=new NativeSurfaceBackdropLayer();
        var state=layer.Diagnostics();
        Assert.Equal(nint.Zero,layer.Handle);Assert.False(layer.MaterialApiSucceeded);
        Assert.False(state["PerPixelLayering"]!.GetValue<bool>());Assert.False(state["UsesUpdateLayeredWindow"]!.GetValue<bool>());
        Assert.Equal(0,state["CpuBitmapBytes"]!.GetValue<int>());Assert.False(state["WindowRegionApplied"]!.GetValue<bool>());
        Assert.False(state["AcrylicVisuallyVerified"]!.GetValue<bool>());Assert.False(state["RoundedSilhouetteVisuallyVerified"]!.GetValue<bool>());
        Assert.Null(state["CornerPreferenceHResult"]);
        layer.Dispose();layer.Dispose();Assert.Equal(before,NativeSurfaceBackdropLayer.LiveWindowCount);
        Assert.Throws<ObjectDisposedException>(()=>layer.Prepare(false,NativeBackdropBackend.CanonicalTintSwca,true));
    }
    [Fact]
    public void BackendProbeConfigurationIsOnlyInMemoryAndRequiresANewShow()
    {
        int bodies=NativeSkiaSurface.LiveWindowCount,backdrops=NativeSurfaceBackdropLayer.LiveWindowCount;
        try
        {
            NativeSkiaSurface.ConfigureBackdrop(NativeBackdropBackend.SystemTransient,false,false);
            var state=NativeSkiaSurface.BackdropConfigurationDiagnostics();
            Assert.Equal("SystemTransient",state["Backend"]!.GetValue<string>());Assert.False(state["NativeFrameHint"]!.GetValue<bool>());
            Assert.False(state["CustomShadow"]!.GetValue<bool>());Assert.True(state["AppliesOnNewShow"]!.GetValue<bool>());
            Assert.Equal(bodies,NativeSkiaSurface.LiveWindowCount);Assert.Equal(backdrops,NativeSurfaceBackdropLayer.LiveWindowCount);
        }
        finally{NativeSkiaSurface.ConfigureBackdrop(NativeBackdropBackend.CanonicalTintSwca,NativeBackdropMaterial.DefaultNativeFrameHint,true);}
    }
    [Theory]
    [InlineData(0x200u,true,true)]
    [InlineData(0x201u,true,true)]
    [InlineData(0x202u,true,true)]
    [InlineData(0x203u,true,true)]
    [InlineData(0x20Au,true,false)]
    [InlineData(0x2A3u,true,false)]
    [InlineData(0x100u,false,false)]
    [InlineData(0x102u,false,false)]
    [InlineData(0x10Du,false,false)]
    public void BackdropForwardsOnlyObservedPointerMessagesAndPreservesWheelScreenCoordinates(uint message,bool pointer,bool clientPoint)
    {
        Assert.Equal(pointer,NativeBackdropInput.IsPointerMessage(message));
        Assert.Equal(clientPoint,NativeBackdropInput.IsClientPointMessage(message));
    }
    [Theory]
    [InlineData(20,30)]
    [InlineData(-5,300)]
    [InlineData(8000,-12)]
    public void ForwardedClientPointKeepsSignedNativeCoordinates(int x,int y)
    {
        long packed=NativeBackdropInput.PackClientPoint(x,y).ToInt64();
        Assert.Equal(x,(short)(packed&0xffff));Assert.Equal(y,(short)((packed>>16)&0xffff));
    }
    private sealed class ContentProbe:NativeSkiaSurface
    {
        internal ContentProbe():base(_=>{}){}
        internal byte FillAlpha=>SurfaceFill.Alpha;
        protected override void Draw(SKCanvas canvas,SKRect bounds,float scale){}
    }
}
