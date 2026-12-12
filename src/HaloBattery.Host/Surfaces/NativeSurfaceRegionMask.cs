using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

/// <summary>Binary outer support of the owned, antialiased CPU silhouette.
/// Keeps every nonzero-alpha edge pixel; it does not claim a soft DWM mask.</summary>
internal sealed class NativeSurfaceRegionMask
{
    private readonly NativeSurfaceInterop.RECT[] bands;
    internal int Width {get;}internal int Height {get;}
    internal int BandCount=>bands.Length;
    private NativeSurfaceRegionMask(int width,int height,NativeSurfaceInterop.RECT[] bands)
    {Width=width;Height=height;this.bands=bands;}
    internal static unsafe NativeSurfaceRegionMask FromOuterAlpha(SKSurface surface)
    {
        surface.Canvas.Flush();using var pixels=surface.PeekPixels()??throw new InvalidOperationException("Missing owned CPU region pixels.");
        if(pixels.ColorType!=SKColorType.Bgra8888||pixels.Width>8192||pixels.Height>8192)
            throw new ArgumentException("Incompatible owned CPU region raster.");
        byte* first=(byte*)pixels.GetPixels();if(first==null)throw new InvalidOperationException("Missing owned CPU region storage.");
        List<NativeSurfaceInterop.RECT> result=[];
        for(int y=0;y<pixels.Height;y++)
        {
            byte* row=first+y*pixels.RowBytes;int left=0,right=pixels.Width;
            while(left<right&&row[left*4+3]==0)left++;
            while(right>left&&row[(right-1)*4+3]==0)right--;
            if(left==right)continue;
            if(result.Count>0&&result[^1] is var prior&&prior.Left==left&&prior.Right==right&&prior.Bottom==y)
                result[^1]=new(left,prior.Top,right,y+1);
            else result.Add(new(left,y,right,y+1));
        }
        return new(pixels.Width,pixels.Height,result.ToArray());
    }
    internal bool Contains(int x,int y)=>x>=0&&y>=0&&x<Width&&y<Height&&bands.Any(band=>band.Contains(x,y));
    internal NativeSurfaceInterop.RECT[] Intersect(NativeSurfaceInterop.RECT clip)
    {
        List<NativeSurfaceInterop.RECT> result=[];
        foreach(var band in bands)
        {
            int left=Math.Max(band.Left,clip.Left),top=Math.Max(band.Top,clip.Top),right=Math.Min(band.Right,clip.Right),bottom=Math.Min(band.Bottom,clip.Bottom);
            if(right>left&&bottom>top)result.Add(new(left,top,right,bottom));
        }
        return result.ToArray();
    }
}
