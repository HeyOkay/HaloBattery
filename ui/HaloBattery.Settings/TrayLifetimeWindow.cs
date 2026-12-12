using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace HaloBattery.Settings;

/// <summary>One never-shown XAML Window keeps Application.Start alive while all
/// transient surfaces are closed. The native Shell callback HWND does not count
/// toward WinUI's last-Window lifetime. Owned exclusively by the application UI thread.</summary>
internal sealed partial class TrayLifetimeWindow : IDisposable
{
 private Window? window;
 private readonly int ownerThread=Environment.CurrentManagedThreadId;
 internal TrayLifetimeWindow(Action<string> log)
 {
  window=new Window {Title="HaloBattery tray lifetime"};
  var appWindow=window.AppWindow;
  appWindow.IsShownInSwitchers=false;
  if(appWindow.Presenter is OverlappedPresenter presenter)
  {
   presenter.IsResizable=false;presenter.IsMaximizable=false;presenter.IsMinimizable=false;
   presenter.IsAlwaysOnTop=false;presenter.SetBorderAndTitleBar(false,false);
  }
  nint hwnd=WinRT.Interop.WindowNative.GetWindowHandle(window);
  nint nativeStyle=GetWindowLongPtrW(hwnd,-16);
  SetWindowLongPtrW(hwnd,-16,(nativeStyle&~(nint)0x00cf0000)|unchecked((nint)0x80000000u));
  nint style=GetWindowLongPtrW(hwnd,-20);
  SetWindowLongPtrW(hwnd,-20,(style|0x80)&~(nint)0x40008); // TOOLWINDOW, no APPWINDOW/TOPMOST.
  // HIDEWINDOW | NOACTIVATE | NOMOVE; explicitly remove TOPMOST and size in pixels.
  if(!SetWindowPos(hwnd,-2,0,0,1,1,0xb2))throw new Win32Exception(Marshal.GetLastWin32Error());
  appWindow.Hide(); // Never Show/Activate, no content, backdrop, shadow or animations.
  if(!GetWindowRect(hwnd,out var rect)||IsWindowVisible(hwnd)||rect.Right-rect.Left!=1||rect.Bottom-rect.Top!=1||(GetWindowLongPtrW(hwnd,-20)&8)!=0)
   throw new InvalidOperationException("Tray lifetime HWND must stay hidden,1x1,and non-topmost.");
  log($"WinUI keepalive created hwnd=0x{hwnd:x} hidden=True size=1x1 topmost=False");
 }
 public void Dispose()
 {
  if(Environment.CurrentManagedThreadId!=ownerThread)throw new InvalidOperationException("Close the tray lifetime window on the UI thread.");
  var closing=window;window=null;closing?.Close();
 }
 [StructLayout(LayoutKind.Sequential)]private struct Rect {public int Left,Top,Right,Bottom;}
 [DllImport("user32.dll",SetLastError=true)]private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
 [DllImport("user32.dll")]private static extern bool IsWindowVisible(nint hwnd);
 [DllImport("user32.dll")]private static extern bool GetWindowRect(nint hwnd,out Rect rectangle);
 [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]private static extern nint GetWindowLongPtrW(nint hwnd,int index);
 [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]private static extern nint SetWindowLongPtrW(nint hwnd,int index,nint value);
}