using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
namespace HaloBattery.Settings;
// In-process layout evidence for synthetic QA only. Does not capture other windows or send input.
internal static class DemoSurfaceCapture
{
 internal static async Task Capture(FrameworkElement element,string path)
 {
  var args=Environment.GetCommandLineArgs();
  if(!args.Contains("--demo-tray")||!args.Contains("--demo-ui-smoke")||!args.Contains("--report"))throw new InvalidOperationException("Synthetic QA only.");
  element.UpdateLayout();
  double scale=element.XamlRoot?.RasterizationScale??1;
  int width=(int)Math.Ceiling(element.ActualWidth*scale),height=(int)Math.Ceiling(element.ActualHeight*scale);
  if(width<100||height<100)throw new InvalidOperationException($"Surface clipped: {width}x{height}");
  var bitmap=new RenderTargetBitmap();await bitmap.RenderAsync(element,width,height);
  var pixels=await bitmap.GetPixelsAsync();
  using var file=new FileStream(path,FileMode.Create,FileAccess.ReadWrite,FileShare.None);
  using var stream=file.AsRandomAccessStream();
  var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
  encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)bitmap.PixelWidth,(uint)bitmap.PixelHeight,96*scale,96*scale,pixels.ToArray());
  await encoder.FlushAsync();
 }
}
