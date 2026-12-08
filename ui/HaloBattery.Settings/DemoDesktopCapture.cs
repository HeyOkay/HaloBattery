using System.ComponentModel;
using System.Runtime.InteropServices;
using SkiaSharp;
using Windows.Graphics;
namespace HaloBattery.Settings;

// Software-test capture of only the owned surface rectangle, including its
// desktop-composited Acrylic/shadow. No window is created and no input is sent.
internal static class DemoDesktopCapture
{
 internal static void Capture(RectInt32 area,string path)
 {
  if(area.Width<1||area.Height<1||(long)area.Width*area.Height>16_000_000)throw new ArgumentOutOfRangeException(nameof(area));
  nint screen=GetDC(0),dc=0,bitmap=0,previous=0;
  try
  {
   if(screen==0)throw new Win32Exception();dc=CreateCompatibleDC(screen);bitmap=CreateCompatibleBitmap(screen,area.Width,area.Height);
   if(dc==0||bitmap==0)throw new Win32Exception();previous=SelectObject(dc,bitmap);
   if(previous==0||previous==-1)throw new Win32Exception();
   if(!BitBlt(dc,0,0,area.Width,area.Height,screen,area.X,area.Y,0x40cc0020))throw new Win32Exception();
   SelectObject(dc,previous);previous=0;
   using var image=new SKBitmap(new SKImageInfo(area.Width,area.Height,SKColorType.Bgra8888,SKAlphaType.Opaque));
   var info=new Info{Header=new Header{Size=(uint)Marshal.SizeOf<Header>(),Width=area.Width,Height=-area.Height,Planes=1,BitCount=32}};
   if(GetDIBits(dc,bitmap,0,(uint)area.Height,image.GetPixels(),ref info,0)!=area.Height)throw new Win32Exception();
   using var png=image.Encode(SKEncodedImageFormat.Png,100);using var output=File.Create(path);png.SaveTo(output);
  }
  finally {if(previous!=0&&dc!=0)SelectObject(dc,previous);if(bitmap!=0)DeleteObject(bitmap);if(dc!=0)DeleteDC(dc);if(screen!=0)ReleaseDC(0,screen);}
 }
 [StructLayout(LayoutKind.Sequential)]private struct Header {public uint Size;public int Width,Height;public ushort Planes,BitCount;public uint Compression,ImageSize;public int XPels,YPels;public uint Used,Important;}
 [StructLayout(LayoutKind.Sequential)]private struct Info {public Header Header;public uint Color;}
 [DllImport("user32.dll")]private static extern nint GetDC(nint h);
 [DllImport("user32.dll")]private static extern int ReleaseDC(nint h,nint d);
 [DllImport("gdi32.dll")]private static extern nint CreateCompatibleDC(nint d);
 [DllImport("gdi32.dll")]private static extern nint CreateCompatibleBitmap(nint d,int w,int h);
 [DllImport("gdi32.dll")]private static extern nint SelectObject(nint d,nint b);
 [DllImport("gdi32.dll")]private static extern bool DeleteObject(nint b);
 [DllImport("gdi32.dll")]private static extern bool DeleteDC(nint d);
 [DllImport("gdi32.dll")]private static extern bool BitBlt(nint dst,int x,int y,int w,int h,nint src,int sx,int sy,uint op);
 [DllImport("gdi32.dll")]private static extern int GetDIBits(nint dc,nint bitmap,uint first,uint count,nint bits,ref Info info,uint usage);
}