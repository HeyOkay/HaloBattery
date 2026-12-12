using System.Text.Json.Nodes;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

internal readonly record struct NativeSurfaceRasterEvidence(int Width,int Height,int NonzeroAlphaPixels,int HighCoveragePixels,int MaximumAlpha)
{
    internal JsonObject ToJson()=>new(){["Width"]=Width,["Height"]=Height,["NonzeroAlphaPixels"]=NonzeroAlphaPixels,["HighCoveragePixels"]=HighCoveragePixels,["MaximumAlpha"]=MaximumAlpha,["Scope"]="Read-only owned BGRA8 pixels; proves CPU content only, never window visibility"};
    internal static unsafe NativeSurfaceRasterEvidence Capture(SKSurface surface)
    {
        surface.Canvas.Flush();using var pixels=surface.PeekPixels()??throw new InvalidOperationException("Missing owned CPU raster.");
        if(pixels.ColorType!=SKColorType.Bgra8888)throw new ArgumentException("Evidence requires the owned BGRA8 raster.",nameof(surface));
        byte* first=(byte*)pixels.GetPixels();if(first==null)throw new InvalidOperationException("Missing owned CPU pixel storage.");
        int nonzero=0,high=0,maximum=0;
        for(int y=0;y<pixels.Height;y++)
        {
            byte* row=first+y*pixels.RowBytes;
            for(int x=0;x<pixels.Width;x++){int alpha=row[x*4+3];if(alpha!=0)nonzero++;if(alpha>=128)high++;maximum=Math.Max(maximum,alpha);}
        }
        return new(pixels.Width,pixels.Height,nonzero,high,maximum);
    }
}
