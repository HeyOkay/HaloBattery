using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
namespace HaloBattery.Settings;
internal sealed partial class ShellAnimatedSurface
{
 private readonly RectangleGeometry workAreaClip = new();
 private bool nativeViewportApplied;
 [DllImport("gdi32.dll",EntryPoint="CreateRectRgn",SetLastError=true)]private static extern nint ViewportCreateRectRgn(int left,int top,int right,int bottom);
 [DllImport("user32.dll",EntryPoint="SetWindowRgn",SetLastError=true)]private static extern int ViewportSetWindowRgn(nint hwnd,nint region,[MarshalAs(UnmanagedType.Bool)]bool redraw);
 [DllImport("gdi32.dll",EntryPoint="DeleteObject")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool ViewportDeleteObject(nint handle);
 internal void SetWorkAreaClip(RectInt32 window,RectInt32 workArea,double rasterizationScale,nint hwnd)
 {
  if(disposed)return;
  double dpi=double.IsFinite(rasterizationScale)&&rasterizationScale>0?rasterizationScale:1;
  // Stationary client-coordinate clip. Never attach it to the moving surface:
  // 36DIP motion with a12DIP final gap must not draw24DIP over the taskbar.
  int left=Math.Clamp(workArea.X-window.X,0,window.Width),top=Math.Clamp(workArea.Y-window.Y,0,window.Height);
  int right=Math.Clamp(workArea.X+workArea.Width-window.X,left,window.Width),bottom=Math.Clamp(workArea.Y+workArea.Height-window.Y,top,window.Height);
  workAreaClip.Rect=new Rect(left/dpi,top/dpi,(right-left)/dpi,(bottom-top)/dpi);
  Root.Clip=workAreaClip;
  // The same viewport is a native INPUT region. Transparent shadow padding
  // must not intercept Explorer/taskbar input across another UI thread.
  nint region=ViewportCreateRectRgn(left,top,right,bottom);
  if(region==0)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
  if(ViewportSetWindowRgn(hwnd,region,true)==0){ViewportDeleteObject(region);throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());}
  // On success User32 owns/deletes region.
  nativeViewportApplied=true;

 }
 internal Rect? WorkAreaClipForSmoke => ReferenceEquals(Root.Clip,workAreaClip)?workAreaClip.Rect:null;
}
public sealed partial class BatteryDayWindow
{
 private IDisposable? dismissObserver;
 private nint openingForeground, closingFocusTarget;
 private bool activationObserved,externalDepartureObserved,trayGestureObserved;
 private void StartDismissObservation()
 {
  StopDismissObservation();activationObserved=false;externalDepartureObserved=false;trayGestureObserved=false;closingFocusTarget=0;
  openingForeground=CustomMenuNative.GetForegroundWindow();
  dismissObserver=ShellDismissMonitor.Subscribe(OnObservedForeground,OnObservedMouseDown);
 }
 private void StopDismissObservation(){dismissObserver?.Dispose();dismissObserver=null;}
 private void OnObservedForeground(nint foreground)
 {
  if(!shown||closed||foreground==0)return;
  if(foreground==hwnd){if(SystemBackdrop is QuickSettingsBackdrop {IsRevealed:true})activationObserved=true;return;}
  // Shell transients can announce their focus while the application still owns
  // the foreground queue. Observe the user's destination throughout dismissal.
  if(activationObserved||externalDepartureObserved)RememberClosingFocus(foreground);
  if(closePending)return;
  if(!activationObserved&&foreground==openingForeground)return;
  // The mouse-down snapshot survives a released button while the UI queue is
  // busy. Let the already-queued Shell callback toggle this same instance.
  if(ShouldDeferTrayGesture()){HandleActivation(false);return;}
  UiEventLog.Write($"Day dismiss foreground=0x{foreground:x} initial=0x{openingForeground:x} activeSeen={activationObserved}");
  externalDepartureObserved=true;Close();
 }
 private bool ShouldDeferTrayGesture()=>trayGestureObserved||GetCursorPos(out var point)&&BatteryDayDeactivation.CanDeferTrayDeactivation(point.X,point.Y,(GetAsyncKeyState(1)&0x8000)!=0,anchor.X,anchor.Y,anchor.Width,anchor.Height);
 private void OnObservedMouseDown(int x,int y,uint message)
 {
  if(!shown||closed)return;
  if(closePending)
  {
   RememberClosingFocus(ClosingGetAncestor(ClosingWindowFromPoint(new NativePoint{X=x,Y=y}),2));
   externalDepartureObserved=true;return;
  }
  var bounds=VisiblePanelBounds();if(x>=bounds.X&&y>=bounds.Y&&x<(long)bounds.X+bounds.Width&&y<(long)bounds.Y+bounds.Height)return;
  if(message==0x0201&&x>=anchor.X&&y>=anchor.Y&&x<(long)anchor.X+anchor.Width&&y<(long)anchor.Y+anchor.Height){trayGestureObserved=true;return;}
  UiEventLog.Write($"Day dismiss outside button=0x{message:x} point={x},{y}");
  nint clicked=ClosingGetAncestor(ClosingWindowFromPoint(new NativePoint{X=x,Y=y}),2);
  RememberClosingFocus(clicked);
  externalDepartureObserved=true;Close();
 }
 private void RememberClosingFocus(nint destination)
 {
  nint root=ClosingGetAncestor(destination,2);
  if(root!=0)destination=root;
  if(destination==0||destination==hwnd||!ClosingTargetVisible(destination))return;
  if(closingFocusTarget==destination)return;
  closingFocusTarget=destination;
  UiEventLog.Write($"Day closing focus destination=0x{destination:x}");
 }
 private static bool ClosingTargetVisible(nint destination)=>CustomMenuNative.IsWindowVisible(destination)
  &&(ClosingGetDwmAttribute(destination,14,out int cloaked,sizeof(int))<0||cloaked==0);
 [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]private static extern int ClosingGetDwmAttribute(nint window,int attribute,out int value,int size);
 [DllImport("user32.dll",EntryPoint="WindowFromPoint")]private static extern nint ClosingWindowFromPoint(NativePoint point);
 [DllImport("user32.dll",EntryPoint="GetAncestor")]private static extern nint ClosingGetAncestor(nint window,uint flags);
}

internal sealed partial class TrayContextMenu { internal void OutsideDownForSmoke(int x,int y)=>OnObservedMouseDown(x,y,0x0201); }
public sealed partial class BatteryDayWindow { internal void OutsideDownForSmoke(int x,int y)=>OnObservedMouseDown(x,y,0x0201); }

internal sealed partial class ShellAnimatedSurface { internal void SetGrainForSmoke(bool enabled)=>grainHost.Opacity=enabled?1:0; }
internal sealed partial class CustomTrayMenuWindow { internal void SetGrainForSmoke(bool enabled)=>surface.SetGrainForSmoke(enabled); }
internal sealed partial class TrayContextMenu { internal void SetGrainForSmoke(bool enabled){foreach(var level in levels)level.SetGrainForSmoke(enabled);} }
public sealed partial class BatteryDayWindow { internal void SetGrainForSmoke(bool enabled)=>animatedSurface?.SetGrainForSmoke(enabled); }
