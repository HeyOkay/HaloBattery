using System.Text.Json;
using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeSurfaceShadowTests
{
    [Theory]
    [InlineData(1.25f, 100)]
    [InlineData(1.5f, 120)]
    public void PaddingIsOneXAndDoesNotInflateTheFourXContentRaster(float scale,int padding)
    {
        var layout=NativeSurfaceShadowLayout.Create(450,309,scale);
        Assert.Equal(padding,layout.Padding);
        Assert.Equal(450+2*padding,layout.Width);Assert.Equal(309+2*padding,layout.Height);
        Assert.Equal((long)layout.Width*layout.Height*4,layout.Bytes);
        Assert.Equal(450,layout.ContentWidth);Assert.Equal(309,layout.ContentHeight);
        Assert.Equal(28*scale/3,NativeSurfaceShadow.SigmaPixels(scale));
    }
    [Fact]
    public void InvalidDpiAndOversizedPaddingFailBeforeNativeAllocation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(()=>NativeSurfaceShadowLayout.Create(450,309,float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(()=>NativeSurfaceShadowLayout.Create(8192,8192,8));
        Assert.Throws<ArgumentOutOfRangeException>(()=>NativeSurfaceShadowLayout.Create(0,309,1));
    }
    [Fact]
    public void ConstructionAndRepeatedDisposalCreateNoHiddenShadowWindowOrBuffer()
    {
        var layer=new NativeSurfaceShadowLayer();
        Assert.Equal(nint.Zero,layer.Handle);Assert.Equal(0,layer.BufferBytes);
        layer.Dispose();layer.Dispose();
        Assert.Equal(nint.Zero,layer.Handle);Assert.Equal(0,layer.BufferBytes);
        Assert.Throws<ObjectDisposedException>(()=>layer.Prepare(450,309,1.25f,false));
    }
    [Fact]
    public void DarkShadowGaussianProfileStaysWithinOneA8OfTheAcceptedFrame()
    {
        // Historical4.2 frame pins the unchanged exterior baseline only.
        // It is NOT the newly requested nativeDWM context-menu1.18 reference.
        string path=Path.Combine(AppContext.BaseDirectory,"Fixtures","native-surface-shadow-reference.json");
        using var reference=JsonDocument.Parse(File.ReadAllText(path));var root=reference.RootElement;
        Assert.Equal("558E0B3B6E55A784A59B5258D2B68CE0C14AF1ABAD6B36117F7825B017DD4AF0",root.GetProperty("SourceSHA256").GetString());
        var layout=NativeSurfaceShadowLayout.Create(450,309,1.25f);
        using var bitmap=new SKBitmap(new SKImageInfo(layout.Width,layout.Height,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var canvas=new SKCanvas(bitmap);using var shadow=new NativeSurfaceShadow();canvas.Clear(SKColors.Transparent);shadow.Draw(canvas,layout,false);canvas.Flush();
        int maximum=0;
        foreach(var point in root.GetProperty("Samples").EnumerateArray())
        {
            int x=point[0].GetInt32(),y=point[1].GetInt32(),expected=point[2].GetInt32();
            maximum=Math.Max(maximum,Math.Abs(bitmap.GetPixel(x,y).Alpha-expected));
        }
        // This concerns straight exterior alpha sections only. It does not
        // certify corners, material compositing, animation or full-frame parity.
        Assert.InRange(maximum,0,1);
    }
    [Fact]
    public void ThemeChangesKeepLegacyExteriorAlphasButClearPanelInterior()
    {
        var layout=NativeSurfaceShadowLayout.Create(450,309,1.25f);
        using var bitmap=new SKBitmap(layout.Width,layout.Height);using var canvas=new SKCanvas(bitmap);using var shadow=new NativeSurfaceShadow();
        canvas.Clear(SKColors.Transparent);shadow.Draw(canvas,layout,false);canvas.Flush();
        // Previously this asserted opaque shadow alpha102 under the panel.
        // That is precisely the unintended darkening behind translucent SWCA.
        Assert.Equal(0,bitmap.GetPixel(325,250).Alpha);Assert.Equal(0,bitmap.GetPixel(0,0).Alpha);
        byte dark=bitmap.GetPixel(325,layout.Padding+layout.ContentHeight+5).Alpha;
        Assert.InRange(dark,1,NativeSurfaceShadow.Alpha(false));
        Assert.Equal(0x66,NativeSurfaceShadow.Alpha(false));Assert.Equal(0x4D,NativeSurfaceShadow.Alpha(true));
        canvas.Clear(SKColors.Transparent);shadow.Draw(canvas,layout,true);canvas.Flush();
        Assert.Equal(0,bitmap.GetPixel(325,250).Alpha);
        Assert.InRange(bitmap.GetPixel(325,layout.Padding+layout.ContentHeight+5).Alpha,1,dark-1);
    }
    [Theory]
    [InlineData(1f,false)]
    [InlineData(1.25f,false)]
    [InlineData(1.5f,false)]
    [InlineData(1f,true)]
    [InlineData(1.25f,true)]
    [InlineData(1.5f,true)]
    public void RoundedKnockoutUsesThePanelOriginRatherThanTheOffsetShadow(float scale,bool light)
    {
        var layout=NativeSurfaceShadowLayout.Create(225,293,scale);
        using var actual=Render(layout,light,true);using var previous=Render(layout,light,false);
        float radius=NativeSurfaceShadow.CornerRadiusDip*scale;
        bool cornerShadowPreserved=false;
        for(int y=0;y<layout.Height;y++)for(int x=0;x<layout.Width;x++)
        {
            double distance=PanelDistance(x+.5,y+.5,layout,radius);
            if(distance< -1)Assert.Equal(new SKColor(0,0,0,0),actual.GetPixel(x,y));
            if(distance>1)
            {
                Assert.Equal(previous.GetPixel(x,y),actual.GetPixel(x,y));
                if(x>=layout.Padding&&x<layout.Padding+radius&&y>=layout.Padding&&y<layout.Padding+radius&&previous.GetPixel(x,y).Alpha>0)cornerShadowPreserved=true;
            }
        }
        Assert.True(cornerShadowPreserved,"The rounded corner cutout must not clear the entire rectangular panel bounds.");
        int centre=layout.Padding+layout.ContentWidth/2;
        Assert.Equal(0,actual.GetPixel(centre,layout.Padding).Alpha);
        Assert.Equal(0,actual.GetPixel(centre,layout.Padding+layout.ContentHeight-1).Alpha);
        // A cutout mistakenly shifted down by8DIP would also erase this tail.
        Assert.Equal(previous.GetPixel(centre,layout.Padding+layout.ContentHeight),actual.GetPixel(centre,layout.Padding+layout.ContentHeight));
        Assert.True(actual.GetPixel(centre,layout.Padding+layout.ContentHeight).Alpha>0);
        if(scale==1.25f)WriteShadowEvidence("root-before",previous,layout,light,false);
    }
    [Theory]
    [InlineData(1f,false)]
    [InlineData(1.25f,false)]
    [InlineData(1.5f,false)]
    [InlineData(1f,true)]
    [InlineData(1.25f,true)]
    [InlineData(1.5f,true)]
    public void DayRootChildAndGrandchildHaveIdenticalFourDirectionExteriorProfiles(float scale,bool light)
    {
        byte[]? expected=null;
        foreach(var size in new[]{(Name:"day",W:450,H:309),(Name:"root",W:225,H:293),(Name:"child",W:194,H:210),(Name:"grandchild",W:160,H:330)})
        {
            var layout=NativeSurfaceShadowLayout.Create(size.W,size.H,scale);
            using var bitmap=Render(layout,light,true);
            var profile=FourDirectionProfile(bitmap,layout);
            if(expected is not null)Assert.Equal(expected,profile);
            expected=profile;
            if(scale==1.25f)WriteShadowEvidence(size.Name,bitmap,layout,light,true);
        }
    }
    private static void WriteShadowEvidence(string name,SKBitmap bitmap,NativeSurfaceShadowLayout layout,bool light,bool interiorCleared)
    {
        string? root=Environment.GetEnvironmentVariable("HALOBATTERY_SHADOW_EVIDENCE_ROOT");if(string.IsNullOrEmpty(root))return;
        root=Path.GetFullPath(root);if(!root.StartsWith("D:\\",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Shadow evidence must be on D:.");
        Directory.CreateDirectory(root);string stem=Path.Combine(root,(light?"light-":"dark-")+name+"-125");
        using var image=SKImage.FromBitmap(bitmap);using(var png=image.Encode(SKEncodedImageFormat.Png,100))File.WriteAllBytes(stem+"-alpha-1x.png",png.ToArray());
        int cx=layout.Padding+layout.ContentWidth/2,cy=layout.Padding+layout.ContentHeight/2;
        var centres=new[]{(Name:"left",X:layout.Padding,Y:cy),(Name:"right",X:layout.Padding+layout.ContentWidth,Y:cy),
            (Name:"top",X:cx,Y:layout.Padding),(Name:"bottom",X:cx,Y:layout.Padding+layout.ContentHeight)};
        using var strips=new SKBitmap(4*32*4,32*4);using(var canvas=new SKCanvas(strips))
        {
            canvas.Clear(SKColors.White);
            for(int i=0;i<centres.Length;i++)
            {
                var p=centres[i];canvas.DrawImage(image,new SKRect(p.X-16,p.Y-16,p.X+16,p.Y+16),new SKRect(i*128,0,(i+1)*128,128),new SKSamplingOptions(SKFilterMode.Nearest));
            }
        }
        using(var preview=SKImage.FromBitmap(strips))using(var png=preview.Encode(SKEncodedImageFormat.Png,100))File.WriteAllBytes(stem+"-four-directions-4x.png",png.ToArray());
        var profile=FourDirectionProfile(bitmap,layout);
        var samples=Enumerable.Range(0,profile.Length/4).Select(i=>new{DistancePixels=i,Left=profile[i*4],Right=profile[i*4+1],Top=profile[i*4+2],Bottom=profile[i*4+3]}).ToArray();
        File.WriteAllText(stem+"-profile.json",JsonSerializer.Serialize(new
        {Reference="Exterior retained from15B7; NOT a measured1.18DWM reference",InteriorCleared=interiorCleared,Scale=layout.Scale,Panel=new{X=layout.Padding,Y=layout.Padding,Width=layout.ContentWidth,Height=layout.ContentHeight},
            BlurRadiusDip=NativeSurfaceShadow.BlurRadiusDip,SigmaPixels=NativeSurfaceShadow.SigmaPixels(layout.Scale),OffsetDip=NativeSurfaceShadow.OffsetDip,ColourAlpha=NativeSurfaceShadow.Alpha(light),
            SampleOrder="left,right,top,bottom at centre;distance0 is first exterior pixel",Preview="32x32 physical neighbours nearest-enlarged4x onto white; left/right/top/bottom",Samples=samples},new JsonSerializerOptions{WriteIndented=true}));
    }
    private static double PanelDistance(double x,double y,NativeSurfaceShadowLayout layout,float radius)
    {
        double qx=Math.Abs(x-layout.Padding-layout.ContentWidth/2d)-(layout.ContentWidth/2d-radius);
        double qy=Math.Abs(y-layout.Padding-layout.ContentHeight/2d)-(layout.ContentHeight/2d-radius);
        return Math.Sqrt(Math.Max(qx,0)*Math.Max(qx,0)+Math.Max(qy,0)*Math.Max(qy,0))+Math.Min(Math.Max(qx,qy),0)-radius;
    }
    private static byte[] FourDirectionProfile(SKBitmap bitmap,NativeSurfaceShadowLayout layout)
    {
        int cx=layout.Padding+layout.ContentWidth/2,cy=layout.Padding+layout.ContentHeight/2;
        var result=new List<byte>();
        for(int distance=0;distance<Math.Ceiling(48*layout.Scale);distance++)
        {
            result.Add(bitmap.GetPixel(layout.Padding-1-distance,cy).Alpha);
            result.Add(bitmap.GetPixel(layout.Padding+layout.ContentWidth+distance,cy).Alpha);
            result.Add(bitmap.GetPixel(cx,layout.Padding-1-distance).Alpha);
            result.Add(bitmap.GetPixel(cx,layout.Padding+layout.ContentHeight+distance).Alpha);
        }
        return result.ToArray();
    }
    private static SKBitmap Render(NativeSurfaceShadowLayout layout,bool light,bool knockout)
    {
        var bitmap=new SKBitmap(new SKImageInfo(layout.Width,layout.Height,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var canvas=new SKCanvas(bitmap);canvas.Clear(SKColors.Transparent);
        if(knockout){using var shadow=new NativeSurfaceShadow();shadow.Draw(canvas,layout,light);}
        else
        {
            using var filter=SKMaskFilter.CreateBlur(SKBlurStyle.Normal,NativeSurfaceShadow.SigmaPixels(layout.Scale));
            using var paint=new SKPaint{IsAntialias=true,Color=new(0,0,0,NativeSurfaceShadow.Alpha(light)),MaskFilter=filter};
            float left=layout.Padding,top=layout.Padding+NativeSurfaceShadow.OffsetDip*layout.Scale;
            canvas.DrawRoundRect(new SKRect(left,top,left+layout.ContentWidth,top+layout.ContentHeight),NativeSurfaceShadow.CornerRadiusDip*layout.Scale,NativeSurfaceShadow.CornerRadiusDip*layout.Scale,paint);
        }
        canvas.Flush();return bitmap;
    }
}
