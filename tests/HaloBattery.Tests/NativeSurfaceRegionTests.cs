using System.Runtime.InteropServices;
using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeSurfaceRegionTests
{
    [Theory]
    [InlineData(1.25f,8)]
    [InlineData(1.5f,8)]
    [InlineData(1.25f,4)]
    [InlineData(1.5f,4)]
    public void BinaryRegionKeepsEveryCpuAaPixelAndExcludesTheEmptyCorners(float scale,float radius)
    {
        using var surface=Rounded(48,32,scale,radius);
        var mask=NativeSurfaceRegionMask.FromOuterAlpha(surface);
        using var image=surface.Snapshot();using var pixels=SKBitmap.FromImage(image);
        Assert.False(mask.Contains(0,0));Assert.False(mask.Contains(mask.Width-1,0));
        Assert.True(mask.Contains(mask.Width/2,mask.Height/2));
        Assert.InRange(mask.BandCount,1,(int)Math.Ceiling(2*radius*scale)+3);
        for(int y=0;y<mask.Height;y++)for(int x=0;x<mask.Width;x++)
            Assert.Equal(pixels.GetPixel(x,y).Alpha!=0,mask.Contains(x,y));
        Assert.False(mask.Contains(-1,5));Assert.False(mask.Contains(mask.Width,5));
    }
    [Theory]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    public void MovingRoundedMaskIntersectsTheStationaryScreenViewport(float scale)
    {
        using var surface=Rounded(48,32,scale,8);var mask=NativeSurfaceRegionMask.FromOuterAlpha(surface);
        var work=new NativeSurfaceInterop.RECT(-1920,0,0,1080);
        var window=new NativeSurfaceInterop.RECT(-1930,-6,-1930+mask.Width,-6+mask.Height);
        var clip=NativeSurfaceViewport.Clip(window,work);var intersection=mask.Intersect(clip);
        for(int y=0;y<mask.Height;y++)for(int x=0;x<mask.Width;x++)
            Assert.Equal(mask.Contains(x,y)&&work.Contains(window.Left+x,window.Top+y),intersection.Any(rect=>rect.Contains(x,y)));
        Assert.Empty(mask.Intersect(new(mask.Width+1,0,mask.Width+10,mask.Height)));
    }
    [Fact]
    public void RegionDataAbiHasTheSdkSizesAndCallerOwnershipTransfersOnlyOnSuccess()
    {
        Assert.Equal(32,Marshal.SizeOf<NativeSurfaceInterop.REGIONHEADER>());
        Assert.Equal(16,Marshal.SizeOf<NativeSurfaceInterop.RECT>());
        int failures=0;var failed=new NativeRegionOwnership(123,_=>failures++);
        failed.Dispose();failed.Dispose();Assert.Equal(1,failures);Assert.Equal(nint.Zero,failed.Handle);
        int successes=0;var accepted=new NativeRegionOwnership(456,_=>successes++);
        accepted.TransferToWindow();accepted.Dispose();accepted.Dispose();Assert.Equal(0,successes);Assert.Equal(nint.Zero,accepted.Handle);
    }
    [Fact]
    public void StartupClassRegistrationDoesNotCreateAnyHiddenSurfaceOrShadowWindow()
    {
        int surfaces=NativeSkiaSurface.LiveWindowCount,shadows=NativeSurfaceShadowLayer.LiveWindowCount,backdrops=NativeSurfaceBackdropLayer.LiveWindowCount;
        NativeSkiaSurface.PreRegisterWindowClasses();NativeSkiaSurface.PreRegisterWindowClasses();
        Assert.Equal(surfaces,NativeSkiaSurface.LiveWindowCount);Assert.Equal(shadows,NativeSurfaceShadowLayer.LiveWindowCount);
        Assert.Equal(backdrops,NativeSurfaceBackdropLayer.LiveWindowCount);
    }
    private static SKSurface Rounded(int widthDip,int heightDip,float scale,float radius)
    {
        int width=(int)Math.Ceiling(widthDip*scale),height=(int)Math.Ceiling(heightDip*scale);
        using var high=SKSurface.Create(new SKImageInfo(width*4,height*4,SKColorType.Bgra8888,SKAlphaType.Premul));
        var canvas=high.Canvas;canvas.Clear(SKColors.Transparent);canvas.Scale(scale*4);
        using var rounded=new SKRoundRect(new(0,0,width/scale,height/scale),radius,radius);
        canvas.ClipRoundRect(rounded,SKClipOperation.Intersect,true);canvas.Clear(SKColors.White);
        var result=SKSurface.Create(new SKImageInfo(width,height,SKColorType.Bgra8888,SKAlphaType.Premul));
        NativeSurfaceRaster.DownsampleBox(high,result,4);return result;
    }
}
