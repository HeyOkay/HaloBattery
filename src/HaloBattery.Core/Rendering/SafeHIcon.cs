using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SkiaSharp;

namespace HaloBattery.Core.Rendering;

/// <summary>Owns one non-shared HICON. Static callers dispose after Notify; animation cycles own cached handles.</summary>
public sealed partial class SafeHIcon : SafeHandleZeroOrMinusOneIsInvalid
{
    private SafeHIcon(nint value) : base(true) => SetHandle(value);
    protected override bool ReleaseHandle() => DestroyIcon(handle) != 0;

    public const string CreationMethod = "LoadImageW/single-physical-size-PNG-ICO";
    public static SafeHIcon Create(RenderedIcon image)
    {
        if (image.Size is not (16 or 20 or 24 or 32) || image.BgraPremultiplied.Length != image.Size * image.Size * 4)
            throw new ArgumentException("Invalid tray image.");
        // Same as halo/tray_dpi.py: Pillow single-frame ICO -> LoadImageW at exact
        // taskbar physical dimensions, LR_LOADFROMFILE, no LR_DEFAULTSIZE/scaling.
        using var bitmap = new SKBitmap(new SKImageInfo(image.Size,image.Size,SKColorType.Bgra8888,SKAlphaType.Premul));
        Marshal.Copy(image.BgraPremultiplied,0,bitmap.GetPixels(),image.BgraPremultiplied.Length);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png,100);
        string path = Path.Combine(Path.GetTempPath(), $"halobattery-{Guid.NewGuid():N}.ico");
        try
        {
            using (var file = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using (var writer = new BinaryWriter(file))
            {
                writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)1);
                writer.Write((byte)image.Size); writer.Write((byte)image.Size); writer.Write((byte)0); writer.Write((byte)0);
                writer.Write((ushort)1); writer.Write((ushort)32); writer.Write((uint)png.Size); writer.Write((uint)22);
                writer.Write(png.Span);
            }
            nint value = LoadImage(0,path,1,image.Size,image.Size,0x10);
            if(value == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            return new(value);
        }
        finally { File.Delete(path); }
    }
    [LibraryImport("user32.dll", EntryPoint="LoadImageW", StringMarshalling=StringMarshalling.Utf16, SetLastError=true)]
    private static partial nint LoadImage(nint instance,string path,uint kind,int width,int height,uint flags);
    public static unsafe SafeHIcon CreateIndirect(RenderedIcon image)
    {
        ArgumentNullException.ThrowIfNull(image);
        int size = image.Size;
        if (size is not (16 or 20 or 24 or 32) || image.BgraPremultiplied.Length != size * size * 4)
            throw new ArgumentException("Invalid tray image dimensions or buffer.");
        // CreateIconIndirect interprets its DIB as straight BGRA and premultiplies internally.
        // Explicitly unpremultiply Skia pixels once; DrawIconEx regression guards double darkening.
        var info = new BitmapInfo { HeaderSize=40, Width=size, Height=-size, Planes=1, Bits=32 };
        nint bits;
        nint color=CreateDIBSection(0,in info,0,out bits,0,0);
        if(color==0) throw new Win32Exception(Marshal.GetLastPInvokeError());
        nint mask=0;
        try
        {
            byte* destination=(byte*)bits;
            for(int i=0;i<image.BgraPremultiplied.Length;i+=4)
            {
                int alpha=image.BgraPremultiplied[i+3];
                destination[i+3]=(byte)alpha;
                for(int channel=0;channel<3;channel++) destination[i+channel]=alpha==0?(byte)0:(byte)Math.Min(255,(image.BgraPremultiplied[i+channel]*255+alpha/2)/alpha);
            }
            byte[] zeroMask = new byte[((size+15)/16)*2*size];
            fixed(byte* zero=zeroMask) mask=CreateBitmap(size,size,1,1,(nint)zero);
            if(mask==0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            var iconInfo=new IconInfo { IsIcon=1,Mask=mask,Color=color };
            nint icon=CreateIconIndirect(in iconInfo);
            if(icon==0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            return new(icon);
        }
        finally { if(mask!=0) DeleteObject(mask); DeleteObject(color); }
    }
    public static unsafe SafeHIcon CreatePng(RenderedIcon image)
    {
        if(image.Size is not (16 or 20 or 24 or 32) || image.BgraPremultiplied.Length!=image.Size*image.Size*4) throw new ArgumentException("Invalid tray image.");
        using var bitmap=new SKBitmap(new SKImageInfo(image.Size,image.Size,SKColorType.Bgra8888,SKAlphaType.Premul));
        Marshal.Copy(image.BgraPremultiplied,0,bitmap.GetPixels(),image.BgraPremultiplied.Length);
        using var data=bitmap.Encode(SKEncodedImageFormat.Png,100);
        fixed(byte* bytes=data.Span)
        {
            var value=CreateIconFromResourceEx(bytes,(uint)data.Size,1,0x30000,image.Size,image.Size,0);
            if(value==0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            return new(value);
        }
    }
    public unsafe IconInspection Inspect()
    {
        if(!GetIconInfo(handle,out var info))throw new Win32Exception(Marshal.GetLastPInvokeError());
        nint dc=CreateCompatibleDC(0);
        try
        {
            if(GetObject(info.Color,Marshal.SizeOf<NativeBitmap>(),out var bitmap)==0)throw new Win32Exception();
            int width=bitmap.Width,height=Math.Abs(bitmap.Height);
            var header=new BitmapInfo {HeaderSize=40,Width=width,Height=-height,Planes=1,Bits=32};
            byte[] pixels=new byte[width*height*4];
            fixed(byte* p=pixels) if(GetDIBits(dc,info.Color,0,(uint)height,p,ref header,0)==0)throw new Win32Exception();
            // Read monochrome mask as32-bit pixels: black means every AND bit is zero.
            var maskHeader=new BitmapInfo {HeaderSize=40,Width=width,Height=-height,Planes=1,Bits=32};
            byte[] mask=new byte[width*height*4];
            fixed(byte* p=mask) if(GetDIBits(dc,info.Mask,0,(uint)height,p,ref maskHeader,0)==0)throw new Win32Exception();
            bool zero=true; for(int i=0;i<mask.Length;i+=4)zero &= mask[i]==0 && mask[i+1]==0 && mask[i+2]==0;
            int partial=0; for(int i=3;i<pixels.Length;i+=4)if(pixels[i]>0 && pixels[i]<255)partial++;
            return new(width,height,partial,zero,pixels);
        }
        finally {if(dc!=0)DeleteDC(dc);DeleteObject(info.Color);DeleteObject(info.Mask);}
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativeBitmap { public int Type,Width,Height,WidthBytes;public ushort Planes,BitsPixel;public nint Bits; }
    [LibraryImport("user32.dll",SetLastError=true)] private static unsafe partial nint CreateIconFromResourceEx(byte* data,uint size,int icon,uint version,int width,int height,uint flags);
    [LibraryImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]private static partial bool GetIconInfo(nint icon,out IconInfo info);
    [LibraryImport("gdi32.dll",EntryPoint="GetObjectW")] private static partial int GetObject(nint bitmap,int size,out NativeBitmap value);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] private static unsafe partial int GetDIBits(nint dc,nint bitmap,uint first,uint lines,byte* bits,ref BitmapInfo info,uint usage);
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo { public uint HeaderSize; public int Width,Height; public ushort Planes,Bits; public uint Compression,ImageSize; public int XPels,YPels; public uint Colors,Important,FirstColor; }
    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public int IsIcon; public uint X,Y; public nint Mask,Color; }
    [LibraryImport("gdi32.dll",SetLastError=true)] private static partial nint CreateDIBSection(nint dc,in BitmapInfo info,uint usage,out nint bits,nint section,uint offset);
    [LibraryImport("gdi32.dll",SetLastError=true)] private static partial nint CreateBitmap(int width,int height,uint planes,uint bits,nint data);
    [LibraryImport("gdi32.dll")] private static partial int DeleteObject(nint handle);
    [LibraryImport("user32.dll",SetLastError=true)] private static partial nint CreateIconIndirect(in IconInfo info);
    [LibraryImport("user32.dll",SetLastError=true)] private static partial int DestroyIcon(nint icon);
}

public sealed record IconInspection(int Width,int Height,int SemitransparentPixels,bool ZeroMask,byte[] Bgra);
