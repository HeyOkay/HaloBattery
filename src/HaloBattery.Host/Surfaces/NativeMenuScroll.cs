namespace HaloBattery.Host.Surfaces;

internal static class NativeMenuScroll
{
    internal static float EnsureVisible(float offset,float viewport,float content,float rowTop,float rowBottom)
    {
        if(rowTop<offset+4)offset=rowTop-4;
        else if(rowBottom>offset+viewport-4)offset=rowBottom-viewport+4;
        return Math.Clamp(offset,0,Math.Max(0,content-viewport));
    }
}
