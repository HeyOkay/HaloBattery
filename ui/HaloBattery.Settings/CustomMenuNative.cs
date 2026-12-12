using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Graphics;
namespace HaloBattery.Settings;
internal static class CustomMenuNative
{
 [StructLayout(LayoutKind.Sequential)]internal struct Point {public int X,Y;}
 [StructLayout(LayoutKind.Sequential)]private struct Rect {public int L,T,R,B;}
 internal static void Configure(nint hwnd,nint owner)
 {
  long ex=GetWindowLongPtr(hwnd,-20).ToInt64();SetWindowLongPtr(hwnd,-20,(nint)((ex|0x80)&~0x40100));
  long style=GetWindowLongPtr(hwnd,-16).ToInt64();SetWindowLongPtr(hwnd,-16,(nint)((style&~0x00cc0000)|0x80000000L));
  SetWindowLongPtr(hwnd,-8,owner); // Root has no hidden native owner; children explicitly own to their parent.
  SetWindowPos(hwnd,0,0,0,0,0,0x37);
 }
 internal static RectInt32 Bounds(nint hwnd){if(!GetWindowRect(hwnd,out var r))throw new Win32Exception(Marshal.GetLastWin32Error());return new(r.L,r.T,r.R-r.L,r.B-r.T);}
 internal static bool ButtonsDown()=>new[]{1,2,4}.Any(vk=>(GetAsyncKeyState(vk)&0x8000)!=0);
 internal static void Stack(IReadOnlyList<nint> bottomToTop)
 {
  if(bottomToTop.Count==0)return;
  nint shell=FindWindowW("Shell_TrayWnd",null),monitor=MonitorFromWindow(bottomToTop[0],2);
  for(nint next=FindWindowExW(0,0,"Shell_SecondaryTrayWnd",null);next!=0;next=FindWindowExW(0,next,"Shell_SecondaryTrayWnd",null))
   if(IsWindowVisible(next)&&MonitorFromWindow(next,2)==monitor){shell=next;break;}
  if(shell!=0&&(!IsWindowVisible(shell)||MonitorFromWindow(shell,2)!=monitor||(GetWindowLongPtr(shell,-20).ToInt64()&8)==0))shell=0;
  // Stay in the popup band, but put the uppermost child directly BELOW Shell.
  // Reverse iteration then preserves grandchild > child > parent.
  nint above=shell!=0?shell:-1,batch=BeginDeferWindowPos(bottomToTop.Count);
  for(int i=bottomToTop.Count-1;i>=0&&batch!=0;i--){batch=DeferWindowPos(batch,bottomToTop[i],above,0,0,0,0,0x213);above=bottomToTop[i];}
  if(batch!=0&&EndDeferWindowPos(batch))return;
  above=shell!=0?shell:-1;for(int i=bottomToTop.Count-1;i>=0;i--){SetWindowPos(bottomToTop[i],above,0,0,0,0,0x213);above=bottomToTop[i];}
 }
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern nint FindWindowW(string cls,string? title);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern nint FindWindowExW(nint parent,nint after,string cls,string? title);
 [DllImport("user32.dll")]private static extern nint MonitorFromWindow(nint hwnd,uint flags);
 [DllImport("user32.dll")]internal static extern bool GetCursorPos(out Point point);
 [DllImport("user32.dll")]internal static extern nint GetForegroundWindow();
 [DllImport("user32.dll")]internal static extern bool GetLayeredWindowAttributes(nint hwnd,out uint color,out byte alpha,out uint flags);
 [DllImport("user32.dll")]internal static extern bool SetForegroundWindow(nint hwnd);
 [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);
 [DllImport("user32.dll")]internal static extern bool IsWindowVisible(nint hwnd);
 [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]internal static extern nint GetWindowLongPtr(nint hwnd,int index);
 [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]private static extern nint SetWindowLongPtr(nint hwnd,int index,nint value);
 [DllImport("user32.dll",SetLastError=true)]private static extern bool GetWindowRect(nint hwnd,out Rect rectangle);
 [DllImport("user32.dll")]private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
 [DllImport("user32.dll")]private static extern nint BeginDeferWindowPos(int count);
 [DllImport("user32.dll")]private static extern nint DeferWindowPos(nint batch,nint hwnd,nint after,int x,int y,int width,int height,uint flags);
 [DllImport("user32.dll")]private static extern bool EndDeferWindowPos(nint batch);
 [DllImport("user32.dll")]internal static extern nint GetTopWindow(nint hwnd);
 [DllImport("user32.dll")]internal static extern nint GetWindow(nint hwnd,uint command);
}

/// <summary>Transparent GPU-shadow margins must never eat desktop or taskbar input.</summary>
internal sealed partial class CustomMenuHitTestHook : IDisposable
{
 private const nuint HookId=0x48424d48;
 [UnmanagedFunctionPointer(CallingConvention.Winapi)]private delegate nint Subclass(nint hwnd,uint message,nint w,nint l,nuint id,nuint data);
 private readonly Subclass callback;private readonly Func<RectInt32> bounds;private nint window;
 internal CustomMenuHitTestHook(nint hwnd,Func<RectInt32> visibleBounds)
 {
  window=hwnd;bounds=visibleBounds;callback=WindowProc;
  if(!SetWindowSubclass(hwnd,callback,HookId,0))throw new Win32Exception(Marshal.GetLastWin32Error());
 }
 private nint WindowProc(nint hwnd,uint message,nint w,nint l,nuint id,nuint data)
 {
  if(message==0x84)
  {
   int x=(short)(l.ToInt64()&0xffff),y=(short)((l.ToInt64()>>16)&0xffff);var visible=bounds();
   if(x<visible.X||y<visible.Y||x>=(long)visible.X+visible.Width||y>=(long)visible.Y+visible.Height)return -1; // HTTRANSPARENT
  }
  if(message==0x82)Dispose();
  return DefSubclassProc(hwnd,message,w,l);
 }
 public void Dispose(){if(window==0)return;RemoveWindowSubclass(window,callback,HookId);window=0;}
 [DllImport("comctl32.dll",SetLastError=true)]private static extern bool SetWindowSubclass(nint hwnd,Subclass callback,nuint id,nuint data);
 [DllImport("comctl32.dll")]private static extern bool RemoveWindowSubclass(nint hwnd,Subclass callback,nuint id);
 [DllImport("comctl32.dll")]private static extern nint DefSubclassProc(nint hwnd,uint message,nint w,nint l);
}