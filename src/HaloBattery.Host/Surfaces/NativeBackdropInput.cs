namespace HaloBattery.Host.Surfaces;

internal static class NativeBackdropInput
{
    internal static bool IsPointerMessage(uint message)=>message is >=0x200 and <=0x20E or 0x2A3;
    internal static bool IsClientPointMessage(uint message)=>message is >=0x200 and <=0x209 or >=0x20B and <=0x20D;
    internal static nint PackClientPoint(int x,int y)=>unchecked((nint)((uint)(ushort)x|((uint)(ushort)y<<16)));
}
