using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HaloBattery.Host.Surfaces;
using HaloBattery.Core.Rendering;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativePhysicalTextTests
{
    private static string FontPath(bool medium=false) => Path.Combine(RepositoryRoot(),"ui","HaloBattery.Settings","Assets","OriginalDayFonts",medium?"GoogleSans-500.ttf":"GoogleSans-400.ttf");
    private static SKTypeface LoadFont(bool medium=false)
    {
        string path=FontPath(medium);var face=SKTypeface.FromFile(path);
        NativeSurfaceText.RegisterSource(face,path);return face;
    }
    [Theory]
    [InlineData(1.25f,11)]
    [InlineData(1.25f,13)]
    [InlineData(1.25f,36)]
    [InlineData(1.5f,11)]
    [InlineData(1.5f,13)]
    [InlineData(1.5f,36)]
    public void PhysicalGlyphPixelsMatchOneXReferenceExactlyIncludingFractionalBaselines(float scale,float size)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            using var face=LoadFont(size==36);
            const string text="72% ~100% 0123456789 Ag";
            using var reference=Render(face,text,size,scale,0);
            using var candidate=Render(face,text,size,scale,1);
            using var legacy=Render(face,text,size,scale,2);
            byte[] expected=Pixels(reference),actual=Pixels(candidate),prior=Pixels(legacy);
            Assert.Equal(expected,actual);
            Assert.False(expected.SequenceEqual(prior)); // The former double-filtered path is measurably different.
            Assert.True(actual.Where((_,index)=>index%4==3).Count(alpha=>alpha!=0)>30);
            Assert.True(NativeSurfaceText.PhysicalScratchBytes>0);
            using var fixedNatural=RenderFixed(face,text,size,scale,4,1);
            using var fixedSymmetric=RenderFixed(face,text,size,scale,5,2);
            WriteEvidence(reference,candidate,legacy,$"google-{size}-{scale.ToString(System.Globalization.CultureInfo.InvariantCulture)}",fixedNatural,fixedSymmetric);
        }
        finally {NativeSurfaceText.ClearCache();}
        Assert.Equal(0,NativeSurfaceText.CachedFontCount);
        Assert.Equal(0,NativeSurfaceText.CachedFontBytes);
        Assert.Equal(0,NativeSurfaceText.PhysicalScratchBytes);
    }
    [Theory]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    public void TooltipLayerOpacityAndOcclusionKeepOriginalDrawOrder(float scale)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            using var face=LoadFont();
            using var reference=Render(face,"Header behind tooltip",13,scale,0,true);
            using var candidate=Render(face,"Header behind tooltip",13,scale,1,true);
            Assert.Equal(Pixels(reference),Pixels(candidate));
        }
        finally {NativeSurfaceText.ClearCache();}
    }
    [Theory]
    [InlineData(1.25f,4)]
    [InlineData(1.5f,4)]
    [InlineData(1.25f,3)]
    public void ClippedLongGlyphRunKeepsPhysicalPhaseAndBoundsItsMask(float scale,int factor)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            using var face=LoadFont();
            using var reference=RenderClipped(face,scale,1);
            using var candidate=RenderClipped(face,scale,factor);
            Assert.Equal(Pixels(reference),Pixels(candidate));
            Assert.Contains(Pixels(candidate),pixel=>pixel!=0);
            Assert.InRange(NativeDirectWriteTextRasterizer.ScratchBytes,1,128*55*2);
        }
        finally {NativeSurfaceText.ClearCache();}
    }
    [Fact]
    public void TypefaceDataAndNativeFontAreReusedAcrossStringsAndReleasedTogether()
    {
        NativeSurfaceText.ClearCache();
        try
        {
            using var face=LoadFont();
            long before=NativeSurfaceText.FontContextCreationCount;
            for(int i=0;i<80;i++)Assert.True(NativeSurfaceText.Measure("Day label "+i,face,13)>0);
            Assert.Equal(before+1,NativeSurfaceText.FontContextCreationCount);
            Assert.Equal(1,NativeSurfaceText.CachedFontCount);
            Assert.Equal(new FileInfo(FontPath()).Length,NativeSurfaceText.CachedFontBytes);
            for(int i=0;i<32;i++)GC.KeepAlive(new byte[64*1024+i]);
            GC.Collect(GC.MaxGeneration,GCCollectionMode.Forced,blocking:true,compacting:true); // Isolated ownership regression only.
            Assert.True(NativeSurfaceText.Measure("New label after compaction",face,13)>0);
            Assert.Equal(before+1,NativeSurfaceText.FontContextCreationCount);
        }
        finally {NativeSurfaceText.ClearCache();}
        Assert.Equal(0,NativeSurfaceText.CachedFontCount);
        Assert.Equal(0,NativeSurfaceText.CachedFontBytes);
    }
    [Theory]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    public void PhysicalPictogramKeepsItsSingleFinalResolutionFilter(float scale)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            using var renderer=new IconRenderer();
            using var glyph=SKBitmap.Decode(renderer.RenderPictogramPng("mouse",(int)Math.Round(18*scale),false));
            using var reference=SKSurface.Create(new SKImageInfo(100,100,SKColorType.Bgra8888,SKAlphaType.Premul));
            using var high=SKSurface.Create(new SKImageInfo(400,400,SKColorType.Bgra8888,SKAlphaType.Premul));
            using var candidate=SKSurface.Create(new SKImageInfo(100,100,SKColorType.Bgra8888,SKAlphaType.Premul));
            using var paint=new SKPaint {Color=SKColors.White};
            reference.Canvas.Clear(SKColors.Transparent);reference.Canvas.Scale(scale);reference.Canvas.Translate(.3f,.2f);
            NativeSurfaceText.DrawPhysicalBitmap(reference.Canvas,glyph,new(20,20,38,38),paint);
            high.Canvas.Clear(SKColors.Transparent);high.Canvas.Scale(scale*4);high.Canvas.Translate(.3f,.2f);
            using(NativeSurfaceText.BeginPhysicalPass(4))NativeSurfaceText.DrawPhysicalBitmap(high.Canvas,glyph,new(20,20,38,38),paint);
            NativeSurfaceRaster.DownsampleBox(high,candidate,4);
            Assert.Equal(Pixels(reference),Pixels(candidate));
        }
        finally {NativeSurfaceText.ClearCache();}
    }
    [Fact]
    public void VariableMenuWeightsKeepDistinctGlyphCoverage()
    {
        NativeSurfaceText.ClearCache();
        try
        {
            using var regular=SKTypeface.FromFamilyName("Segoe UI Variable Text",SKFontStyle.Normal);
            using var semibold=SKTypeface.FromFamilyName("Segoe UI Variable Text",new SKFontStyle(600,5,SKFontStyleSlant.Upright));
            using var a=Render(regular,"Device name 0123456789",13,1.25f,1);
            using var b=Render(semibold,"Device name 0123456789",13,1.25f,1);
            byte[] first=Pixels(a),second=Pixels(b);
            Assert.False(first.SequenceEqual(second));
            Assert.True(second.Where((_,index)=>index%4==3).Sum(alpha=>(long)alpha)>first.Where((_,index)=>index%4==3).Sum(alpha=>(long)alpha));
            Assert.Equal(2,NativeSurfaceText.CachedFontCount);
        }
        finally {NativeSurfaceText.ClearCache();}
    }
    [Fact]
    public void LiveTypefaceCacheEvictsAtEightFaces()
    {
        NativeSurfaceText.ClearCache();
        try
        {
            long before=NativeSurfaceText.FontContextCreationCount;
            foreach(string family in new[]{"Segoe UI","Arial","Consolas","Courier New","Georgia","Tahoma","Times New Roman","Verdana","Trebuchet MS"})
            {
                using var face=SKTypeface.FromFamilyName(family);
                Assert.True(NativeSurfaceText.Measure("Owned font data",face,13)>0);
                Assert.InRange(NativeSurfaceText.CachedFontCount,1,8);
                Assert.InRange(NativeSurfaceText.CachedFontBytes,1,96L*1024*1024);
            }
            Assert.True(NativeSurfaceText.FontContextCreationCount-before>=9);
            Assert.Equal(8,NativeSurfaceText.CachedFontCount);
        }
        finally {NativeSurfaceText.ClearCache();}
    }
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void BoxReductionAveragesEveryPremultipliedChannelOnce(int factor)
    {
        using var high=SKSurface.Create(new SKImageInfo(factor,factor,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var low=SKSurface.Create(new SKImageInfo(1,1,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var paint=new SKPaint {IsAntialias=false,BlendMode=SKBlendMode.Src};
        int red=0,green=0,blue=0;
        for(int y=0;y<factor;y++)for(int x=0;x<factor;x++)
        {
            var color=new SKColor((byte)(x*35+y*11),(byte)(x*7+y*41),(byte)(x*19+y*13),255);
            red+=color.Red;green+=color.Green;blue+=color.Blue;paint.Color=color;high.Canvas.DrawRect(x,y,1,1,paint);
        }
        NativeSurfaceRaster.DownsampleBox(high,low,factor);
        byte[] pixel=Pixels(low);int samples=factor*factor;
        Assert.Equal((byte)((blue+samples/2)/samples),pixel[0]);
        Assert.Equal((byte)((green+samples/2)/samples),pixel[1]);
        Assert.Equal((byte)((red+samples/2)/samples),pixel[2]);
        Assert.Equal(255,pixel[3]);
    }
    private static SKSurface Render(SKTypeface face,string text,float size,float scale,int mode,bool overlay=false)
    {
        const int width=520,height=100;
        var result=SKSurface.Create(new SKImageInfo(width,height,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var high=mode==0?null:SKSurface.Create(new SKImageInfo(width*4,height*4,SKColorType.Bgra8888,SKAlphaType.Premul));
        var canvas=(high??result).Canvas;canvas.Clear(SKColors.Transparent);canvas.Scale(scale*(mode==0?1:4));canvas.Translate(.3f,.2f);
        using(var scope=NativeSurfaceText.BeginPhysicalPass(mode==1?4:1))
        {
            NativeSurfaceText.Draw(canvas,text,face,size,10.4f,48.2f,new(243,243,243));
            if(overlay)
            {
                using var opacity=new SKPaint {Color=SKColors.White.WithAlpha(128)};
                canvas.SaveLayer(opacity);
                using var background=new SKPaint {Color=new(44,44,44),IsAntialias=false};
                // Deliberately pixel-aligned geometry isolates group opacity and
                // text stacking from independent geometry-edge AA differences.
                canvas.Save();canvas.ResetMatrix();canvas.DrawRect(20*(mode==0?1:4),20*(mode==0?1:4),300*(mode==0?1:4),60*(mode==0?1:4),background);canvas.Restore();
                NativeSurfaceText.Draw(canvas,"Tooltip text 012345",face,11.5f,25.6f,37.4f,new(210,230,245));
                canvas.Restore();
            }
        }
        canvas.Flush();
        if(mode==1)NativeSurfaceRaster.DownsampleBox(high!,result,4);
        else if(mode==2){using var image=high!.Snapshot();result.Canvas.DrawImage(image,new SKRect(0,0,width,height),new SKSamplingOptions(SKCubicResampler.Mitchell));result.Canvas.Flush();}
        return result;
    }
    private static SKSurface RenderClipped(SKTypeface face,float scale,int factor)
    {
        var result=SKSurface.Create(new SKImageInfo(128,55,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var high=factor==1?null:SKSurface.Create(new SKImageInfo(128*factor,55*factor,SKColorType.Bgra8888,SKAlphaType.Premul));
        var canvas=(high??result).Canvas;canvas.Clear(SKColors.Transparent);canvas.Save();
        canvas.ClipRect(new SKRect(8*factor,6*factor,112*factor,49*factor),SKClipOperation.Intersect,false);
        canvas.Scale(scale*factor);canvas.Translate(.3f,.2f);
        using(NativeSurfaceText.BeginPhysicalPass(factor))
            NativeSurfaceText.Draw(canvas,new string('W',2000),face,13,-10.3f,28.2f,new(243,243,243));
        canvas.Restore();canvas.Flush();
        if(factor!=1)NativeSurfaceRaster.DownsampleBox(high!,result,factor);
        return result;
    }
    private static SKSurface RenderFixed(SKTypeface face,string text,float size,float scale,int mode,int grid)
    {
        using var scope=NativeDirectWriteTextRasterizer.UseFixedModesForEvidence(mode,grid);
        return Render(face,text,size,scale,0);
    }
    private static byte[] Pixels(SKSurface surface)
    {
        using var pixels=surface.PeekPixels();var result=new byte[pixels.Width*pixels.Height*4];
        for(int y=0;y<pixels.Height;y++)Marshal.Copy(pixels.GetPixels()+y*pixels.RowBytes,result,y*pixels.Width*4,pixels.Width*4);
        return result;
    }
    private static void WriteEvidence(SKSurface reference,SKSurface candidate,SKSurface legacy,string name,SKSurface fixedNatural,SKSurface fixedSymmetric)
    {
        string? root=Environment.GetEnvironmentVariable("HALOBATTERY_TEXT_EVIDENCE_ROOT");
        if(string.IsNullOrEmpty(root))return;
        root=Path.GetFullPath(root);if(!root.StartsWith("D:\\",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Text evidence must be on D:.");
        Directory.CreateDirectory(root);
        foreach(var item in new[]{("reference-physical",reference),("new-physical",candidate),("reference-4x-mitchell",legacy),("dwrite-fixed4-grid1",fixedNatural),("dwrite-fixed5-grid2",fixedSymmetric)})
        {using var image=item.Item2.Snapshot();using var png=image.Encode(SKEncodedImageFormat.Png,100);File.WriteAllBytes(Path.Combine(root,name+"-"+item.Item1+".png"),png.ToArray());}
    }
    private static string RepositoryRoot([CallerFilePath] string file="")=>Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!,"..",".."));
}
