// Geometry from assets/artwork/settings/lucide-*.svg, lucide-static v1.17.0, ISC.
// Exact card-only copy of the reference factory; protected Settings code stays unchanged.
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
namespace HaloBattery.Settings;
internal static class ReferenceDayLucide
{
 private static readonly Dictionary<string,string[]> LucidePaths=new()
 {
  ["keyboard"]=new[]{"M10 8h.01","M12 12h.01","M14 8h.01","M16 12h.01","M18 8h.01","M6 8h.01","M7 16h10","M8 12h.01","M4.0,4.0 H20.0 A2.0,2.0 0 0 1 22.0,6.0 V18.0 A2.0,2.0 0 0 1 20.0,20.0 H4.0 A2.0,2.0 0 0 1 2.0,18.0 V6.0 A2.0,2.0 0 0 1 4.0,4.0 Z"},
  ["headphones"]=new[]{"M3 14h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a9 9 0 0 1 18 0v7a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3"},
  ["mic"]=new[]{"M12 19v3","M19 10v2a7 7 0 0 1-14 0v-2","M12.0,2.0 H12.0 A3.0,3.0 0 0 1 15.0,5.0 V12.0 A3.0,3.0 0 0 1 12.0,15.0 H12.0 A3.0,3.0 0 0 1 9.0,12.0 V5.0 A3.0,3.0 0 0 1 12.0,2.0 Z"},
  ["speaker"]=new[]{"M6.0,2.0 H18.0 A2.0,2.0 0 0 1 20.0,4.0 V20.0 A2.0,2.0 0 0 1 18.0,22.0 H6.0 A2.0,2.0 0 0 1 4.0,20.0 V4.0 A2.0,2.0 0 0 1 6.0,2.0 Z","M12 6h.01","M8.0,14.0 A4.0,4.0 0 1 0 16.0,14.0 A4.0,4.0 0 1 0 8.0,14.0","M12 14h.01"},
  ["webcam"]=new[]{"M4.0,10.0 A8.0,8.0 0 1 0 20.0,10.0 A8.0,8.0 0 1 0 4.0,10.0","M9.0,10.0 A3.0,3.0 0 1 0 15.0,10.0 A3.0,3.0 0 1 0 9.0,10.0","M7 22h10","M12 22v-4"},
  ["heart-pulse"]=new[]{"M2 9.5a5.5 5.5 0 0 1 9.591-3.676.56.56 0 0 0 .818 0A5.49 5.49 0 0 1 22 9.5c0 2.29-1.5 4-3 5.5l-5.492 5.313a2 2 0 0 1-3 .019L5 15c-1.5-1.5-3-3.2-3-5.5","M3.22 13H9.5l.5-1 2 4.5 2-7 1.5 3.5h5.27"},
  ["house"]=new[]{"M15 21v-8a1 1 0 0 0-1-1h-4a1 1 0 0 0-1 1v8","M3 10a2 2 0 0 1 .709-1.528l7-6a2 2 0 0 1 2.582 0l7 6A2 2 0 0 1 21 10v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"},
  ["watch"]=new[]{"M12 10v2.2l1.6 1","m16.13 7.66-.81-4.05a2 2 0 0 0-2-1.61h-2.68a2 2 0 0 0-2 1.61l-.78 4.05","m7.88 16.36.8 4a2 2 0 0 0 2 1.61h2.72a2 2 0 0 0 2-1.61l.81-4.05","M6.0,12.0 A6.0,6.0 0 1 0 18.0,12.0 A6.0,6.0 0 1 0 6.0,12.0"},
  ["tv-minimal"]=new[]{"M7 21h10","M4.0,3.0 H20.0 A2.0,2.0 0 0 1 22.0,5.0 V15.0 A2.0,2.0 0 0 1 20.0,17.0 H4.0 A2.0,2.0 0 0 1 2.0,15.0 V5.0 A2.0,2.0 0 0 1 4.0,3.0 Z"},
  ["radar"]=new[]{"M19.07 4.93A10 10 0 0 0 6.99 3.34","M4 6h.01","M2.29 9.62A10 10 0 1 0 21.31 8.35","M16.24 7.76A6 6 0 1 0 8.23 16.67","M12 18h.01","M17.99 11.66A6 6 0 0 1 15.77 16.67","M10.0,12.0 A2.0,2.0 0 1 0 14.0,12.0 A2.0,2.0 0 1 0 10.0,12.0","m13.41 10.59 5.66-5.66"},
  ["gamepad-2"]=new[]{"M6.0,11.0 L10.0,11.0","M8.0,9.0 L8.0,13.0","M15.0,12.0 L15.01,12.0","M18.0,10.0 L18.01,10.0","M17.32 5H6.68a4 4 0 0 0-3.978 3.59c-.006.052-.01.101-.017.152C2.604 9.416 2 14.456 2 16a3 3 0 0 0 3 3c1 0 1.5-.5 2-1l1.414-1.414A2 2 0 0 1 9.828 16h4.344a2 2 0 0 1 1.414.586L17 18c.5.5 1 1 2 1a3 3 0 0 0 3-3c0-1.545-.604-6.584-.685-7.258-.007-.05-.011-.1-.017-.151A4 4 0 0 0 17.32 5z"},
  ["smartphone"]=new[]{"M7.0,2.0 H17.0 A2.0,2.0 0 0 1 19.0,4.0 V20.0 A2.0,2.0 0 0 1 17.0,22.0 H7.0 A2.0,2.0 0 0 1 5.0,20.0 V4.0 A2.0,2.0 0 0 1 7.0,2.0 Z","M12 18h.01"},
  ["bluetooth"]=new[]{"m7 7 10 10-5 5V2l5 5L7 17"},
  ["info"]=new[]{"M2.0,12.0 A10.0,10.0 0 1 0 22.0,12.0 A10.0,10.0 0 1 0 2.0,12.0","M12 16v-4","M12 8h.01"},
  ["mouse"]=new[]{"M12.0,2.0 H12.0 A7.0,7.0 0 0 1 19.0,9.0 V15.0 A7.0,7.0 0 0 1 12.0,22.0 H12.0 A7.0,7.0 0 0 1 5.0,15.0 V9.0 A7.0,7.0 0 0 1 12.0,2.0 Z","M12 6v4"},
 };
 internal static UIElement CreateLucideIcon(string name,double size,string strokeColor,double strokeThickness=1.5)
 {
  name=name.Replace("lucide-","");
  if(!LucidePaths.TryGetValue(name,out var paths))paths=LucidePaths["info"];
  var stroke=strokeColor;
  var geometry=string.Concat(paths.Select(d=>FormattableString.Invariant($"<Path Data='{d}' Stroke='{stroke}' StrokeThickness='{strokeThickness}' StrokeLineJoin='Round' StrokeStartLineCap='Round' StrokeEndLineCap='Round'/>")));
  return (UIElement)XamlReader.Load(FormattableString.Invariant($"<Viewbox xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Width='{size}' Height='{size}' VerticalAlignment='Center'><Canvas Width='24' Height='24'>{geometry}</Canvas></Viewbox>"));
 }
 internal static string DeviceKindGlyph(string? kind)=>kind switch
 {
  "mouse"=>"mouse", "keyboard"=>"keyboard", "headset"=>"headphones",
  "microphone"=>"mic", "speaker"=>"speaker", "webcam"=>"webcam",
  "health"=>"heart-pulse", "smart_home"=>"house", "watch"=>"watch",
  "phone"=>"smartphone", "display"=>"tv-minimal", "tracker"=>"radar",
  "gamepad" or "dualshock" or "dualsense"=>"gamepad-2", _=>"bluetooth"
 };
}
