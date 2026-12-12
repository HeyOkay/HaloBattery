using System.ComponentModel;
using System.Runtime.InteropServices;
using HaloBattery.Core.Presentation;
using HaloBattery.Tray.Shell;
using Microsoft.UI.Windowing;
using Windows.Foundation;
using Windows.Graphics;

namespace HaloBattery.Settings;

internal sealed record TrayShellSnapshot(TrayAnchor Anchor,RectInt32 WorkArea,RectInt32 MonitorBounds,double Scale,TrayTaskbarEdge Edge)
{
 internal int GapPixels => checked((int)Math.Round(TrayPopupPlacement.DefaultGapDip*Scale,MidpointRounding.AwayFromZero));
 internal Point ToOwnerPoint(double screenX,double screenY,nint ownerHwnd)
 {
  var origin=new TrayShellGeometry.NativePoint();
  if(!TrayShellGeometry.ClientToScreen(ownerHwnd,ref origin))throw new Win32Exception(Marshal.GetLastWin32Error());
  uint dpi=TrayShellGeometry.GetDpiForWindow(ownerHwnd);
  double scale=dpi==0?Scale:dpi/96d;
  return new((screenX-origin.X)/scale,(screenY-origin.Y)/scale);
 }
 internal int GapFromTaskbar(RectInt32 visual) => Edge switch
 {
  TrayTaskbarEdge.Bottom=>WorkArea.Y+WorkArea.Height-visual.Y-visual.Height,
  TrayTaskbarEdge.Top=>visual.Y-WorkArea.Y,
  TrayTaskbarEdge.Left=>visual.X-WorkArea.X,
  TrayTaskbarEdge.Right=>WorkArea.X+WorkArea.Width-visual.X-visual.Width,
  _=>throw new InvalidOperationException("Unknown tray edge."),
 };
}

// One immutable, fresh per-invocation coordinate snapshot. No previous owner
// position, foreground window or taskbar activation participates in placement.
internal static class TrayShellGeometry
{
 internal static TrayShellSnapshot Resolve(TrayAnchor anchor)
 {
  int x=checked((int)((long)anchor.Left+((long)anchor.Right-anchor.Left)/2));
  int y=checked((int)((long)anchor.Top+((long)anchor.Bottom-anchor.Top)/2));
  nint monitor=MonitorFromPoint(new NativePoint(x,y),2);
  var info=new MonitorInfo {Size=(uint)Marshal.SizeOf<MonitorInfo>()};
  if(monitor==0||!GetMonitorInfo(monitor,ref info))throw new Win32Exception(Marshal.GetLastWin32Error());
  var bounds=new RectInt32(info.Bounds.Left,info.Bounds.Top,info.Bounds.Right-info.Bounds.Left,info.Bounds.Bottom-info.Bounds.Top);
  var work=new RectInt32(info.Work.Left,info.Work.Top,info.Work.Right-info.Work.Left,info.Work.Bottom-info.Work.Top);
  uint dpi=96;if(GetDpiForMonitor(monitor,0,out uint actual,out _)>=0&&actual>0)dpi=actual;
  var margins=new[]{(TrayTaskbarEdge.Left,(long)info.Work.Left-info.Bounds.Left),(TrayTaskbarEdge.Top,(long)info.Work.Top-info.Bounds.Top),
   (TrayTaskbarEdge.Right,(long)info.Bounds.Right-info.Work.Right),(TrayTaskbarEdge.Bottom,(long)info.Bounds.Bottom-info.Work.Bottom)};
  var largest=margins.MaxBy(m=>m.Item2);
  TrayTaskbarEdge edge=largest.Item2>0?largest.Item1:new[]{(TrayTaskbarEdge.Left,Math.Abs((long)x-info.Bounds.Left)),
   (TrayTaskbarEdge.Top,Math.Abs((long)y-info.Bounds.Top)),(TrayTaskbarEdge.Right,Math.Abs((long)info.Bounds.Right-x)),
   (TrayTaskbarEdge.Bottom,Math.Abs((long)info.Bounds.Bottom-y))}.MinBy(m=>m.Item2).Item1;
  return new(anchor,work,bounds,dpi/96d,edge);
 }
 internal static PopupPlacement Place(TrayShellSnapshot snapshot,int widthPx,int heightPx) => TrayPopupPlacement.AtEdge(
  checked((int)((long)snapshot.Anchor.Left+((long)snapshot.Anchor.Right-snapshot.Anchor.Left)/2)),
  checked((int)((long)snapshot.Anchor.Top+((long)snapshot.Anchor.Bottom-snapshot.Anchor.Top)/2)),widthPx,heightPx,
  new(snapshot.WorkArea.X,snapshot.WorkArea.Y,snapshot.WorkArea.Width,snapshot.WorkArea.Height),snapshot.Edge,checked((uint)Math.Round(snapshot.Scale*96)));
 [StructLayout(LayoutKind.Sequential)]internal struct NativePoint {internal int X,Y;internal NativePoint(int x,int y){X=x;Y=y;}}
 [StructLayout(LayoutKind.Sequential)]private struct NativeRect {internal int Left,Top,Right,Bottom;}
 [StructLayout(LayoutKind.Sequential)]private struct MonitorInfo {internal uint Size;internal NativeRect Bounds,Work;internal uint Flags;}
 [DllImport("user32.dll")]private static extern nint MonitorFromPoint(NativePoint point,uint flags);
 [DllImport("user32.dll",EntryPoint="GetMonitorInfoW",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
 [DllImport("shcore.dll")]private static extern int GetDpiForMonitor(nint monitor,int kind,out uint x,out uint y);
 [DllImport("user32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool ClientToScreen(nint window,ref NativePoint point);
 [DllImport("user32.dll")]internal static extern uint GetDpiForWindow(nint window);
}
