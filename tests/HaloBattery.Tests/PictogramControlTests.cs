using HaloBattery.Core.Rendering;
using SkiaSharp;
namespace HaloBattery.Tests;
public class PictogramControlTests
{
    [Theory]
    [InlineData(18)] [InlineData(23)] [InlineData(27)] [InlineData(36)] [InlineData(45)]
    public void ControlIsRasterizedAtItsExactPhysicalSize(int pixels)
    {
        using var renderer=new IconRenderer();
        using var image=SKBitmap.Decode(renderer.RenderPictogramPng("mouse",pixels,false));
        Assert.Equal(pixels,image.Width); Assert.Equal(pixels,image.Height);
        Assert.Contains(image.Pixels,p=>p.Alpha is >0 and <255);
        Assert.Contains(image.Pixels,p=>p.Alpha>200);
        Assert.Equal((byte)0,image.GetPixel(0,0).Alpha);
    }
    [Theory] [InlineData("mouse")] [InlineData("keyboard")] [InlineData("headset")] [InlineData("gamepad")] [InlineData("unknown")]
    public void DeviceVectorsHaveActualInk(string kind)
    {
        using var renderer=new IconRenderer();
        using var image=SKBitmap.Decode(renderer.RenderPictogramPng(kind,23,true));
        Assert.Contains(image.Pixels,p=>p.Alpha>100 && p.Red<10);
    }
}
