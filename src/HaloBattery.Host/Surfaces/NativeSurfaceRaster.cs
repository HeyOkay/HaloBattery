using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

/// <summary>Exact premultiplied BGRA area reduction over the owned CPU rasters.</summary>
internal static class NativeSurfaceRaster
{
    internal static unsafe void DownsampleBox(SKSurface source,SKSurface destination,int factor)
    {
        if(factor is <1 or >4)throw new ArgumentOutOfRangeException(nameof(factor));
        source.Canvas.Flush();
        using var input=source.PeekPixels()??throw new InvalidOperationException("Missing software source pixels.");
        using var output=destination.PeekPixels()??throw new InvalidOperationException("Missing software destination pixels.");
        if(input.Width!=output.Width*factor||input.Height!=output.Height*factor||input.ColorType!=SKColorType.Bgra8888||output.ColorType!=SKColorType.Bgra8888)
            throw new ArgumentException("Incompatible software area-reduction rasters.");
        byte* first=(byte*)input.GetPixels();byte* last=(byte*)output.GetPixels();
        if(first==null||last==null)throw new InvalidOperationException("Missing software pixel storage.");
        int width=output.Width,height=output.Height,inputStride=input.RowBytes,outputStride=output.RowBytes;
        if(factor==1)
        {
            if(first==last)return;
            for(int y=0;y<height;y++)Buffer.MemoryCopy(first+y*inputStride,last+y*outputStride,outputStride,width*4L);
            return;
        }
        const uint lanes=0x00ff00ff;
        int samples=factor*factor,half=samples/2;
        for(int y=0;y<height;y++)
        {
            uint* target=(uint*)(last+y*outputStride);
            byte* row=first+y*factor*inputStride;
            for(int x=0;x<width;x++)
            {
                uint rb=0,ga=0;
                for(int yy=0;yy<factor;yy++)
                {
                    uint* pixel=(uint*)(row+yy*inputStride)+x*factor;
                    for(int xx=0;xx<factor;xx++) {uint value=pixel[xx];rb+=value&lanes;ga+=(value>>8)&lanes;}
                }
                // Each16-bit lane sums at most16*255. There is no cross-lane
                // carry; divide only after the full box, with one rounding.
                if(factor==4)target[x]=(((rb+0x00080008)>>4)&lanes)|((((ga+0x00080008)>>4)&lanes)<<8);
                else if(factor==2)target[x]=(((rb+0x00020002)>>2)&lanes)|((((ga+0x00020002)>>2)&lanes)<<8);
                else target[x]=((rb&0xffff)+(uint)half)/(uint)samples|
                    ((((ga&0xffff)+(uint)half)/(uint)samples)<<8)|
                    ((((rb>>16)+(uint)half)/(uint)samples)<<16)|
                    ((((ga>>16)+(uint)half)/(uint)samples)<<24);
            }
        }
    }
}
