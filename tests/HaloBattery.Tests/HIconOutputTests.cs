using HaloBattery.Core.Rendering;
namespace HaloBattery.Tests;
[Collection("NativeRendering")]
public sealed class HIconOutputTests
{
 [Theory][InlineData(16)][InlineData(20)][InlineData(24)][InlineData(32)]
 public void FinalNativeIconPreservesPhysicalSizeAndAntialiasing(int size)
 {
  using var renderer=new IconRenderer();var image=renderer.Render(new(72,Size:size,Kind:"keyboard"));
  using var final=SafeHIcon.Create(image);using var png=SafeHIcon.CreatePng(image);using var indirect=SafeHIcon.CreateIndirect(image);
  foreach(var icon in new[]{final,png,indirect})
  {
   var actual=icon.Inspect();Assert.Equal(size,actual.Width);Assert.Equal(size,actual.Height);
   Assert.Equal(image.BgraPremultiplied.Where((_,i)=>i%4==3),actual.Bgra.Where((_,i)=>i%4==3));
   Assert.True(actual.SemitransparentPixels>size,$"{(ReferenceEquals(icon,png)?"PNG":"DIB")}: partial={actual.SemitransparentPixels}");// PNG ICO loading generates Windows' transparency fallback mask, just as Pillow's
   // LoadImageW pipeline does. It is not required to be zero for an alpha HICON.
   if(ReferenceEquals(icon,indirect)) Assert.True(actual.ZeroMask);
   for(int i=0;i<actual.Bgra.Length;i+=4)
    for(int channel=0;channel<3;channel++)
     Assert.InRange(Math.Abs((actual.Bgra[i+channel]*actual.Bgra[i+3]+127)/255-image.BgraPremultiplied[i+channel]),0,1);
  }
 }
}
