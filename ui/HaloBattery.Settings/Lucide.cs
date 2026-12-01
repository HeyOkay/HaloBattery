// Geometry from assets/artwork/settings/lucide-*.svg, lucide-static v1.17.0, ISC.
// See assets/artwork/settings/README.md and sources.json for attribution and provenance.
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
namespace HaloBattery.Settings;
public sealed partial class MainWindow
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
  ["languages"]=new[]{"m5 8 6 6","m4 14 6-6 2-3","M2 5h12","M7 2h1","m22 22-5-10-5 10","M14 18h6"},
  ["circle-arrow-up"]=new[]{"M2.0,12.0 A10.0,10.0 0 1 0 22.0,12.0 A10.0,10.0 0 1 0 2.0,12.0","m16 12-4-4-4 4","M12 16V8"},
  ["smartphone"]=new[]{"M7.0,2.0 H17.0 A2.0,2.0 0 0 1 19.0,4.0 V20.0 A2.0,2.0 0 0 1 17.0,22.0 H7.0 A2.0,2.0 0 0 1 5.0,20.0 V4.0 A2.0,2.0 0 0 1 7.0,2.0 Z","M12 18h.01"},
  ["smartphone-nfc"]=new[]{"M3.0,6.0 H8.0 A1.0,1.0 0 0 1 9.0,7.0 V17.0 A1.0,1.0 0 0 1 8.0,18.0 H3.0 A1.0,1.0 0 0 1 2.0,17.0 V7.0 A1.0,1.0 0 0 1 3.0,6.0 Z","M13 8.32a7.43 7.43 0 0 1 0 7.36","M16.46 6.21a11.76 11.76 0 0 1 0 11.58","M19.91 4.1a15.91 15.91 0 0 1 .01 15.8"},
  ["bluetooth"]=new[]{"m7 7 10 10-5 5V2l5 5L7 17"},
  ["circle"]=new[]{"M2.0,12.0 A10.0,10.0 0 1 0 22.0,12.0 A10.0,10.0 0 1 0 2.0,12.0"},
  ["loader-circle"]=new[]{"M21 12a9 9 0 1 1-6.219-8.56"},
  ["sun-moon"]=new[]{"M12 2v2","M14.837 16.385a6 6 0 1 1-7.223-7.222c.624-.147.97.66.715 1.248a4 4 0 0 0 5.26 5.259c.589-.255 1.396.09 1.248.715","M16 12a4 4 0 0 0-4-4","m19 5-1.256 1.256","M20 12h2"},
  ["battery-full"]=new[]{"M10 10v4","M14 10v4","M22 14v-4","M6 10v4","M4.0,6.0 H16.0 A2.0,2.0 0 0 1 18.0,8.0 V16.0 A2.0,2.0 0 0 1 16.0,18.0 H4.0 A2.0,2.0 0 0 1 2.0,16.0 V8.0 A2.0,2.0 0 0 1 4.0,6.0 Z"},
  ["bell-off"]=new[]{"M10.268 21a2 2 0 0 0 3.464 0","M17 17H4a1 1 0 0 1-.74-1.673C4.59 13.956 6 12.499 6 8a6 6 0 0 1 .258-1.742","m2 2 20 20","M8.668 3.01A6 6 0 0 1 18 8c0 2.687.77 4.653 1.707 6.05"},
  ["battery-medium"]=new[]{"M10 14v-4","M22 14v-4","M6 14v-4","M4.0,6.0 H16.0 A2.0,2.0 0 0 1 18.0,8.0 V16.0 A2.0,2.0 0 0 1 16.0,18.0 H4.0 A2.0,2.0 0 0 1 2.0,16.0 V8.0 A2.0,2.0 0 0 1 4.0,6.0 Z"},
  ["bell"]=new[]{"M10.268 21a2 2 0 0 0 3.464 0","M3.262 15.326A1 1 0 0 0 4 17h16a1 1 0 0 0 .74-1.673C19.41 13.956 18 12.499 18 8A6 6 0 0 0 6 8c0 4.499-1.411 5.956-2.738 7.326"},
  ["check"]=new[]{"M20 6 9 17l-5-5"},
  ["chevron-down"]=new[]{"m6 9 6 6 6-6"},
  ["chevron-right"]=new[]{"m9 18 6-6-6-6"},
  ["download"]=new[]{"M12 15V3","M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4","m7 10 5 5 5-5"},
  ["external-link"]=new[]{"M15 3h6v6","M10 14 21 3","M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"},
  ["eye-closed"]=new[]{"m15 18-.722-3.25","M2 8a10.645 10.645 0 0 0 20 0","m20 15-1.726-2.05","m4 15 1.726-2.05","m9 18 .722-3.25"},
  ["eye-off"]=new[]{"M10.733 5.076a10.744 10.744 0 0 1 11.205 6.575 1 1 0 0 1 0 .696 10.747 10.747 0 0 1-1.444 2.49","M14.084 14.158a3 3 0 0 1-4.242-4.242","M17.479 17.499a10.75 10.75 0 0 1-15.417-5.151 1 1 0 0 1 0-.696 10.75 10.75 0 0 1 4.446-5.143","m2 2 20 20"},
  ["eye"]=new[]{"M2.062 12.348a1 1 0 0 1 0-.696 10.75 10.75 0 0 1 19.876 0 1 1 0 0 1 0 .696 10.75 10.75 0 0 1-19.876 0","M9.0,12.0 A3.0,3.0 0 1 0 15.0,12.0 A3.0,3.0 0 1 0 9.0,12.0"},
  ["folder-open"]=new[]{"m6 14 1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2"},
  ["info"]=new[]{"M2.0,12.0 A10.0,10.0 0 1 0 22.0,12.0 A10.0,10.0 0 1 0 2.0,12.0","M12 16v-4","M12 8h.01"},
  ["maximize-2"]=new[]{"M15 3h6v6","m21 3-7 7","m3 21 7-7","M9 21H3v-6"},
  ["menu"]=new[]{"M4 5h16","M4 12h16","M4 19h16"},
  ["minimize-2"]=new[]{"m14 10 7-7","M20 10h-6V4","m3 21 7-7","M4 14h6v6"},
  ["minus"]=new[]{"M5 12h14"},
  ["mouse"]=new[]{"M12.0,2.0 H12.0 A7.0,7.0 0 0 1 19.0,9.0 V15.0 A7.0,7.0 0 0 1 12.0,22.0 H12.0 A7.0,7.0 0 0 1 5.0,15.0 V9.0 A7.0,7.0 0 0 1 12.0,2.0 Z","M12 6v4"},
  ["palette"]=new[]{"M12 22a1 1 0 0 1 0-20 10 9 0 0 1 10 9 5 5 0 0 1-5 5h-2.25a1.75 1.75 0 0 0-1.4 2.8l.3.4a1.75 1.75 0 0 1-1.4 2.8z","M13.0,6.5 A0.5,0.5 0 1 0 14.0,6.5 A0.5,0.5 0 1 0 13.0,6.5","M17.0,10.5 A0.5,0.5 0 1 0 18.0,10.5 A0.5,0.5 0 1 0 17.0,10.5","M6.0,12.5 A0.5,0.5 0 1 0 7.0,12.5 A0.5,0.5 0 1 0 6.0,12.5","M8.0,7.5 A0.5,0.5 0 1 0 9.0,7.5 A0.5,0.5 0 1 0 8.0,7.5"},
  ["pencil"]=new[]{"M21.174 6.812a1 1 0 0 0-3.986-3.987L3.842 16.174a2 2 0 0 0-.5.83l-1.321 4.352a.5.5 0 0 0 .623.622l4.353-1.32a2 2 0 0 0 .83-.497z","m15 5 4 4"},
  ["plus"]=new[]{"M5 12h14","M12 5v14"},
  ["refresh-cw"]=new[]{"M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8","M21 3v5h-5","M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16","M8 16H3v5"},
  ["search"]=new[]{"m21 21-4.34-4.34","M3.0,11.0 A8.0,8.0 0 1 0 19.0,11.0 A8.0,8.0 0 1 0 3.0,11.0"},
  ["settings"]=new[]{"M9.671 4.136a2.34 2.34 0 0 1 4.659 0 2.34 2.34 0 0 0 3.319 1.915 2.34 2.34 0 0 1 2.33 4.033 2.34 2.34 0 0 0 0 3.831 2.34 2.34 0 0 1-2.33 4.033 2.34 2.34 0 0 0-3.319 1.915 2.34 2.34 0 0 1-4.659 0 2.34 2.34 0 0 0-3.32-1.915 2.34 2.34 0 0 1-2.33-4.033 2.34 2.34 0 0 0 0-3.831A2.34 2.34 0 0 1 6.35 6.051a2.34 2.34 0 0 0 3.319-1.915","M9.0,12.0 A3.0,3.0 0 1 0 15.0,12.0 A3.0,3.0 0 1 0 9.0,12.0"},
  ["sliders-horizontal"]=new[]{"M10 5H3","M12 19H3","M14 3v4","M16 17v4","M21 12h-9","M21 19h-5","M21 5h-7","M8 10v4","M8 12H3"},
  ["wrench"]=new[]{"M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.106-3.105c.32-.322.863-.22.983.218a6 6 0 0 1-8.259 7.057l-7.91 7.91a1 1 0 0 1-2.999-3l7.91-7.91a6 6 0 0 1 7.057-8.259c.438.12.54.662.219.984z"},
  ["x"]=new[]{"M18 6 6 18","m6 6 12 12"},
 };
 internal UIElement LucideIcon(string name,double size=20,string? strokeColor=null,double strokeThickness=1.5)
  =>CreateLucideIcon(name,size,strokeColor??(dark?"#FFFFFF":"#1B1B1B"),strokeThickness);
 // Shared vector factory: popup-only callers do not construct a Settings window.
 internal static UIElement CreateLucideIcon(string name,double size,string strokeColor,double strokeThickness=1.5)
 {
  name=name.Replace("lucide-","");
  if(!LucidePaths.TryGetValue(name,out var paths))paths=LucidePaths["info"];
  var stroke=strokeColor;
  var geometry=string.Concat(paths.Select(d=>FormattableString.Invariant($"<Path Data='{d}' Stroke='{stroke}' StrokeThickness='{strokeThickness}' StrokeLineJoin='Round' StrokeStartLineCap='Round' StrokeEndLineCap='Round'/>")));
  return (UIElement)XamlReader.Load(FormattableString.Invariant($"<Viewbox xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Width='{size}' Height='{size}' VerticalAlignment='Center'><Canvas Width='24' Height='24'>{geometry}</Canvas></Viewbox>"));
 }
 private static string NavigationIcon(string id)=>id switch
 {"general"=>"sliders-horizontal","devices"=>"mouse","icons"=>"palette","notifications"=>"bell","advanced"=>"wrench","about"=>"info",_=>"sliders-horizontal"};
 internal static string DeviceKindGlyph(string? kind)=>kind switch
 {
  "mouse"=>"mouse", "keyboard"=>"keyboard", "headset"=>"headphones",
  "microphone"=>"mic", "speaker"=>"speaker", "webcam"=>"webcam",
  "health"=>"heart-pulse", "smart_home"=>"house", "watch"=>"watch",
  "phone"=>"smartphone", "display"=>"tv-minimal", "tracker"=>"radar",
  "gamepad" or "dualshock" or "dualsense"=>"gamepad-2", _=>"bluetooth"
 };
}
